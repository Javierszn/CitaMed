namespace CitaMed.Domain;

public enum Role { Admin, Doctor, Receptionist, Patient }
public enum Gender { Unspecified, Female, Male, Other }

public abstract class TenantEntity(Guid organizationId)
{
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid Id { get; private set; } = Guid.NewGuid();
}

public sealed class Organization(Guid id, string name, string clinicAddress, string phone, string? whatsAppPhone)
{
    public Guid Id { get; private set; } = id;
    public string Name { get; private set; } = name;
    public string ClinicAddress { get; private set; } = clinicAddress;
    public string Phone { get; private set; } = phone;
    public string? WhatsAppPhone { get; private set; } = whatsAppPhone;
    public bool IsActive { get; private set; } = true;

    public void Update(string name, string address, string phone, string? whatsAppPhone)
    {
        Name = name;
        ClinicAddress = address;
        Phone = phone;
        WhatsAppPhone = whatsAppPhone;
    }
}

public sealed class User(Guid organizationId, string email, string passwordHash, string fullName, Role role)
    : TenantEntity(organizationId)
{
    public string Email { get; private set; } = NormalizeEmail(email);
    public string PasswordHash { get; private set; } = passwordHash;
    public string FullName { get; private set; } = fullName;
    public string? AvatarFileKey { get; private set; }
    public Role Role { get; private set; } = role;
    public bool IsActive { get; private set; } = true;

    public static string NormalizeEmail(string value) => value.Trim().ToUpperInvariant();

    public void Deactivate() => IsActive = false;
    public void Rename(string name) => FullName = name;
    public void ChangePassword(string hash) => PasswordHash = hash;
    public void SetAvatar(string? key) => AvatarFileKey = key;
}

public sealed class RefreshSession(Guid organizationId, Guid userId, DateTimeOffset expiresAt)
    : TenantEntity(organizationId)
{
    public Guid UserId { get; private set; } = userId;
    public DateTimeOffset ExpiresAt { get; private set; } = expiresAt.ToUniversalTime();
    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsActiveAt(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
    public void Revoke(DateTimeOffset now) => RevokedAt ??= now.ToUniversalTime();
}

public sealed class RefreshToken(Guid organizationId, Guid sessionId, string tokenHash, DateTimeOffset issuedAt)
    : TenantEntity(organizationId)
{
    public Guid SessionId { get; private set; } = sessionId;
    public string TokenHash { get; private set; } = tokenHash;
    public DateTimeOffset IssuedAt { get; private set; } = issuedAt.ToUniversalTime();
    public DateTimeOffset? UsedAt { get; private set; }

    public void Use(DateTimeOffset now)
    {
        if (UsedAt is not null)
            throw new DomainRuleException("El token ya fue utilizado.");

        UsedAt = now.ToUniversalTime();
    }
}

public sealed record PatientDetails(string FullName, DateOnly BirthDate, Gender Gender, string Phone,
    string? WhatsAppPhone, string? Email, string? Allergies, string? EmergencyContact);

public sealed class Patient : TenantEntity
{
    private Patient(Guid organizationId) : base(organizationId) { }

    public Patient(Guid organizationId, Guid? userId, PatientDetails details) : this(organizationId)
    {
        UserId = userId;
        Update(details);
    }

    public Guid? UserId { get; private set; }
    public string FullName { get; private set; } = "";
    public DateOnly BirthDate { get; private set; }
    public Gender Gender { get; private set; }
    public string Phone { get; private set; } = "";
    public string? WhatsAppPhone { get; private set; }
    public string? Email { get; private set; }
    public string? Allergies { get; private set; }
    public string? EmergencyContact { get; private set; }

    public void Update(PatientDetails details)
    {
        FullName = details.FullName;
        BirthDate = details.BirthDate;
        Gender = details.Gender;
        Phone = details.Phone;
        WhatsAppPhone = details.WhatsAppPhone;
        Email = details.Email;
        Allergies = details.Allergies;
        EmergencyContact = details.EmergencyContact;
    }
}
