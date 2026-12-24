namespace CitaMed.Domain;

public sealed class DomainRuleException(string message) : Exception(message);

public enum AppointmentStatus { Scheduled, Confirmed, WaitingRoom, InConsultation, Completed, Cancelled, NoShow }

public readonly record struct TimeRange
{
    public TimeOnly Start { get; }
    public TimeOnly End { get; }

    public TimeRange(TimeOnly start, TimeOnly end)
    {
        if (end <= start)
            throw new DomainRuleException("La hora de fin debe ser posterior a la hora de inicio.");

        Start = start;
        End = end;
    }

    public bool Overlaps(TimeRange other) => Start < other.End && other.Start < End;
    public bool Contains(TimeRange other) => Start <= other.Start && other.End <= End;
}

public sealed class DoctorProfile : TenantEntity
{
    private DoctorProfile(Guid organizationId) : base(organizationId) { }

    public DoctorProfile(Guid organizationId, Guid userId, string specialty, string professionalLicense,
        int defaultSlotMinutes, Money fee, string colorHex) : this(organizationId)
    {
        UserId = userId;
        Update(specialty, professionalLicense, defaultSlotMinutes, fee, colorHex, true);
    }

    public Guid UserId { get; private set; }
    public string Specialty { get; private set; } = "";
    public string ProfessionalLicense { get; private set; } = "";
    public int DefaultSlotMinutes { get; private set; }
    public decimal ConsultationFee { get; private set; }
    public string ColorHex { get; private set; } = "";
    public bool IsActive { get; private set; }

    public void Update(string specialty, string professionalLicense, int slotMinutes, Money fee, string colorHex, bool isActive)
    {
        if (slotMinutes is < 5 or > 240)
            throw new DomainRuleException("Los turnos deben durar entre 5 y 240 minutos.");

        Specialty = specialty;
        ProfessionalLicense = professionalLicense;
        DefaultSlotMinutes = slotMinutes;
        ConsultationFee = fee.Amount;
        ColorHex = colorHex;
        IsActive = isActive;
    }
}

public sealed class DoctorSchedule : TenantEntity
{
    private DoctorSchedule(Guid organizationId) : base(organizationId) { }

    public DoctorSchedule(Guid organizationId, Guid doctorId, DayOfWeek dayOfWeek, TimeRange range, TimeRange? rest)
        : this(organizationId)
    {
        if (rest is { } breakRange && (!range.Contains(breakRange) || range == breakRange))
            throw new DomainRuleException("El descanso debe estar dentro del horario laboral.");

        DoctorId = doctorId;
        DayOfWeek = dayOfWeek;
        StartTime = range.Start;
        EndTime = range.End;
        BreakStart = rest?.Start;
        BreakEnd = rest?.End;
    }

    public Guid DoctorId { get; private set; }
    public DayOfWeek DayOfWeek { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public TimeOnly? BreakStart { get; private set; }
    public TimeOnly? BreakEnd { get; private set; }

    public IEnumerable<TimeRange> WorkingRanges()
    {
        if (BreakStart is not { } start || BreakEnd is not { } end)
        {
            yield return new TimeRange(StartTime, EndTime);
            yield break;
        }

        if (StartTime < start)
            yield return new TimeRange(StartTime, start);
        if (end < EndTime)
            yield return new TimeRange(end, EndTime);
    }
}

public sealed class Appointment : TenantEntity
{
    private Appointment(Guid organizationId) : base(organizationId) { }

    public Appointment(Guid organizationId, Guid doctorId, Guid patientId, DateOnly date, TimeRange time, string? reason)
        : this(organizationId)
    {
        DoctorId = doctorId;
        PatientId = patientId;
        Reason = reason;
        Reschedule(date, time);
    }

    public Guid DoctorId { get; private set; }
    public Guid PatientId { get; private set; }
    public DateOnly AppointmentDate { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public string? Reason { get; private set; }
    public AppointmentStatus Status { get; private set; } = AppointmentStatus.Scheduled;
    public DateTimeOffset? CheckedInAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public string? CancellationReason { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Reschedule(DateOnly date, TimeRange time)
    {
        Require(AppointmentStatus.Scheduled, AppointmentStatus.Confirmed);
        AppointmentDate = date;
        StartTime = time.Start;
        EndTime = time.End;
    }

    public void Confirm()
    {
        Require(AppointmentStatus.Scheduled);
        Status = AppointmentStatus.Confirmed;
    }

    public void CheckIn(DateTimeOffset now)
    {
        Require(AppointmentStatus.Scheduled, AppointmentStatus.Confirmed);
        CheckedInAt = now.ToUniversalTime();
        Status = AppointmentStatus.WaitingRoom;
    }

    public void StartConsultation(DateTimeOffset now)
    {
        Require(AppointmentStatus.WaitingRoom);
        StartedAt = now.ToUniversalTime();
        Status = AppointmentStatus.InConsultation;
    }

    public void Complete(DateTimeOffset now)
    {
        Require(AppointmentStatus.InConsultation);
        CompletedAt = now.ToUniversalTime();
        Status = AppointmentStatus.Completed;
    }

    public void Cancel(string reason)
    {
        Require(AppointmentStatus.Scheduled, AppointmentStatus.Confirmed, AppointmentStatus.WaitingRoom);
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainRuleException("Indica el motivo de cancelación.");

        CancellationReason = reason;
        Status = AppointmentStatus.Cancelled;
    }

    public void MarkNoShow()
    {
        Require(AppointmentStatus.Scheduled, AppointmentStatus.Confirmed);
        Status = AppointmentStatus.NoShow;
    }

    private void Require(params AppointmentStatus[] allowed)
    {
        if (!allowed.Contains(Status))
            throw new DomainRuleException($"La operación no está permitida cuando la cita está en estado {Status}.");
    }
}
