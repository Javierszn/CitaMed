using System.Globalization;
using System.Text;
using CitaMed.Domain;
using FluentValidation;

namespace CitaMed.Application;

internal enum AssistantTopic { Appointments, Slots, Waiting, CashToday, CashMonth, Reminder }

public sealed record AssistantRequest(string Question, Guid? DoctorId = null, DateOnly? Date = null,
    Guid? AppointmentId = null);
public sealed record AssistantResponse(string Answer, string Source);

public interface IReminderComposer
{
    Task<string?> CourtesyLineAsync(CancellationToken ct);
}

public sealed class AssistantValidator : AbstractValidator<AssistantRequest>
{
    public AssistantValidator()
    {
        RuleFor(x => x.Question).NotEmpty().MaximumLength(400);
        RuleFor(x => x.DoctorId).NotEqual(Guid.Empty);
        RuleFor(x => x.AppointmentId).NotEqual(Guid.Empty);
        RuleFor(x => x.Date).Must(date => date is null || QueryLimits.ValidDate(date.Value));
    }
}

public sealed class ClinicAssistant(IClinicData data, ICurrentUserService current, UserScope scope, ClinicClock clock,
    Agenda agenda, CashRegister cash, ClinicMessaging messaging, IReminderComposer composer)
{
    private static readonly CultureInfo Mexico = CultureInfo.GetCultureInfo("es-MX");

    public async Task<Result<AssistantResponse>> AskAsync(AssistantRequest request, CancellationToken ct)
    {
        var topic = Classify(request.Question);
        if (topic is null)
            return Local("Puedo ayudarte con la operación de la clínica: citas, huecos, sala de espera, ingresos y recordatorios.");

        var doctor = request.DoctorId;
        if (current.Role == Role.Doctor)
        {
            var own = await scope.DoctorIdAsync(ct);
            if (own is null || (doctor.HasValue && doctor != own))
                return Errors.Forbidden;
            doctor = own;
        }

        if (doctor is { } id && !await data.AnyAsync(data.Query<DoctorProfile>().Where(x => x.Id == id), ct))
            return Errors.NotFound("Doctor");
        var today = clock.Today;
        return topic switch
        {
            AssistantTopic.Appointments => await AppointmentsAsync(request.Date ?? today, doctor, waiting: false, ct),
            AssistantTopic.Waiting => await AppointmentsAsync(today, doctor, waiting: true, ct),
            AssistantTopic.Slots => await SlotsAsync(request.Date ?? today, doctor, ct),
            AssistantTopic.CashToday => await CashAsync(today, today, doctor, ct),
            AssistantTopic.CashMonth => await CashAsync(new DateOnly(today.Year, today.Month, 1), today, doctor, ct),
            AssistantTopic.Reminder => await ReminderAsync(request.AppointmentId, doctor, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(request))
        };
    }

    private async Task<Result<AssistantResponse>> AppointmentsAsync(DateOnly date, Guid? doctor, bool waiting, CancellationToken ct)
    {
        var query = from appointment in data.Query<Appointment>()
                    join userProfile in data.Query<DoctorProfile>() on appointment.DoctorId equals userProfile.Id
                    join user in data.Query<User>() on userProfile.UserId equals user.Id
                    join patient in data.Query<Patient>() on appointment.PatientId equals patient.Id
                    where appointment.AppointmentDate == date && (!doctor.HasValue || appointment.DoctorId == doctor)
                        && (!waiting || appointment.Status == AppointmentStatus.WaitingRoom)
                    orderby appointment.StartTime, appointment.Id
                    select new { appointment.StartTime, Patient = patient.FullName, Doctor = user.FullName, appointment.Status };
        var rows = await data.ListAsync(query, ct);
        if (rows.Count == 0)
            return Local(waiting ? "No hay pacientes en espera." : $"No hay citas para el {date:dd/MM/yyyy}.");

        var lines = rows.Take(12).Select(x => $"{x.StartTime:HH:mm} · {x.Patient} · {x.Doctor} · {AppointmentLabel(x.Status)}");
        var subject = waiting ? "pacientes en espera" : "citas";
        var more = rows.Count > 12 ? $"\nY {rows.Count - 12} más. Consulta la agenda para ver el resto." : "";
        return Local($"{rows.Count} {subject} el {date:dd/MM/yyyy}.\n{string.Join("\n", lines)}{more}");
    }

    private async Task<Result<AssistantResponse>> SlotsAsync(DateOnly date, Guid? doctor, CancellationToken ct)
    {
        if (date < clock.Today)
            return Local("Selecciona hoy o una fecha posterior para buscar huecos.");
        var localTime = date == clock.Today ? TimeOnly.FromDateTime(clock.LocalNow.DateTime) : (TimeOnly?)null;
        if (doctor is null)
            return await ClinicSlotsAsync(date, localTime, ct);

        var result = await agenda.SlotsAsync(doctor.Value, date, ct);
        if (result.Error is { } error)
            return error;
        var available = AvailableSlots(result.Value!, localTime).ToArray();
        if (available.Length == 0)
            return Local($"No quedan horarios disponibles el {date:dd/MM/yyyy}.");
        var slots = available.Take(12).Select(x => $"{x.StartTime:HH:mm}–{x.EndTime:HH:mm}");
        return Local($"{available.Length} horarios libres el {date:dd/MM/yyyy}.\n{string.Join(" · ", slots)}");
    }

    private async Task<Result<AssistantResponse>> ClinicSlotsAsync(DateOnly date, TimeOnly? localTime, CancellationToken ct)
    {
        var doctors = await data.ListAsync(
            from doctor in data.Query<DoctorProfile>()
            join user in data.Query<User>() on doctor.UserId equals user.Id
            where doctor.IsActive && user.IsActive
            select new { doctor.Id, user.FullName, doctor.DefaultSlotMinutes }, ct);
        var schedules = (await data.ListAsync(data.Query<DoctorSchedule>()
            .Where(x => x.DayOfWeek == date.DayOfWeek), ct)).ToLookup(x => x.DoctorId);
        var occupied = (await data.ListAsync(data.Query<Appointment>()
            .Where(x => x.AppointmentDate == date && x.Status != AppointmentStatus.Cancelled && x.Status != AppointmentStatus.NoShow)
            .Select(x => new { x.DoctorId, x.StartTime, x.EndTime }), ct))
            .ToLookup(x => x.DoctorId, x => new TimeRange(x.StartTime, x.EndTime));

        var available = doctors.Select(doctor => new
        {
            doctor.FullName,
            Slots = AvailableSlots(SlotGenerator.Generate(schedules[doctor.Id], doctor.DefaultSlotMinutes,
                occupied[doctor.Id].ToArray()), localTime).Take(3).ToArray()
        }).Where(x => x.Slots.Length > 0).OrderBy(x => x.Slots[0].StartTime).ThenBy(x => x.FullName).ToArray();
        if (available.Length == 0)
            return Local($"No quedan horarios disponibles el {date:dd/MM/yyyy}.");

        var lines = available.Take(6).Select(x => $"{x.FullName} · {string.Join(" · ", x.Slots.Select(s => $"{s.StartTime:HH:mm}–{s.EndTime:HH:mm}"))}");
        return Local($"Primeros horarios libres del {date:dd/MM/yyyy}.\n{string.Join("\n", lines)}\nElige un doctor para ver más horarios.");
    }

    private static IEnumerable<SlotDto> AvailableSlots(IEnumerable<SlotDto> slots, TimeOnly? localTime) =>
        slots.Where(x => x.IsAvailable && (localTime is null || x.StartTime > localTime.Value));

    private async Task<Result<AssistantResponse>> CashAsync(DateOnly from, DateOnly to, Guid? doctor, CancellationToken ct)
    {
        var result = await cash.SummaryAsync(from, to, doctor, ct);
        if (result.Error is { } error)
            return error;
        var summary = result.Value!;
        return Local($"Del {from:dd/MM/yyyy} al {to:dd/MM/yyyy} se cobraron {summary.Total.ToString("C2", Mexico)} MXN " +
            $"en {summary.Count} pagos.\n" + string.Join(" · ", summary.ByMethod.Select(row =>
                $"{PaymentLabel(row.Method)} {row.Amount.ToString("C2", Mexico)}")));
    }

    private async Task<Result<AssistantResponse>> ReminderAsync(Guid? appointmentId, Guid? doctor, CancellationToken ct)
    {
        if (appointmentId is null)
        {
            var closing = await composer.CourtesyLineAsync(ct);
            return new AssistantResponse("Hola, [paciente]. Te escribimos de [clínica] para recordarte tu cita con [doctor] " +
                $"el [fecha] a las [hora]. {closing ?? "Por favor, confírmanos tu asistencia. Gracias."}",
                closing is null ? "Local" : "Híbrido");
        }

        var result = await messaging.AppointmentAsync(appointmentId.Value, ct);
        if (result.Error is { } error)
            return error;
        var appointment = result.Value!;
        if (doctor.HasValue && appointment.DoctorId != doctor)
            return Errors.NotFound("Cita");

        var courtesy = await composer.CourtesyLineAsync(ct);
        return new AssistantResponse(ClinicMessaging.Reminder(appointment, courtesy), courtesy is null ? "Local" : "Híbrido");
    }

    private static AssistantTopic? Classify(string question)
    {
        var normalized = string.Concat(question.Normalize(NormalizationForm.FormD).ToLowerInvariant()
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        if (Has(normalized, "diagnost", "nota clin", "notas", "expediente", "alerg", "receta", "medicament", "tratamiento", "signos vitales"))
            return null;
        if (Has(normalized, "recordatorio", "redact", "mensaje", "whatsapp"))
            return AssistantTopic.Reminder;
        if (Has(normalized, "hueco", "disponib", "horario libre", "turno libre"))
            return AssistantTopic.Slots;
        if (Has(normalized, "espera", "check-in"))
            return AssistantTopic.Waiting;
        if (Has(normalized, "ingreso", "caja", "cobr", "recaud"))
            return normalized.Contains("mes", StringComparison.Ordinal) ? AssistantTopic.CashMonth : AssistantTopic.CashToday;
        return Has(normalized, "cita", "agenda", "turno") ? AssistantTopic.Appointments : null;
    }

    private static bool Has(string value, params string[] terms) => terms.Any(term => value.Contains(term, StringComparison.Ordinal));
    private static AssistantResponse Local(string answer) => new(answer, "Local");
    private static string AppointmentLabel(AppointmentStatus status) => status switch
    {
        AppointmentStatus.Scheduled => "Agendada", AppointmentStatus.Confirmed => "Confirmada",
        AppointmentStatus.WaitingRoom => "En espera", AppointmentStatus.InConsultation => "En consulta",
        AppointmentStatus.Completed => "Completada", AppointmentStatus.Cancelled => "Cancelada",
        AppointmentStatus.NoShow => "No asistió", _ => status.ToString()
    };
    private static string PaymentLabel(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "Efectivo", PaymentMethod.Card => "Tarjeta", PaymentMethod.Transfer => "Transferencia",
        _ => method.ToString()
    };
}
