using CitaMed.Domain;

namespace CitaMed.Application;

public sealed class CashRegister(IClinicData data, ICurrentUserService current, UserScope scope, ClinicClock clock,
    IPdfDocumentService pdf)
{
    public async Task<Result<ChargeDto>> CreateAsync(CreateChargeRequest request, CancellationToken ct)
    {
        var result = await data.WriteAsync<PaymentCharge>(async () =>
        {
            var patientId = request.PatientId;
            var doctorId = request.DoctorId;
            if (request.AppointmentId is { } appointmentId)
            {
                var appointment = await data.SingleAsync(data.Query<Appointment>().Where(x => x.Id == appointmentId), ct);
                if (appointment is null)
                    return Errors.NotFound("Cita");
                if ((patientId.HasValue && patientId != appointment.PatientId) ||
                    (doctorId.HasValue && doctorId != appointment.DoctorId))
                    return Errors.Invalid("El paciente y el doctor deben corresponder a la cita.");

                patientId = appointment.PatientId;
                doctorId = appointment.DoctorId;
            }

            if (patientId is not { } patient || !await data.AnyAsync(data.Query<Patient>().Where(x => x.Id == patient), ct))
                return Errors.NotFound("Paciente");
            var doctor = await data.SingleAsync(data.Query<DoctorProfile>().Where(x => x.Id == doctorId), ct);
            if (doctor is null)
                return Errors.NotFound("Doctor");

            string? concept = request.Concept?.Trim();
            decimal? amount = request.Amount;
            if (request.ServiceId is { } serviceId)
            {
                var service = await data.SingleAsync(data.Query<ClinicService>().Where(x => x.Id == serviceId && x.IsActive), ct);
                if (service is null)
                    return Errors.NotFound("Servicio");
                concept = service.Name;
                amount = service.Price;
            }
            else if (request.AppointmentId.HasValue)
            {
                concept ??= "Consulta";
                amount ??= doctor.ConsultationFee;
            }

            if (string.IsNullOrWhiteSpace(concept) || amount is null or <= 0)
                return Errors.Invalid("Indica un concepto y un importe mayor que cero.");

            var charge = new PaymentCharge(current.OrganizationId, request.AppointmentId, patient, doctor.Id, concept,
                new Money(amount.Value), current.UserId!.Value);
            if (request.Method is { } method)
                charge.Pay(method, request.Reference, clock.Now);

            data.Add(charge);
            return charge;
        }, ct);

        return ToResult(result);
    }

    public async Task<Result<ChargeDto>> UpdateAsync(Guid id, PayChargeRequest? payment, CancellationToken ct)
    {
        var result = await data.WriteAsync<PaymentCharge>(async () =>
        {
            var charge = await data.SingleAsync(data.Query<PaymentCharge>().Where(x => x.Id == id), ct);
            if (charge is null)
                return Errors.NotFound("Cargo");

            if (payment is null)
                charge.Cancel();
            else
                charge.Pay(payment.Method, payment.Reference, clock.Now);

            return charge;
        }, ct);

        return ToResult(result);
    }

    public async Task<Result<IReadOnlyList<ChargeDto>>> ListAsync(Guid? appointmentId, int page, CancellationToken ct)
    {
        if (!QueryLimits.ValidPage(page))
            return Errors.Invalid("Indica una página válida.");

        var query = data.Query<PaymentCharge>();
        if (current.Role == Role.Patient)
        {
            var own = await scope.PatientIdAsync(ct);
            if (own is null)
                return Errors.Forbidden;
            query = query.Where(x => x.PatientId == own && x.Status == PaymentStatus.Paid);
        }
        else if (current.Role == Role.Doctor)
        {
            var own = await scope.DoctorIdAsync(ct);
            if (own is null)
                return Errors.Forbidden;
            query = query.Where(x => x.DoctorId == own);
        }

        if (appointmentId is { } id)
            query = query.Where(x => x.AppointmentId == id);

        var charges = await data.ListAsync(query.OrderByDescending(x => x.PaidAt).ThenBy(x => x.Id)
            .Skip((page - 1) * QueryLimits.PageSize).Take(QueryLimits.PageSize), ct);
        return charges.Select(ToDto).ToArray();
    }

    public async Task<Result<byte[]>> ReceiptAsync(Guid id, CancellationToken ct)
    {
        var query = from charge in data.Query<PaymentCharge>()
                    join patient in data.Query<Patient>() on charge.PatientId equals patient.Id
                    join doctor in data.Query<DoctorProfile>() on charge.DoctorId equals doctor.Id
                    join user in data.Query<User>() on doctor.UserId equals user.Id
                    from org in data.Query<Organization>()
                    where charge.Id == id && charge.Status == PaymentStatus.Paid
                    select new { Charge = charge, org.Name, org.ClinicAddress, Patient = patient.FullName, Doctor = user.FullName };
        var row = await data.SingleAsync(query, ct);
        if (row is null || !await scope.OwnsAsync(row.Charge.DoctorId, row.Charge.PatientId, ct))
            return Errors.NotFound("Recibo");

        var payment = row.Charge;
        return pdf.Receipt(new ReceiptDocument(id, row.Name, row.ClinicAddress, row.Patient, row.Doctor,
            payment.Concept, payment.Amount, payment.Method!.Value, payment.Reference, payment.PaidAt!.Value));
    }

    public async Task<Result<CashSummary>> SummaryAsync(DateOnly? from, DateOnly? to, Guid? doctorId, CancellationToken ct)
    {
        var first = from ?? clock.Today;
        var last = to ?? first;
        if (!QueryLimits.ValidRange(first, last, 366))
            return Errors.Invalid("Usa un rango válido de hasta 366 días.");

        if (current.Role == Role.Doctor)
        {
            var own = await scope.DoctorIdAsync(ct);
            if (own is null || (doctorId.HasValue && doctorId != own))
                return Errors.Forbidden;
            doctorId = own;
        }

        if (doctorId is { } id && !await data.AnyAsync(data.Query<DoctorProfile>().Where(x => x.Id == id), ct))
            return Errors.NotFound("Doctor");

        var start = ClinicClock.StartOfDay(first);
        var end = ClinicClock.StartOfDay(last.AddDays(1));
        var query = from charge in data.Query<PaymentCharge>()
                    join doctor in data.Query<DoctorProfile>() on charge.DoctorId equals doctor.Id
                    join user in data.Query<User>() on doctor.UserId equals user.Id
                    where charge.Status == PaymentStatus.Paid && charge.PaidAt >= start && charge.PaidAt < end
                        && (!doctorId.HasValue || charge.DoctorId == doctorId)
                    orderby charge.PaidAt, charge.Id
                    select new CashEntry(charge.Id, doctor.Id, user.FullName, charge.Method!.Value,
                        charge.Amount, charge.PaidAt!.Value);
        var entries = await data.ListAsync(query, ct);
        var doctors = entries.GroupBy(x => (x.DoctorId, x.Doctor)).OrderBy(x => x.Key.Doctor)
            .Select(g => new DoctorTotal(g.Key.DoctorId, g.Key.Doctor, g.Count(), g.Sum(x => x.Amount), ByMethod(g))).ToArray();

        return new CashSummary(first, last, Money.Currency, entries.Count, entries.Sum(x => x.Amount),
            ByMethod(entries), doctors, entries);
    }

    public async Task<Result<byte[]>> SummaryPdfAsync(DateOnly? from, DateOnly? to, Guid? doctorId, CancellationToken ct)
    {
        var summary = await SummaryAsync(from, to, doctorId, ct);
        if (summary.Error is { } error)
            return error;
        var organization = await data.SingleAsync(data.Query<Organization>(), ct);
        return organization is null ? Errors.NotFound("Clínica") : pdf.CashReport(organization.Name, organization.ClinicAddress, summary.Value!);
    }

    private static MethodTotal[] ByMethod(IEnumerable<CashEntry> entries)
    {
        var groups = entries.ToLookup(x => x.Method);
        return Enum.GetValues<PaymentMethod>().Select(method =>
            new MethodTotal(method, groups[method].Count(), groups[method].Sum(x => x.Amount))).ToArray();
    }

    private static Result<ChargeDto> ToResult(Result<PaymentCharge> result) =>
        result.Error is { } error ? error : Result<ChargeDto>.Success(ToDto(result.Value!));

    private static ChargeDto ToDto(PaymentCharge x) => new(x.Id, x.AppointmentId, x.PatientId, x.DoctorId, x.Concept,
        x.Amount, Money.Currency, x.Method, x.Reference, x.Status, x.PaidAt, x.RecordedByUserId, x.RowVersion);
}
