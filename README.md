# OpsEye

Blazor Server 기반 운영 모니터링 대시보드입니다. 호스트 스냅샷/알림/로그 분석을 포함합니다.

## Requirements
- .NET 10 SDK의 최신 servicing patch (`dotnet --list-sdks`로 확인)
- SQL Server (예: SQLEXPRESS)

## Quick Start
```powershell
dotnet restore
dotnet build
dotnet run
dotnet watch run --project .\Monitoring.Blazor.csproj --launch-profile http
```

기본 접속: `http://localhost:8050` (launchSettings 기준)

개발 launch profile은 `127.0.0.1`에만 바인딩하므로 같은 컴퓨터에서만 접속할 수 있습니다. 다른 장치에서 확인해야 한다면 개발 앱을 전체 네트워크 인터페이스에 공개하지 말고, 접근이 통제된 별도 테스트 환경을 사용하세요.

빌드 중 `MSB3026`과 함께 `Monitoring.Blazor.dll`을 `.NET Host`가 사용 중이라는 메시지가 나오면, 실행 중인 앱이나 `dotnet watch`가 이전 DLL을 점유한 상태일 수 있습니다. 기본 포트의 프로세스를 확인합니다.

```powershell
Get-NetTCPConnection -State Listen -LocalPort 8050 |
  Select-Object LocalAddress, LocalPort, OwningProcess

$appProcessId = 1234 # 위 결과에서 확인한 PID로 바꾸세요.
Get-Process -Id $appProcessId |
  Select-Object Id, StartTime, Path
```

해당 프로세스가 이 프로젝트의 실행 앱인지 확인한 뒤, 소유한 터미널에서 `Ctrl+C`를 누르거나 IDE의 중지 버튼으로 종료하고 다시 빌드·실행합니다. PID가 다른 서비스의 것이라면 종료하지 마세요. 오래된 앱이 계속 포트를 점유하면 새 빌드 대신 이전 코드가 응답할 수 있습니다.

## Tests

```powershell
dotnet test .\Monitoring.Blazor.Tests\Monitoring.Blazor.Tests.csproj
```

UI·접근성 회귀 검사에는 Node.js 24 이상이 필요합니다.

```powershell
$jsTests = (Get-ChildItem .\tests\js -Filter *.test.mjs).FullName
node --test $jsTests
```

Health endpoints:
- `GET /health/live` checks that the process is running.
- `GET /health/ready` checks database connectivity and current monitoring state.
- The public readiness response contains only its status. An administrator session also gets `processId` and `processStartedUtc` to compare the responding process with the process listening on port 8050.

## Local Run
- `appsettings.private.json`에 로컬 DB 값을 넣으면 됩니다.
- SQL Server가 떠 있어야 합니다.
- `Monitoring:Ingest:ApiKey`에 Agent Key를 설정해야 클라이언트 수집 요청을 받을 수 있습니다.
- 로컬에서는 `Monitoring:Ollama`, `Monitoring:LogExport`, `Monitoring:LogImport`, `Monitoring:Email`, `Monitoring:Dooray`, `Monitoring:Alerts`를 끄는 것을 권장합니다.

## Agent 실행

Python 3.10 이상에서 의존성을 설치한 뒤 서버 주소, 대상 호스트, 앱과 같은 Agent Key를 설정합니다.

```powershell
python -m pip install -r requirements.txt
$env:MONITOR_SERVER_URL = "http://localhost:8050/api/monitor/client-message"
$env:MONITOR_TARGET_URL = "TARGET_HOST_OR_IP"
$env:MONITOR_AGENT_API_KEY = "SAME_KEY_AS_SERVER"
python client.py
```

## Configuration
설정 파일은 `appsettings.json`/`appsettings.Development.json`에 있습니다. `appsettings.private.json`은 Git에서 제외되지만 값 자체는 평문이므로 운영 비밀값은 환경 변수나 플랫폼 Secret 저장소로 주입하세요.

