namespace CitaMed.Domain;

public sealed record VitalSigns(decimal? WeightKg, decimal? HeightCm, string? BloodPressure, decimal? TemperatureC);
public sealed record MedicationOrder(string Medication, string Dosage, string Frequency, string Duration, string? Instructions);

public sealed class ConsultationRecord : TenantEntity
{
    private ConsultationRecord(Guid organizationId) : base(organizationId) { }

    public ConsultationRecord(Appointment appointment, DateTimeOffset now) : this(appointment.OrganizationId)
    {
        RequireConsultation(appointment);
        AppointmentId = appointment.Id;
        DoctorId = appointment.DoctorId;
        PatientId = appointment.PatientId;
        CreatedAt = now.ToUniversalTime();
    }

    public Guid AppointmentId { get; private set; }
    public Guid DoctorId { get; private set; }
    public Guid PatientId { get; private set; }
    public decimal? WeightKg { get; private set; }
    public decimal? HeightCm { get; private set; }
    public string? BloodPressure { get; private set; }
    public decimal? TemperatureC { get; private set; }
    public string ChiefComplaint { get; private set; } = "";
    public string ClinicalNotes { get; private set; } = "";
    public string Diagnosis { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void Write(Appointment appointment, VitalSigns vitals, string chiefComplaint, string notes, string diagnosis,
        DateTimeOffset now)
    {
        RequireConsultation(appointment);
        if (appointment.Id != AppointmentId || appointment.OrganizationId != OrganizationId)
            throw new DomainRuleException("La cita no corresponde a esta consulta.");

        WeightKg = vitals.WeightKg;
        HeightCm = vitals.HeightCm;
        BloodPressure = vitals.BloodPressure;
        TemperatureC = vitals.TemperatureC;
        ChiefComplaint = chiefComplaint;
        ClinicalNotes = notes;
        Diagnosis = diagnosis;
        UpdatedAt = now.ToUniversalTime();
    }

    private static void RequireConsultation(Appointment appointment)
    {
        if (appointment.Status is not (AppointmentStatus.InConsultation or AppointmentStatus.Completed))
            throw new DomainRuleException("La cita debe estar en consulta o completada.");
    }
}

public sealed class PrescriptionItem : TenantEntity
{
    private PrescriptionItem(Guid organizationId) : base(organizationId) { }

    public PrescriptionItem(ConsultationRecord record, int position, MedicationOrder order) : this(record.OrganizationId)
    {
        ConsultationRecordId = record.Id;
        Position = position;
        Medication = order.Medication;
        Dosage = order.Dosage;
        Frequency = order.Frequency;
        Duration = order.Duration;
        Instructions = order.Instructions;
    }

    public Guid ConsultationRecordId { get; private set; }
    public int Position { get; private set; }
    public string Medication { get; private set; } = "";
    public string Dosage { get; private set; } = "";
    public string Frequency { get; private set; } = "";
    public string Duration { get; private set; } = "";
    public string? Instructions { get; private set; }
}
