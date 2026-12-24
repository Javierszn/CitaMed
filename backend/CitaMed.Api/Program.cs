using System.Threading.RateLimiting;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using CitaMed.Api;
using CitaMed.Application;
using CitaMed.Domain;
using CitaMed.Infrastructure.Assistant;
using CitaMed.Infrastructure.Documents;
using CitaMed.Infrastructure.Persistence;
using CitaMed.Infrastructure.Security;
using CitaMed.Infrastructure.Storage;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using QuestPDF.Infrastructure;
using Serilog;

var provision = args is ["--provision-tenant"];
var builder = WebApplication.CreateBuilder(provision ? [] : args);
var development = builder.Environment.IsDevelopment();
var testing = builder.Environment.IsEnvironment("Testing");

builder.Host.UseSerilog((context, services, logger) => logger.ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services).Enrich.FromLogContext().WriteTo.Console());
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

var connection = builder.Configuration.GetConnectionString("SqlServer");
if (string.IsNullOrWhiteSpace(connection) && !testing)
    throw new InvalidOperationException("Configura ConnectionStrings:SqlServer.");

var jwt = builder.Configuration.GetSection("Jwt").Get<JwtSettings>() ?? new JwtSettings();
if (string.IsNullOrEmpty(jwt.SigningKey) && (development || testing))
    jwt.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
if (jwt.SigningKey is null || Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32 ||
    string.IsNullOrWhiteSpace(jwt.Issuer) || string.IsNullOrWhiteSpace(jwt.Audience) ||
    jwt.AccessTokenMinutes is < 1 or > 60 || jwt.RefreshTokenDays is < 1 or > 90)
    throw new InvalidOperationException("Configura Jwt con una clave de al menos 32 bytes y duraciones válidas.");

var license = builder.Configuration["Pdf:License"] ?? (development || testing ? "Community" : "");
if (!Enum.TryParse<LicenseType>(license, ignoreCase: true, out var licenseType) || !Enum.IsDefined(licenseType))
    throw new InvalidOperationException("Configura Pdf:License con la licencia QuestPDF aplicable.");
QuestPDF.Settings.License = licenseType;

builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ClinicClock>();
builder.Services.AddOptions<PasswordSettings>().BindConfiguration("Passwords")
    .Validate(x => x.WorkFactor >= (testing ? 4 : 10) && x.WorkFactor <= 16).ValidateOnStart();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<AuditInterceptor>();
builder.Services.AddDbContext<ClinicDbContext>((services, options) => options
    .UseSqlServer(connection ?? "Server=localhost;Database=CitaMedTests;Integrated Security=true")
    .AddInterceptors(services.GetRequiredService<AuditInterceptor>()));
