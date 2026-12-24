using CitaMed.Application;
using Microsoft.AspNetCore.Mvc;
using static CitaMed.Api.EndpointResults;

namespace CitaMed.Api;

internal static class WorkspaceEndpoints
{
    public static void MapWorkspaceFeatures(this RouteGroupBuilder api)
    {
        api.MapGet("/auth/session", async (MemberProfile profile, CancellationToken ct) =>
            Reply(await profile.SessionAsync(ct))).RequireAuthorization(Policies.Member)
            .WithTags("Autenticación").Produces<SessionDto>();

        var profile = api.MapGroup("/profile").WithTags("Mi perfil").RequireAuthorization(Policies.Member);
        profile.MapGet("", async (MemberProfile member, CancellationToken ct) =>
            Reply(await member.GetAsync(ct))).Produces<ProfileDto>();
        profile.MapPut("", async (UpdateProfileRequest body, MemberProfile member, CancellationToken ct) =>
            Reply(await member.UpdateAsync(body, ct))).Validate<UpdateProfileRequest>().Produces<ProfileDto>();
        profile.MapPut("/password", async (ChangePasswordRequest body, MemberProfile member, CancellationToken ct) =>
            Reply(await member.ChangePasswordAsync(body, ct), _ => Results.NoContent()))
            .Validate<ChangePasswordRequest>().RequireRateLimiting("auth").Produces(204);
        profile.MapPost("/avatar", async (IFormFile file, MemberProfile member, CancellationToken ct) =>
        {
            await using var content = file.OpenReadStream();
            return Reply(await member.UploadAvatarAsync(content, file.Length, ct), _ => Results.NoContent());
        }).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(MemberProfile.MaxAvatarBytes + 65_536))
            .Produces(204).ProducesProblem(400).ProducesProblem(413);
        profile.MapGet("/avatar", async (MemberProfile member, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Reply(await member.OpenAvatarAsync(ct), file => Results.Stream(file.Content, file.ContentType));
        }).Produces(200, contentType: "image/png", additionalContentTypes: ["image/jpeg"]);
        profile.MapDelete("/avatar", async (MemberProfile member, CancellationToken ct) =>
            Reply(await member.DeleteAvatarAsync(ct), _ => Results.NoContent())).Produces(204);

        api.MapGet("/clinic/contact", async (ClinicMessaging messaging, CancellationToken ct) =>
            Reply(await messaging.ContactAsync(ct))).RequireAuthorization(Policies.Member)
            .WithTags("Clínica").Produces<ClinicContactDto>();
        api.MapGet("/appointments/{id:guid}/whatsapp", async (Guid id, ClinicMessaging messaging, CancellationToken ct) =>
            Reply(await messaging.LinkAsync(id, ct))).RequireAuthorization(Policies.Staff)
            .WithTags("Agenda").Produces<WhatsAppLinkDto>();
        api.MapGet("/dashboard/summary", async (DateOnly? from, DateOnly? to, Guid? doctorId, ClinicDashboard dashboard,
            CancellationToken ct) => Reply(await dashboard.SummaryAsync(from, to, doctorId, ct)))
            .RequireAuthorization(Policies.Staff).WithTags("Dashboard").Produces<DashboardSummary>();
        api.MapPost("/assistant/ask", async (AssistantRequest body, ClinicAssistant assistant, CancellationToken ct) =>
            Reply(await assistant.AskAsync(body, ct))).RequireAuthorization(Policies.Staff)
            .WithTags("Copiloto").Validate<AssistantRequest>().Produces<AssistantResponse>();
    }
}
