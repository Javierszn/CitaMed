namespace CitaMed.Domain;

public readonly record struct Money
{
    public const string Currency = "MXN";
    public decimal Amount { get; }

    public Money(decimal amount)
    {
        if (amount < 0 || amount > 9999999999999999.99m || decimal.Round(amount, 2) != amount)
            throw new DomainRuleException("El importe en MXN debe tener hasta dos decimales.");

        Amount = amount;
    }
}

public enum PaymentMethod { Cash, Card, Transfer }
public enum PaymentStatus { Pending, Paid, Cancelled }

public sealed class ClinicService : TenantEntity
{
    private ClinicService(Guid organizationId) : base(organizationId) { }

    public ClinicService(Guid organizationId, string name, Money price) : this(organizationId) => Update(name, price, true);

    public string Name { get; private set; } = "";
    public decimal Price { get; private set; }
    public bool IsActive { get; private set; }

    public void Update(string name, Money price, bool isActive)
    {
        Name = name;
        Price = price.Amount;
        IsActive = isActive;
    }
}

public sealed class PaymentCharge : TenantEntity
{
    private PaymentCharge(Guid organizationId) : base(organizationId) { }

    public PaymentCharge(Guid organizationId, Guid? appointmentId, Guid patientId, Guid doctorId, string concept,
        Money amount, Guid recordedByUserId) : this(organizationId)
    {
        if (amount.Amount <= 0)
            throw new DomainRuleException("El importe del cargo debe ser mayor que cero.");

        AppointmentId = appointmentId;
        PatientId = patientId;
        DoctorId = doctorId;
        Concept = concept;
        Amount = amount.Amount;
        RecordedByUserId = recordedByUserId;
    }

    public Guid? AppointmentId { get; private set; }
    public Guid PatientId { get; private set; }
    public Guid DoctorId { get; private set; }
    public string Concept { get; private set; } = "";
    public decimal Amount { get; private set; }
    public PaymentMethod? Method { get; private set; }
    public string? Reference { get; private set; }
    public PaymentStatus Status { get; private set; } = PaymentStatus.Pending;
    public DateTimeOffset? PaidAt { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Pay(PaymentMethod method, string? reference, DateTimeOffset now)
    {
        RequirePending();
        Method = method;
        Reference = reference;
        PaidAt = now.ToUniversalTime();
        Status = PaymentStatus.Paid;
    }

    public void Cancel()
    {
        RequirePending();
        Status = PaymentStatus.Cancelled;
    }

    private void RequirePending()
    {
        if (Status != PaymentStatus.Pending)
            throw new DomainRuleException("Solo se pueden pagar o cancelar los cargos pendientes.");
    }
}

public sealed class AuditLog(Guid organizationId, Guid? userId, string entityType, Guid entityId,
    string operation, string changedFields, string? previousStatus, string? currentStatus, DateTimeOffset occurredAt)
    : TenantEntity(organizationId)
{
    public Guid? UserId { get; private set; } = userId;
    public string EntityType { get; private set; } = entityType;
    public Guid EntityId { get; private set; } = entityId;
    public string Operation { get; private set; } = operation;
    public string ChangedFields { get; private set; } = changedFields;
    public string? PreviousStatus { get; private set; } = previousStatus;
    public string? CurrentStatus { get; private set; } = currentStatus;
    public DateTimeOffset OccurredAt { get; private set; } = occurredAt.ToUniversalTime();
}