builder.Services.AddScoped<IClinicData>(services => services.GetRequiredService<ClinicDbContext>());
builder.Services.AddScoped<DbInitializer>();
builder.Services.AddSingleton<IPasswordHasher, PasswordHasher>();
builder.Services.AddScoped<IAuthenticationService, AuthenticationService>();
builder.Services.AddSingleton<IPdfDocumentService, PdfDocumentService>();
builder.Services.AddSingleton<ICashExportService, CashExportService>();
builder.Services.AddSingleton<IWaitingRoomNotifier, SignalRWaitingRoomNotifier>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<UserScope>();
builder.Services.AddScoped<Agenda>();
builder.Services.AddScoped<Consultations>();
builder.Services.AddScoped<CashRegister>();
builder.Services.AddScoped<ClinicManagement>();
builder.Services.AddScoped<MemberProfile>();
builder.Services.AddScoped<ClinicMessaging>();
builder.Services.AddScoped<ClinicDashboard>();
builder.Services.AddScoped<ClinicAssistant>();
builder.Services.AddHttpClient<IReminderComposer, ReminderComposer>(client => client.Timeout = TimeSpan.FromSeconds(5));
var contentRoot = builder.Environment.ContentRootPath;
var avatarRoot = Path.GetFullPath(builder.Configuration["Files:AvatarRoot"] ?? "App_Data/avatars", contentRoot);
var webRoot = Path.GetFullPath(builder.Environment.WebRootPath ?? Path.Combine(contentRoot, "wwwroot"));
var fromWebRoot = Path.GetRelativePath(webRoot, avatarRoot);
if (!Path.IsPathRooted(fromWebRoot) && fromWebRoot != ".." && !fromWebRoot.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
    throw new InvalidOperationException("Files:AvatarRoot debe estar fuera de wwwroot.");
builder.Services.AddSingleton<IFileStorageService>(services => new PrivateFileStorage(avatarRoot,
    services.GetRequiredService<ILogger<PrivateFileStorage>>()));

ValidatorOptions.Global.LanguageManager.Culture = System.Globalization.CultureInfo.GetCultureInfo("es");
foreach (var validator in typeof(LoginValidator).Assembly.GetTypes().Where(type => !type.IsAbstract && !type.IsInterface))
    foreach (var contract in validator.GetInterfaces().Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IValidator<>)))
        builder.Services.AddScoped(contract, validator);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwt.Issuer,
        ValidateAudience = true,
        ValidAudience = jwt.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = jwt.CreateKey(),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(10),
        RoleClaimType = IdentityClaims.Role
    };
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null)
            {
                context.NoResult();
                return Task.CompletedTask;
            }

            if (context.HttpContext.Request.Path == WaitingRoomHub.Path &&
                context.Request.Query.TryGetValue("access_token", out var token) && token.Count == 1)
                context.Token = token[0];
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var identity = CurrentUserService.ReadSession(context.Principal);
            if (identity is null || !await context.HttpContext.RequestServices.GetRequiredService<IAuthenticationService>()
                .IsSessionActiveAsync(identity.OrganizationId, identity.UserId, identity.SessionId, identity.Role,
                    context.HttpContext.RequestAborted))
                context.Fail("Sesión no válida.");
        }
    };
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Member, policy => policy.RequireAuthenticatedUser()
        .RequireRole(nameof(Role.Admin), nameof(Role.Doctor), nameof(Role.Receptionist), nameof(Role.Patient)))
    .AddPolicy(Policies.Staff, policy => policy.RequireRole(nameof(Role.Admin), nameof(Role.Doctor), nameof(Role.Receptionist)))
    .AddPolicy(Policies.Cashier, policy => policy.RequireRole(nameof(Role.Admin), nameof(Role.Receptionist)))
    .AddPolicy(Policies.Admin, policy => policy.RequireRole(nameof(Role.Admin)))
    .AddPolicy(Policies.Doctor, policy => policy.RequireRole(nameof(Role.Doctor)))
    .AddPolicy(Policies.Prescriptions, policy => policy.RequireRole(nameof(Role.Doctor), nameof(Role.Patient)));

var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddHealthChecks().AddCheck<DatabaseReadiness>("database", tags: ["ready"]);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, ct) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString();
        return new ValueTask(Results.Problem(statusCode: 429, title: "Demasiadas solicitudes.").ExecuteAsync(context.HttpContext));
    };
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        if (!context.Request.Path.StartsWithSegments("/api") && !context.Request.Path.StartsWithSegments("/hubs"))
            return RateLimitPartition.GetNoLimiter("other");
        var identity = CurrentUserService.ReadSession(context.User);
        var key = identity is null ? ClientAddress(context) : $"{identity.OrganizationId:D}/{identity.UserId:D}";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        });
    });
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(ClientAddress(context),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "CitaMed API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
    });
    options.OperationFilter<BearerOperationFilter>();
});

var app = builder.Build();
if (provision || (builder.Configuration.GetValue<bool?>("Database:MigrateOnStartup") ?? development) ||
    (development && builder.Configuration.GetValue("Database:SeedDemo", true)))
{
    await using var scope = app.Services.CreateAsyncScope();
    var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
    if (builder.Configuration.GetValue<bool?>("Database:MigrateOnStartup") ?? development)
        await initializer.MigrateAsync();

    if (provision)
    {
        string Value(string key) => builder.Configuration[$"Provision:{key}"] ??
            throw new InvalidOperationException($"Configura Provision:{key}.");
        if (!Guid.TryParse(Value("OrganizationId"), out var organizationId) || organizationId == Guid.Empty)
            throw new InvalidOperationException("Provision:OrganizationId debe ser un UUID válido.");

        await initializer.ProvisionAsync(organizationId,
            new OrganizationRequest(Value("Name"), Value("ClinicAddress"), Value("Phone"), builder.Configuration["Provision:WhatsAppPhone"]),
            new CreateUserRequest(Value("AdminEmail"), Value("AdminPassword"), Value("AdminName"), Role.Admin),
            CancellationToken.None);
        Console.WriteLine($"Clínica creada. OrganizationId = {organizationId:D}");
        return;
    }

    if (development && builder.Configuration.GetValue("Database:SeedDemo", true))
        await initializer.SeedDemoAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();
if (development)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs"))
        context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = x => x.Tags.Contains("ready") }).AllowAnonymous();
app.MapHub<WaitingRoomHub>(WaitingRoomHub.Path, options => options.CloseOnAuthenticationExpiration = true);
app.MapCitaMed();
app.Run();

static string ClientAddress(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

public partial class Program;
