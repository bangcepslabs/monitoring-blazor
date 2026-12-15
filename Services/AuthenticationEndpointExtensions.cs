using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public static class AuthenticationEndpointExtensions
{
    private const string PendingTwoFactorMemberIdKey = "pending_2fa_member_id";
    private const string PendingTwoFactorRememberMeKey = "pending_2fa_remember_me";
    private const string PendingTwoFactorReturnUrlKey = "pending_2fa_return_url";
    private const string PendingTwoFactorUserNameKey = "pending_2fa_user_name";
    private const string PendingTwoFactorExpiresUtcKey = "pending_2fa_expires_utc";
    private static readonly TimeSpan PendingTwoFactorLifetime = TimeSpan.FromMinutes(5);

    public static WebApplication MapAuthenticationEndpoints(this WebApplication app)
    {
        app.MapPost("/auth/bootstrap", async (HttpRequest request, HttpContext context, MemberAuthService memberAuth, MemberAdministrationService memberAdministration, MemberAccountRecoveryService accountRecovery, IDbContextFactory<MonitoringDbContext> dbFactory, EmailSenderService emailSender, IConfiguration configuration, IHostEnvironment environment, CancellationToken ct) =>
        {
            var result = await ProcessRegisterAsync(request, context, memberAuth, memberAdministration, accountRecovery, dbFactory, emailSender, configuration, environment, ct, bootstrapOnly: true);
            return result;
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));

        app.MapPost("/auth/login", async (HttpRequest request, HttpContext context, MemberAuthService memberAuth, MemberSessionService memberSessions, IDbContextFactory<MonitoringDbContext> dbFactory, SecuritySettingsRepository securitySettingsRepository, IConfiguration configuration, CancellationToken ct) =>
        {
            ClearPendingTwoFactor(context.Session);

            if (!request.HasFormContentType)
            {
                return Results.BadRequest("Expected form post.");
            }

            var form = await request.ReadFormAsync(ct);
            var userName = form["userName"].ToString();
            var password = form["password"].ToString();
            var rememberMe = form.ContainsKey("rememberMe");
            var returnUrl = ReturnUrlPolicy.Normalize(form["returnUrl"].ToString());

            if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
            {
                await WriteMemberAuditAsync(dbFactory, "anonymous", MemberAuthService.NormalizeUserName(userName), "login", false, "required fields missing", ct);
                return Results.Redirect($"/login?error=required{returnUrlQuery(returnUrl)}");
            }

            var loginResult = await memberAuth.AuthenticateAsync(userName, password, ct);
            if (!loginResult.Succeeded || loginResult.Member is null)
            {
                await WriteMemberAuditAsync(dbFactory, MemberAuthService.NormalizeUserName(userName), MemberAuthService.NormalizeUserName(userName), "login", false, loginResult.ErrorCode ?? "invalid credentials", ct);
                var errorCode = loginResult.ErrorCode ?? "invalid";
                return Results.Redirect($"/login?error={errorCode}{returnUrlQuery(returnUrl)}");
            }

            var baseSecuritySettings = configuration.GetSection("Monitoring:Security").Get<SecuritySettings>() ?? new SecuritySettings();
            var securitySettings = securitySettingsRepository.Load(baseSecuritySettings);
            if (securitySettings.TwoFactorEnabled && loginResult.Member.TwoFactorEnabled)
            {
                context.Session.SetString(PendingTwoFactorMemberIdKey, loginResult.Member.Id.ToString(CultureInfo.InvariantCulture));
                context.Session.SetString(PendingTwoFactorRememberMeKey, rememberMe ? "true" : "false");
                context.Session.SetString(PendingTwoFactorReturnUrlKey, returnUrl);
                context.Session.SetString(PendingTwoFactorUserNameKey, loginResult.Member.UserName);
                context.Session.SetString(
                    PendingTwoFactorExpiresUtcKey,
                    DateTime.UtcNow.Add(PendingTwoFactorLifetime).ToString("O", CultureInfo.InvariantCulture));
                return Results.Redirect($"/two-factor?returnUrl={Uri.EscapeDataString(returnUrl)}");
            }

            var sessionId = await memberSessions.CreateSessionAsync(loginResult.Member.Id, rememberMe, ct);
            await SignInMemberAsync(context, loginResult.Member, rememberMe, sessionId);
            await memberAuth.UpdateLastLoginUtcAsync(loginResult.Member.Id, DateTime.UtcNow, ct);
            await WriteMemberAuditAsync(dbFactory, loginResult.Member.UserName, loginResult.Member.UserName, "login", true, rememberMe ? "remember me" : "session", ct);
            return Results.Redirect(returnUrl);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));

        app.MapPost("/auth/two-factor", async (HttpRequest request, HttpContext context, MemberAuthService memberAuth, MemberSessionService memberSessions, MemberTwoFactorService twoFactor, IDbContextFactory<MonitoringDbContext> dbFactory, CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
            {
                return Results.BadRequest("Expected form post.");
            }

            var form = await request.ReadFormAsync(ct);
            var code = form["code"].ToString();
            var returnUrl = ReturnUrlPolicy.Normalize(form["returnUrl"].ToString());
            var pendingMemberId = context.Session.GetString(PendingTwoFactorMemberIdKey);
            var pendingUserName = context.Session.GetString(PendingTwoFactorUserNameKey);
            var rememberMe = string.Equals(context.Session.GetString(PendingTwoFactorRememberMeKey), "true", StringComparison.OrdinalIgnoreCase);
            var pendingReturnUrl = ReturnUrlPolicy.Normalize(context.Session.GetString(PendingTwoFactorReturnUrlKey));
            var pendingExpiresUtc = context.Session.GetString(PendingTwoFactorExpiresUtcKey);

            if (string.IsNullOrWhiteSpace(pendingMemberId) ||
                !long.TryParse(pendingMemberId, NumberStyles.None, CultureInfo.InvariantCulture, out var memberId) ||
                !DateTime.TryParseExact(pendingExpiresUtc, "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresUtc) ||
                expiresUtc <= DateTime.UtcNow)
            {
                ClearPendingTwoFactor(context.Session);
                return Results.Redirect("/two-factor?error=expired");
            }

            var verificationResult = await twoFactor.VerifyLoginCodeAsync(memberId, code, ct);
            if (verificationResult != TwoFactorLoginVerificationResult.Succeeded)
            {
                await WriteMemberAuditAsync(
                    dbFactory,
                    pendingUserName ?? "anonymous",
                    pendingUserName,
                    "two_factor",
                    false,
                    verificationResult == TwoFactorLoginVerificationResult.Locked ? "account locked" : "invalid code",
                    ct);
                var error = verificationResult == TwoFactorLoginVerificationResult.Locked ? "locked" : "invalid";
                return Results.Redirect($"/two-factor?error={error}{returnUrlQuery(returnUrl)}");
            }

            var member = await memberAuth.GetSignInIdentityAsync(memberId, ct);
            if (member is null)
            {
                return Results.Redirect("/login?error=invalid");
            }

            var sessionId = await memberSessions.CreateSessionAsync(member.Id, rememberMe, ct);
            await SignInMemberAsync(context, member, rememberMe, sessionId);
            await memberAuth.UpdateLastLoginUtcAsync(member.Id, DateTime.UtcNow, ct);
            ClearPendingTwoFactor(context.Session);
            await WriteMemberAuditAsync(dbFactory, member.UserName, member.UserName, "two_factor", true, "verified", ct);
            return Results.Redirect(string.IsNullOrWhiteSpace(pendingReturnUrl) ? returnUrl : pendingReturnUrl);
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("two-factor")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));

        app.MapPost("/auth/register", async (HttpRequest request, HttpContext context, MemberAuthService memberAuth, MemberAdministrationService memberAdministration, MemberAccountRecoveryService accountRecovery, IDbContextFactory<MonitoringDbContext> dbFactory, EmailSenderService emailSender, IConfiguration configuration, IHostEnvironment environment, CancellationToken ct) =>
        {
            var result = await ProcessRegisterAsync(request, context, memberAuth, memberAdministration, accountRecovery, dbFactory, emailSender, configuration, environment, ct, bootstrapOnly: false);
            return result;
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));

        app.MapPost("/auth/password-reset-request", async (
            HttpRequest request,
            HttpContext context,
            MemberAccountRecoveryService accountRecovery,
            IConfiguration configuration,
            IHostEnvironment environment,
            EmailSettingsRepository emailSettingsRepository,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
            {
                return Results.BadRequest("Expected form post.");
            }

            var form = await request.ReadFormAsync(ct);
            var email = form["email"].ToString();
            var baseSettings = configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
            var emailSettings = emailSettingsRepository.Load(baseSettings);
            if (!emailSettings.Enabled || !emailSettings.PasswordResetEnabled)
            {
                return Results.Redirect("/forgot-password?result=disabled");
            }

            if (string.IsNullOrWhiteSpace(email))
            {
                return Results.Redirect("/forgot-password?result=invalid");
            }

            try
            {
                await accountRecovery.CreatePasswordResetRequestByEmailAsync(email, PublicUrlBuilder.BuildPublicOrigin(context, configuration, environment), ct);
            }
            catch (InvalidOperationException exception) when (
                string.Equals(exception.Message, "Member not found.", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(exception.Message, "Please wait a few minutes before requesting another reset link.", StringComparison.OrdinalIgnoreCase))
            {
                // Do not distinguish unknown accounts or recently throttled requests in the public response.
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                loggerFactory.CreateLogger("PasswordResetRequest").LogWarning(
                    "Password reset request failed ({ErrorType}).",
                    exception.GetType().Name);
                return Results.Redirect("/forgot-password?result=requested");
            }

            return Results.Redirect("/forgot-password?result=requested");
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).AllowAnonymous().RequireRateLimiting("auth")
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));

        app.MapPost("/auth/logout", async (
            HttpContext context,
            IDbContextFactory<MonitoringDbContext> dbFactory,
            MemberSessionService memberSessions,
            ILoggerFactory loggerFactory) =>
        {
            var actor = context.User.Identity?.Name ?? "anonymous";
            var sessionToken = context.User.FindFirst("sid")?.Value;
            var memberIdText = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (long.TryParse(memberIdText, out var memberId) && !string.IsNullOrWhiteSpace(sessionToken))
            {
                try
                {
                    await memberSessions.RevokeCurrentSessionAsync(memberId, sessionToken, "logout", CancellationToken.None);
                }
                catch (Exception exception)
                {
                    loggerFactory.CreateLogger("Logout").LogWarning(
                        "Could not revoke the current session during logout ({ErrorType}).",
                        exception.GetType().Name);
                }
            }

            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            await WriteMemberAuditAsync(dbFactory, actor, actor, "logout", true, null, CancellationToken.None);
            return Results.Redirect("/login");
        }).WithMetadata(new RequireAntiforgeryTokenAttribute()).RequireAuthorization()
          .WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.AuthenticationMaxBytes));


        return app;
    }

    static async Task SignInMemberAsync(HttpContext context, MemberSignInIdentity member, bool rememberMe, string sessionId)
    {
        var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, member.Id.ToString(CultureInfo.InvariantCulture)),
        new(ClaimTypes.Name, string.IsNullOrWhiteSpace(member.DisplayName) ? member.UserName : member.DisplayName),
        new(MemberClaimTypes.UserName, member.UserName),
        new(ClaimTypes.Role, member.Role),
        new("sid", sessionId)
    };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        var properties = new AuthenticationProperties
        {
            IsPersistent = rememberMe,
            AllowRefresh = true,
            ExpiresUtc = rememberMe ? DateTimeOffset.UtcNow.Add(MemberSessionService.PersistentSessionDuration) : null
        };

        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, properties);
    }

    private static void ClearPendingTwoFactor(ISession session)
    {
        session.Remove(PendingTwoFactorMemberIdKey);
        session.Remove(PendingTwoFactorRememberMeKey);
        session.Remove(PendingTwoFactorReturnUrlKey);
        session.Remove(PendingTwoFactorUserNameKey);
        session.Remove(PendingTwoFactorExpiresUtcKey);
    }

    static string returnUrlQuery(string returnUrl)
    {
        return string.IsNullOrWhiteSpace(returnUrl) || returnUrl == "/"
            ? string.Empty
            : $"&returnUrl={Uri.EscapeDataString(returnUrl)}";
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
