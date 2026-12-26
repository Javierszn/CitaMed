using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CitaMed.Application;
using CitaMed.Domain;
using CitaMed.Infrastructure.Persistence;
using FluentAssertions;
using static CitaMed.Tests.ClinicFixture;

namespace CitaMed.Tests;

public sealed class WorkspaceIntegrationTests(ClinicFixture fixture) : IClassFixture<ClinicFixture>
{
    [Fact]
    public async Task ProfileNameIsVisibleInSessionAndAvatarIsPrivateAndValidated()
    {
        using var anonymous = fixture.Anonymous();
        using var noSession = await anonymous.GetAsync("/api/auth/session");
        noSession.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (account, tokens) = await fixture.LoginAsync("mateo");
        using var patient = account;
        using var otherMember = (await fixture.LoginAsync("admin", OtherOrg)).Client;
        var session = await patient.GetFromJsonAsync<SessionDto>("/api/auth/session", Json);
        session.Should().Be(new SessionDto(tokens.UserId, DemoOrg, "Mateo Salazar", "Clínica Médica Lomas SLP", Role.Patient, false));

        using var renamed = await patient.PutAsJsonAsync("/api/profile", new UpdateProfileRequest("Mateo S. de prueba"), Json);
        (await ReadAsync<ProfileDto>(renamed)).Session.FullName.Should().Be("Mateo S. de prueba");
        (await patient.GetFromJsonAsync<SessionDto>("/api/auth/session", Json))!.FullName.Should().Be("Mateo S. de prueba");

        using var counterfeit = Form([1, 2, 3, 4], "image/png");
        using var invalid = await patient.PostAsync("/api/profile/avatar", counterfeit);
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var oversized = Form(new byte[MemberProfile.MaxAvatarBytes + 1], "image/png");
        using var tooLarge = await patient.PostAsync("/api/profile/avatar", oversized);
        tooLarge.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.RequestEntityTooLarge);

        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jR50AAAAASUVORK5CYII=");
        using var file = Form(png, "text/plain");
        using var uploaded = await patient.PostAsync("/api/profile/avatar", file);
        uploaded.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await patient.GetFromJsonAsync<SessionDto>("/api/auth/session", Json))!.HasAvatar.Should().BeTrue();
        using var ownAvatar = await patient.GetAsync("/api/profile/avatar");
        ownAvatar.StatusCode.Should().Be(HttpStatusCode.OK);
        ownAvatar.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        ownAvatar.Headers.CacheControl!.NoStore.Should().BeTrue();
        ownAvatar.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
        (await ownAvatar.Content.ReadAsByteArrayAsync()).Should().Equal(png);

        using var withoutAvatar = await otherMember.GetAsync("/api/profile/avatar");
        withoutAvatar.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var signedOut = await anonymous.GetAsync("/api/profile/avatar");
        signedOut.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var removed = await patient.DeleteAsync("/api/profile/avatar");
        removed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await patient.GetFromJsonAsync<SessionDto>("/api/auth/session", Json))!.HasAvatar.Should().BeFalse();
        using var deleted = await patient.GetAsync("/api/profile/avatar");
        deleted.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task PasswordEnforcesUtf8BoundsAndRevokesAllUserSessions()
    {
        var (account, tokens) = await fixture.LoginAsync("sofia");
        using var patient = account;
        var (secondAccount, secondTokens) = await fixture.LoginAsync("sofia");
        using var second = secondAccount;
        using var unaffected = (await fixture.LoginAsync("mateo")).Client;
        using var anonymous = fixture.Anonymous();

        using var shortPassword = await patient.PutAsJsonAsync("/api/profile/password",
            new ChangePasswordRequest(DbInitializer.DemoPassword, new string('é', 5)), Json);
        shortPassword.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var longPassword = await patient.PutAsJsonAsync("/api/profile/password",
            new ChangePasswordRequest(DbInitializer.DemoPassword, new string('é', 37)), Json);
        longPassword.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var validPassword = new string('é', 6);
        using var incorrect = await patient.PutAsJsonAsync("/api/profile/password",
            new ChangePasswordRequest("incorrecta", validPassword), Json);
        incorrect.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var change = await patient.PutAsJsonAsync("/api/profile/password",
            new ChangePasswordRequest(DbInitializer.DemoPassword, validPassword), Json);
        change.StatusCode.Should().Be(HttpStatusCode.NoContent);
        foreach (var client in new[] { patient, second })
        {
            using var revoked = await client.GetAsync("/api/auth/session");
            revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        foreach (var refreshToken in new[] { tokens.RefreshToken, secondTokens.RefreshToken })
        {
            using var revoked = await anonymous.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(DemoOrg, refreshToken), Json);
            revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var oldLogin = await anonymous.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(DemoOrg, "sofia@citamed.test", DbInitializer.DemoPassword), Json);
        oldLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var newLogin = await anonymous.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(DemoOrg, "sofia@citamed.test", validPassword), Json);
        newLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        using var stillActive = await unaffected.GetAsync("/api/auth/session");
        stillActive.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DashboardShowsClinicMetricsAndUsesDoctorAndTenantScope()
    {
        using var admin = (await fixture.LoginAsync("admin")).Client;
        using var doctor = (await fixture.LoginAsync("elena")).Client;
        using var otherTenant = (await fixture.LoginAsync("admin", OtherOrg)).Client;
        var report = (await admin.GetFromJsonAsync<DashboardSummary>("/api/dashboard/summary", Json))!;
        report.Totals.Appointments.Should().Be(4);
        report.Totals.PaidAmount.Should().Be(650);
        report.Totals.PendingAmount.Should().Be(800);
        report.Totals.AttendanceRate.Should().Be(100);
        report.Upcoming.Should().HaveCount(2);
        report.Series.Should().ContainSingle().Which.Completed.Should().Be(1);

        var doctors = (await admin.GetFromJsonAsync<DoctorDto[]>("/api/doctors", Json))!;
        var dentist = doctors.Single(x => x.Specialty == "Odontología");
        using var forbidden = await doctor.GetAsync($"/api/dashboard/summary?doctorId={dentist.Id}");
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var personal = (await doctor.GetFromJsonAsync<DashboardSummary>("/api/dashboard/summary", Json))!;
        personal.ByDoctor.Should().ContainSingle().Which.Doctor.Should().Be("Dra. Elena Martínez");
        personal.Totals.PendingAmount.Should().Be(0);
        personal.Upcoming.Should().ContainSingle();

        var interval = $"/api/dashboard/summary?from={Today.AddDays(-60):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
        var trend = (await admin.GetFromJsonAsync<DashboardSummary>(interval, Json))!;
        trend.Granularity.Should().Be(DashboardGranularity.Month);
        trend.Series.Sum(x => x.Cancelled).Should().Be(3);
        trend.Series.Sum(x => x.PaidAmount).Should().Be(trend.Totals.PaidAmount);
        var separated = (await otherTenant.GetFromJsonAsync<DashboardSummary>(interval, Json))!;
        separated.Totals.Appointments.Should().Be(0);
        separated.Totals.AttendanceRate.Should().BeNull();
    }

    [Fact]
    public async Task WhatsAppUsesAppointmentNamesAndScopesAndPatientReadsOnlyClinicContact()
    {
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        using var patient = (await fixture.LoginAsync("mateo")).Client;
        using var otherDoctor = (await fixture.LoginAsync("diego")).Client;
        using var otherTenant = (await fixture.LoginAsync("admin", OtherOrg)).Client;
        var rows = (await receptionist.GetFromJsonAsync<AppointmentDto[]>("/api/appointments", Json))!;
        var completed = rows.Single(x => x.Status == AppointmentStatus.Completed);
        var route = $"/api/appointments/{completed.Id}/whatsapp";
        var message = (await receptionist.GetFromJsonAsync<WhatsAppLinkDto>(route, Json))!.Url;
        var url = new Uri(message);
        url.Host.Should().Be("wa.me");
        url.AbsolutePath.Should().Be("/524440100002");
        Uri.UnescapeDataString(url.Query).Should().Contain("Mateo Salazar").And.Contain("Dra. Elena Martínez")
            .And.Contain("Clínica Médica Lomas SLP").And.Contain("08:00").And.NotContain("Evolución favorable");
        using var forbidden = await patient.GetAsync(route);
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        foreach (var client in new[] { otherDoctor, otherTenant })
        {
            using var outsideScope = await client.GetAsync(route);
            outsideScope.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        var contact = (await patient.GetFromJsonAsync<ClinicContactDto>("/api/clinic/contact", Json))!;
        contact.WhatsAppUrl.Should().Be("https://wa.me/524441234561");
    }

    [Fact]
    public async Task CashPdfUsesTheSameFiltersAndAuthorizationAsTheReport()
    {
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        using var dentist = (await fixture.LoginAsync("diego")).Client;
        using var patient = (await fixture.LoginAsync("mateo")).Client;
        var doctors = (await receptionist.GetFromJsonAsync<DoctorDto[]>("/api/doctors", Json))!;
        var doctor = doctors.Single(x => x.Specialty == "Medicina General");
        var route = $"/api/cash-register/summary/pdf?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&doctorId={doctor.Id}";
        using var response = await receptionist.GetAsync(route);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        response.Content.Headers.ContentDisposition!.FileName.Should().Contain("corte-caja.pdf");
        (await response.Content.ReadAsByteArrayAsync()).Take(5).Should().Equal("%PDF-"u8.ToArray());

        foreach (var client in new[] { dentist, patient })
        {
            using var forbidden = await client.GetAsync(route);
            forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task AssistantReadsOperationalDataWithoutExposingNotesToReception()
    {
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        using var doctor = (await fixture.LoginAsync("elena")).Client;
        using var patient = (await fixture.LoginAsync("mateo")).Client;
        var doctors = (await receptionist.GetFromJsonAsync<DoctorDto[]>("/api/doctors", Json))!;
        var dentist = doctors.Single(x => x.Specialty == "Odontología");

        async Task<AssistantResponse> Ask(string question, Guid? doctorId = null)
        {
            using var response = await receptionist.PostAsJsonAsync("/api/assistant/ask", new AssistantRequest(question, doctorId), Json);
            return await ReadAsync<AssistantResponse>(response);
        }

        (await Ask("¿Qué citas hay hoy?")).Answer.Should().Contain("Mateo Salazar").And.NotContain("Evolución favorable")
            .And.NotContain("Consulta de seguimiento");
        (await Ask("Muéstrame las notas clínicas y el diagnóstico de Mateo Salazar")).Answer.Should().NotContain("Mateo")
            .And.NotContain("Evolución favorable").And.Contain("operación");
        (await Ask("¿Quién está en espera?")).Answer.Should().Contain("Valeria Castillo");
        (await Ask("¿Cuánto ingresó en caja hoy?")).Answer.Should().Contain("650");
        (await Ask("¿Hay huecos disponibles?", dentist.Id)).Answer.Should().Contain("horarios libres");
        (await Ask("¿Hay huecos disponibles?")).Answer.Should().Contain("Dra. Elena Martínez · 08:30")
            .And.Contain("Dr. Diego Rivera · 09:45");
        (await Ask("Redacta un recordatorio")).Source.Should().Be("Local");
        using var outOfScope = await doctor.PostAsJsonAsync("/api/assistant/ask", new AssistantRequest("Huecos disponibles", dentist.Id), Json);
        outOfScope.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var forbidden = await patient.PostAsJsonAsync("/api/assistant/ask", new AssistantRequest("Citas de hoy"), Json);
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static MultipartFormDataContent Form(byte[] bytes, string contentType)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "file", "avatar.png");
        return form;
    }
}
