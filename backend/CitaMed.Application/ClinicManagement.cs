using CitaMed.Domain;

namespace CitaMed.Application;

public sealed class ClinicManagement(IClinicData data, ICurrentUserService current, UserScope scope,
    IPasswordHasher passwords, ClinicClock clock)
{
    public async Task<Result<OrganizationDto>> OrganizationAsync(CancellationToken ct)
    {
        var org = await data.SingleAsync(data.Query<Organization>(), ct);
        return org is null ? Errors.NotFound("Organización") : Result<OrganizationDto>.Success(ToDto(org));
    }

    public Task<Result<OrganizationDto>> UpdateOrganizationAsync(OrganizationRequest request, CancellationToken ct) =>
        data.WriteAsync<OrganizationDto>(async () =>
        {
            var org = await data.SingleAsync(data.Query<Organization>(), ct);
            if (org is null)
                return Errors.NotFound("Organización");

            org.Update(request.Name.Trim(), request.ClinicAddress.Trim(), request.Phone, request.WhatsAppPhone);
            return ToDto(org);
        }, ct);

    public async Task<Result<IReadOnlyList<UserDto>>> UsersAsync(int page, CancellationToken ct)
    {
        if (!QueryLimits.ValidPage(page))
            return Errors.Invalid("Indica una página válida.");
        var users = await data.ListAsync(data.Query<User>().OrderBy(x => x.Email)
            .Skip((page - 1) * QueryLimits.PageSize).Take(QueryLimits.PageSize), ct);
        return users.Select(ToDto).ToArray();
    }

    public Task<Result<UserDto>> CreateUserAsync(CreateUserRequest request, CancellationToken ct)
    {
        var hash = passwords.Hash(request.Password);
        var email = User.NormalizeEmail(request.Email);
        return data.WriteAsync<UserDto>(async () =>
        {
            if (await data.AnyAsync(data.Query<User>().Where(x => x.Email == email), ct))
                return Errors.Conflict("Ya existe un usuario con ese correo.");

            var user = new User(current.OrganizationId, email, hash, request.FullName.Trim(), request.Role);
            data.Add(user);
            return ToDto(user);
        }, ct);
    }

    public Task<Result<UserDto>> DeactivateUserAsync(Guid id, CancellationToken ct) =>
        data.WriteAsync<UserDto>(async () =>
        {
            if (id == current.UserId)
                return Errors.Conflict("Un administrador no puede desactivar su propia cuenta.");

            var user = await data.SingleAsync(data.Query<User>().Where(x => x.Id == id), ct);
            if (user is null)
                return Errors.NotFound("Usuario");
            if (user.Role == Role.Admin && !await data.AnyAsync(data.Query<User>()
                .Where(x => x.Id != id && x.Role == Role.Admin && x.IsActive), ct))
                return Errors.Conflict("La clínica debe conservar un administrador activo.");

            user.Deactivate();
            var sessions = await data.ListAsync(data.Query<RefreshSession>().Where(x => x.UserId == id && x.RevokedAt == null), ct);
            foreach (var session in sessions)
                session.Revoke(clock.Now);
            return ToDto(user);
        }, ct);

    public async Task<Result<IReadOnlyList<DoctorDto>>> DoctorsAsync(int page, CancellationToken ct)
    {
        if (!QueryLimits.ValidPage(page))
            return Errors.Invalid("Indica una página válida.");

        var query = from doctor in data.Query<DoctorProfile>()
                    join user in data.Query<User>() on doctor.UserId equals user.Id
                    where current.Role == Role.Admin || (doctor.IsActive && user.IsActive)
                    orderby user.FullName, doctor.Id
                    select new DoctorDto(doctor.Id, user.Id, user.FullName, doctor.Specialty, doctor.ProfessionalLicense,
                        doctor.DefaultSlotMinutes, doctor.ConsultationFee, doctor.ColorHex, doctor.IsActive && user.IsActive);
        return await data.ListAsync(query.Skip((page - 1) * QueryLimits.PageSize).Take(QueryLimits.PageSize), ct);
    }

    public Task<Result<DoctorDto>> CreateDoctorAsync(CreateDoctorRequest request, CancellationToken ct) =>
        data.WriteAsync<DoctorDto>(async () =>
        {
            var user = await data.SingleAsync(data.Query<User>().Where(x => x.Id == request.UserId &&
                x.IsActive && x.Role == Role.Doctor), ct);
            if (user is null)
                return Errors.NotFound("Usuario médico");
            if (await data.AnyAsync(data.Query<DoctorProfile>().Where(x => x.UserId == user.Id), ct))
                return Errors.Conflict("El usuario ya tiene un perfil médico.");

            var s = request.Settings;
            var doctor = new DoctorProfile(current.OrganizationId, user.Id, s.Specialty, s.ProfessionalLicense,
                s.DefaultSlotMinutes, new Money(s.ConsultationFee), s.ColorHex);
            Apply(doctor, s);
            data.Add(doctor);
            return ToDto(doctor, user);
        }, ct);

    public Task<Result<DoctorDto>> UpdateDoctorAsync(Guid id, DoctorSettings request, CancellationToken ct) =>
        data.WriteAsync<DoctorDto>(async () =>
        {
            var doctor = await data.SingleAsync(data.Query<DoctorProfile>().Where(x => x.Id == id), ct);
            if (doctor is null)
                return Errors.NotFound("Doctor");

            var user = (await data.SingleAsync(data.Query<User>().Where(x => x.Id == doctor.UserId), ct))!;
            Apply(doctor, request);
            return ToDto(doctor, user);
        }, ct);

    public async Task<Result<IReadOnlyList<ScheduleEntry>>> ScheduleAsync(Guid doctorId, CancellationToken ct)
    {
        if (!await data.AnyAsync(data.Query<DoctorProfile>().Where(x => x.Id == doctorId), ct))
            return Errors.NotFound("Doctor");

        var schedule = await data.ListAsync(data.Query<DoctorSchedule>().Where(x => x.DoctorId == doctorId)
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartTime)
            .Select(x => new ScheduleEntry(x.DayOfWeek, x.StartTime, x.EndTime, x.BreakStart, x.BreakEnd)), ct);
        return schedule;
    }

    public Task<Result<IReadOnlyList<ScheduleEntry>>> SetScheduleAsync(Guid doctorId, ReplaceScheduleRequest request,
        CancellationToken ct) => data.WriteAsync<IReadOnlyList<ScheduleEntry>>(async () =>
    {
        if (!await data.AnyAsync(data.Query<DoctorProfile>().Where(x => x.Id == doctorId), ct))
            return Errors.NotFound("Doctor");

        var entries = request.Entries.OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartTime).ToArray();
        foreach (var day in entries.GroupBy(x => x.DayOfWeek))
        {
            ScheduleEntry? previous = null;
            foreach (var entry in day)
            {
                if (previous is not null && entry.StartTime < previous.EndTime)
                    return Errors.Invalid("Los horarios de un mismo día no pueden empalmarse.");
                previous = entry;
            }
        }

        var replacement = entries.Select(x => new DoctorSchedule(current.OrganizationId, doctorId, x.DayOfWeek,
            new TimeRange(x.StartTime, x.EndTime), x.BreakStart is { } start && x.BreakEnd is { } end
                ? new TimeRange(start, end) : null)).ToArray();

        var upcoming = await data.ListAsync(data.Query<Appointment>().Where(x => x.DoctorId == doctorId &&
            x.AppointmentDate >= clock.Today && (x.Status == AppointmentStatus.Scheduled ||
            x.Status == AppointmentStatus.Confirmed || x.Status == AppointmentStatus.WaitingRoom ||
            x.Status == AppointmentStatus.InConsultation)), ct);
        if (upcoming.Any(x => !replacement.Where(s => s.DayOfWeek == x.AppointmentDate.DayOfWeek)
            .SelectMany(s => s.WorkingRanges()).Any(r => r.Contains(new TimeRange(x.StartTime, x.EndTime)))))
            return Errors.Conflict("El horario deja citas activas fuera de la jornada.");

        data.RemoveRange(await data.ListAsync(data.Query<DoctorSchedule>().Where(x => x.DoctorId == doctorId), ct));
        foreach (var item in replacement)
            data.Add(item);
        return entries;
    }, ct);

    public async Task<Result<IReadOnlyList<PatientDto>>> PatientsAsync(string? search, int page, CancellationToken ct)
    {
        if (!QueryLimits.ValidPage(page) || search?.Length > 160)
            return Errors.Invalid("Indica un criterio y una página válidos.");

        var query = await PatientQueryAsync(ct);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.FullName.Contains(term) || x.Phone.Contains(term));
        }

        var patients = await data.ListAsync(query.OrderBy(x => x.FullName).ThenBy(x => x.Id)
            .Skip((page - 1) * QueryLimits.PageSize).Take(QueryLimits.PageSize), ct);
        return patients.Select(x => ToDto(x, current.Role)).ToArray();
    }

    public async Task<Result<PatientDto>> PatientAsync(Guid id, CancellationToken ct)
    {
        var query = await PatientQueryAsync(ct);
        var patient = await data.SingleAsync(query.Where(x => x.Id == id), ct);
        return patient is null ? Errors.NotFound("Paciente") : Result<PatientDto>.Success(ToDto(patient, current.Role));
    }

    public Task<Result<PatientDto>> SavePatientAsync(Guid? id, PatientRequest request, CancellationToken ct) =>
        data.WriteAsync<PatientDto>(async () =>
        {
            if (id is { } patientId)
            {
                var patient = await data.SingleAsync(data.Query<Patient>().Where(x => x.Id == patientId), ct);
                if (patient is null)
                    return Errors.NotFound("Paciente");
                if (request.UserId.HasValue && request.UserId != patient.UserId)
                    return Errors.Invalid("El usuario de portal se asigna al dar de alta al paciente.");

                var details = current.Role == Role.Receptionist ? request.Details with { Allergies = patient.Allergies } : request.Details;
                patient.Update(details);
                return ToDto(patient, current.Role);
            }

            if (request.UserId is { } userId)
            {
                if (current.Role != Role.Admin)
                    return Errors.Forbidden;
                if (!await data.AnyAsync(data.Query<User>().Where(x => x.Id == userId && x.IsActive && x.Role == Role.Patient), ct))
                    return Errors.NotFound("Usuario de portal");
                if (await data.AnyAsync(data.Query<Patient>().Where(x => x.UserId == userId), ct))
                    return Errors.Conflict("El usuario ya está vinculado a un paciente.");
            }

            var newDetails = current.Role == Role.Receptionist ? request.Details with { Allergies = null } : request.Details;
            var newPatient = new Patient(current.OrganizationId, request.UserId, newDetails);
            data.Add(newPatient);
            return ToDto(newPatient, current.Role);
        }, ct);

    public async Task<Result<IReadOnlyList<ServiceDto>>> ServicesAsync(int page, CancellationToken ct)
    {
        if (!QueryLimits.ValidPage(page))
            return Errors.Invalid("Indica una página válida.");
        var services = await data.ListAsync(data.Query<ClinicService>()
            .Where(x => current.Role == Role.Admin || x.IsActive).OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Skip((page - 1) * QueryLimits.PageSize).Take(QueryLimits.PageSize), ct);
        return services.Select(ToDto).ToArray();
    }

    public Task<Result<ServiceDto>> SaveServiceAsync(Guid? id, ServiceRequest request, CancellationToken ct) =>
        data.WriteAsync<ServiceDto>(async () =>
        {
            ClinicService service;
            if (id is { } serviceId)
            {
                var existing = await data.SingleAsync(data.Query<ClinicService>().Where(x => x.Id == serviceId), ct);
                if (existing is null)
                    return Errors.NotFound("Servicio");
                service = existing;
            }
            else
            {
                service = new ClinicService(current.OrganizationId, request.Name, new Money(request.Price));
                data.Add(service);
            }

            service.Update(request.Name, new Money(request.Price), request.IsActive);
            return ToDto(service);
        }, ct);

    public async Task<Result<IReadOnlyList<AuditDto>>> AuditAsync(int page, CancellationToken ct)
    {
        if (!QueryLimits.ValidPage(page))
            return Errors.Invalid("Indica una página válida.");
        return await data.ListAsync(data.Query<AuditLog>().OrderByDescending(x => x.OccurredAt).ThenBy(x => x.Id)
            .Skip((page - 1) * QueryLimits.PageSize).Take(QueryLimits.PageSize)
            .Select(x => new AuditDto(x.Id, x.UserId, x.EntityType, x.EntityId, x.Operation, x.ChangedFields,
                x.PreviousStatus, x.CurrentStatus, x.OccurredAt)), ct);
    }

    private async Task<IQueryable<Patient>> PatientQueryAsync(CancellationToken ct)
    {
        var query = data.Query<Patient>();
        if (current.Role == Role.Doctor)
        {
            var doctor = await scope.DoctorIdAsync(ct);
            var appointments = data.Query<Appointment>().Where(x => x.DoctorId == doctor);
            return query.Where(x => appointments.Any(a => a.PatientId == x.Id));
        }

        return query;
    }

    private static void Apply(DoctorProfile doctor, DoctorSettings settings) =>
        doctor.Update(settings.Specialty, settings.ProfessionalLicense, settings.DefaultSlotMinutes,
            new Money(settings.ConsultationFee), settings.ColorHex, settings.IsActive);

    private static OrganizationDto ToDto(Organization x) => new(x.Id, x.Name, x.ClinicAddress, x.Phone, x.WhatsAppPhone, x.IsActive);
    private static UserDto ToDto(User x) => new(x.Id, x.Email, x.FullName, x.Role, x.IsActive);
    private static DoctorDto ToDto(DoctorProfile x, User user) => new(x.Id, x.UserId, user.FullName, x.Specialty,
        x.ProfessionalLicense, x.DefaultSlotMinutes, x.ConsultationFee, x.ColorHex, x.IsActive && user.IsActive);
    private static PatientDto ToDto(Patient x, Role? role) => new(x.Id, x.UserId, x.FullName, x.BirthDate, x.Gender, x.Phone,
        x.WhatsAppPhone, x.Email, role == Role.Receptionist ? null : x.Allergies, x.EmergencyContact);
    private static ServiceDto ToDto(ClinicService x) => new(x.Id, x.Name, x.Price, x.IsActive);
}
