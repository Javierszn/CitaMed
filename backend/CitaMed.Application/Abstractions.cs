using CitaMed.Domain;

namespace CitaMed.Application;

public enum ErrorKind { Validation, NotFound, Forbidden, Conflict, Unauthorized }

public sealed record Error(ErrorKind Kind, string Message);
public sealed record Result<T>
{
    private Result(T? value, Error? error) => (Value, Error) = (value, error);
    public T? Value { get; }
    public Error? Error { get; }
    public bool IsSuccess => Error is null;

    public static Result<T> Success(T value) => new(value, null);
    public static Result<T> Fail(ErrorKind kind, string message) => new(default, new Error(kind, message));

    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => new(default, error);
}

public static class Errors
{
    public static Error NotFound(string resource) => new(ErrorKind.NotFound, $"{resource} no encontrado.");
    public static Error Invalid(string message) => new(ErrorKind.Validation, message);
    public static Error Conflict(string message) => new(ErrorKind.Conflict, message);
    public static Error Forbidden => new(ErrorKind.Forbidden, "No tienes acceso a este recurso.");
    public static Error InvalidCredentials => new(ErrorKind.Unauthorized, "Credenciales o sesión no válidas.");
}

public interface ICurrentUserService
{
    Guid OrganizationId { get; }
    Guid? UserId { get; }
    Role? Role { get; }
}

public interface IClinicData
{
    IQueryable<T> Query<T>() where T : class;
    Task<List<T>> ListAsync<T>(IQueryable<T> query, CancellationToken ct);
    Task<T?> SingleAsync<T>(IQueryable<T> query, CancellationToken ct);
    Task<bool> AnyAsync<T>(IQueryable<T> query, CancellationToken ct);
    void Add<T>(T entity) where T : class;
    void RemoveRange<T>(IEnumerable<T> entities) where T : class;
    Task<Result<T>> WriteAsync<T>(Func<Task<Result<T>>> work, CancellationToken ct);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface IAuthenticationService
{
    Task<Result<TokenResponse>> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<Result<TokenResponse>> RefreshAsync(RefreshRequest request, CancellationToken ct);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct);
    Task<bool> IsSessionActiveAsync(Guid organizationId, Guid userId, Guid sessionId, Role role, CancellationToken ct);
}

public interface IWaitingRoomNotifier
{
    Task PublishAsync(Guid organizationId, WaitingRoomSnapshot snapshot, CancellationToken ct);
}

public interface INotificationService
{
    Task WaitingRoomChangedAsync(Guid organizationId, Func<CancellationToken, Task<WaitingRoomSnapshot>> load);
}

public interface IPdfDocumentService
{
    byte[] Prescription(PrescriptionDocument document);
    byte[] Receipt(ReceiptDocument document);
    byte[] CashReport(string clinic, string address, CashSummary summary);
}

public interface ICashExportService
{
    byte[] Csv(CashSummary summary);
    byte[] Excel(CashSummary summary);
}

public sealed class ClinicClock(TimeProvider timeProvider)
{
    public const string ZoneId = "America/Mexico_City";
    public static TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById(ZoneId);
    public DateTimeOffset Now => timeProvider.GetUtcNow();
    public DateTimeOffset LocalNow => TimeZoneInfo.ConvertTime(Now, Zone);
    public DateOnly Today => DateOnly.FromDateTime(LocalNow.DateTime);

    public static DateTimeOffset StartOfDay(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), Zone);
}

public static class QueryLimits
{
    public const int PageSize = 100;

    public static bool ValidPage(int page) => page is >= 1 and <= 10_000;
    public static bool ValidDate(DateOnly date) => date.Year is >= 1900 and <= 9998;
    public static bool ValidRange(DateOnly from, DateOnly to, int maxDays) =>
        ValidDate(from) && ValidDate(to) && to.DayNumber - from.DayNumber >= 0 && to.DayNumber - from.DayNumber < maxDays;
}

public sealed class UserScope(IClinicData data, ICurrentUserService current)
{
    public async Task<Guid?> DoctorIdAsync(CancellationToken ct)
    {
        if (current.Role != Role.Doctor || current.UserId is not { } userId)
            return null;

        return await data.SingleAsync(data.Query<DoctorProfile>()
            .Where(x => x.UserId == userId && x.IsActive).Select(x => (Guid?)x.Id), ct);
    }

    public async Task<Guid?> PatientIdAsync(CancellationToken ct)
    {
        if (current.Role != Role.Patient || current.UserId is not { } userId)
            return null;

        return await data.SingleAsync(data.Query<Patient>()
            .Where(x => x.UserId == userId).Select(x => (Guid?)x.Id), ct);
    }

    public async Task<bool> OwnsAsync(Guid doctorId, Guid patientId, CancellationToken ct) => current.Role switch
    {
        Role.Doctor => await DoctorIdAsync(ct) == doctorId,
        Role.Patient => await PatientIdAsync(ct) == patientId,
        Role.Admin or Role.Receptionist => true,
        _ => false
    };
}
