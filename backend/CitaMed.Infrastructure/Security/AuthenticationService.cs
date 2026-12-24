using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CitaMed.Application;
using CitaMed.Domain;
using CitaMed.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CitaMed.Infrastructure.Security;

public static class IdentityClaims
{
    public const string Organization = "org";
    public const string Session = "sid";
    public const string Role = "role";
}

public sealed class JwtSettings
{
    public string Issuer { get; init; } = "CitaMed";
    public string Audience { get; init; } = "CitaMed.Api";
    public string? SigningKey { get; set; }
    public int AccessTokenMinutes { get; init; } = 15;
    public int RefreshTokenDays { get; init; } = 14;

    public SymmetricSecurityKey CreateKey() => new(Encoding.UTF8.GetBytes(SigningKey!));
}

public sealed class PasswordHasher(IOptions<PasswordSettings> configuration) : IPasswordHasher
{
    public string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, configuration.Value.WorkFactor);
    public bool Verify(string password, string hash) => BCrypt.Net.BCrypt.Verify(password, hash);
}

public sealed class PasswordSettings
{
    public int WorkFactor { get; init; } = 12;
}

public sealed class AuthenticationService(ClinicDbContext db, IPasswordHasher passwords,
    JwtSettings settings, TimeProvider timeProvider) : IAuthenticationService
{
    private static readonly Lazy<string> DummyHash = new(() =>
        BCrypt.Net.BCrypt.HashPassword(Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32)), 12));

    public async Task<Result<TokenResponse>> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        db.UseTenant(request.OrganizationId);
        var email = User.NormalizeEmail(request.Email);
        var candidate = await db.Set<User>().AsNoTracking().SingleOrDefaultAsync(x => x.Email == email, ct);
        var verified = passwords.Verify(request.Password, candidate?.PasswordHash ?? DummyHash.Value);
        if (!verified || candidate is null)
            return Errors.InvalidCredentials;

        var result = await db.WriteAsync<TokenResponse?>(async () =>
        {
            var user = await db.Set<User>().SingleOrDefaultAsync(x => x.Id == candidate.Id && x.IsActive, ct);
            if (user is null || user.PasswordHash != candidate.PasswordHash || !await OrganizationActiveAsync(ct))
                return Result<TokenResponse?>.Success(null);

            var now = timeProvider.GetUtcNow();
            var session = new RefreshSession(user.OrganizationId, user.Id, now.AddDays(settings.RefreshTokenDays));
            db.Add(session);
            return Issue(user, session, now);
        }, ct);
        return Unwrap(result);
    }

    public async Task<Result<TokenResponse>> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        db.UseTenant(request.OrganizationId);
        var hash = HashToken(request.RefreshToken);
        var result = await db.WriteAsync<TokenResponse?>(async () =>
        {
            var found = await FindSessionAsync(hash, ct);
            var now = timeProvider.GetUtcNow();
            if (found is null || !found.Session.IsActiveAt(now))
                return Result<TokenResponse?>.Success(null);

            if (found.Token.UsedAt is not null)
            {
                found.Session.Revoke(now);
                return Result<TokenResponse?>.Success(null);
            }

            var user = await db.Set<User>().SingleOrDefaultAsync(x => x.Id == found.Session.UserId && x.IsActive, ct);
            if (user is null || !await OrganizationActiveAsync(ct))
                return Result<TokenResponse?>.Success(null);

            found.Token.Use(now);
            return Issue(user, found.Session, now);
        }, ct);

        return Unwrap(result);
    }

    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct)
    {
        db.UseTenant(request.OrganizationId);
        var hash = HashToken(request.RefreshToken);
        var result = await db.WriteAsync<bool>(async () =>
        {
            var found = await FindSessionAsync(hash, ct);
            found?.Session.Revoke(timeProvider.GetUtcNow());
            return true;
        }, ct);

        if (result.Error is { } error)
            throw new LogoutConflictException(error.Message);
    }

    public Task<bool> IsSessionActiveAsync(Guid organizationId, Guid userId, Guid sessionId, Role role, CancellationToken ct)
    {
        db.UseTenant(organizationId);
        var now = timeProvider.GetUtcNow();
        var query = from session in db.Set<RefreshSession>()
                    join user in db.Set<User>() on session.UserId equals user.Id
                    from organization in db.Set<Organization>()
                    where session.Id == sessionId && session.RevokedAt == null && session.ExpiresAt > now &&
                        user.Id == userId && user.IsActive && user.Role == role && organization.IsActive
                    select session.Id;
        return query.AnyAsync(ct);
    }

    private Task<bool> OrganizationActiveAsync(CancellationToken ct) => db.Set<Organization>().AnyAsync(x => x.IsActive, ct);

    private Task<SessionMatch?> FindSessionAsync(string hash, CancellationToken ct) =>
        (from token in db.Set<RefreshToken>()
         join session in db.Set<RefreshSession>() on token.SessionId equals session.Id
         where token.TokenHash == hash
         select new SessionMatch(token, session)).SingleOrDefaultAsync(ct);

    private TokenResponse Issue(User user, RefreshSession session, DateTimeOffset now)
    {
        var refresh = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        db.Add(new RefreshToken(user.OrganizationId, session.Id, HashToken(refresh), now));
        var accessUntil = now.AddMinutes(settings.AccessTokenMinutes);
        if (session.ExpiresAt < accessUntil)
            accessUntil = session.ExpiresAt;

        var jwt = new JwtSecurityToken(settings.Issuer, settings.Audience,
        [
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString("D")),
            new Claim(IdentityClaims.Organization, user.OrganizationId.ToString("D")),
            new Claim(IdentityClaims.Session, session.Id.ToString("D")),
            new Claim(IdentityClaims.Role, user.Role.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("D"))
        ], now.UtcDateTime, accessUntil.UtcDateTime, new SigningCredentials(settings.CreateKey(), SecurityAlgorithms.HmacSha256));

        return new TokenResponse(new JwtSecurityTokenHandler().WriteToken(jwt), refresh, accessUntil,
            session.ExpiresAt, user.OrganizationId, user.Id, user.Role);
    }

    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    private static Result<TokenResponse> Unwrap(Result<TokenResponse?> result) => result.Error is { } error
        ? error : result.Value is { } value ? Result<TokenResponse>.Success(value) : Errors.InvalidCredentials;

    private sealed record SessionMatch(RefreshToken Token, RefreshSession Session);
}

public sealed class LogoutConflictException(string message) : Exception(message);
