using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Register
{
    private bool _isBootstrap;
    private bool _registrationAvailabilityKnown;
    private string _returnUrl = "/";
    private string? _message;

    protected override async Task OnInitializedAsync()
    {
        var uri = NavigationManager.ToAbsoluteUri(NavigationManager.Uri);
        var query = QueryHelpers.ParseQuery(uri.Query);
        if (query.TryGetValue("returnUrl", out var returnUrl) && !string.IsNullOrWhiteSpace(returnUrl))
        {
            _returnUrl = ReturnUrlPolicy.Normalize(returnUrl.ToString());
        }

        if (query.TryGetValue("error", out var error) && !string.IsNullOrWhiteSpace(error))
        {
            _message = error.ToString() switch
            {
                "invalid" => Language.T("사용자 ID 또는 비밀번호가 올바르지 않습니다.", "Invalid username or password."),
                "duplicate" => Language.T("이미 존재하는 사용자 이름입니다.", "This user name already exists."),
                "password_mismatch" => Language.T("비밀번호가 일치하지 않습니다.", "Passwords do not match."),
                "password_policy" => Language.T("비밀번호가 요구 사항을 충족하지 않습니다.", "The password does not meet the requirements."),
                "required" => Language.T("필수 입력값이 누락되었습니다.", "Required fields are missing."),
                "email_required" => Language.T("인증 링크를 받을 이메일 주소를 입력하세요.", "Please enter an email address to receive the verification link."),
                "email_send_failed" => Language.T("인증 이메일을 보내지 못했습니다. SMTP 설정을 확인하세요.", "We could not send the verification email. Please check SMTP settings."),
                "field_length" => Language.T("사용자 ID, 표시 이름 또는 이메일 길이가 허용 한도를 초과했습니다.", "The user name, display name, or email address exceeds its length limit."),
                "configured" => Language.T("이미 회원이 존재하여 최초 설정 모드를 사용할 수 없습니다.", "Members already exist, so bootstrap mode is no longer available."),
                _ => error.ToString()
            };
        }

        if (query.TryGetValue("success", out var success) && success.ToString() == "verification_sent")
        {
            _message = Language.T("계정이 생성되었습니다. 로그인 전에 이메일에서 주소를 인증하세요.", "Account created. Please check your email and verify your address before signing in.");
        }

        var authState = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        if (authState.User.Identity?.IsAuthenticated == true)
        {
            NavigationManager.NavigateTo(_returnUrl, forceLoad: true);
            return;
        }

        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            _isBootstrap = !await db.Members.AnyAsync();

            var baseSettings = Configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
            var emailSettings = EmailSettingsRepository.Load(baseSettings);
            _emailAddressRequired = emailSettings.Enabled && (emailSettings.VerificationEnabled || emailSettings.PasswordResetEnabled);
            _registrationAvailabilityKnown = true;

            if (_isBootstrap)
            {
                _message ??= Language.T("아직 회원이 없습니다. 첫 관리자 계정을 생성하세요.", "No members exist yet. Create the first admin account.");
            }
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Registration availability check failed ({ErrorType}).", exception.GetType().Name);
            _isBootstrap = false;
            _registrationAvailabilityKnown = false;
            _message = Language.T("\uD68C\uC6D0 \uB4F1\uB85D \uAC00\uB2A5 \uC5EC\uBD80\uB97C \uD655\uC778\uD558\uC9C0 \uBABB\uD588\uC2B5\uB2C8\uB2E4. \uC7A0\uC2DC \uD6C4 \uB2E4\uC2DC \uC2DC\uB3C4\uD558\uC138\uC694.", "Could not verify registration availability. Please try again later.");
        }
    }

    private bool _emailAddressRequired;
}
