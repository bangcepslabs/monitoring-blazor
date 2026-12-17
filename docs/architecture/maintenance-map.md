# Maintenance map

This note maps the main responsibilities and test boundaries for large log analysis and member authentication. It is a navigation aid; implementation and tests remain authoritative.

## IIS log analysis

`Components/Pages/LogParser.razor` owns the page markup. Its partial code-behind is split by workflow:

| File | Responsibility |
| --- | --- |
| `LogParser.razor.cs` | Shared page state, workspace owner resolution, common summary formatting, and component disposal. |
| `LogParser.Upload.cs` | File selection and limits, cancellation, preview parsing, and upload into a large-log workspace. |
| `LogParser.Filtering.cs` | In-memory filters, sort state, pagination, and row display helpers. |
| `LogParser.Workspace.cs` | Workspace filter debounce, summary/page queries, and selection refresh. |
| `LogParser.Analysis.cs` | Analysis request construction, cancellation, fallback reports, history, and candidate IP copy actions. |
| `LogParser.Export.cs` | Spreadsheet and scheduled log export actions. |
| `LogParser.ClientUi.cs` | Browser preferences, analysis settings/history loading, chart initialization, and JavaScript cleanup. |

`Services/LogAnalysisPayloadBuilder.cs` coordinates detection rules and the bounded IP, URL attack, suspicious query, and 404 scan builders. It converts parsed rows and runtime analysis settings into the compact payload sent for analysis. The detector and focused builders own their individual classification and ranking rules.

Useful regression coverage is in `Monitoring.Blazor.Tests/LogAnalysisPayloadBuilderTests.cs`, `LogAnalysisPresentationServiceTests.cs`, and the focused `*BuilderTests.cs` files. UI bindings and keyboard/accessibility contracts are checked by `tests/js/`.

## Member authentication

`Services/AuthenticationEndpointExtensions.cs` owns HTTP request parsing, origin checks, cookie/claim creation, and endpoint response mapping. Business and persistence rules are split across services:

| Service | Responsibility |
| --- | --- |
| `MemberAuthService` | Password authentication, login-attempt recording, account/sign-in identity reads, and normalized role/password policy helpers. |
| `MemberAdministrationService` | Bootstrap/registration/admin account creation, activation and lock state, profile/role updates, password changes, and associated audit/session updates. |
| `MemberAccountRecoveryService` | Password reset and email-verification request creation, token confirmation, and password reset completion. |
| `MemberSessionService` | Session creation, active-session listing, and revoking current, selected, other, or all sessions. |
| `MemberTwoFactorService` | TOTP setup and verification, login verification, recovery-code use/rotation, and QR/OTP URI generation. |

`MemberDirectoryService` and `MemberAuditLogQueryService` provide read-side user and audit views. SQL transaction/concurrency behavior is covered by `Monitoring.Blazor.SqlServer.Tests`; request, policy, and service behavior is covered by `Monitoring.Blazor.Tests/AuthenticationFlowTests.cs` and the focused member-service test files.

`ActiveAdminInvariant` protects the last available administrator across deactivation, manual lock, and role demotion. Relational stores use serializable transactions; SQL Server also acquires a transaction-owned application lock so concurrent changes serialize before checking the remaining active, unlocked admins. `ConcurrentAdminChanges_PreserveOneAvailableAdmin` covers all three operations in one SQL Server race.

## Change boundaries

- Keep HTTP and Blazor concerns at the endpoint/component boundary; put reusable policy in services with focused tests.
- Preserve large-log filtering, cancellation, and export contracts when moving code between partial files.
- Use SQL Server integration tests for unique constraints, atomic updates, concurrent consumption, schema migration, and retry behavior. Do not infer these guarantees from SQLite tests alone.
- Keep retention periods and external IP-provider choices explicit configuration or user policy; do not silently delete records or transmit IPs to a provider based on this map.
