namespace Monitoring.Blazor.Components.Pages;

public partial class AdminUsers
{
    private async Task LoadSelectedMemberSecurityAsync(CancellationToken cancellationToken = default)
    {
        _memberSecurityLoadCancellation?.Cancel();
        _memberSecurityLoadCancellation = null;
        _loginAttempts.Clear();

        var member = _selectedMember;
        if (member is null)
        {
            return;
        }

        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _memberSecurityLoadCancellation = requestCancellation;
        try
        {
            var attempts = await MemberDirectoryService.GetRecentLoginAttemptsAsync(member.UserName, 10, requestCancellation.Token);
            if (!requestCancellation.IsCancellationRequested && _selectedMember?.Id == member.Id)
            {
                _loginAttempts.AddRange(attempts);
            }
        }
        catch (OperationCanceledException) when (requestCancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_memberSecurityLoadCancellation, requestCancellation))
            {
                _memberSecurityLoadCancellation = null;
            }
        }
    }

    private bool IsLockActionDisabled() =>
        _selectedMember is null ||
        IsCurrentUserSelected() ||
        (_selectedMember.LockoutUntilUtc is not null && _selectedMember.LockoutUntilUtc > DateTime.UtcNow);

    private bool IsUnlockActionDisabled() =>
        _selectedMember is null ||
        IsCurrentUserSelected() ||
        (_selectedMember.LockoutUntilUtc is null || _selectedMember.LockoutUntilUtc <= DateTime.UtcNow);

    private bool IsDisableSelectedMemberTwoFactorDisabled() =>
        _selectedMember is null || _selectedMember.TwoFactorEnabled != true;

    private async Task LockSelectedMemberAsync()
    {
        if (_selectedMember is null || IsCurrentUserSelected())
        {
            return;
        }

        ClearMessage();

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자 계정을 잠그시겠습니까?", $"Lock the account for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberAdministrationService.LockMemberAsync(_selectedMember.Id, "manual admin lock");
            SetSuccess(Language.T("계정을 잠갔습니다.", "The account has been locked."));
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member lock");
        }
    }

    private async Task UnlockSelectedMemberAsync()
    {
        if (_selectedMember is null || IsCurrentUserSelected())
        {
            return;
        }

        ClearMessage();

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자 계정의 잠금을 해제하시겠습니까?", $"Unlock the account for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberAdministrationService.UnlockMemberAsync(_selectedMember.Id);
            SetSuccess(Language.T("계정 잠금을 해제했습니다.", "The account has been unlocked."));
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member unlock");
        }
    }

    private async Task DisableSelectedMemberTwoFactorAsync()
    {
        if (_selectedMember is null)
        {
            return;
        }

        ClearMessage();

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자의 2차 인증을 해제하시겠습니까?", $"Disable two-factor authentication for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberTwoFactorService.DisableAsync(_selectedMember.Id);
            SetSuccess(Language.T("2차 인증을 해제했습니다.", "Two-factor authentication has been disabled."));
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "two-factor disable");
        }
    }

}
