using CitaMed.Application;
using CitaMed.Domain;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace CitaMed.Infrastructure.Persistence;

public sealed class DbInitializer(ClinicDbContext db, IPasswordHasher passwords, ClinicClock clock)
{
    public static readonly Guid DemoOrganizationId = Guid.Parse("be338755-d220-4ab4-a05f-315b95d14901");
    public const string DemoPassword = "CitaMedDemo2026!";

    public Task MigrateAsync(CancellationToken ct = default) => db.Database.MigrateAsync(ct);

    public async Task SeedDemoAsync(CancellationToken ct = default)
    {
        db.UseTenant(DemoOrganizationId);
        var orgExists = await db.Set<Organization>().AnyAsync(ct);
        var accounts = orgExists ? [] : new[]
        {
            DemoUser("admin", "Lucía Hernández", Role.Admin),
            DemoUser("recepcion", "Mariana Torres", Role.Receptionist),
            DemoUser("elena", "Dra. Elena Martínez", Role.Doctor),
            DemoUser("diego", "Dr. Diego Rivera", Role.Doctor),
            DemoUser("sofia", "Sofía Mendoza", Role.Patient),
            DemoUser("mateo", "Mateo Salazar", Role.Patient)
        };

        var result = await db.WriteAsync<bool>(async () =>
        {
            if (!await db.Set<Organization>().AnyAsync(ct))
            {
                db.Add(new Organization(DemoOrganizationId, "Clínica Médica Lomas SLP",
                    "Av. Sierra Vista 120, Lomas 4a Sección, San Luis Potosí, SLP", "+524441234560", "+524441234561"));
                db.AddRange(accounts);

                var general = new DoctorProfile(DemoOrganizationId, accounts[2].Id, "Medicina General",
                    "12345678", 30, new Money(650), "#236A72");
                var dental = new DoctorProfile(DemoOrganizationId, accounts[3].Id, "Odontología",
                    "87654321", 45, new Money(800), "#6A4E87");
                db.AddRange(general, dental);
                foreach (var day in Enum.GetValues<DayOfWeek>())
                {
                    db.Add(new DoctorSchedule(DemoOrganizationId, general.Id, day, Range(8, 18), Range(14, 15)));
                    db.Add(new DoctorSchedule(DemoOrganizationId, dental.Id, day, Range(9, 18), Range(13, 14)));
                }

                var patients = new[]
                {
                    DemoPatient("Sofía Mendoza", new DateOnly(1994, 4, 10), Gender.Female, 1, accounts[4].Id),
                    DemoPatient("Mateo Salazar", new DateOnly(1987, 7, 21), Gender.Male, 2, accounts[5].Id, "Penicilina"),
                    DemoPatient("Valeria Castillo", new DateOnly(2001, 12, 3), Gender.Female, 3),
                    DemoPatient("Jorge Vázquez", new DateOnly(1978, 8, 11), Gender.Male, 4)
                };
                db.AddRange(patients);
                db.AddRange(new ClinicService(DemoOrganizationId, "Curación", new Money(250)),
                    new ClinicService(DemoOrganizationId, "Limpieza dental", new Money(850)));
                SeedAppointments(general, dental, patients, accounts[1].Id);
                SeedDashboardHistory(general, dental, patients, accounts[1].Id);
                return true;
            }

            // Existing demo data is preserved, including appointments created through the API.
            if (await db.Set<Appointment>().AnyAsync(x => x.AppointmentDate == clock.Today, ct))
                return true;

            var generalId = await DemoDoctorAsync("elena", ct);
            var dentalId = await DemoDoctorAsync("diego", ct);
            var receptionist = await db.Set<User>().SingleOrDefaultAsync(x => x.Email == DemoEmail("recepcion") && x.IsActive, ct);
            var roster = await db.Set<Patient>().Where(x => x.Phone.StartsWith("+52444010000")).OrderBy(x => x.Phone).Take(4).ToArrayAsync(ct);
            if (generalId is not null && dentalId is not null && receptionist is not null && roster.Length == 4)
            {
                var schedules = await db.Set<DoctorSchedule>().Where(x => x.DayOfWeek == clock.Today.DayOfWeek).ToListAsync(ct);
                if (Fits(schedules, generalId.Id, 8, 0, 30) && Fits(schedules, generalId.Id, 11, 0, 30) &&
                    Fits(schedules, dentalId.Id, 9, 0, 45) && Fits(schedules, dentalId.Id, 12, 0, 45))
                    SeedAppointments(generalId, dentalId, roster, receptionist.Id);
            }

            return true;
        }, ct);

        RequireSuccess(result);
    }

    public async Task ProvisionAsync(Guid organizationId, OrganizationRequest clinic, CreateUserRequest admin, CancellationToken ct)
    {
        db.UseTenant(organizationId);
        await new OrganizationValidator().ValidateAndThrowAsync(clinic, ct);
        await new CreateUserValidator().ValidateAndThrowAsync(admin, ct);
        if (admin.Role != Role.Admin)
            throw new ArgumentException("La cuenta inicial debe ser administradora.", nameof(admin));

        var hash = passwords.Hash(admin.Password);
        var result = await db.WriteAsync<bool>(async () =>
        {
            if (await db.Set<Organization>().AnyAsync(ct))
                return Errors.Conflict("Ya existe una clínica con ese identificador.");

            db.Add(new Organization(organizationId, clinic.Name, clinic.ClinicAddress, clinic.Phone, clinic.WhatsAppPhone));
            db.Add(new User(organizationId, admin.Email, hash, admin.FullName, Role.Admin));
            return true;
        }, ct);
        RequireSuccess(result);
    }

