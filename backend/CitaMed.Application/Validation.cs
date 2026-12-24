using System.Text;
using CitaMed.Domain;
using FluentValidation;

namespace CitaMed.Application;

public sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(x => x.OrganizationId).NotEmpty();
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Password).NotEmpty().Must(ValidationRules.FitsBcrypt);
    }
}

public sealed class RefreshValidator : AbstractValidator<RefreshRequest>
{
    public RefreshValidator()
    {
        RuleFor(x => x.OrganizationId).NotEmpty();
        RuleFor(x => x.RefreshToken).NotEmpty().Matches("^[A-Za-z0-9_-]{43}$");
    }
}

public sealed class OrganizationValidator : AbstractValidator<OrganizationRequest>
{
    public OrganizationValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(160);
        RuleFor(x => x.ClinicAddress).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Phone).NotEmpty().MaximumLength(32);
        RuleFor(x => x.WhatsAppPhone).MaximumLength(32);
    }
}

public sealed class CreateUserValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(12).Must(ValidationRules.FitsBcrypt)
            .WithMessage("La contraseña admite hasta 72 bytes UTF-8.");
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(160);
        RuleFor(x => x.Role).IsInEnum();
    }
}

public sealed class DoctorSettingsValidator : AbstractValidator<DoctorSettings>
{
    public DoctorSettingsValidator()
    {
        RuleFor(x => x.Specialty).NotEmpty().MaximumLength(120);
        RuleFor(x => x.ProfessionalLicense).NotEmpty().MaximumLength(32);
        RuleFor(x => x.DefaultSlotMinutes).InclusiveBetween(5, 240);
        RuleFor(x => x.ConsultationFee).Must(ValidationRules.ValidMoney);
        RuleFor(x => x.ColorHex).NotEmpty().Matches("^#[0-9a-fA-F]{6}$");
    }
}

public sealed class CreateDoctorValidator : AbstractValidator<CreateDoctorRequest>
{
    public CreateDoctorValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Settings).NotNull().SetValidator(new DoctorSettingsValidator());
    }
}

public sealed class ScheduleValidator : AbstractValidator<ReplaceScheduleRequest>
{
    public ScheduleValidator()
    {
        RuleFor(x => x.Entries).NotNull().Must(x => x is not null && x.Count <= 21);
        RuleForEach(x => x.Entries).NotNull().ChildRules(entry =>
        {
            entry.RuleFor(x => x.DayOfWeek).IsInEnum();
            entry.RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime);
            entry.RuleFor(x => x).Must(x => x.BreakStart.HasValue == x.BreakEnd.HasValue)
                .WithMessage("Indica ambas horas del descanso.");
            entry.RuleFor(x => x).Must(x => x.BreakStart is not { } start || x.BreakEnd is not { } end ||
                (x.StartTime <= start && start < end && end <= x.EndTime && (start != x.StartTime || end != x.EndTime)))
                .WithMessage("El descanso debe estar dentro del horario laboral.");
        });
    }
}

public sealed class PatientValidator : AbstractValidator<PatientRequest>
{
    public PatientValidator(ClinicClock clock)
    {
        RuleFor(x => x.UserId).NotEqual(Guid.Empty);
        RuleFor(x => x.Details).NotNull().ChildRules(details =>
        {
            details.RuleFor(x => x.FullName).NotEmpty().MaximumLength(160);
            details.RuleFor(x => x.BirthDate).Must(d => QueryLimits.ValidDate(d) && d <= clock.Today);
            details.RuleFor(x => x.Gender).IsInEnum();
            details.RuleFor(x => x.Phone).NotEmpty().MaximumLength(32);
            details.RuleFor(x => x.WhatsAppPhone).MaximumLength(32);
            details.RuleFor(x => x.Email).MaximumLength(254).EmailAddress().When(x => !string.IsNullOrEmpty(x.Email));
            details.RuleFor(x => x.Allergies).MaximumLength(1000);
            details.RuleFor(x => x.EmergencyContact).MaximumLength(300);
        });
    }
}

