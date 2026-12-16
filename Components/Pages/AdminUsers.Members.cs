namespace Monitoring.Blazor.Components.Pages;

public partial class AdminUsers
{
    private async Task CreateMemberAsync()
    {
        ClearMessage();

        if (!CanCreateMember)
        {
            SetError(Language.T("사용자 생성에 필요한 항목을 모두 입력하고 비밀번호 정책을 확인하세요.", "Complete all required fields and make sure the password meets the requirements."));
            return;
        }

        try
        {
            await MemberAdministrationService.CreateMemberAsync(_newUserName, _newDisplayName, _newPasswordForCreate, _newRole);
            _newUserName = string.Empty;
            _newDisplayName = string.Empty;
            _newRole = "User";
            _newPasswordForCreate = string.Empty;
            _newPasswordConfirmForCreate = string.Empty;
            SetSuccess(Language.T("사용자를 생성했습니다.", "User created successfully."));
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member creation");
        }
    }

    private async Task SaveSelectedMemberAsync()
    {
        if (_selectedMember is null)
        {
            return;
        }

        ClearMessage();

        try
        {
            var roleChanged = _selectedMemberOriginal is not null &&
                              !string.Equals(_selectedMember.Role, _selectedMemberOriginal.Role, StringComparison.OrdinalIgnoreCase);
            var activeChanged = _selectedMemberOriginal is not null &&
                                _selectedMember.IsActive != _selectedMemberOriginal.IsActive;

            if (!IsCurrentUserSelected() && (roleChanged || activeChanged))
            {
                var confirmText = roleChanged && activeChanged
                    ? Language.T($"{_selectedMember.UserName} 사용자의 역할과 계정 상태를 변경하시겠습니까?", $"Update the role and account status for {_selectedMember.UserName}?")
                    : roleChanged
                        ? Language.T($"{_selectedMember.UserName} 사용자의 역할을 변경하시겠습니까?", $"Update the role for {_selectedMember.UserName}?")
                        : Language.T($"{_selectedMember.UserName} 사용자의 계정 상태를 변경하시겠습니까?", $"Update the account status for {_selectedMember.UserName}?");

                if (!await ConfirmAsync(confirmText))
                {
                    return;
                }
            }

            await MemberAdministrationService.UpdateDisplayNameAsync(_selectedMember.Id, _selectedMember.DisplayName);

            if (!IsCurrentUserSelected())
            {
                await MemberAdministrationService.UpdateRoleAsync(_selectedMember.Id, _selectedMember.Role);
                await MemberAdministrationService.SetMemberActiveAsync(_selectedMember.Id, _selectedMember.IsActive);
            }

            SetSuccess(Language.T("사용자 정보를 수정했습니다.", "User details have been updated."));
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member update");
        }
    }

    private async Task ResetSelectedPasswordAsync()
    {
        if (_selectedMember is null)
        {
            return;
        }

        ClearMessage();

        if (!CanResetSelectedPassword)
        {
            SetError(Language.T("새 비밀번호를 입력하고 확인란과 일치하는지 확인하세요.", "Enter a valid new password and confirm that both password fields match."));
            return;
        }

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자의 비밀번호를 재설정하시겠습니까?", $"Reset the password for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberAdministrationService.ChangePasswordAsync(_selectedMember.Id, _selectedPassword);
            _selectedPassword = string.Empty;
            _selectedPasswordConfirm = string.Empty;
            SetSuccess(Language.T("비밀번호를 재설정했습니다.", "The password has been reset."));
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "password reset");
        }
    }

    private async Task SelectMember(long memberId)
    {
        var member = _members.FirstOrDefault(x => x.Id == memberId);
        if (member is null)
        {
            return;
        }

        _selectedMember = CloneMember(member);
        _selectedMemberOriginal = CloneMember(member);
        _selectedPassword = string.Empty;
        _selectedPasswordConfirm = string.Empty;
        ClearMessage();
        await LoadSelectedMemberSecurityAsync();
    }

    private void ClearSelection()
    {
        _memberSecurityLoadCancellation?.Cancel();
        _memberSecurityLoadCancellation = null;
        _selectedMember = null;
        _selectedMemberOriginal = null;
        _selectedPassword = string.Empty;
        _selectedPasswordConfirm = string.Empty;
        _loginAttempts.Clear();
    }

    private bool IsSelected(long memberId) => _selectedMember?.Id == memberId;

    private bool IsCurrentUserSelected() => _currentMemberId.HasValue && _selectedMember?.Id == _currentMemberId.Value;

}
