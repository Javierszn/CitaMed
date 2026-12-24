using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using CitaMed.Application;
using CitaMed.Domain;
using CitaMed.Infrastructure.Persistence;
using CitaMed.Infrastructure.Security;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace CitaMed.Api;

internal static class Policies
{
    public const string Member = "Member";
    public const string Staff = "Staff";
    public const string Cashier = "Cashier";
    public const string Admin = "Admin";
    public const string Doctor = "Doctor";
    public const string Prescriptions = "Prescriptions";
}

public sealed class CurrentUserService(IHttpContextAccessor accessor) : ICurrentUserService
{
    private SessionIdentity? Identity => ReadSession(accessor.HttpContext?.User);
    public Guid OrganizationId => Identity?.OrganizationId ?? Guid.Empty;
    public Guid? UserId => Identity?.UserId;
    public Role? Role => Identity?.Role;

    internal static SessionIdentity? ReadSession(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(principal.FindFirstValue(IdentityClaims.Organization), out var org) || org == Guid.Empty ||
            !Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var user) || user == Guid.Empty ||
            !Guid.TryParse(principal.FindFirstValue(IdentityClaims.Session), out var session) || session == Guid.Empty ||
            !Enum.TryParse<Role>(principal.FindFirstValue(IdentityClaims.Role), out var role) || !Enum.IsDefined(role))
            return null;

        return new SessionIdentity(org, user, session, role);
    }

    internal sealed record SessionIdentity(Guid OrganizationId, Guid UserId, Guid SessionId, Role Role);
}

[Authorize(Policy = Policies.Staff)]
public sealed class WaitingRoomHub : Hub
{
    public const string Path = "/hubs/waiting-room";
    internal static string Group(Guid id) => $"org:{id:D}";

    public override async Task OnConnectedAsync()
    {
        var identity = CurrentUserService.ReadSession(Context.User);
        if (identity is null)
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(identity.OrganizationId), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }
}

public sealed class SignalRWaitingRoomNotifier(IHubContext<WaitingRoomHub> hub) : IWaitingRoomNotifier
{
    public Task PublishAsync(Guid organizationId, WaitingRoomSnapshot snapshot, CancellationToken ct) =>
        hub.Clients.Group(WaitingRoomHub.Group(organizationId)).SendAsync("WaitingRoomUpdated", snapshot, ct);
}

public sealed class NotificationService(IWaitingRoomNotifier notifier, ILogger<NotificationService> logger)
    : INotificationService
{
    public async Task WaitingRoomChangedAsync(Guid organizationId, Func<CancellationToken, Task<WaitingRoomSnapshot>> load)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await notifier.PublishAsync(organizationId, await load(timeout.Token), timeout.Token);
        }
        catch (Exception exception)
        {
            logger.LogWarning("Falló la emisión de sala de espera para la clínica {OrganizationId}. Tipo {ExceptionType}.",
                organizationId, exception.GetType().Name);
        }
    }
}

public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (context.Response.HasStarted)
            return false;

        if (exception is LogoutConflictException conflict)
        {
            await Results.Problem(statusCode: 409, title: "Conflicto", detail: conflict.Message).ExecuteAsync(context);
            return true;
        }

        if (exception is BadHttpRequestException badRequest)
        {
            await Results.Problem(statusCode: badRequest.StatusCode, title: "Solicitud inválida").ExecuteAsync(context);
            return true;
        }

        logger.LogError("Error no controlado {ExceptionType}. TraceId {TraceId}.", exception.GetType().Name, context.TraceIdentifier);
        await Results.Problem(statusCode: 500, title: "Error interno del servidor").ExecuteAsync(context);
        return true;
    }
}

public sealed class DatabaseReadiness(IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClinicDbContext>();
        await db.Set<Organization>().AnyAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}

public sealed class BearerOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (!metadata.OfType<IAuthorizeData>().Any() || metadata.OfType<IAllowAnonymous>().Any())
            return;

        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            }] = []
        });
    }
}

internal static class EndpointResults
{
    public static RouteHandlerBuilder Validate<T>(this RouteHandlerBuilder builder) where T : class =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var validator = context.HttpContext.RequestServices.GetRequiredService<IValidator<T>>();
            var value = context.Arguments.OfType<T>().Single();
            var validated = await validator.ValidateAsync(value, context.HttpContext.RequestAborted);
            return validated.IsValid ? await next(context) : Results.ValidationProblem(validated.ToDictionary());
        }).ProducesValidationProblem();

    public static IResult Reply<T>(Result<T> result, Func<T, IResult>? success = null)
    {
        if (result.Error is not { } error)
            return success is null ? Results.Ok(result.Value) : success(result.Value!);

        var (status, title) = error.Kind switch
        {
            ErrorKind.Validation => (400, "Solicitud inválida"),
            ErrorKind.Unauthorized => (401, "Sesión no válida"),
            ErrorKind.Forbidden => (403, "Acceso denegado"),
            ErrorKind.NotFound => (404, "Recurso no encontrado"),
            ErrorKind.Conflict => (409, "Conflicto"),
            _ => (500, "Error interno del servidor")
        };
        return Results.Problem(statusCode: status, title: title, detail: error.Message);
    }
}
