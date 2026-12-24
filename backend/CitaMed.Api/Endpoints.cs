using CitaMed.Application;
using Microsoft.AspNetCore.RateLimiting;
using static CitaMed.Api.EndpointResults;

namespace CitaMed.Api;

internal static class Endpoints
{
    public static void MapCitaMed(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        MapAuth(api);
        MapManagement(api);
        MapAgenda(api);
        MapConsultations(api);
        MapCash(api);
        api.MapWorkspaceFeatures();
    }

    private static void MapAuth(RouteGroupBuilder api)
    {
        var routes = api.MapGroup("/auth").WithTags("Autenticación").AllowAnonymous().RequireRateLimiting("auth");
        routes.MapPost("/login", async (LoginRequest body, IAuthenticationService auth, CancellationToken ct) =>
            Reply(await auth.LoginAsync(body, ct))).Validate<LoginRequest>().Produces<TokenResponse>().ProducesProblem(401);
        routes.MapPost("/refresh", async (RefreshRequest body, IAuthenticationService auth, CancellationToken ct) =>
            Reply(await auth.RefreshAsync(body, ct))).Validate<RefreshRequest>().Produces<TokenResponse>().ProducesProblem(401);
        routes.MapPost("/logout", async (RefreshRequest body, IAuthenticationService auth, CancellationToken ct) =>
        {
            await auth.LogoutAsync(body, ct);
            return Results.NoContent();
        }).Validate<RefreshRequest>().Produces(204);
    }

    private static void MapManagement(RouteGroupBuilder api)
    {
        var org = api.MapGroup("/organization").WithTags("Clínica").RequireAuthorization(Policies.Admin);
        org.MapGet("", async (ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.OrganizationAsync(ct))).Produces<OrganizationDto>();
        org.MapPut("", async (OrganizationRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.UpdateOrganizationAsync(body, ct))).Validate<OrganizationRequest>().Produces<OrganizationDto>();

        var users = api.MapGroup("/users").WithTags("Usuarios").RequireAuthorization(Policies.Admin);
        users.MapGet("", async (int? page, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.UsersAsync(page ?? 1, ct))).Produces<UserDto[]>();
        users.MapPost("", async (CreateUserRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.CreateUserAsync(body, ct), dto => Results.Json(dto, statusCode: 201)))
            .Validate<CreateUserRequest>().Produces<UserDto>(201);
        users.MapPost("/{id:guid}/deactivate", async (Guid id, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.DeactivateUserAsync(id, ct))).Produces<UserDto>();

        var doctors = api.MapGroup("/doctors").WithTags("Doctores");
        doctors.MapGet("", async (int? page, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.DoctorsAsync(page ?? 1, ct))).Produces<DoctorDto[]>();
        doctors.MapPost("", async (CreateDoctorRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.CreateDoctorAsync(body, ct), dto => Results.Json(dto, statusCode: 201)))
            .RequireAuthorization(Policies.Admin).Validate<CreateDoctorRequest>().Produces<DoctorDto>(201);
        doctors.MapPut("/{id:guid}", async (Guid id, DoctorSettings body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.UpdateDoctorAsync(id, body, ct))).RequireAuthorization(Policies.Admin)
            .Validate<DoctorSettings>().Produces<DoctorDto>();
        doctors.MapGet("/{id:guid}/schedule", async (Guid id, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.ScheduleAsync(id, ct))).RequireAuthorization(Policies.Admin).Produces<ScheduleEntry[]>();
        doctors.MapPut("/{id:guid}/schedule", async (Guid id, ReplaceScheduleRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.SetScheduleAsync(id, body, ct))).RequireAuthorization(Policies.Admin)
            .Validate<ReplaceScheduleRequest>().Produces<ScheduleEntry[]>();

        var patients = api.MapGroup("/patients").WithTags("Pacientes").RequireAuthorization(Policies.Staff);
        patients.MapGet("", async (string? search, int? page, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.PatientsAsync(search, page ?? 1, ct))).Produces<PatientDto[]>();
        patients.MapGet("/{id:guid}", async (Guid id, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.PatientAsync(id, ct))).Produces<PatientDto>();
        patients.MapPost("", async (PatientRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.SavePatientAsync(null, body, ct), dto => Results.Created($"/api/patients/{dto.Id:D}", dto)))
            .RequireAuthorization(Policies.Cashier).Validate<PatientRequest>().Produces<PatientDto>(201);
        patients.MapPut("/{id:guid}", async (Guid id, PatientRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.SavePatientAsync(id, body, ct))).RequireAuthorization(Policies.Cashier)
            .Validate<PatientRequest>().Produces<PatientDto>();

        var services = api.MapGroup("/services").WithTags("Servicios").RequireAuthorization(Policies.Staff);
        services.MapGet("", async (int? page, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.ServicesAsync(page ?? 1, ct))).Produces<ServiceDto[]>();
        services.MapPost("", async (ServiceRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.SaveServiceAsync(null, body, ct), dto => Results.Json(dto, statusCode: 201)))
            .RequireAuthorization(Policies.Admin).Validate<ServiceRequest>().Produces<ServiceDto>(201);
        services.MapPut("/{id:guid}", async (Guid id, ServiceRequest body, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.SaveServiceAsync(id, body, ct))).RequireAuthorization(Policies.Admin)
            .Validate<ServiceRequest>().Produces<ServiceDto>();

        api.MapGet("/audit-logs", async (int? page, ClinicManagement clinic, CancellationToken ct) =>
            Reply(await clinic.AuditAsync(page ?? 1, ct))).RequireAuthorization(Policies.Admin).WithTags("Auditoría").Produces<AuditDto[]>();
    }

