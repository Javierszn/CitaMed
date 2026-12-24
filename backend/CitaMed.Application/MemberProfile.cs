using CitaMed.Domain;
using FluentValidation;
using System.Text;

namespace CitaMed.Application;

public sealed record SessionDto(Guid UserId, Guid OrganizationId, string FullName, string OrganizationName,
    Role Role, bool HasAvatar);
public sealed record ProfileDto(SessionDto Session, string Email);
public sealed record UpdateProfileRequest(string FullName);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record AvatarFile(Stream Content, string ContentType);

public interface IFileStorageService
{
    Task<string> StoreAvatarAsync(Guid organizationId, ReadOnlyMemory<byte> content, string extension, CancellationToken ct);
    AvatarFile? OpenAvatar(Guid organizationId, string key);
    void DeleteAvatar(Guid organizationId, string key);
}

public sealed class UpdateProfileValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileValidator() => RuleFor(x => x.FullName).NotEmpty().MaximumLength(160);
}

public sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().Must(ValidationRules.FitsBcrypt);
        RuleFor(x => x.NewPassword).Cascade(CascadeMode.Stop).NotEmpty()
            .Must(x => ValidationRules.FitsBcrypt(x) && Encoding.UTF8.GetByteCount(x) >= 12)
            .WithMessage("La contraseña nueva debe tener entre 12 y 72 bytes UTF-8.")
            .NotEqual(x => x.CurrentPassword).WithMessage("Elige una contraseña distinta a la actual.");
    }
}

public sealed class MemberProfile(IClinicData data, ICurrentUserService current, IPasswordHasher passwords,
    IFileStorageService storage, TimeProvider time)
{
    public const int MaxAvatarBytes = 2 * 1024 * 1024;

    public async Task<Result<ProfileDto>> GetAsync(CancellationToken ct)
    {
        var profile = await data.SingleAsync(from user in data.Query<User>()
            from org in data.Query<Organization>()
            where user.Id == current.UserId && user.IsActive && org.IsActive
            select new ProfileDto(new SessionDto(user.Id, org.Id, user.FullName, org.Name, user.Role,
                user.AvatarFileKey != null), user.Email), ct);

        return profile is null ? Errors.NotFound("Perfil") : profile;
    }

    public async Task<Result<SessionDto>> SessionAsync(CancellationToken ct)
    {
        var profile = await GetAsync(ct);
        if (profile.Error is { } error)
            return error;
        return profile.Value!.Session;
    }

    public Task<Result<ProfileDto>> UpdateAsync(UpdateProfileRequest request, CancellationToken ct) =>
        data.WriteAsync<ProfileDto>(async () =>
        {
            var user = await FindUserAsync(ct);
            var org = await data.SingleAsync(data.Query<Organization>(), ct);
            if (user is null || org is null)
                return Errors.NotFound("Perfil");

            user.Rename(request.FullName.Trim());
            return new ProfileDto(new SessionDto(user.Id, org.Id, user.FullName, org.Name, user.Role,
                user.AvatarFileKey is not null), user.Email);
        }, ct);

    public Task<Result<bool>> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct) =>
        data.WriteAsync<bool>(async () =>
        {
            var user = await FindUserAsync(ct);
            if (user is null)
                return Errors.NotFound("Perfil");
            if (!passwords.Verify(request.CurrentPassword, user.PasswordHash))
                return Errors.Invalid("La contraseña actual no es correcta.");

            user.ChangePassword(passwords.Hash(request.NewPassword));
            var sessions = await data.ListAsync(data.Query<RefreshSession>()
                .Where(x => x.UserId == user.Id && x.RevokedAt == null), ct);
            var now = time.GetUtcNow();
            foreach (var session in sessions)
                session.Revoke(now);
            return true;
        }, ct);

    public async Task<Result<bool>> UploadAvatarAsync(Stream input, long length, CancellationToken ct)
    {
        if (length is <= 0 or > MaxAvatarBytes)
            return Errors.Invalid("Selecciona una foto JPG o PNG de hasta 2 MB.");

        var bytes = new byte[(int)length];
        await input.ReadExactlyAsync(bytes, ct);
        var extension = ImageExtension(bytes);
        if (extension is null)
            return Errors.Invalid("La foto debe ser un archivo JPG o PNG válido.");

        var key = await storage.StoreAvatarAsync(current.OrganizationId, bytes, extension, ct);
        // A storage write precedes the database commit so the profile never points to a partial file.
        // If the commit outcome itself is unknown, retain the object for reconciliation.
        var result = await ReplaceAvatarAsync(key, CancellationToken.None);
        if (result.Error is { } error)
        {
            storage.DeleteAvatar(current.OrganizationId, key);
            return error;
        }

        DeletePrevious(result.Value);
        return true;
    }

    public async Task<Result<AvatarFile>> OpenAvatarAsync(CancellationToken ct)
    {
        var key = await data.SingleAsync(data.Query<User>().Where(x => x.Id == current.UserId && x.IsActive)
            .Select(x => x.AvatarFileKey), ct);
        var found = key is null ? null : storage.OpenAvatar(current.OrganizationId, key);
        return found is null ? Errors.NotFound("Foto de perfil") : found;
    }

    public async Task<Result<bool>> DeleteAvatarAsync(CancellationToken ct)
    {
        var result = await ReplaceAvatarAsync(null, ct);
        if (result.Error is { } error)
            return error;

        DeletePrevious(result.Value);
        return true;
    }

    private Task<Result<string?>> ReplaceAvatarAsync(string? key, CancellationToken ct) =>
        data.WriteAsync<string?>(async () =>
        {
            var user = await FindUserAsync(ct);
            if (user is null)
                return Errors.NotFound("Perfil");

            var previous = user.AvatarFileKey;
            user.SetAvatar(key);
            return Result<string?>.Success(previous);
        }, ct);

    private void DeletePrevious(string? key)
    {
        if (key is not null)
            storage.DeleteAvatar(current.OrganizationId, key);
    }

    private Task<User?> FindUserAsync(CancellationToken ct) =>
        data.SingleAsync(data.Query<User>().Where(x => x.Id == current.UserId && x.IsActive), ct);

    private static string? ImageExtension(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
        if (bytes.Length >= 33 && bytes.StartsWith(png) && bytes.Slice(12, 4).SequenceEqual("IHDR"u8))
            return ".png";
        if (bytes.Length > 4 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff &&
            bytes[^2] == 0xff && bytes[^1] == 0xd9)
            return ".jpg";

        return null;
    }
}
