using CitaMed.Application;
using Microsoft.Extensions.Logging;

namespace CitaMed.Infrastructure.Storage;

public sealed class PrivateFileStorage(string root, ILogger<PrivateFileStorage> logger) : IFileStorageService
{
    public async Task<string> StoreAvatarAsync(Guid organizationId, ReadOnlyMemory<byte> content, string extension,
        CancellationToken ct)
    {
        var key = $"{Guid.NewGuid():N}{extension}";
        var target = AvatarPath(organizationId, key);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);
        try
        {
            await using (stream)
                await stream.WriteAsync(content, ct);
        }
        catch
        {
            DeleteAvatar(organizationId, key);
            throw;
        }

        return key;
    }

    public AvatarFile? OpenAvatar(Guid organizationId, string key)
    {
        var path = AvatarPath(organizationId, key);
        try
        {
            return new AvatarFile(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                bufferSize: 81920, useAsync: true), key.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public void DeleteAvatar(Guid organizationId, string key)
    {
        try
        {
            File.Delete(AvatarPath(organizationId, key));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("No se pudo eliminar un avatar reemplazado en la clínica {OrganizationId}.", organizationId);
        }
    }

    private string AvatarPath(Guid organizationId, string key)
    {
        if (key.Length != 36 || !Guid.TryParseExact(key.AsSpan(0, 32), "N", out _) ||
            key[32..] is not (".jpg" or ".png"))
            throw new ArgumentException("La clave del avatar no es válida.", nameof(key));

        return Path.Combine(root, organizationId.ToString("N"), key);
    }
}
