namespace Monitoring.Blazor.Services;

public static class AuditActionLabelService
{
    public static string GetLabel(string action, LanguageState language) => action switch
    {
        "member_create" => language.T("사용자 생성", "User created"),
        "member_register" => language.T("회원가입", "User registered"),
        "member_update" => language.T("사용자 정보 수정", "User updated"),
        "login" => language.T("로그인", "Sign-in"),
        "logout" => language.T("로그아웃", "Sign-out"),
        "two_factor" => language.T("2차 인증 변경", "Two-factor authentication changed"),
        "member_active" => language.T("계정 상태 변경", "Account status changed"),
        "member_role" => language.T("사용자 역할 변경", "User role changed"),
        "member_display_name" => language.T("표시 이름 변경", "Display name changed"),
        "password_change" => language.T("비밀번호 변경", "Password changed"),
        "password_reset_request" => language.T("비밀번호 재설정 요청", "Password reset requested"),
        "password_reset_confirm" => language.T("비밀번호 재설정 완료", "Password reset completed"),
        "alert_settings_update" => language.T("알림 설정 변경", "Alert settings updated"),
        "security_settings_update" => language.T("보안 설정 변경", "Security settings updated"),
        "email_settings_update" => language.T("이메일 설정 변경", "Email settings updated"),
        "sql_target_update" => language.T("SQL 연결 설정 변경", "SQL connection settings updated"),
        "sql_target_remove" => language.T("SQL 연결 설정 삭제", "SQL connection settings removed"),
        "settings_backup" => language.T("설정 백업", "Settings backed up"),
        "settings_restore" => language.T("설정 복원", "Settings restored"),
        "notification_settings_update" => language.T("알림 채널 설정 변경", "Notification settings updated"),
        _ => action
    };
}
