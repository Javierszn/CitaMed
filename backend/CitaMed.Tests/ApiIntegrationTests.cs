using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CitaMed.Application;
using CitaMed.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using static CitaMed.Tests.ClinicFixture;

namespace CitaMed.Tests;

public sealed class ApiIntegrationTests(ClinicFixture fixture) : IClassFixture<ClinicFixture>
{
    [Fact]
    public async Task TenantFiltersProtectListsIdsBookingAndCash()
    {
        using var first = (await fixture.LoginAsync("admin")).Client;
        using var second = (await fixture.LoginAsync("admin", OtherOrg)).Client;

        var appointments = await first.GetFromJsonAsync<AppointmentDto[]>("/api/appointments", Json);
        appointments.Should().HaveCountGreaterThanOrEqualTo(4);
        (await second.GetFromJsonAsync<AppointmentDto[]>("/api/appointments", Json)).Should().BeEmpty();
        second.DefaultRequestHeaders.Add("X-Organization-Id", DemoOrg.ToString("D"));
        using var wrongAppointment = await second.GetAsync($"/api/appointments/{appointments![0].Id}");
        wrongAppointment.StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var crossBooking = await second.PostAsJsonAsync("/api/appointments",
            new BookAppointmentRequest(appointments[0].DoctorId, appointments[0].PatientId, Today,
                new TimeOnly(16, 0), new TimeOnly(16, 30), null), Json);
        crossBooking.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await second.GetFromJsonAsync<CashSummary>("/api/cash-register/summary", Json))!.Total.Should().Be(0);
        (await second.GetFromJsonAsync<OrganizationDto>("/api/organization", Json))!.Id.Should().Be(OtherOrg);
    }

    [Fact]
    public async Task RepeatedSameStartReturnsConflictAndCancellationReleasesSlot()
    {
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        var booking = await BookingAsync(receptionist, Today.AddDays(1), 10, 0, 30);
        using var first = await receptionist.PostAsJsonAsync("/api/appointments", booking, Json);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var appointment = await ReadAsync<AppointmentDto>(first);
        appointment.RowVersion.Should().NotBeEmpty();
        using var second = await receptionist.PostAsJsonAsync("/api/appointments", booking, Json);
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        second.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        using var cancellation = await receptionist.PostAsJsonAsync($"/api/appointments/{appointment.Id}/cancel",
            new CancelAppointmentRequest("Reagendó"), Json);
        var cancelled = await ReadAsync<AppointmentDto>(cancellation);
        cancelled.RowVersion.Should().NotEqual(appointment.RowVersion);

        using var replacement = await receptionist.PostAsJsonAsync("/api/appointments", booking, Json);
        replacement.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task ConcurrentOverlapWithDifferentStartsReturnsConflictAndRescheduleChecksRanges()
    {
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        using var otherReceptionist = (await fixture.LoginAsync("recepcion")).Client;
        var booking = await BookingAsync(receptionist, Today.AddDays(2), 10, 0, 45);
        var intersecting = booking with { StartTime = new TimeOnly(10, 30), EndTime = new TimeOnly(11, 0) };
        var responses = await Task.WhenAll(
            receptionist.PostAsJsonAsync("/api/appointments", booking, Json),
            otherReceptionist.PostAsJsonAsync("/api/appointments", intersecting, Json));
        using var first = responses[0];
        using var second = responses[1];
        responses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);

        using var separate = await receptionist.PostAsJsonAsync("/api/appointments",
            booking with { StartTime = new TimeOnly(12, 0), EndTime = new TimeOnly(12, 30) }, Json);
        var appointment = await ReadAsync<AppointmentDto>(separate);
        using var update = await receptionist.PutAsJsonAsync($"/api/appointments/{appointment.Id}/reschedule",
            new RescheduleAppointmentRequest(booking.AppointmentDate, new TimeOnly(10, 35), new TimeOnly(11, 5)), Json);
        update.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var slots = await receptionist.GetFromJsonAsync<SlotDto[]>(
            $"/api/appointments/slots?doctorId={booking.DoctorId}&date={booking.AppointmentDate:yyyy-MM-dd}", Json);
        slots.Should().Contain(x => x.StartTime == new TimeOnly(10, 30) && !x.IsAvailable);
    }

    [Fact]
    public async Task PatientCanBookAnOfferedSlotForTheirAccount()
    {
        using var patient = (await fixture.LoginAsync("sofia")).Client;
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        var date = Today.AddDays(3);
        var request = await BookingAsync(receptionist, date, 10, 0, 30);
        var others = await receptionist.GetFromJsonAsync<PatientDto[]>("/api/patients", Json);
        using var wrongPatient = await patient.PostAsJsonAsync("/api/appointments",
            request with { PatientId = others!.Single(x => x.FullName == "Mateo Salazar").Id }, Json);
        wrongPatient.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var offGrid = await patient.PostAsJsonAsync("/api/appointments",
            request with { PatientId = null, StartTime = new TimeOnly(10, 5), EndTime = new TimeOnly(10, 35) }, Json);
        offGrid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var correct = await patient.PostAsJsonAsync("/api/appointments", request with { PatientId = null }, Json);
        correct.StatusCode.Should().Be(HttpStatusCode.Created);
        var appointment = await ReadAsync<AppointmentDto>(correct);
        appointment.PatientId.Should().Be(request.PatientId!.Value);
        var personalAgenda = await patient.GetFromJsonAsync<AppointmentDto[]>(
            $"/api/appointments?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}", Json);
        personalAgenda.Should().ContainSingle(x => x.Id == appointment.Id);
    }

    [Fact]
    public async Task ConsultationNotesArePrivateAndPortalOnlySeesOwnDocuments()
    {
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        using var admin = (await fixture.LoginAsync("admin")).Client;
        using var assignedDoctor = (await fixture.LoginAsync("elena")).Client;
        using var wrongDoctor = (await fixture.LoginAsync("diego")).Client;
        using var patient = (await fixture.LoginAsync("mateo")).Client;
        using var wrongPatient = (await fixture.LoginAsync("sofia")).Client;

        var appointments = await receptionist.GetFromJsonAsync<AppointmentDto[]>("/api/appointments", Json);
        var existing = appointments!.Single(x => x.Status == AppointmentStatus.Completed && x.StartTime == new TimeOnly(8, 0));
        foreach (var client in new[] { receptionist, admin, patient })
        {
            using var response = await client.GetAsync($"/api/consultations/{existing.Id}");
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await response.Content.ReadAsStringAsync()).Should().NotContain("Evolución favorable");
        }

        (await assignedDoctor.GetFromJsonAsync<ConsultationDto>($"/api/consultations/{existing.Id}", Json))!
            .ClinicalNotes.Should().Contain("Evolución favorable");
        using var wrongDoctorResult = await wrongDoctor.GetAsync($"/api/consultations/{existing.Id}");
        wrongDoctorResult.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var receptionistPdf = await receptionist.GetAsync($"/api/consultations/{existing.Id}/prescription-pdf");
        receptionistPdf.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var wrongPdf = await wrongPatient.GetAsync($"/api/consultations/{existing.Id}/prescription-pdf");
        wrongPdf.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await AssertPdfAsync(patient, $"/api/consultations/{existing.Id}/prescription-pdf");

        var patientCharges = await patient.GetFromJsonAsync<ChargeDto[]>($"/api/charges?appointmentId={existing.Id}", Json);
        var charge = patientCharges!.Single();
        await AssertPdfAsync(patient, $"/api/charges/{charge.Id}/receipt-pdf");
        using var wrongReceipt = await wrongPatient.GetAsync($"/api/charges/{charge.Id}/receipt-pdf");
        wrongReceipt.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CheckInConsultationPdfPaymentReportAndAuditWorkTogether()
    {
        using var receptionist = (await fixture.LoginAsync("recepcion")).Client;
        using var doctor = (await fixture.LoginAsync("elena")).Client;
        using var admin = (await fixture.LoginAsync("admin")).Client;

        var request = await BookingAsync(receptionist, Today, 16, 0, 30);
        using var booked = await receptionist.PostAsJsonAsync("/api/appointments", request, Json);
        var appointment = await ReadAsync<AppointmentDto>(booked);
        var url = $"/api/appointments/{appointment.Id}";
        var consultationUrl = $"/api/consultations/{appointment.Id}";
        var clinical = new SaveConsultationRequest(new VitalSigns(68.5m, 167m, "119/78", 36.4m), "Revisión",
            "DETALLE_CLINICO_RESERVADO", "DIAGNOSTICO_RESERVADO",
            [new MedicationOrder("Medicamento prueba", "Una dosis", "Una vez", "Un día", null)]);

        using var earlyConsultation = await doctor.PutAsJsonAsync(consultationUrl, clinical, Json);
        earlyConsultation.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var checkIn = await receptionist.PostAsync($"{url}/check-in", null);
        (await ReadAsync<AppointmentDto>(checkIn)).Status.Should().Be(AppointmentStatus.WaitingRoom);

        using var start = await doctor.PostAsync($"{url}/start-consultation", null);
        (await ReadAsync<AppointmentDto>(start)).Status.Should().Be(AppointmentStatus.InConsultation);
        using var saved = await doctor.PutAsJsonAsync(consultationUrl, clinical, Json);
        var record = await ReadAsync<ConsultationDto>(saved);
        record.Prescription.Should().ContainSingle();
        await AssertPdfAsync(doctor, $"{consultationUrl}/prescription-pdf");

        using var complete = await doctor.PostAsync($"{url}/complete", null);
        (await ReadAsync<AppointmentDto>(complete)).Status.Should().Be(AppointmentStatus.Completed);
        using var edit = await doctor.PutAsJsonAsync(consultationUrl, clinical with { Diagnosis = "DIAGNOSTICO_ACTUALIZADO" }, Json);
        (await ReadAsync<ConsultationDto>(edit)).Id.Should().Be(record.Id);

        using var createCharge = await receptionist.PostAsJsonAsync("/api/charges", new CreateChargeRequest(
            appointment.Id, null, null, null, "Consulta de prueba", 321.55m, null, null), Json);
        var charge = await ReadAsync<ChargeDto>(createCharge);
        charge.Status.Should().Be(PaymentStatus.Pending);
        using var paid = await receptionist.PostAsJsonAsync($"/api/charges/{charge.Id}/pay",
            new PayChargeRequest(PaymentMethod.Transfer, "SPEI-PRUEBA"), Json);
        var paidCharge = await ReadAsync<ChargeDto>(paid);
        paidCharge.Status.Should().Be(PaymentStatus.Paid);
        using var duplicatePayment = await receptionist.PostAsJsonAsync($"/api/charges/{charge.Id}/pay",
            new PayChargeRequest(PaymentMethod.Transfer, "SPEI-PRUEBA"), Json);
        duplicatePayment.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await AssertPdfAsync(receptionist, $"/api/charges/{charge.Id}/receipt-pdf");

        var filter = $"from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
        var summary = await receptionist.GetFromJsonAsync<CashSummary>($"/api/cash-register/summary?{filter}", Json);
        summary!.Currency.Should().Be("MXN");
        summary.ByMethod.Should().ContainSingle(x => x.Method == PaymentMethod.Transfer && x.Amount == 321.55m);
        summary.Entries.Should().Contain(x => x.Id == charge.Id);

        var csv = await receptionist.GetByteArrayAsync($"/api/cash-register/summary/csv?{filter}");
        csv.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        Encoding.UTF8.GetString(csv).Should().Contain("Transferencia").And.Contain("321.55");
        var xlsx = await receptionist.GetByteArrayAsync($"/api/cash-register/summary/xlsx?{filter}");
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(xlsx));
        workbook.Worksheet("Pagos").CellsUsed().Any(x => x.Value.ToString() == charge.Id.ToString("D")).Should().BeTrue();

        var audit = await admin.GetFromJsonAsync<AuditDto[]>("/api/audit-logs", Json);
        audit.Should().Contain(x => x.EntityId == appointment.Id && x.CurrentStatus == "WaitingRoom");
        audit.Should().Contain(x => x.EntityId == record.Id && x.ChangedFields.Contains("Diagnosis"));
        audit.Should().Contain(x => x.EntityId == charge.Id && x.CurrentStatus == "Paid");
        JsonSerializer.Serialize(audit).Should().NotContain("DETALLE_CLINICO_RESERVADO").And.NotContain("DIAGNOSTICO_ACTUALIZADO");
    }

    [Fact]
    public async Task CheckInBroadcastsThroughWebSocketOnlyToTheSameOrganization()
    {
        var (receptionist, tokens) = await fixture.LoginAsync("recepcion");
        using var client = receptionist;
        var (outsiderClient, outsiderTokens) = await fixture.LoginAsync("admin", OtherOrg);
        using var outsider = outsiderClient;
        using var patient = (await fixture.LoginAsync("sofia")).Client;
        using var forbidden = await patient.PostAsync("/hubs/waiting-room/negotiate?negotiateVersion=1", null);
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var request = await BookingAsync(client, Today, 16, 30, 30);
        using var booked = await client.PostAsJsonAsync("/api/appointments", request with { Reason = "MOTIVO_RESERVADO" }, Json);
        var appointment = await ReadAsync<AppointmentDto>(booked);
        await using var hub = Connect(tokens.AccessToken);
        await using var otherHub = Connect(outsiderTokens.AccessToken);
        var eventReceived = new TaskCompletionSource<WaitingRoomSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var outsideEvent = new TaskCompletionSource<WaitingRoomSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = hub.On<WaitingRoomSnapshot>("WaitingRoomUpdated", snapshot =>
        {
            if (snapshot.Entries.Any(x => x.AppointmentId == appointment.Id && x.Status == AppointmentStatus.WaitingRoom))
                eventReceived.TrySetResult(snapshot);
        });
        using var outsideListener = otherHub.On<WaitingRoomSnapshot>("WaitingRoomUpdated", snapshot => outsideEvent.TrySetResult(snapshot));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await hub.StartAsync(timeout.Token);
        await otherHub.StartAsync(timeout.Token);

        using var checkIn = await client.PostAsync($"/api/appointments/{appointment.Id}/check-in", null, timeout.Token);
        checkIn.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await eventReceived.Task.WaitAsync(timeout.Token);
        result.Date.Should().Be(Today);
        result.Entries.Should().Contain(x => x.AppointmentId == appointment.Id && x.Turn > 0 && x.Patient.Length > 0 &&
            x.Doctor.Length > 0 && x.StartTime == request.StartTime && x.Status == AppointmentStatus.WaitingRoom);
        JsonSerializer.Serialize(result).Should().NotContain("MOTIVO_RESERVADO");
        (await Task.WhenAny(outsideEvent.Task, Task.Delay(300, timeout.Token))).Should().NotBeSameAs(outsideEvent.Task);
    }

    [Fact]
    public async Task RefreshRotationReuseAndLogoutRevokeTheFamily()
    {
        var (authenticated, original) = await fixture.LoginAsync("admin");
        using var client = authenticated;
        using var anonymous = fixture.Anonymous();
        var firstToken = new RefreshRequest(DemoOrg, original.RefreshToken);
        using var refresh = await client.PostAsJsonAsync("/api/auth/refresh", firstToken, Json);
        var rotated = await ReadAsync<TokenResponse>(refresh);
        rotated.RefreshToken.Should().NotBe(original.RefreshToken);
        using var reuse = await anonymous.PostAsJsonAsync("/api/auth/refresh", firstToken, Json);
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated.AccessToken);
        using var revoked = await client.GetAsync("/api/organization");
        revoked.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var deadRefresh = await anonymous.PostAsJsonAsync("/api/auth/refresh",
            new RefreshRequest(DemoOrg, rotated.RefreshToken), Json);
        deadRefresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (freshClient, freshTokens) = await fixture.LoginAsync("admin");
        using var activeClient = freshClient;
        using var logout = await activeClient.PostAsJsonAsync("/api/auth/logout", new RefreshRequest(DemoOrg, freshTokens.RefreshToken), Json);
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var afterLogout = await activeClient.GetAsync("/api/organization");
        afterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task HealthAndReadyEndpointsAreAnonymous()
    {
        using var client = fixture.Anonymous();
        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
        ready.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private HubConnection Connect(string token) => new HubConnectionBuilder()
        .WithUrl("http://localhost/hubs/waiting-room", options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            options.SkipNegotiation = true;
            options.WebSocketFactory = async (context, ct) =>
            {
                var uri = new UriBuilder(context.Uri) { Query = $"access_token={Uri.EscapeDataString(token)}" };
                return await fixture.Server.CreateWebSocketClient().ConnectAsync(uri.Uri, ct);
            };
        })
        .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()))
        .Build();

    private static async Task<BookAppointmentRequest> BookingAsync(HttpClient client, DateOnly date, int hour, int minute, int duration)
    {
        var doctors = await client.GetFromJsonAsync<DoctorDto[]>("/api/doctors", Json);
        var patients = await client.GetFromJsonAsync<PatientDto[]>("/api/patients", Json);
        var doctor = doctors!.Single(x => x.Specialty == "Medicina General");
        var patient = patients!.Single(x => x.FullName == "Sofía Mendoza");
        var start = new TimeOnly(hour, minute);
        return new BookAppointmentRequest(doctor.Id, patient.Id, date, start, start.AddMinutes(duration), "Prueba de agenda");
    }

    private static async Task AssertPdfAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(bytes.AsSpan(0, 5)).Should().Be("%PDF-");
    }
}
