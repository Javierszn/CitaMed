using CitaMed.Domain;

namespace CitaMed.Application;

public sealed class Consultations(IClinicData data, UserScope scope, ICurrentUserService current, ClinicClock clock,
    IPdfDocumentService pdf)
{
    public async Task<Result<ConsultationDto>> GetAsync(Guid appointmentId, CancellationToken ct)
    {
        var record = await FindForDoctorAsync(appointmentId, ct);
        if (record is null)
            return Errors.NotFound("Consulta");

        return ToDto(record, await PrescriptionAsync(record.Id, ct));
    }

    public Task<Result<ConsultationDto>> SaveAsync(Guid appointmentId, SaveConsultationRequest request, CancellationToken ct) =>
        data.WriteAsync<ConsultationDto>(async () =>
        {
            var doctor = await scope.DoctorIdAsync(ct);
            var appointment = await data.SingleAsync(data.Query<Appointment>()
                .Where(x => x.Id == appointmentId && x.DoctorId == doctor), ct);
            if (appointment is null)
                return Errors.NotFound("Cita");

            var record = await data.SingleAsync(data.Query<ConsultationRecord>().Where(x => x.AppointmentId == appointmentId), ct);
            if (record is null)
            {
                record = new ConsultationRecord(appointment, clock.Now);
                data.Add(record);
            }
            else
            {
                var previous = await data.ListAsync(data.Query<PrescriptionItem>()
                    .Where(x => x.ConsultationRecordId == record.Id), ct);
                data.RemoveRange(previous);
            }

            record.Write(appointment, request.Vitals, request.ChiefComplaint, request.ClinicalNotes, request.Diagnosis, clock.Now);
            for (var i = 0; i < request.Prescription.Count; i++)
                data.Add(new PrescriptionItem(record, i, request.Prescription[i]));

            return ToDto(record, request.Prescription);
        }, ct);

    public async Task<Result<byte[]>> PrescriptionPdfAsync(Guid appointmentId, CancellationToken ct)
    {
        var appointment = await data.SingleAsync(data.Query<Appointment>().Where(x => x.Id == appointmentId), ct);
        if (appointment is null || current.Role is not (Role.Doctor or Role.Patient) ||
            !await scope.OwnsAsync(appointment.DoctorId, appointment.PatientId, ct))
            return Errors.NotFound("Receta");

        var query = from record in data.Query<ConsultationRecord>()
                    join patient in data.Query<Patient>() on record.PatientId equals patient.Id
                    join doctor in data.Query<DoctorProfile>() on record.DoctorId equals doctor.Id
                    join user in data.Query<User>() on doctor.UserId equals user.Id
                    from org in data.Query<Organization>()
                    join item in data.Query<PrescriptionItem>() on record.Id equals item.ConsultationRecordId
                    where record.AppointmentId == appointmentId
                    orderby item.Position
                    select new { org.Name, org.ClinicAddress, Doctor = user.FullName, doctor.ProfessionalLicense,
                        Patient = patient.FullName, patient.Allergies, record.UpdatedAt,
                        Item = new MedicationOrder(item.Medication, item.Dosage, item.Frequency, item.Duration, item.Instructions) };
        var rows = await data.ListAsync(query, ct);
        if (rows.Count == 0)
            return Errors.NotFound("Receta");

        var header = rows[0];
        return pdf.Prescription(new PrescriptionDocument(header.Name, header.ClinicAddress, header.Doctor, header.ProfessionalLicense,
            header.Patient, header.Allergies, header.UpdatedAt, rows.Select(x => x.Item).ToArray()));
    }

    private async Task<ConsultationRecord?> FindForDoctorAsync(Guid appointmentId, CancellationToken ct)
    {
        var doctor = await scope.DoctorIdAsync(ct);
        return await data.SingleAsync(data.Query<ConsultationRecord>()
            .Where(x => x.AppointmentId == appointmentId && x.DoctorId == doctor), ct);
    }

    private Task<List<MedicationOrder>> PrescriptionAsync(Guid recordId, CancellationToken ct) =>
        data.ListAsync(data.Query<PrescriptionItem>().Where(x => x.ConsultationRecordId == recordId)
            .OrderBy(x => x.Position).Select(x => new MedicationOrder(x.Medication, x.Dosage, x.Frequency,
                x.Duration, x.Instructions)), ct);

    private static ConsultationDto ToDto(ConsultationRecord x, IReadOnlyList<MedicationOrder> prescription) =>
        new(x.Id, x.AppointmentId, x.DoctorId, x.PatientId, new VitalSigns(x.WeightKg, x.HeightCm, x.BloodPressure, x.TemperatureC),
            x.ChiefComplaint, x.ClinicalNotes, x.Diagnosis, x.CreatedAt, x.UpdatedAt, prescription);
}
