using System.Security.Cryptography;
using CitaMed.Application;
using CitaMed.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CitaMed.Infrastructure.Persistence;

public sealed class AuditInterceptor(ICurrentUserService current, TimeProvider timeProvider) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Track(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Track(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Track(DbContext? context)
    {
        if (context is not ClinicDbContext db)
            return;

        var entries = db.ChangeTracker.Entries()
            .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray();
        var now = timeProvider.GetUtcNow();
        var audits = new List<AuditLog>();
        var changedPrescriptions = entries.Where(x => x.Entity is PrescriptionItem)
            .Select(x => ((PrescriptionItem)x.Entity).ConsultationRecordId).ToHashSet();

        foreach (var entry in entries)
        {
            var tenantId = entry.Entity switch
            {
                TenantEntity entity => entity.OrganizationId,
                Organization org => org.Id,
                _ => Guid.Empty
            };
            if (tenantId == Guid.Empty || tenantId != db.TenantId)
                throw new InvalidOperationException("La entidad no pertenece a la clínica de la operación.");

            if (entry.Entity is not (Appointment or ConsultationRecord or PaymentCharge))
                continue;

            var tenantEntity = (TenantEntity)entry.Entity;
            var fields = entry.Properties.Where(p => entry.State != EntityState.Modified || p.IsModified)
                .Select(p => p.Metadata.Name)
                .Except([nameof(TenantEntity.Id), nameof(TenantEntity.OrganizationId), nameof(Appointment.RowVersion)]).ToList();

            if (entry.Entity is ConsultationRecord && changedPrescriptions.Remove(tenantEntity.Id))
                fields.Add(nameof(PrescriptionItem));

            var status = entry.Metadata.FindProperty(nameof(Appointment.Status)) is null
                ? null : entry.Property(nameof(Appointment.Status));
            audits.Add(new AuditLog(tenantId, current.UserId, entry.Metadata.ClrType.Name, tenantEntity.Id,
                entry.State.ToString(), string.Join(",", fields.Order(StringComparer.Ordinal)),
                Status(status, entry.State != EntityState.Added, original: true),
                Status(status, entry.State != EntityState.Deleted, original: false), now));

            if (!db.Database.IsSqlServer() && entry.State != EntityState.Deleted &&
                entry.Entity is Appointment or PaymentCharge)
            {
                var version = entry.Property(nameof(Appointment.RowVersion));
                version.CurrentValue = RandomNumberGenerator.GetBytes(8);
                if (entry.State == EntityState.Modified)
                    version.IsModified = true;
            }
        }

        foreach (var consultationId in changedPrescriptions)
            audits.Add(new AuditLog(db.TenantId, current.UserId, nameof(ConsultationRecord), consultationId,
                nameof(EntityState.Modified), nameof(PrescriptionItem), null, null, now));

        db.AddRange(audits);
    }

    private static string? Status(PropertyEntry? property, bool present, bool original) =>
        present ? (original ? property?.OriginalValue : property?.CurrentValue)?.ToString() : null;
}
