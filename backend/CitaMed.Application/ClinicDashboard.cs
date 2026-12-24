using CitaMed.Domain;

namespace CitaMed.Application;

public enum DashboardGranularity { Day, Month }

public sealed record DashboardTotals(int Appointments, int Attended, int Completed, int Cancelled, int NoShow,
    decimal? AttendanceRate, decimal PaidAmount, int PendingCount, decimal PendingAmount);

public sealed record DashboardPoint(DateOnly Period, int Completed, int Cancelled, decimal PaidAmount);
public sealed record DoctorPerformance(Guid DoctorId, string Doctor, DashboardTotals Totals);
public sealed record UpcomingAppointment(Guid AppointmentId, string Patient, string Doctor, TimeOnly StartTime,
    AppointmentStatus Status);
public sealed record DashboardSummary(DateOnly From, DateOnly To, string Currency, DashboardGranularity Granularity,
    DashboardTotals Totals, IReadOnlyList<DashboardPoint> Series, IReadOnlyList<DoctorPerformance> ByDoctor,
    DateOnly Today, IReadOnlyList<UpcomingAppointment> Upcoming);

public sealed class ClinicDashboard(IClinicData data, ICurrentUserService current, UserScope scope, ClinicClock clock,
    CashRegister cash)
{
    public async Task<Result<DashboardSummary>> SummaryAsync(DateOnly? from, DateOnly? to, Guid? doctorId, CancellationToken ct)
    {
        var today = clock.Today;
        var first = from ?? today;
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

        var paid = await cash.SummaryAsync(first, last, doctorId, ct);
        if (paid.Error is { } error)
            return error;
        var paidEntries = paid.Value!.Entries;

        var appointmentQuery = data.Query<Appointment>().Where(x => !doctorId.HasValue || x.DoctorId == doctorId);
        var appointments = await data.ListAsync(appointmentQuery.Where(x => x.AppointmentDate >= first && x.AppointmentDate <= last)
            .Select(x => new AppointmentMetric(x.DoctorId, x.AppointmentDate, x.Status)), ct);
        var pending = await data.ListAsync(data.Query<PaymentCharge>()
            .Where(x => x.Status == PaymentStatus.Pending && (!doctorId.HasValue || x.DoctorId == doctorId))
            .Select(x => new PendingMetric(x.DoctorId, x.Amount)), ct);

        var range = last.DayNumber - first.DayNumber + 1;
        var granularity = range > 31 ? DashboardGranularity.Month : DashboardGranularity.Day;
        var points = Series(first, last, granularity, appointments, paidEntries);
        var appointmentGroups = appointments.ToLookup(x => x.DoctorId);
        var paidGroups = paidEntries.ToLookup(x => x.DoctorId);
        var pendingGroups = pending.ToLookup(x => x.DoctorId);
        var doctors = await data.ListAsync(from doctor in data.Query<DoctorProfile>()
            join user in data.Query<User>() on doctor.UserId equals user.Id
            where !doctorId.HasValue || doctor.Id == doctorId
            orderby user.FullName, doctor.Id
            select new { doctor.Id, user.FullName }, ct);
        var byDoctor = doctors.Where(x => appointmentGroups.Contains(x.Id) || paidGroups.Contains(x.Id) || pendingGroups.Contains(x.Id))
            .Select(x => new DoctorPerformance(x.Id, x.FullName, Totals(appointmentGroups[x.Id], paidGroups[x.Id], pendingGroups[x.Id])))
            .ToArray();

        var now = TimeOnly.FromDateTime(clock.LocalNow.DateTime);
        var upcoming = await data.ListAsync((from appointment in appointmentQuery
            join patient in data.Query<Patient>() on appointment.PatientId equals patient.Id
            join doctor in data.Query<DoctorProfile>() on appointment.DoctorId equals doctor.Id
            join user in data.Query<User>() on doctor.UserId equals user.Id
            where appointment.AppointmentDate == today && appointment.StartTime >= now &&
                (appointment.Status == AppointmentStatus.Scheduled || appointment.Status == AppointmentStatus.Confirmed)
            orderby appointment.StartTime, appointment.Id
            select new UpcomingAppointment(appointment.Id, patient.FullName, user.FullName, appointment.StartTime,
                appointment.Status)).Take(8), ct);

        return new DashboardSummary(first, last, Money.Currency, granularity, Totals(appointments, paidEntries, pending),
            points, byDoctor, today, upcoming);
    }

    private static DashboardTotals Totals(IEnumerable<AppointmentMetric> appointments, IEnumerable<CashEntry> paid,
        IEnumerable<PendingMetric> pending)
    {
        var statuses = appointments.ToLookup(x => x.Status);
        var completed = statuses[AppointmentStatus.Completed].Count();
        var attended = completed + statuses[AppointmentStatus.WaitingRoom].Count() + statuses[AppointmentStatus.InConsultation].Count();
        var cancelled = statuses[AppointmentStatus.Cancelled].Count();
        var noShow = statuses[AppointmentStatus.NoShow].Count();
        var resolved = attended + cancelled + noShow;
        return new DashboardTotals(statuses.Sum(x => x.Count()), attended, completed, cancelled, noShow,
            resolved == 0 ? null : decimal.Round(100m * attended / resolved, 1), paid.Sum(x => x.Amount),
            pending.Count(), pending.Sum(x => x.Amount));
    }

    private static List<DashboardPoint> Series(DateOnly first, DateOnly last, DashboardGranularity granularity,
        IEnumerable<AppointmentMetric> appointments, IEnumerable<CashEntry> paid)
    {
        DateOnly Period(DateOnly date) => granularity == DashboardGranularity.Day ? date : new DateOnly(date.Year, date.Month, 1);
        var appointmentGroups = appointments.ToLookup(x => Period(x.Date));
        var income = paid.ToLookup(x => Period(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(x.PaidAt, ClinicClock.Zone).DateTime)));
        var series = new List<DashboardPoint>();
        for (var period = Period(first); period <= last; period = granularity == DashboardGranularity.Day
            ? period.AddDays(1) : period.AddMonths(1))
        {
            series.Add(new DashboardPoint(period, appointmentGroups[period].Count(x => x.Status == AppointmentStatus.Completed),
                appointmentGroups[period].Count(x => x.Status == AppointmentStatus.Cancelled), income[period].Sum(x => x.Amount)));
        }

        return series;
    }

    private sealed record AppointmentMetric(Guid DoctorId, DateOnly Date, AppointmentStatus Status);
    private sealed record PendingMetric(Guid DoctorId, decimal Amount);
}