필수 설정:
- `ConnectionStrings:MonitoringDb` — 배포에서는 `ConnectionStrings__MonitoringDb` 환경 변수나 플랫폼 Secret으로 주입합니다.
- `Monitoring:PublicBaseUrl` — 이메일 확인·비밀번호 재설정 링크에 사용할 고정 공개 origin입니다. 예: `https://ops.example.com` 또는 환경 변수 `Monitoring__PublicBaseUrl`. Development에서는 생략 시 요청 origin을 사용하고 HTTP도 허용하지만, 그 외 환경에서는 HTTPS origin을 반드시 설정해야 합니다. 운영 설정이 누락되거나 HTTP이면 요청 Host로 fallback하지 않고 이메일 링크 생성을 거절합니다. origin만 입력하고 경로, query, fragment는 넣지 않습니다.
- `Monitoring:Retention:ApiMetricDays` — API 요청 지표 보존 기간(일)입니다. 미설정 시 기존 `Monitoring:Retention:LogIpDailyStatDays` 값을 사용하고, 둘 다 없으면 365일입니다. 환경 변수 예: `Monitoring__Retention__ApiMetricDays=365`.
- `Monitoring:TargetAddress` — 호스트 상태 확인용 GET 대상입니다. Development에서는 외부 요청을 기본 생략하며, 꼭 필요하면 `Monitoring__AllowExternalTargetProbeInDevelopment=true`로 허용합니다. Production 등 다른 환경의 주기 확인은 유지됩니다.
- `Monitoring:DataDirectory` — 운영 데이터와 Data Protection 키 링을 둘 영속 경로입니다. 예: `Monitoring__DataDirectory=/var/lib/opseye`. 미설정 시 앱 실행 디렉터리를 사용하며, Development 이외 환경에서는 배포 후 설정 파일이나 키 링이 사라질 수 있으므로 시작 경고를 남깁니다. Docker Compose는 `/data` 볼륨 경로를 지정합니다.

모니터링 스냅샷은 SQL Server 저장이 끝날 때까지 `<Monitoring:DataDirectory>/monitoring-snapshot-queue.db`에 최대 10,000개 대기합니다. 배포·재시작 사이에 미처리 샘플을 복구하려면 이 데이터 디렉터리를 영속 볼륨으로 유지하세요. 대기열이 가득 차면 가장 오래된 대기 샘플부터 폐기하며, 누계는 데이터 상태 화면에서 확인할 수 있습니다.

Production 설정 파일에는 연결 문자열을 두지 않습니다. 값이 주입되지 않으면 앱은 DB 기능 없이 실행되며 `/health/ready`가 HTTP 503을 반환합니다.

운영 및 스테이징에서는 인증·세션 쿠키에 `Secure` 플래그를 강제하므로 HTTPS로 서비스해야 합니다. 개발 환경의 HTTP 실행은 기존 동작을 유지합니다.
또한 모든 응답에 `nosniff`, 동일 출처 프레이밍, 출처 경로를 제한하는 리퍼러 정책 헤더를 적용합니다. CSP는 요청별 nonce로 Blazor import map만 허용하고 일반 인라인 스크립트를 차단하며, 폼 제출·프레임 출처를 같은 출처로 제한하고 플러그인 object를 차단합니다. 브라우저 카메라·마이크·위치 권한도 비활성화합니다.
인증 폼과 쓰기 API는 요청의 `Origin` 및 Fetch Metadata를 확인해 교차 출처 브라우저 쓰기를 거부합니다. Origin 헤더가 없는 네이티브 에이전트 요청은 기존 방식대로 허용됩니다.

로컬 개발에서는 `appsettings.private.json`을 사용할 수 있습니다. 이 파일은 Git에 올라가지 않으며, `appsettings.private.example.json`을 복사해서 사용하면 됩니다.

`appsettings.Development.json`, `appsettings.local.json`, `appsettings.private.json`은 publish 패키지에서 제외됩니다. 배포 설정과 비밀값은 환경 변수나 플랫폼 Secret 저장소로 주입하세요.