    private static void MapAgenda(RouteGroupBuilder api)
    {
        var routes = api.MapGroup("/appointments").WithTags("Agenda");
        routes.MapGet("", async (DateOnly? from, DateOnly? to, Guid? doctorId, int? page, Agenda agenda, CancellationToken ct) =>
            Reply(await agenda.ListAsync(from, to, doctorId, page ?? 1, ct))).Produces<AppointmentDto[]>();
        routes.MapGet("/{id:guid}", async (Guid id, Agenda agenda, CancellationToken ct) =>
            Reply(await agenda.GetAsync(id, ct))).Produces<AppointmentDto>();
        routes.MapGet("/slots", async (Guid doctorId, DateOnly date, Agenda agenda, CancellationToken ct) =>
            Reply(await agenda.SlotsAsync(doctorId, date, ct))).Produces<SlotDto[]>();
        routes.MapPost("", async (BookAppointmentRequest body, Agenda agenda, CancellationToken ct) =>
            Reply(await agenda.BookAsync(body, ct), dto => Results.Created($"/api/appointments/{dto.Id:D}", dto)))
            .Validate<BookAppointmentRequest>().Produces<AppointmentDto>(201).ProducesProblem(409);
        routes.MapPut("/{id:guid}/reschedule", async (Guid id, RescheduleAppointmentRequest body, Agenda agenda, CancellationToken ct) =>
            Reply(await agenda.RescheduleAsync(id, body, ct))).Validate<RescheduleAppointmentRequest>()
            .Produces<AppointmentDto>().ProducesProblem(409);

        MapTransition(routes, "/confirm", AppointmentAction.Confirm, Policies.Staff);
        MapTransition(routes, "/check-in", AppointmentAction.CheckIn, Policies.Staff);
        MapTransition(routes, "/start-consultation", AppointmentAction.StartConsultation, Policies.Doctor);
        MapTransition(routes, "/complete", AppointmentAction.Complete, Policies.Doctor);
        MapTransition(routes, "/no-show", AppointmentAction.MarkNoShow, Policies.Staff);
        routes.MapPost("/{id:guid}/cancel", async (Guid id, CancelAppointmentRequest body, Agenda agenda, CancellationToken ct) =>
            Reply(await agenda.ChangeStateAsync(id, AppointmentAction.Cancel, body.Reason, ct)))
            .RequireAuthorization(Policies.Staff).Validate<CancelAppointmentRequest>().Produces<AppointmentDto>();

        api.MapGet("/waiting-room", (Agenda agenda, CancellationToken ct) => agenda.WaitingRoomAsync(ct))
            .RequireAuthorization(Policies.Staff).WithTags("Sala de espera");
    }

    private static void MapTransition(RouteGroupBuilder group, string path, AppointmentAction action, string policy) =>
        group.MapPost("/{id:guid}" + path, async (Guid id, Agenda agenda, CancellationToken ct) =>
            Reply(await agenda.ChangeStateAsync(id, action, null, ct)))
            .RequireAuthorization(policy).Produces<AppointmentDto>().ProducesProblem(409);

