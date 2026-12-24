using CitaMed.Domain;

namespace CitaMed.Application;

public sealed record LoginRequest(Guid OrganizationId, string Email, string Password);
public sealed record RefreshRequest(Guid OrganizationId, string RefreshToken);
public sealed record TokenResponse(string AccessToken, string RefreshToken, DateTimeOffset AccessTokenExpiresAt,
    DateTimeOffset RefreshTokenExpiresAt, Guid OrganizationId, Guid UserId, Role Role);

public sealed record OrganizationRequest(string Name, string ClinicAddress, string Phone, string? WhatsAppPhone);
public sealed record OrganizationDto(Guid Id, string Name, string ClinicAddress, string Phone, string? WhatsAppPhone, bool IsActive);
public sealed record CreateUserRequest(string Email, string Password, string FullName, Role Role);
public sealed record UserDto(Guid Id, string Email, string FullName, Role Role, bool IsActive);
public sealed record DoctorSettings(string Specialty, string ProfessionalLicense, int DefaultSlotMinutes,
    decimal ConsultationFee, string ColorHex, bool IsActive = true);
public sealed record CreateDoctorRequest(Guid UserId, DoctorSettings Settings);
public sealed record DoctorDto(Guid Id, Guid UserId, string FullName, string Specialty, string ProfessionalLicense,
    int DefaultSlotMinutes, decimal ConsultationFee, string ColorHex, bool IsActive);
public sealed record ScheduleEntry(DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime, TimeOnly? BreakStart, TimeOnly? BreakEnd);
public sealed record ReplaceScheduleRequest(IReadOnlyList<ScheduleEntry> Entries);
public sealed record PatientRequest(Guid? UserId, PatientDetails Details);
public sealed record PatientDto(Guid Id, Guid? UserId, string FullName, DateOnly BirthDate, Gender Gender, string Phone,
    string? WhatsAppPhone, string? Email, string? Allergies, string? EmergencyContact);
public sealed record ServiceRequest(string Name, decimal Price, bool IsActive = true);
public sealed record ServiceDto(Guid Id, string Name, decimal Price, bool IsActive);
public sealed record AuditDto(Guid Id, Guid? UserId, string EntityType, Guid EntityId, string Operation,
    string ChangedFields, string? PreviousStatus, string? CurrentStatus, DateTimeOffset OccurredAt);

public sealed record BookAppointmentRequest(Guid DoctorId, Guid? PatientId, DateOnly AppointmentDate,
    TimeOnly StartTime, TimeOnly EndTime, string? Reason);
public sealed record RescheduleAppointmentRequest(DateOnly AppointmentDate, TimeOnly StartTime, TimeOnly EndTime);
public sealed record CancelAppointmentRequest(string Reason);
public sealed record AppointmentDto(Guid Id, Guid DoctorId, Guid PatientId, DateOnly AppointmentDate, TimeOnly StartTime,
    TimeOnly EndTime, AppointmentStatus Status, string? Reason, DateTimeOffset? CheckedInAt, DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt, string? CancellationReason, byte[] RowVersion);
public sealed record SlotDto(TimeOnly StartTime, TimeOnly EndTime, bool IsAvailable);
public sealed record WaitingRoomEntry(Guid AppointmentId, int Turn, string Patient, string Doctor, TimeOnly StartTime,
    AppointmentStatus Status);
public sealed record WaitingRoomSnapshot(DateOnly Date, IReadOnlyList<WaitingRoomEntry> Entries);

public sealed record SaveConsultationRequest(VitalSigns Vitals, string ChiefComplaint, string ClinicalNotes,
    string Diagnosis, IReadOnlyList<MedicationOrder> Prescription);
public sealed record ConsultationDto(Guid Id, Guid AppointmentId, Guid DoctorId, Guid PatientId, VitalSigns Vitals,
    string ChiefComplaint, string ClinicalNotes, string Diagnosis, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    IReadOnlyList<MedicationOrder> Prescription);
public sealed record PrescriptionDocument(string Clinic, string ClinicAddress, string Doctor, string ProfessionalLicense,
    string Patient, string? Allergies, DateTimeOffset Date, IReadOnlyList<MedicationOrder> Items);

public sealed record CreateChargeRequest(Guid? AppointmentId, Guid? PatientId, Guid? DoctorId, Guid? ServiceId,
    string? Concept, decimal? Amount, PaymentMethod? Method, string? Reference);
public sealed record PayChargeRequest(PaymentMethod Method, string? Reference);
public sealed record ChargeDto(Guid Id, Guid? AppointmentId, Guid PatientId, Guid DoctorId, string Concept, decimal Amount,
    string Currency, PaymentMethod? Method, string? Reference, PaymentStatus Status, DateTimeOffset? PaidAt,
    Guid RecordedByUserId, byte[] RowVersion);
public sealed record ReceiptDocument(Guid Id, string Clinic, string ClinicAddress, string Patient, string Doctor,
    string Concept, decimal Amount, PaymentMethod Method, string? Reference, DateTimeOffset PaidAt);
public sealed record CashEntry(Guid Id, Guid DoctorId, string Doctor, PaymentMethod Method, decimal Amount, DateTimeOffset PaidAt);
public sealed record MethodTotal(PaymentMethod Method, int Count, decimal Amount);
public sealed record DoctorTotal(Guid DoctorId, string Doctor, int Count, decimal Amount, IReadOnlyList<MethodTotal> ByMethod);
public sealed record CashSummary(DateOnly From, DateOnly To, string Currency, int Count, decimal Total,
    IReadOnlyList<MethodTotal> ByMethod, IReadOnlyList<DoctorTotal> ByDoctor, IReadOnlyList<CashEntry> Entries);
