using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.JSInterop;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Login
{
    private string _returnUrl = "/";
    private string _lastUserName = string.Empty;
    private string? _message;
    private bool _passwordResetEnabled;
    private ElementReference _globeCanvas;
    private IJSObjectReference? _loginGlobeModule;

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
                "inactive" => Language.T("비활성화된 계정입니다.", "This account is inactive."),
                "locked" => Language.T("로그인 실패가 반복되어 계정이 일시적으로 잠겼습니다.", "This account is temporarily locked because of repeated failed sign-in attempts."),
                "duplicate" => Language.T("이미 존재하는 사용자 이름입니다.", "This user name already exists."),
                "password_mismatch" => Language.T("비밀번호가 일치하지 않습니다.", "Passwords do not match."),
                "password_policy" => Language.T("비밀번호가 요구 사항을 충족하지 않습니다.", "The password does not meet the requirements."),
                "required" => Language.T("필수 입력값이 누락되었습니다.", "Required fields are missing."),
                "email_unverified" => Language.T("로그인 전에 이메일 주소를 인증하세요.", "Please verify your email address before signing in."),
                _ => error.ToString()
            };
        }

        if (query.TryGetValue("success", out var success) && success.ToString() == "registered")
        {
            _message = Language.T("계정이 생성되었습니다. 로그인하세요.", "Account created. Please sign in.");
        }

        if (query.TryGetValue("success", out var emailSuccess) && emailSuccess.ToString() == "verification_sent")
        {
            _message = Language.T("계정이 생성되었습니다. 로그인 전에 이메일 인증을 완료하세요.", "Account created. Please check your email to verify your address before signing in.");
        }

        var baseSettings = Configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
        var emailSettings = EmailSettingsRepository.Load(baseSettings);
        _passwordResetEnabled = emailSettings.Enabled && emailSettings.PasswordResetEnabled;

        var authState = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        if (authState.User.Identity?.IsAuthenticated == true)
        {
            NavigationManager.NavigateTo(_returnUrl, forceLoad: true);
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;

        try
        {
            _loginGlobeModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/login-globe.js");
            await _loginGlobeModule.InvokeVoidAsync("init", _globeCanvas);
        }
        catch (JSDisconnectedException)
        {
            // The circuit can close while navigating away from the login page.
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_loginGlobeModule is not null)
            {
                await _loginGlobeModule.InvokeVoidAsync("dispose", _globeCanvas);
                await _loginGlobeModule.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
            // The browser context is already gone.
        }
    }
}
