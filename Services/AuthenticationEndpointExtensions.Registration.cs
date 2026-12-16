using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public static partial class AuthenticationEndpointExtensions
{
    private static void MapRegistrationEndpoints(WebApplication app)
    {
        app.MapPost("/auth/bootstrap", (
            HttpRequest request,
            HttpContext context,
            MemberAuthService memberAuth,
            MemberAdministrationService memberAdministration,
            MemberAccountRecoveryService accountRecovery,
            IDbContextFactory<MonitoringDbContext> dbFactory,
            EmailSenderService emailSender,
            IConfiguration configuration,
            IHostEnvironment environment,
            CancellationToken ct) =>
        {
            return ProcessRegisterAsync(
                request,
                context,
                memberAuth,
                memberAdministration,
                accountRecovery,
                dbFactory,
                emailSender,
                configuration,
                environment,
                ct,
                bootstrapOnly: true);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));

        app.MapPost("/auth/register", (
            HttpRequest request,
            HttpContext context,
            MemberAuthService memberAuth,
            MemberAdministrationService memberAdministration,
            MemberAccountRecoveryService accountRecovery,
            IDbContextFactory<MonitoringDbContext> dbFactory,
            EmailSenderService emailSender,
            IConfiguration configuration,
            IHostEnvironment environment,
            CancellationToken ct) =>
        {
            return ProcessRegisterAsync(
                request,
                context,
                memberAuth,
                memberAdministration,
                accountRecovery,
                dbFactory,
                emailSender,
                configuration,
                environment,
                ct,
                bootstrapOnly: false);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));
    }

    static async Task DeleteMemberAsync(IDbContextFactory<MonitoringDbContext> dbFactory, long memberId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var userName = await db.Members
            .Where(x => x.Id == memberId)
            .Select(x => x.UserName)
            .FirstOrDefaultAsync(ct);
        if (userName is null)
        {
            await transaction.CommitAsync(ct);
            return;
        }

        await db.EmailVerificationRequests.Where(x => x.MemberId == memberId).ExecuteDeleteAsync(ct);
        await db.PasswordResetRequests.Where(x => x.UserName == userName).ExecuteDeleteAsync(ct);
        await db.MemberSessions.Where(x => x.MemberId == memberId).ExecuteDeleteAsync(ct);
        await db.MemberRecoveryCodes.Where(x => x.MemberId == memberId).ExecuteDeleteAsync(ct);
        await db.Members.Where(x => x.Id == memberId).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
    }

    static async Task WriteMemberAuditAsync(
        IDbContextFactory<MonitoringDbContext> dbFactory,
        string actorUserName,
        string? targetUserName,
        string action,
        bool success,
        string? details,
        CancellationToken ct)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.MemberAuditLogs.Add(new MemberAuditLogEntity
            {
                ActorUserName = string.IsNullOrWhiteSpace(actorUserName) ? "system" : actorUserName.Trim().ToLowerInvariant(),
                TargetUserName = string.IsNullOrWhiteSpace(targetUserName) ? null : targetUserName.Trim().ToLowerInvariant(),
                Action = action,
                Details = details,
                Success = success,
                CreatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Audit logs must not break authentication flows.
        }
    }

    static async Task<IResult> ProcessRegisterAsync(
        HttpRequest request,
        HttpContext context,
        MemberAuthService memberAuth,
        MemberAdministrationService memberAdministration,
        MemberAccountRecoveryService accountRecovery,
        IDbContextFactory<MonitoringDbContext> dbFactory,
        EmailSenderService emailSender,
        IConfiguration configuration,
        IHostEnvironment environment,
        CancellationToken ct,
        bool bootstrapOnly)
    {
        if (!request.HasFormContentType)
        {
            return Results.BadRequest("Expected form post.");
        }

        var form = await request.ReadFormAsync(ct);
        var userName = form["userName"].ToString();
        var displayName = form["displayName"].ToString();
        var emailAddress = form["email"].ToString();
        var password = form["password"].ToString();
        var confirmPassword = form["confirmPassword"].ToString();
        var returnUrl = ReturnUrlPolicy.Normalize(form["returnUrl"].ToString());
        var isBootstrap = bootstrapOnly || string.Equals(form["isBootstrap"].ToString(), "true", StringComparison.OrdinalIgnoreCase);
        var emailSettings = emailSender.GetSettings();
        var emailAddressRequired = emailSettings.Enabled && (emailSettings.VerificationEnabled || emailSettings.PasswordResetEnabled);

        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(password))
        {
            await WriteMemberAuditAsync(dbFactory, "anonymous", MemberAuthService.NormalizeUserName(userName), bootstrapOnly ? "bootstrap_register" : "register", false, "required fields missing", ct);
            return Results.Redirect($"/register?error=required{returnUrlQuery(returnUrl)}");
        }

        if (MemberAuthService.NormalizeUserName(userName).Length > MemberInputLimits.UserName ||
            displayName.Trim().Length > MemberInputLimits.DisplayName ||
            emailAddress.Trim().Length > MemberInputLimits.EmailAddress)
        {
            return Results.Redirect($"/register?error=field_length{returnUrlQuery(returnUrl)}");
        }

        if (emailAddressRequired && string.IsNullOrWhiteSpace(emailAddress))
        {
            return Results.Redirect($"/register?error=email_required{returnUrlQuery(returnUrl)}");
        }

        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            return Results.Redirect($"/register?error=password_mismatch{returnUrlQuery(returnUrl)}");
        }

        if (isBootstrap)
        {
            if (await memberAuth.HasMembersAsync(ct))
            {
                await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "bootstrap_register", false, "members already exist", ct);
                return Results.Redirect($"/register?error=configured{returnUrlQuery(returnUrl)}");
            }

            try
            {
                var verifyUrlBase = emailSettings.VerificationEnabled
                    ? PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email", configuration, environment)
                    : null;
                var member = await memberAdministration.CreateBootstrapMemberAsync(userName, displayName, password, "Admin", emailAddress, ct);
                if (emailSettings.VerificationEnabled)
                {
                    var token = await accountRecovery.CreateEmailVerificationRequestAsync(member.Id, emailAddress, ct);
                    var verifyUrl = $"{verifyUrlBase!}?token={Uri.EscapeDataString(token)}";
                    try
                    {
                        await emailSender.SendVerificationEmailAsync(emailAddress, verifyUrl, displayName, ct);
                    }
                    catch (Exception sendEx)
                    {
                        await DeleteMemberAsync(dbFactory, member.Id, ct);
                        await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "email_verification_send", false, $"Email delivery failed ({sendEx.GetType().Name}).", ct);
                        return Results.Redirect($"/register?error=email_send_failed{returnUrlQuery(returnUrl)}");
                    }
                }

                await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "bootstrap_register", true, "role=Admin", ct);
                return Results.Redirect($"/login?success={(emailSettings.VerificationEnabled ? "verification_sent" : "registered")}{returnUrlQuery(returnUrl)}");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (ex.Message.Contains("exists", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "bootstrap_register", false, "duplicate user", ct);
                    return Results.Redirect($"/register?error=duplicate{returnUrlQuery(returnUrl)}");
                }

                if (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "bootstrap_register", false, "password policy", ct);
                    return Results.Redirect($"/register?error=password_policy{returnUrlQuery(returnUrl)}");
                }

                await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "bootstrap_register", false, "bootstrap failed", ct);
                return Results.Redirect($"/register?error=bootstrap{returnUrlQuery(returnUrl)}");
            }
        }

        try
        {
            var needsVerification = emailAddressRequired && emailSettings.VerificationEnabled;
            var verifyUrlBase = needsVerification
                ? PublicUrlBuilder.BuildAbsoluteUrl(context, "/verify-email", configuration, environment)
                : null;
            var member = await memberAdministration.RegisterMemberAsync(userName, displayName, password, emailAddress, ct);
            if (needsVerification)
            {
                var token = await accountRecovery.CreateEmailVerificationRequestAsync(member.Id, emailAddress, ct);
                var verifyUrl = $"{verifyUrlBase!}?token={Uri.EscapeDataString(token)}";
                try
                {
                    await emailSender.SendVerificationEmailAsync(emailAddress, verifyUrl, displayName, ct);
                }
                catch (Exception sendEx)
                {
                    await DeleteMemberAsync(dbFactory, member.Id, ct);
                    await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "email_verification_send", false, $"Email delivery failed ({sendEx.GetType().Name}).", ct);
                    return Results.Redirect($"/register?error=email_send_failed{returnUrlQuery(returnUrl)}");
                }
            }

            await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "register", true, "role=User", ct);
            return Results.Redirect($"/login?success={(emailSettings.VerificationEnabled ? "verification_sent" : "registered")}{returnUrlQuery(returnUrl)}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("exists", StringComparison.OrdinalIgnoreCase))
            {
                await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "register", false, "duplicate user", ct);
                return Results.Redirect($"/register?error=duplicate{returnUrlQuery(returnUrl)}");
            }

            if (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
            {
                await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "register", false, "password policy", ct);
                return Results.Redirect($"/register?error=password_policy{returnUrlQuery(returnUrl)}");
            }

            await WriteMemberAuditAsync(dbFactory, "system", MemberAuthService.NormalizeUserName(userName), "register", false, "register failed", ct);
            return Results.Redirect($"/register?error=register_failed{returnUrlQuery(returnUrl)}");
        }
    }
}