    private void SeedAppointments(DoctorProfile general, DoctorProfile dental, Patient[] patients, Guid receptionistId)
    {
        var now = clock.Now;
        var today = clock.Today;
        var completed = DemoAppointment(general.Id, patients[1].Id, today, 8, 0, 30, "Consulta de seguimiento");
        completed.Confirm();
        completed.CheckIn(now.AddMinutes(-50));
        completed.StartConsultation(now.AddMinutes(-40));
        completed.Complete(now.AddMinutes(-20));

        var waiting = DemoAppointment(dental.Id, patients[2].Id, today, 9, 0, 45, "Revisión dental");
        waiting.CheckIn(now.AddMinutes(-10));
        var confirmed = DemoAppointment(general.Id, patients[0].Id, today, 11, 0, 30, "Consulta general");
        confirmed.Confirm();
        var scheduled = DemoAppointment(dental.Id, patients[3].Id, today, 12, 0, 45, "Valoración");
        db.AddRange(completed, waiting, confirmed, scheduled);

        var consultation = new ConsultationRecord(completed, now.AddMinutes(-20));
        consultation.Write(completed, new VitalSigns(72.5m, 174m, "118/76", 36.6m), "Seguimiento de padecimiento leve",
            "Registro ficticio de demostración. Evolución favorable.", "Consulta de seguimiento", now.AddMinutes(-20));
        db.Add(consultation);
        db.Add(new PrescriptionItem(consultation, 0,
            new MedicationOrder("Medicamento de demostración", "Según indicación médica", "No aplica",
                "No aplica", "Datos ficticios para demostración del sistema.")));

        var payment = new PaymentCharge(DemoOrganizationId, completed.Id, patients[1].Id, general.Id, "Consulta general",
            new Money(650), receptionistId);
        payment.Pay(PaymentMethod.Card, "DEMO-SLP", now);
        db.Add(payment);
        db.Add(new PaymentCharge(DemoOrganizationId, waiting.Id, patients[2].Id, dental.Id, "Consulta odontológica",
            new Money(dental.ConsultationFee), receptionistId));
    }

    private void SeedDashboardHistory(DoctorProfile general, DoctorProfile dental, Patient[] patients, Guid cashier)
    {
        for (var daysAgo = 2; daysAgo <= 6; daysAgo += 2)
        {
            var doctor = daysAgo == 4 ? dental : general;
            var day = clock.Today.AddDays(-daysAgo);
            var past = DemoAppointment(doctor.Id, patients[2].Id, day, 10, 0, doctor.DefaultSlotMinutes, "Consulta de demostración");
            var visit = ClinicClock.StartOfDay(day).AddHours(10);
            past.CheckIn(visit);
            past.StartConsultation(visit.AddMinutes(5));
            past.Complete(visit.AddMinutes(25));
            var charge = new PaymentCharge(DemoOrganizationId, past.Id, past.PatientId, doctor.Id, "Consulta de demostración",
                new Money(doctor.ConsultationFee), cashier);
            charge.Pay(daysAgo == 4 ? PaymentMethod.Transfer : PaymentMethod.Cash, null, visit.AddMinutes(25));
            var cancelled = DemoAppointment(doctor.Id, patients[3].Id, day, 11, 0, doctor.DefaultSlotMinutes, "Consulta de demostración");
            cancelled.Cancel("El paciente solicitó un cambio de fecha.");
            db.AddRange(past, cancelled, charge);
        }
    }

    private Task<DoctorProfile?> DemoDoctorAsync(string username, CancellationToken ct)
    {
        var email = DemoEmail(username);
        return (from doctor in db.Set<DoctorProfile>() join user in db.Set<User>() on doctor.UserId equals user.Id
                where user.Email == email && user.IsActive && doctor.IsActive
                select doctor).SingleOrDefaultAsync(ct);
    }

    private static bool Fits(IEnumerable<DoctorSchedule> schedules, Guid doctorId, int hour, int minute, int duration)
    {
        var start = new TimeOnly(hour, minute);
        return schedules.Any(s => s.DoctorId == doctorId &&
            s.WorkingRanges().Any(r => r.Contains(new TimeRange(start, start.AddMinutes(duration)))));
    }

    private User DemoUser(string name, string displayName, Role role) =>
        new(DemoOrganizationId, DemoEmail(name), passwords.Hash(DemoPassword), displayName, role);
    private static string DemoEmail(string name) => User.NormalizeEmail($"{name}@citamed.test");
    private static TimeRange Range(int start, int end) => new(new TimeOnly(start, 0), new TimeOnly(end, 0));
    private static Appointment DemoAppointment(Guid doctor, Guid patient, DateOnly date, int hour, int minute, int duration, string reason)
    {
        var start = new TimeOnly(hour, minute);
        return new Appointment(DemoOrganizationId, doctor, patient, date, new TimeRange(start, start.AddMinutes(duration)), reason);
    }

    private static Patient DemoPatient(string name, DateOnly birthDate, Gender gender, int number, Guid? user = null,
        string? allergies = null) => new(DemoOrganizationId, user,
        new PatientDetails(name, birthDate, gender, $"+52444010000{number}", $"+52444010000{number}",
            $"paciente{number}@citamed.test", allergies, null));

    private static void RequireSuccess(Result<bool> result)
    {
        if (result.Error is { } error)
            throw new InvalidOperationException(error.Message);
    }
}