public sealed class ServiceValidator : AbstractValidator<ServiceRequest>
{
    public ServiceValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(160);
        RuleFor(x => x.Price).Must(ValidationRules.ValidMoney);
    }
}

public sealed class BookAppointmentValidator : AbstractValidator<BookAppointmentRequest>
{
    public BookAppointmentValidator()
    {
        RuleFor(x => x.DoctorId).NotEmpty();
        RuleFor(x => x.PatientId).NotEqual(Guid.Empty);
        RuleFor(x => x.AppointmentDate).Must(QueryLimits.ValidDate);
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime);
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}

public sealed class RescheduleValidator : AbstractValidator<RescheduleAppointmentRequest>
{
    public RescheduleValidator()
    {
        RuleFor(x => x.AppointmentDate).Must(QueryLimits.ValidDate);
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime);
    }
}

public sealed class CancelAppointmentValidator : AbstractValidator<CancelAppointmentRequest>
{
    public CancelAppointmentValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class ConsultationValidator : AbstractValidator<SaveConsultationRequest>
{
    public ConsultationValidator()
    {
        RuleFor(x => x.Vitals).NotNull().ChildRules(vitals =>
        {
            vitals.RuleFor(x => x.WeightKg).InclusiveBetween(0.1m, 700m).PrecisionScale(6, 2, true);
            vitals.RuleFor(x => x.HeightCm).InclusiveBetween(10m, 300m).PrecisionScale(6, 2, true);
            vitals.RuleFor(x => x.TemperatureC).InclusiveBetween(20m, 50m).PrecisionScale(6, 2, true);
            vitals.RuleFor(x => x.BloodPressure).MaximumLength(32);
        });
        RuleFor(x => x.ChiefComplaint).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.ClinicalNotes).NotNull().MaximumLength(8000);
        RuleFor(x => x.Diagnosis).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.Prescription).NotNull().Must(x => x is not null && x.Count <= 30);
        RuleForEach(x => x.Prescription).NotNull().ChildRules(item =>
        {
            item.RuleFor(x => x.Medication).NotEmpty().MaximumLength(200);
            item.RuleFor(x => x.Dosage).NotEmpty().MaximumLength(120);
            item.RuleFor(x => x.Frequency).NotEmpty().MaximumLength(120);
            item.RuleFor(x => x.Duration).NotEmpty().MaximumLength(120);
            item.RuleFor(x => x.Instructions).MaximumLength(1000);
        });
    }
}

public sealed class CreateChargeValidator : AbstractValidator<CreateChargeRequest>
{
    public CreateChargeValidator()
    {
        RuleFor(x => x.AppointmentId).NotEqual(Guid.Empty);
        RuleFor(x => x.PatientId).NotEqual(Guid.Empty);
        RuleFor(x => x.DoctorId).NotEqual(Guid.Empty);
        RuleFor(x => x.ServiceId).NotEqual(Guid.Empty);
        RuleFor(x => x.Concept).MaximumLength(200);
        RuleFor(x => x.Amount).Must(x => x is null || (x > 0 && ValidationRules.ValidMoney(x.Value)));
        RuleFor(x => x.Method).IsInEnum();
        RuleFor(x => x.Reference).MaximumLength(160);
        RuleFor(x => x.Reference).Empty().When(x => x.Method is null);
    }
}

public sealed class PayChargeValidator : AbstractValidator<PayChargeRequest>
{
    public PayChargeValidator()
    {
        RuleFor(x => x.Method).IsInEnum();
        RuleFor(x => x.Reference).MaximumLength(160);
    }
}

internal static class ValidationRules
{
    public static bool FitsBcrypt(string? password) => password is not null &&
        !password.Contains('\0') && Encoding.UTF8.GetByteCount(password) <= 72;

    public static bool ValidMoney(decimal amount) => amount >= 0 &&
        amount <= 9999999999999999.99m && decimal.Round(amount, 2) == amount;
}
