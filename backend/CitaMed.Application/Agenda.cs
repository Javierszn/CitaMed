using CitaMed.Domain;

namespace CitaMed.Application;

public static class SlotGenerator
{
    public static IReadOnlyList<SlotDto> Generate(IEnumerable<DoctorSchedule> schedule, int slotMinutes,
        IReadOnlyList<TimeRange> occupied)
    {
        if (slotMinutes <= 0)
            throw new ArgumentOutOfRangeException(nameof(slotMinutes));

        var slots = new List<SlotDto>();
        var duration = TimeSpan.FromMinutes(slotMinutes);
        foreach (var range in schedule.SelectMany(x => x.WorkingRanges()).OrderBy(x => x.Start))
        {
            for (var start = range.Start; range.End - start >= duration && start < range.End; start = start.Add(duration))
            {
                var slot = new TimeRange(start, start.Add(duration));
                slots.Add(new SlotDto(slot.Start, slot.End, !occupied.Any(slot.Overlaps)));
            }
        }

        return slots;
    }
}

public enum AppointmentAction { Confirm, CheckIn, StartConsultation, Complete, Cancel, MarkNoShow }

public sealed class Agenda(IClinicData data, ICurrentUserService current, UserScope scope, ClinicClock clock,
    INotificationService notifications)
{
    private IQueryable<Appointment> Active(Guid doctorId, DateOnly date) =>
        data.Query<Appointment>().Where(x => x.DoctorId == doctorId && x.AppointmentDate == date &&
            x.Status != AppointmentStatus.Cancelled && x.Status != AppointmentStatus.NoShow);

    public async Task<Result<IReadOnlyList<AppointmentDto>>> ListAsync(DateOnly? from, DateOnly? to, Guid? doctorId,
        int page, CancellationToken ct)
    {
        var start = from ?? clock.Today;
        var end = to ?? start;
        if (!QueryLimits.ValidRange(start, end, 93) || !QueryLimits.ValidPage(page))
            return Errors.Invalid("Usa un rango de hasta 93 días y una página válida.");

        var query = data.Query<Appointment>().Where(x => x.AppointmentDate >= start && x.AppointmentDate <= end);
        if (current.Role == Role.Doctor)
        {
            var own = await scope.DoctorIdAsync(ct);
            if (own is null || (doctorId.HasValue && doctorId != own))
                return Errors.Forbidden;
            doctorId = own;
        }

        if (current.Role == Role.Patient)
        {
            var own = await scope.PatientIdAsync(ct);
            if (own is null)
                return Errors.Forbidden;
            query = query.Where(x => x.PatientId == own);
        }

        if (doctorId is { } id)
            query = query.Where(x => x.DoctorId == id);
        var appointments = await data.ListAsync(query.OrderBy(x => x.AppointmentDate).ThenBy(x => x.StartTime)
            .ThenBy(x => x.Id).Skip((page - 1) * QueryLimits.PageSize).Take(QueryLimits.PageSize), ct);
        return appointments.Select(ToDto).ToArray();
    }

    public async Task<Result<AppointmentDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var appointment = await FindAsync(id, ct);
        return appointment is null ? Errors.NotFound("Cita") : Result<AppointmentDto>.Success(ToDto(appointment));
    }

    public async Task<Result<IReadOnlyList<SlotDto>>> SlotsAsync(Guid doctorId, DateOnly date, CancellationToken ct)
    {
        if (!QueryLimits.ValidDate(date))
            return Errors.Invalid("Indica una fecha válida.");
        if (current.Role == Role.Doctor && await scope.DoctorIdAsync(ct) != doctorId)
            return Errors.NotFound("Doctor");

        var doctor = await ActiveDoctorAsync(doctorId, ct);
        if (doctor is null)
            return Errors.NotFound("Doctor");

        var schedule = await ScheduleAsync(doctorId, date, ct);
        var appointments = await data.ListAsync(Active(doctorId, date), ct);
        var occupied = appointments.Select(x => new TimeRange(x.StartTime, x.EndTime)).ToArray();
        var slots = SlotGenerator.Generate(schedule, doctor.DefaultSlotMinutes, occupied);
        if (current.Role == Role.Patient)
            slots = slots.Select(x => x with { IsAvailable = x.IsAvailable && IsFuture(date, x.StartTime) }).ToArray();

        return Result<IReadOnlyList<SlotDto>>.Success(slots);
    }

    public async Task<Result<AppointmentDto>> BookAsync(BookAppointmentRequest request, CancellationToken ct)
    {
        var result = await data.WriteAsync<Appointment>(async () =>
        {
            Guid? patientId = request.PatientId;
            if (current.Role == Role.Patient)
            {
                var own = await scope.PatientIdAsync(ct);
                if (own is null || (patientId.HasValue && patientId != own))
                    return Errors.Forbidden;
                patientId = own;
            }

            if (patientId is not { } patient || !await data.AnyAsync(data.Query<Patient>().Where(x => x.Id == patient), ct))
                return Errors.NotFound("Paciente");
            if (!await scope.OwnsAsync(request.DoctorId, patient, ct))
                return Errors.Forbidden;

            var slot = new TimeRange(request.StartTime, request.EndTime);
            var error = await CheckAvailabilityAsync(request.DoctorId, request.AppointmentDate, slot, null, ct);
            if (error is not null)
                return error;

            var appointment = new Appointment(current.OrganizationId, request.DoctorId, patient,
                request.AppointmentDate, slot, request.Reason);
            data.Add(appointment);
            return appointment;
        }, ct);

        return await PublishAsync(result);
    }

    public async Task<Result<AppointmentDto>> RescheduleAsync(Guid id, RescheduleAppointmentRequest request, CancellationToken ct)
    {
        var result = await data.WriteAsync<Appointment>(async () =>
        {
            var appointment = await FindAsync(id, ct);
            if (appointment is null)
                return Errors.NotFound("Cita");

            var slot = new TimeRange(request.StartTime, request.EndTime);
            var error = await CheckAvailabilityAsync(appointment.DoctorId, request.AppointmentDate, slot, id, ct);
            if (error is not null)
                return error;

            appointment.Reschedule(request.AppointmentDate, slot);
            return appointment;
        }, ct);

        return await PublishAsync(result);
    }

    public async Task<Result<AppointmentDto>> ChangeStateAsync(Guid id, AppointmentAction action, string? reason, CancellationToken ct)
    {
        var result = await data.WriteAsync<Appointment>(async () =>
        {
            var appointment = await FindAsync(id, ct);
            if (appointment is null)
                return Errors.NotFound("Cita");

            switch (action)
            {
                case AppointmentAction.Confirm: appointment.Confirm(); break;
                case AppointmentAction.CheckIn: appointment.CheckIn(clock.Now); break;
                case AppointmentAction.StartConsultation: appointment.StartConsultation(clock.Now); break;
                case AppointmentAction.Complete: appointment.Complete(clock.Now); break;
                case AppointmentAction.Cancel: appointment.Cancel(reason ?? ""); break;
                case AppointmentAction.MarkNoShow: appointment.MarkNoShow(); break;
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }

            return appointment;
        }, ct);

        return await PublishAsync(result);
    }

    public async Task<WaitingRoomSnapshot> WaitingRoomAsync(CancellationToken ct)
    {
        var today = clock.Today;
        var query = from appointment in data.Query<Appointment>()
                    join patient in data.Query<Patient>() on appointment.PatientId equals patient.Id
                    join doctor in data.Query<DoctorProfile>() on appointment.DoctorId equals doctor.Id
                    join user in data.Query<User>() on doctor.UserId equals user.Id
                    where appointment.AppointmentDate == today
                    orderby appointment.StartTime, appointment.Id
                    select new { appointment.Id, Patient = patient.FullName, Doctor = user.FullName,
                        appointment.StartTime, appointment.Status };
        var entries = await data.ListAsync(query, ct);
        return new WaitingRoomSnapshot(today, entries.Select((x, index) =>
            new WaitingRoomEntry(x.Id, index + 1, x.Patient, x.Doctor, x.StartTime, x.Status)).ToArray());
    }

    private async Task<Appointment?> FindAsync(Guid id, CancellationToken ct)
    {
        var appointment = await data.SingleAsync(data.Query<Appointment>().Where(x => x.Id == id), ct);
        return appointment is not null && await scope.OwnsAsync(appointment.DoctorId, appointment.PatientId, ct)
            ? appointment : null;
    }

    private Task<DoctorProfile?> ActiveDoctorAsync(Guid id, CancellationToken ct) =>
        data.SingleAsync(from doctor in data.Query<DoctorProfile>()
                         join user in data.Query<User>() on doctor.UserId equals user.Id
                         where doctor.Id == id && doctor.IsActive && user.IsActive
                         select doctor, ct);

    private Task<List<DoctorSchedule>> ScheduleAsync(Guid doctorId, DateOnly date, CancellationToken ct) =>
        data.ListAsync(data.Query<DoctorSchedule>().Where(x => x.DoctorId == doctorId && x.DayOfWeek == date.DayOfWeek), ct);

    private async Task<Error?> CheckAvailabilityAsync(Guid doctorId, DateOnly date, TimeRange slot, Guid? excluded, CancellationToken ct)
    {
        var doctor = await ActiveDoctorAsync(doctorId, ct);
        if (doctor is null)
            return Errors.NotFound("Doctor");

        var schedule = await ScheduleAsync(doctorId, date, ct);
        if (!schedule.SelectMany(x => x.WorkingRanges()).Any(x => x.Contains(slot)))
            return Errors.Invalid("La cita debe estar dentro del horario de atención.");

        if (current.Role == Role.Patient && (!IsFuture(date, slot.Start) ||
            !SlotGenerator.Generate(schedule, doctor.DefaultSlotMinutes, []).Any(x => x.StartTime == slot.Start && x.EndTime == slot.End)))
            return Errors.Invalid("Elige un turno disponible del calendario.");

        if (await data.AnyAsync(Active(doctorId, date)
            .Where(x => x.Id != excluded && x.StartTime < slot.End && slot.Start < x.EndTime), ct))
            return Errors.Conflict("El horario se empalma con otra cita.");

        return null;
    }

    private bool IsFuture(DateOnly date, TimeOnly start) =>
        date > clock.Today || (date == clock.Today && start > TimeOnly.FromDateTime(clock.LocalNow.DateTime));

    private async Task<Result<AppointmentDto>> PublishAsync(Result<Appointment> result)
    {
        if (result.Error is { } error)
            return error;

        await notifications.WaitingRoomChangedAsync(current.OrganizationId, WaitingRoomAsync);
        return ToDto(result.Value!);
    }

    private static AppointmentDto ToDto(Appointment x) => new(x.Id, x.DoctorId, x.PatientId, x.AppointmentDate,
        x.StartTime, x.EndTime, x.Status, x.Reason, x.CheckedInAt, x.StartedAt, x.CompletedAt, x.CancellationReason, x.RowVersion);
}
