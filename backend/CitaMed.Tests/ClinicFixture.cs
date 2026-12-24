using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CitaMed.Application;
using CitaMed.Domain;
using CitaMed.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CitaMed.Tests;

public sealed class ClinicFixture : IAsyncLifetime
{
    public static readonly DateOnly Today = new(2026, 7, 4);
    public static readonly Guid DemoOrg = DbInitializer.DemoOrganizationId;
    public static readonly Guid OtherOrg = Guid.Parse("364e0dec-7899-48cc-a83c-3f8c9681881a");
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly ClinicFactory factory = new();
    public TestServer Server => factory.Server;

    public async Task InitializeAsync()
    {
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ClinicDbContext>();
            if (db.Database.IsSqlServer())
                await db.Database.MigrateAsync();
            else
                await db.Database.EnsureCreatedAsync();
            var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
            await initializer.SeedDemoAsync();
            await initializer.SeedDemoAsync();
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
            await initializer.ProvisionAsync(OtherOrg, new OrganizationRequest("Clínica de prueba", "Av. de prueba", "4441000000", null),
                new CreateUserRequest("admin@citamed.test", DbInitializer.DemoPassword, "Administradora alternativa", Role.Admin),
                CancellationToken.None);
        }
    }

    public async Task DisposeAsync()
    {
        try
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ClinicDbContext>();
            await db.Database.EnsureDeletedAsync();
        }
        finally
        {
            await factory.DisposeAsync();
            factory.DeleteTestAvatars();
        }
    }

    public HttpClient Anonymous() => factory.CreateClient();

    public async Task<(HttpClient Client, TokenResponse Tokens)> LoginAsync(string username, Guid? organization = null)
    {
        var client = Anonymous();
        using var response = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(organization ?? DemoOrg, $"{username}@citamed.test", DbInitializer.DemoPassword), Json);
        var tokens = await ReadAsync<TokenResponse>(response);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return (client, tokens);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private sealed class ClinicFactory : WebApplicationFactory<Program>
    {
        private readonly string sqliteFile = Path.Combine(Path.GetTempPath(), $"citamed-{Guid.NewGuid():N}.sqlite");
        private readonly string avatarRoot = Path.Combine(Path.GetTempPath(), $"citamed-avatars-{Guid.NewGuid():N}");
        private readonly string? sqlServer = TestSqlServer();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Passwords:WorkFactor", "4");
            builder.UseSetting("Files:AvatarRoot", avatarRoot);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ClinicClock>();
                services.AddSingleton(new ClinicClock(new BusinessTime()));
                services.RemoveAll<DbContextOptions<ClinicDbContext>>();
                services.RemoveAll<ClinicDbContext>();
                services.AddDbContext<ClinicDbContext>((provider, options) =>
                {
                    options.AddInterceptors(provider.GetRequiredService<AuditInterceptor>());
                    if (sqlServer is not null)
                        options.UseSqlServer(sqlServer);
                    else
                        options.UseSqlite(new SqliteConnectionStringBuilder
                        {
                            DataSource = sqliteFile, ForeignKeys = true, Pooling = false, DefaultTimeout = 10
                        }.ConnectionString);
                });
            });
        }

        public void DeleteTestAvatars()
        {
            if (Directory.Exists(avatarRoot))
                Directory.Delete(avatarRoot, recursive: true);
        }

        private static string? TestSqlServer()
        {
            var connection = Environment.GetEnvironmentVariable("CITAMED_TEST_SQLSERVER");
            if (string.IsNullOrWhiteSpace(connection))
                return null;

            return new SqlConnectionStringBuilder(connection)
            {
                InitialCatalog = $"CitaMedTests_{Guid.NewGuid():N}",
                ConnectTimeout = 10,
                ConnectRetryCount = 0
            }.ConnectionString;
        }
    }

    private sealed class BusinessTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 7, 4, 6, 10, 0, TimeSpan.Zero);
    }
}
