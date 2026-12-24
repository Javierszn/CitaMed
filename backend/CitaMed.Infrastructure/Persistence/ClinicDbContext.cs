using CitaMed.Application;
using CitaMed.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CitaMed.Infrastructure.Persistence;

public sealed class ClinicDbContext(DbContextOptions<ClinicDbContext> options, ICurrentUserService current)
    : DbContext(options), IClinicData
{
    private Guid? tenantOverride;
    public Guid TenantId => tenantOverride ?? current.OrganizationId;

    internal void UseTenant(Guid organizationId)
    {
        if (organizationId == Guid.Empty || (TenantId != Guid.Empty && TenantId != organizationId))
            throw new InvalidOperationException("El contexto de datos debe pertenecer a una sola clínica.");

        tenantOverride = organizationId;
    }

    public IQueryable<T> Query<T>() where T : class => Set<T>();
    public Task<List<T>> ListAsync<T>(IQueryable<T> query, CancellationToken ct) => query.ToListAsync(ct);
    public Task<T?> SingleAsync<T>(IQueryable<T> query, CancellationToken ct) => query.SingleOrDefaultAsync(ct);
    public Task<bool> AnyAsync<T>(IQueryable<T> query, CancellationToken ct) => query.AnyAsync(ct);
    void IClinicData.Add<T>(T entity) => Add(entity);
    void IClinicData.RemoveRange<T>(IEnumerable<T> entities) => RemoveRange(entities.Cast<object>());

    public async Task<Result<T>> WriteAsync<T>(Func<Task<Result<T>>> work, CancellationToken ct)
    {
        if (TenantId == Guid.Empty)
            return Errors.Forbidden;

        try
        {
            await using var tx = await Database.BeginTransactionAsync(ct);
            if (Database.IsSqlServer())
            {
                var resource = $"CitaMed:{TenantId:D}";
                await Database.ExecuteSqlInterpolatedAsync($"""
                    DECLARE @result int;
                    EXEC @result = sys.sp_getapplock @Resource = {resource},
                        @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
                    IF @result < 0 THROW 51000, 'CitaMed could not acquire the clinic write lock.', 1;
                    """, ct);
            }

            var result = await work();
            if (!result.IsSuccess)
            {
                ChangeTracker.Clear();
                return result;
            }

            await SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (DomainRuleException ex)
        {
            ChangeTracker.Clear();
            return Errors.Conflict(ex.Message);
        }
        catch (Exception ex) when (IsWriteConflict(ex))
        {
            ChangeTracker.Clear();
            return Errors.Conflict("El recurso cambió en otra operación. Consulta su estado e inténtalo de nuevo.");
        }
    }

    private static bool IsWriteConflict(Exception exception)
    {
        var cause = exception is DbUpdateException { InnerException: { } inner } ? inner : exception;
        return exception is DbUpdateConcurrencyException ||
            cause is SqlException { Number: 1205 or 1222 or 2601 or 2627 or 51000 } ||
            cause is SqliteException { SqliteErrorCode: 5 or 6 } or SqliteException { SqliteExtendedErrorCode: 1555 or 2067 };
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        var org = model.Entity<Organization>();
        org.ToTable("Organizations");
        org.HasKey(x => x.Id);
        org.Property(x => x.Id).ValueGeneratedNever();
        org.HasQueryFilter(x => x.Id == TenantId);
        org.Property(x => x.Name).HasMaxLength(160);
        org.Property(x => x.ClinicAddress).HasMaxLength(300);
        org.Property(x => x.Phone).HasMaxLength(32);
        org.Property(x => x.WhatsAppPhone).HasMaxLength(32);

        var users = Tenant<User>(model, "Users");
        users.Property(x => x.Email).HasMaxLength(254);
        users.Property(x => x.PasswordHash).HasMaxLength(100);
        users.Property(x => x.FullName).HasMaxLength(160);
        users.Property(x => x.AvatarFileKey).HasMaxLength(40).IsUnicode(false);
        users.HasIndex(x => new { x.OrganizationId, x.Email }).IsUnique();

        var sessions = Tenant<RefreshSession>(model, "RefreshSessions");
        Foreign<RefreshSession, User>(sessions, nameof(RefreshSession.UserId));
        sessions.HasIndex(x => new { x.OrganizationId, x.ExpiresAt });

        var tokens = Tenant<RefreshToken>(model, "RefreshTokens");
        Foreign<RefreshToken, RefreshSession>(tokens, nameof(RefreshToken.SessionId));
        tokens.Property(x => x.TokenHash).HasMaxLength(64).IsUnicode(false);
        tokens.HasIndex(x => new { x.OrganizationId, x.TokenHash }).IsUnique();

        var doctors = Tenant<DoctorProfile>(model, "DoctorProfiles");
        Foreign<DoctorProfile, User>(doctors, nameof(DoctorProfile.UserId));
        doctors.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique();
        doctors.Property(x => x.Specialty).HasMaxLength(120);
        doctors.Property(x => x.ProfessionalLicense).HasMaxLength(32);
        doctors.Property(x => x.ColorHex).HasMaxLength(7);
        doctors.Property(x => x.ConsultationFee).HasPrecision(18, 2);

        var schedules = Tenant<DoctorSchedule>(model, "DoctorSchedules");
        Foreign<DoctorSchedule, DoctorProfile>(schedules, nameof(DoctorSchedule.DoctorId));
        schedules.HasIndex(x => new { x.OrganizationId, x.DoctorId, x.DayOfWeek, x.StartTime });

        var patients = Tenant<Patient>(model, "Patients");
        Foreign<Patient, User>(patients, nameof(Patient.UserId));
        patients.HasIndex(x => new { x.OrganizationId, x.UserId }).IsUnique().HasFilter("[UserId] IS NOT NULL");
        patients.Property(x => x.FullName).HasMaxLength(160);
        patients.Property(x => x.Phone).HasMaxLength(32);
        patients.Property(x => x.WhatsAppPhone).HasMaxLength(32);
        patients.Property(x => x.Email).HasMaxLength(254);
        patients.Property(x => x.Allergies).HasMaxLength(1000);
        patients.Property(x => x.EmergencyContact).HasMaxLength(300);

        var appointments = Tenant<Appointment>(model, "Appointments");
        Foreign<Appointment, DoctorProfile>(appointments, nameof(Appointment.DoctorId));
        Foreign<Appointment, Patient>(appointments, nameof(Appointment.PatientId));
        appointments.Property(x => x.Reason).HasMaxLength(500);
        appointments.Property(x => x.CancellationReason).HasMaxLength(500);
        var active = string.Join(", ", Enum.GetValues<AppointmentStatus>()
            .Where(s => s is not (AppointmentStatus.Cancelled or AppointmentStatus.NoShow)).Select(s => (int)s));
        appointments.HasIndex(x => new { x.OrganizationId, x.DoctorId, x.AppointmentDate, x.StartTime })
            .IsUnique().HasFilter($"[Status] IN ({active})");
        appointments.HasIndex(x => new { x.OrganizationId, x.AppointmentDate });
        appointments.HasIndex(x => new { x.OrganizationId, x.PatientId, x.AppointmentDate });

        var consultations = Tenant<ConsultationRecord>(model, "ConsultationRecords");
        Foreign<ConsultationRecord, Appointment>(consultations, nameof(ConsultationRecord.AppointmentId));
        Foreign<ConsultationRecord, DoctorProfile>(consultations, nameof(ConsultationRecord.DoctorId));
        Foreign<ConsultationRecord, Patient>(consultations, nameof(ConsultationRecord.PatientId));
        consultations.HasIndex(x => new { x.OrganizationId, x.AppointmentId }).IsUnique();
        consultations.Property(x => x.WeightKg).HasPrecision(6, 2);
        consultations.Property(x => x.HeightCm).HasPrecision(6, 2);
        consultations.Property(x => x.TemperatureC).HasPrecision(6, 2);
        consultations.Property(x => x.BloodPressure).HasMaxLength(32);
        consultations.Property(x => x.ChiefComplaint).HasMaxLength(1000);
        consultations.Property(x => x.ClinicalNotes).HasMaxLength(8000);
        consultations.Property(x => x.Diagnosis).HasMaxLength(2000);

        var prescriptions = Tenant<PrescriptionItem>(model, "PrescriptionItems");
        Foreign<PrescriptionItem, ConsultationRecord>(prescriptions, nameof(PrescriptionItem.ConsultationRecordId));
        prescriptions.HasIndex(x => new { x.OrganizationId, x.ConsultationRecordId, x.Position });
        prescriptions.Property(x => x.Medication).HasMaxLength(200);
        prescriptions.Property(x => x.Dosage).HasMaxLength(120);
        prescriptions.Property(x => x.Frequency).HasMaxLength(120);
        prescriptions.Property(x => x.Duration).HasMaxLength(120);
        prescriptions.Property(x => x.Instructions).HasMaxLength(1000);

        var services = Tenant<ClinicService>(model, "ClinicServices");
        services.Property(x => x.Name).HasMaxLength(160);
        services.Property(x => x.Price).HasPrecision(18, 2);

        var payments = Tenant<PaymentCharge>(model, "PaymentCharges");
        Foreign<PaymentCharge, Appointment>(payments, nameof(PaymentCharge.AppointmentId));
        Foreign<PaymentCharge, DoctorProfile>(payments, nameof(PaymentCharge.DoctorId));
        Foreign<PaymentCharge, Patient>(payments, nameof(PaymentCharge.PatientId));
        Foreign<PaymentCharge, User>(payments, nameof(PaymentCharge.RecordedByUserId));
        payments.Property(x => x.Concept).HasMaxLength(200);
        payments.Property(x => x.Amount).HasPrecision(18, 2);
        payments.Property(x => x.Reference).HasMaxLength(160);
        payments.HasIndex(x => new { x.OrganizationId, x.Status, x.PaidAt });

        var audit = Tenant<AuditLog>(model, "AuditLogs");
        Foreign<AuditLog, User>(audit, nameof(AuditLog.UserId));
        audit.Property(x => x.EntityType).HasMaxLength(64);
        audit.Property(x => x.Operation).HasMaxLength(16);
        audit.Property(x => x.ChangedFields).HasMaxLength(1000);
        audit.Property(x => x.PreviousStatus).HasMaxLength(32);
        audit.Property(x => x.CurrentStatus).HasMaxLength(32);
        audit.HasIndex(x => new { x.OrganizationId, x.OccurredAt });

        if (Database.IsSqlServer())
        {
            appointments.Property(x => x.RowVersion).IsRowVersion();
            payments.Property(x => x.RowVersion).IsRowVersion();
        }
        else
        {
            appointments.Property(x => x.RowVersion).IsConcurrencyToken();
            payments.Property(x => x.RowVersion).IsConcurrencyToken();
            // The SQLite provider can sort and compare the encoded UTC instants.
            var converter = new DateTimeOffsetToBinaryConverter();
            foreach (var property in model.Model.GetEntityTypes().SelectMany(x => x.GetProperties())
                .Where(x => (Nullable.GetUnderlyingType(x.ClrType) ?? x.ClrType) == typeof(DateTimeOffset)))
                property.SetValueConverter(converter);
        }
    }

    private Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> Tenant<T>(ModelBuilder model, string table)
        where T : TenantEntity
    {
        var entity = model.Entity<T>();
        entity.ToTable(table);
        entity.HasKey(x => new { x.OrganizationId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.HasQueryFilter(x => x.OrganizationId == TenantId);
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.NoAction);
        return entity;
    }

    private static void Foreign<T, TPrincipal>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> entity,
        string property) where T : TenantEntity where TPrincipal : TenantEntity =>
        entity.HasOne<TPrincipal>().WithMany().HasForeignKey(nameof(TenantEntity.OrganizationId), property)
            .OnDelete(DeleteBehavior.NoAction);
}

public sealed class ClinicDbContextFactory : IDesignTimeDbContextFactory<ClinicDbContext>
{
    public ClinicDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__SqlServer") ??
            @"Server=.\SQLEXPRESS;Database=CitaMedDev;Integrated Security=true;Encrypt=true;TrustServerCertificate=true";
        var options = new DbContextOptionsBuilder<ClinicDbContext>().UseSqlServer(connection).Options;
        return new ClinicDbContext(options, new SystemUser());
    }

    private sealed class SystemUser : ICurrentUserService
    {
        public Guid OrganizationId => Guid.Empty;
        public Guid? UserId => null;
        public Role? Role => null;
    }
}