개발 환경이 아닌 곳에서 API 키, 비밀번호, 토큰, Webhook 주소, DB 연결 문자열 등 민감 설정의 최종 공급자가 JSON 파일이면 시작 로그에 해당 설정 키 이름만 경고합니다. 실제 설정값은 로그에 기록하지 않으며, 경고만 남기고 앱은 계속 시작합니다. 환경 변수나 플랫폼 Secret 저장소 값이 JSON 값을 덮어쓰면 경고하지 않습니다.

관리 화면에서 저장하는 SMTP 비밀번호, Webhook URL·토큰, SQL 대상 비밀번호는 Data Protection으로 암호화됩니다. 기존 평문 설정 파일은 처음 읽을 때 암호화 형식으로 전환됩니다. 키 링은 `<Monitoring:DataDirectory>/protection-keys`에 보관되므로 배포 간 같은 데이터 경로를 유지하고 호스트 백업에 키 폴더를 포함하세요. Docker 구성에서는 `docker-data/app` 볼륨 안에 저장됩니다. Windows 키는 DPAPI와 실행 계정에 묶이므로 다른 호스트나 계정으로 이전할 때는 키 보호 방식을 함께 계획하세요. 설정 내보내기 파일에는 비밀값과 키 링이 포함되지 않습니다.

## Database
앱 시작 시 SQL Server 애플리케이션 잠금을 획득해 스키마 초기화를 한 번에 한 인스턴스만 수행합니다. 새 데이터베이스는 EF Core `EnsureCreated()`로 기본 스키마를 만들고, `OpsEyeSchemaMigrations` 이력 테이블의 미적용 버전별 SQL을 각각 트랜잭션으로 실행한 뒤 적용 버전을 기록합니다. 이력이 없는 기존 설치는 호환용 기준 버전으로 등록됩니다. 스키마 버전을 낮추는 자동 롤백은 제공하지 않으므로 배포 전 데이터베이스 백업을 권장합니다.

주요 테이블에는 `HostSnapshots`, `AlertEvents`, `ApiMetricBuckets`, `AlertNotificationOutbox`, `AlertSuppressions`, `LogIpDailyStats`, `Members`, `MemberAuditLogs`, `MemberLoginAttempts`, `MemberSessions`, `PasswordResetRequests`, `PasswordResetEmailOutbox`, `MemberRecoveryCodes`, `EmailVerificationRequests`가 있습니다.

DB 초기화가 실패하면 앱은 경고를 기록하고 계속 실행하며 `/health/ready`는 HTTP 503을 반환합니다. 백그라운드 복구 작업이 10초마다 스키마 초기화와 알림 억제 규칙 로드를 다시 시도합니다. `/health/ready`는 DB 연결과 초기화 완료 여부, 모니터링 워커 상태, Agent API 키 설정, 이메일 링크 공개 origin을 점검합니다. 비로그인 응답에는 `status`만 포함하고, 구성 상세는 관리자 세션으로 요청했을 때만 반환합니다. 설정된 origin이 유효해지면 준비 상태를 회복합니다.

SQL Server 스키마 잠금·동시 초기화 통합 테스트는 별도 테스트 프로젝트에서 실행합니다. 전용 컨테이너는 호스트의 `127.0.0.1:14331`에만 바인딩하고 영구 볼륨을 사용하지 않습니다. 테스트는 `master` 연결로 무작위 이름의 테스트 DB만 만들고, 완료 후 해당 DB를 삭제합니다. 운영 또는 다른 개발 DB 연결 문자열은 사용하지 마세요.
GitHub Actions는 일반 빌드·테스트를 통과한 뒤 이 격리 SQL Server 테스트도 실행하고, 종료 후 테스트 컨테이너를 정리합니다.

PowerShell에서 다음 명령으로 실행합니다.

