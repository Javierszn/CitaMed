using System.Globalization;
using CitaMed.Domain;

namespace CitaMed.Application;

public sealed record WhatsAppLinkDto(string Url);
public sealed record ClinicContactDto(string Name, string ClinicAddress, string Phone, string? WhatsAppPhone,
    string? WhatsAppUrl);

public sealed class ClinicMessaging(IClinicData data, UserScope scope)
{
    private static readonly CultureInfo Mexico = CultureInfo.GetCultureInfo("es-MX");

    public async Task<Result<ClinicContactDto>> ContactAsync(CancellationToken ct)
    {
        var org = await data.SingleAsync(data.Query<Organization>().Where(x => x.IsActive), ct);
        if (org is null)
            return Errors.NotFound("Clínica");
        var number = NormalizePhone(org.WhatsAppPhone);
        return new ClinicContactDto(org.Name, org.ClinicAddress, org.Phone, org.WhatsAppPhone,
            number is null ? null : $"https://wa.me/{number}");
    }

    public async Task<Result<WhatsAppLinkDto>> LinkAsync(Guid appointmentId, CancellationToken ct)
    {
        var details = await AppointmentAsync(appointmentId, ct);
        if (details.Error is { } error)
            return error;
        var appointment = details.Value!;
        var number = NormalizePhone(appointment.WhatsAppPhone) ?? NormalizePhone(appointment.Phone);
        if (number is null)
            return Errors.NotFound("Número de WhatsApp del paciente");

        return new WhatsAppLinkDto($"https://wa.me/{number}?text={Uri.EscapeDataString(Reminder(appointment))}");
    }

    internal async Task<Result<ReminderAppointment>> AppointmentAsync(Guid appointmentId, CancellationToken ct)
    {
        var appointment = await data.SingleAsync(
            from row in data.Query<Appointment>()
            join patient in data.Query<Patient>() on row.PatientId equals patient.Id
            join doctor in data.Query<DoctorProfile>() on row.DoctorId equals doctor.Id
            join user in data.Query<User>() on doctor.UserId equals user.Id
            from org in data.Query<Organization>()
            where row.Id == appointmentId
            select new ReminderAppointment(row.DoctorId, row.PatientId, org.Name, user.FullName,
                patient.FullName, patient.Phone, patient.WhatsAppPhone, row.AppointmentDate, row.StartTime), ct);
        if (appointment is null || !await scope.OwnsAsync(appointment.DoctorId, appointment.PatientId, ct))
            return Errors.NotFound("Cita");

        return appointment;
    }

    internal static string Reminder(ReminderAppointment appointment, string? closing = null) =>
        $"Hola, {appointment.Patient}. Te escribimos de {appointment.Clinic} para recordarte tu cita con {appointment.Doctor} " +
        $"el {appointment.Date.ToString("D", Mexico)} a las {appointment.Start:HH:mm} (hora de la Ciudad de México). " +
        (closing ?? "Por favor, confírmanos tu asistencia por este medio. Gracias.");

    private static string? NormalizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone) || phone.Any(c => c is not (>= '0' and <= '9' or '+' or ' ' or '-' or '(' or ')' or '.')))
            return null;
        var digits = string.Concat(phone.Where(char.IsAsciiDigit));
        if (digits.StartsWith("00", StringComparison.Ordinal))
            digits = digits[2..];
        if (digits.Length == 10)
            digits = "52" + digits;
        if (digits.Length == 13 && digits.StartsWith("521", StringComparison.Ordinal))
            digits = "52" + digits[3..];

        return digits.Length is >= 11 and <= 15 && digits[0] != '0' ? digits : null;
    }
}

internal sealed record ReminderAppointment(Guid DoctorId, Guid PatientId, string Clinic, string Doctor,
    string Patient, string Phone, string? WhatsAppPhone, DateOnly Date, TimeOnly Start);