    private static void MapConsultations(RouteGroupBuilder api)
    {
        var routes = api.MapGroup("/consultations").WithTags("Consultas");
        routes.MapGet("/{appointmentId:guid}", async (Guid appointmentId, Consultations consultations, CancellationToken ct) =>
            Reply(await consultations.GetAsync(appointmentId, ct))).RequireAuthorization(Policies.Doctor)
            .Produces<ConsultationDto>().ProducesProblem(403);
        routes.MapPut("/{appointmentId:guid}", async (Guid appointmentId, SaveConsultationRequest body,
            Consultations consultations, CancellationToken ct) => Reply(await consultations.SaveAsync(appointmentId, body, ct)))
            .RequireAuthorization(Policies.Doctor).Validate<SaveConsultationRequest>().Produces<ConsultationDto>();
        routes.MapGet("/{appointmentId:guid}/prescription-pdf", async (Guid appointmentId, Consultations consultations, CancellationToken ct) =>
            Reply(await consultations.PrescriptionPdfAsync(appointmentId, ct),
                bytes => Results.File(bytes, "application/pdf", $"receta-{appointmentId:D}.pdf")))
            .RequireAuthorization(Policies.Prescriptions).Produces(200, contentType: "application/pdf");
    }

    private static void MapCash(RouteGroupBuilder api)
    {
        var charges = api.MapGroup("/charges").WithTags("Caja");
        charges.MapGet("", async (Guid? appointmentId, int? page, CashRegister cash, CancellationToken ct) =>
            Reply(await cash.ListAsync(appointmentId, page ?? 1, ct))).Produces<ChargeDto[]>();
        charges.MapPost("", async (CreateChargeRequest body, CashRegister cash, CancellationToken ct) =>
            Reply(await cash.CreateAsync(body, ct), dto => Results.Json(dto, statusCode: 201)))
            .RequireAuthorization(Policies.Cashier).Validate<CreateChargeRequest>().Produces<ChargeDto>(201);
        charges.MapPost("/{id:guid}/pay", async (Guid id, PayChargeRequest body, CashRegister cash, CancellationToken ct) =>
            Reply(await cash.UpdateAsync(id, body, ct))).RequireAuthorization(Policies.Cashier)
            .Validate<PayChargeRequest>().Produces<ChargeDto>();
        charges.MapPost("/{id:guid}/cancel", async (Guid id, CashRegister cash, CancellationToken ct) =>
            Reply(await cash.UpdateAsync(id, null, ct))).RequireAuthorization(Policies.Cashier).Produces<ChargeDto>();
        charges.MapGet("/{id:guid}/receipt-pdf", async (Guid id, CashRegister cash, CancellationToken ct) =>
            Reply(await cash.ReceiptAsync(id, ct), bytes => Results.File(bytes, "application/pdf", $"recibo-{id:D}.pdf")))
            .Produces(200, contentType: "application/pdf");

        var cashRegister = api.MapGroup("/cash-register").WithTags("Corte de caja").RequireAuthorization(Policies.Staff);
        cashRegister.MapGet("/summary", async (DateOnly? from, DateOnly? to, Guid? doctorId, CashRegister cash, CancellationToken ct) =>
            Reply(await cash.SummaryAsync(from, to, doctorId, ct))).Produces<CashSummary>();
        cashRegister.MapGet("/summary/csv", async (DateOnly? from, DateOnly? to, Guid? doctorId, CashRegister cash,
            ICashExportService exports, CancellationToken ct) => Reply(await cash.SummaryAsync(from, to, doctorId, ct),
                dto => Results.File(exports.Csv(dto), "text/csv; charset=utf-8", "corte-caja.csv")))
            .Produces(200, contentType: "text/csv");
        cashRegister.MapGet("/summary/xlsx", async (DateOnly? from, DateOnly? to, Guid? doctorId, CashRegister cash,
            ICashExportService exports, CancellationToken ct) => Reply(await cash.SummaryAsync(from, to, doctorId, ct),
                dto => Results.File(exports.Excel(dto), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "corte-caja.xlsx")))
            .Produces(200, contentType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        cashRegister.MapGet("/summary/pdf", async (DateOnly? from, DateOnly? to, Guid? doctorId, CashRegister cash,
            CancellationToken ct) => Reply(await cash.SummaryPdfAsync(from, to, doctorId, ct),
                bytes => Results.File(bytes, "application/pdf", "corte-caja.pdf")))
            .Produces(200, contentType: "application/pdf");
    }
}