```powershell
$env:OPSEYE_TEST_SQLSERVER_PASSWORD = "OpsEyeTest!$([guid]::NewGuid().ToString('N'))"
docker compose -f docker-compose.sqlserver-test.yml up -d --wait
$env:OPSEYE_TEST_SQLSERVER_CONNECTION = "Server=127.0.0.1,14331;Database=master;User Id=sa;Password=$env:OPSEYE_TEST_SQLSERVER_PASSWORD;TrustServerCertificate=True;Encrypt=False;Connect Timeout=5"
dotnet test Monitoring.Blazor.SqlServer.Tests\Monitoring.Blazor.SqlServer.Tests.csproj -c Release
docker compose -f docker-compose.sqlserver-test.yml down
Remove-Item Env:OPSEYE_TEST_SQLSERVER_CONNECTION, Env:OPSEYE_TEST_SQLSERVER_PASSWORD -ErrorAction SilentlyContinue
```

기본 `monitoring-blazor.sln` 테스트는 SQL Server 없이 계속 실행할 수 있습니다. SQL Server 통합 테스트는 위의 별도 명령으로 명시적으로 실행합니다.

## API (요약)
- `POST /api/monitor/client-message` : 클라이언트 상태 수신 (최대 64 KiB, 초과 시 413; 잘못된 JSON은 400; 모니터링 호스트 상태가 10,000개에 도달하면 503, 30일 이상 갱신되지 않은 호스트는 정리)
- `GET /api/monitor/history?hostname=HOST&minutes=60` : 호스트 스냅샷 히스토리
- `GET /api/alerts/history?hostname=HOST&take=200` : 알림 히스토리
- `POST /api/monitor/parse-logs` : 인증이 필요한 IIS 로그 업로드 및 분석/저장 (최대 5개 파일, 파일 합계 512 MiB, `serverName` 최대 200자, 멀티파트 여유를 포함한 요청 본문 513 MiB, 업로드 용량 초과 시 413)
- 기본 요청 본문은 최대 16 MiB입니다. 로그인·가입 등 인증 POST, 알림 mute/ack 요청은 64 KiB, 알림·이메일·Ollama 및 로그 설정 저장 POST는 256 KiB로 더 좁게 제한합니다. 업로드와 Ollama 분석 API는 별도 명시된 한도를 사용하며, 상한 초과 시 413 응답을 반환합니다.

## Publish (Windows)
```powershell
# Self-contained 없이 프레임워크 종속 배포

dotnet publish -c Release -o .\publish
```

IIS 배포 시:
- ASP.NET Core Hosting Bundle은 .NET 10의 최신 보안 servicing 버전을 설치합니다. 설치된 런타임은 `dotnet --list-runtimes`에서 `Microsoft.AspNetCore.App 10.0.x`로 확인하고, 오래된 앱 풀은 업데이트 후 재시작합니다.
- IIS에서 사이트 추가 후 `publish` 폴더를 경로로 지정
- 기본 요청 본문은 앱에서 16 MiB로 제한하고, `web.config`는 IIS 요청 필터가 로그 업로드 경로의 513 MiB 한도를 먼저 차단하지 않도록 설정합니다. 로그 업로드 경로 자체는 앱에서 기존 파일·요청 한도를 적용합니다.

운영 환경에서는 `dotnet watch` 대신 `dotnet publish`로 배포합니다.

## Docker
다른 PC에서도 가장 쉽게 올리는 방법입니다.

```powershell
Copy-Item .env.example .env
# .env에서 MSSQL_SA_PASSWORD와 MONITOR_AGENT_API_KEY를 반드시 변경
docker compose build --pull app
docker compose up
```

`build --pull`은 Dockerfile의 .NET SDK/ASP.NET 런타임 기반 이미지를 최신 패치로 갱신한 뒤 앱 이미지를 빌드합니다. 배포 이미지 갱신 때마다 이 명령을 실행하세요.

기본 접속:
- App: `http://localhost:8080`
- SQL Server: `localhost,1433`

`.env`에서 `MSSQL_SA_PASSWORD`와 `MONITOR_AGENT_API_KEY`를 먼저 강한 무작위 값으로 설정해야 합니다. 템플릿은 두 값을 비워 두며, 값이 없으면 Compose가 컨테이너 생성 전에 명확한 오류로 중단합니다. 예시 고정 비밀을 복사해 운영에 사용하는 일을 막기 위한 기본값입니다.
앱과 SQL Server 포트는 기본적으로 호스트의 `127.0.0.1`에만 공개됩니다. 원격 운영은 앱 포트를 공용 HTTP로 직접 노출하지 말고 TLS를 종료하는 리버스 프록시와 방화벽을 사용하세요. 프록시를 통과한 HTTPS scheme과 실제 클라이언트 IP를 사용하려면 `.env`의 `TRUSTED_PROXY_IPS`에 앱 컨테이너가 보는 프록시의 IP 주소를 쉼표로 구분해 지정해야 합니다. 앱은 목록에 있는 proxy의 `X-Forwarded-For`와 `X-Forwarded-Proto`만 최대 한 단계 신뢰합니다. 같은 호스트의 프록시가 앱에 연결해야 한다면 `.env`의 `APP_BIND_ADDRESS`는 기본 loopback으로 유지하세요. 원격 프록시 구성상 바인딩 변경이 필요하면 `APP_BIND_ADDRESS`와 호스트 방화벽을 함께 제한하세요. SQL Server 원격 관리가 필요하면 `.env`의 `MSSQL_BIND_ADDRESS`도 변경하고 방화벽을 제한해야 합니다. 앱 컨테이너는 Docker 내부 네트워크로 DB에 연결합니다.
필요하면 `OLLAMA_*`, `SMTP_*`, `EMAIL_*`만 추가로 켭니다.
이메일 인증·비밀번호 재설정을 사용할 때는 `.env`의 `PUBLIC_BASE_URL`에 실제 HTTPS 공개 origin(예: `https://monitor.example.com`)을 설정하세요. 값이 비어 있거나 잘못되면 Production은 요청 Host를 대신 사용하지 않고 링크 발송을 거부합니다. 이메일 기능을 켜기 전에 주소가 외부에서 접근 가능한 앱 origin인지 확인하세요.
앱 설정은 `docker-data/app`에 저장되어 컨테이너를 다시 올려도 유지됩니다.
앱 컨테이너는 .NET 이미지의 비루트 `app` 사용자(UID 1654)로 실행됩니다. Linux 호스트에서 bind mount를 쓸 때는 시작 전에 `docker-data/app`을 UID/GID 1654가 쓸 수 있게 준비하세요. 예: `sudo install -d -o 1654 -g 1654 docker-data/app`. 기존 root 소유 데이터를 옮기는 경우에만 해당 경로의 소유권을 앱 사용자로 변경해야 합니다.

루트 저장소에서 받는 경우에는 submodule도 함께 초기화합니다.

```powershell
git clone --recurse-submodules https://github.com/jeongbyeongho/dashboard.git
cd dashboard\monitoring-blazor
```

## Operations checklist
- 운영 DB 비밀번호와 외부 Webhook/API 토큰은 저장소에 커밋하지 않습니다.
- 운영에서는 `appsettings.private.json` 대신 환경 변수나 Secret 저장소를 사용하고, Data Protection 키 폴더의 접근을 애플리케이션 계정으로 제한합니다.
- 이메일 인증·비밀번호 재설정을 운영에서 켤 때는 `Monitoring__PublicBaseUrl`에 실제 HTTPS 공개 origin을 설정합니다. Production은 이 주소가 없으면 요청 Host로 링크를 만들지 않습니다.
- 운영에서는 `dotnet watch`가 아닌 Release publish 결과물을 사용합니다.
- 프레임워크 종속 배포는 대상 서버에 .NET 10의 최신 보안 런타임과 ASP.NET Core Hosting Bundle이 설치되어 있는지 `dotnet --list-runtimes`로 확인합니다.
- 배포 전 `Monitoring:UseHttpsRedirection`, 인증 쿠키, 백업 경로와 로그 저장 경로를 확인합니다.
- DB 연결 실패 시 `appsettings.private.json` 또는 환경 변수의 SQL 정보를 확인하세요.

## License
This project is licensed under the MIT License. See [LICENSE](LICENSE) for details.
