# OpsEye 개선 로드맵

마지막 점검: 2026-12-11

## 완료

| 영역 | 개선 내용 | 상태 |
|---|---|---|
| 저장 성능 | 모니터링 스냅샷을 제한된 큐로 모아 일괄 저장하고, 이력 조회 데이터와 인덱스를 정리 | 완료 |
| 보안 | 감사 로그에서 비밀번호·토큰·Webhook 값을 마스킹하고, 로그 업로드·새로고침 호환 별칭을 포함한 운영 API에 인증 요구 | 완료 |
| 신뢰성 | API 지표 경로를 라우트 템플릿 기준으로 집계하고, 저장 실패 시 메모리 지표 복구. Docker Compose에서는 SQL Server healthcheck를 통과한 뒤 앱을 시작 | 완료 |
| 백업 | 설정 백업에서 SMTP·Webhook·DB 비밀값을 제외하고 복원 시 로컬 설정 유지 | 완료 |
| 저장 비밀값 | SMTP 비밀번호, 알림 채널 Webhook·토큰, SQL 대상 비밀번호를 Data Protection으로 암호화 저장하고 키 링을 DataDirectory에 유지. 기존 평문 파일은 읽을 때 자동 전환 | 완료 |
| 알림 | 알림 큐 메모리를 1,000건으로 제한하고 초과 건수와 경고를 기록하며 관리자 화면에 대기량·거절 누계를 표시. 이벤트 저장 상태를 알림 전송 상태와 분리해 노출 | 완료 |
| 알림 저장 신뢰성 | DB 저장을 최대 3회 재시도하고 안정적인 이벤트 ID와 nullable 고유 인덱스로 커밋 응답이 불확실한 경우 중복 저장을 방지 | 완료 |
| 알림 신뢰성 | Dooray 전송 실패가 Slack·Teams 등 다른 활성 채널을 건너뛰지 않도록 채널 전송을 독립 실행하고, 채널 격리 회귀 테스트 추가 | 완료 |
| 파일 내보내기 | 사용자 입력 로그가 스프레드시트 수식으로 실행되지 않도록 CSV 값 처리 | 완료 |
| 상태 점검 | 공개 준비 상태 응답에서 워커 예외 메시지를 제거 | 완료 |
| 로그 분석 | Java 로그와 업로드 IIS 로그를 전체 문자열 대신 줄·512줄 배치 단위로 파싱하고 요청 취소를 전파 | 완료 |
| 임시 데이터 | 로그 작업공간을 계정에 귀속하고 조회·내보내기·삭제에서 소유자를 확인. 전체 예약 용량은 기본 10GB로 제한하고 만료 정리와 여유 공간 검사 유지 | 완료 |
| 인증 성능 | 세션·계정 상태를 한 번의 조회로 검증하고 최근 접속 시각 DB 쓰기를 5분 간격으로 제한 | 완료 |
| 화면 로딩 | 지도 및 차트 라이브러리를 실제 사용 화면에서 필요할 때 로드 | 완료 |
| 정적 자산 | Bootstrap Icons 1.11.3 CSS·폰트를 프로젝트 정적 파일로 제공해 아이콘 CDN 의존성 제거 | 완료 |
| 접근성 | 차트에 설명 연결과 스크린리더용 데이터 목록 제공, 설정 분류 선택 상태를 보조기술에 노출, 한국어 기본 UI와 HTML 문서 언어 일치, 라이트 테마 보조 텍스트 대비 개선 | 완료 |
| 프레임워크 지원성 | .NET 10 대상에 EF Core·SQL Server·SQLite 공급자와 테스트 InMemory를 10.0.16으로 정렬. 지원이 끝난 EF Core 9 참조를 LTS 버전으로 갱신 | 완료 |
| 공급망 보안 | Aspire AppHost SDK를 취약한 13.1.0에서 수정 버전 13.6.5로 갱신하고, 취약점 검사에 AppHost도 포함 | 완료 |
| 배포 설정 보호 | `appsettings.Development.json`, `appsettings.local.json`, `appsettings.private.json`은 publish 패키지에서 제외하고 배포 비밀값은 환경 변수·Secret 저장소로 주입 | 완료 |
| 운영 DB 설정 | Production 설정에서 `REPLACE_ME` 연결 문자열 제거. 필수 연결 문자열은 `ConnectionStrings__MonitoringDb` 환경 변수로 주입하도록 문서화 | 완료 |
| 전송 보안 | 운영·스테이징 인증 쿠키와 세션 쿠키에 Secure 플래그를 강제하고 개발 HTTP 실행은 유지 | 완료 |
| 응답 보안 헤더 | 모든 응답에 `nosniff`, `SAMEORIGIN`, `strict-origin-when-cross-origin` 정책 적용 | 완료 |
| 타임라인 렌더링 | 이벤트 필터·정렬·페이지 결과와 장애 집계 수치를 렌더마다 한 번 계산해 반복 LINQ와 목록 할당을 줄임 | 완료 |
| 반응형 탐색 | 뷰포트보다 긴 사이드바 메뉴를 세로로 스크롤할 수 있게 해 낮은 화면에서 메뉴 접근을 유지 | 완료 |
| 알림 전달 신뢰성 | 알림 이벤트와 채널별 발송 상태를 함께 저장하고, 채널별 재시도·최종 격리·보존 기간 정리 및 수신 측 중복 방지 키 제공 | 완료 |
| 유지보수 | 주요 API 라우트를 별도 매핑 확장으로 분리하고, 로그 파서 집계 서비스와 홈 대시보드 호스트 카드·SQL 진단 영역을 컴포넌트로 분리. 홈·설정·관리자 사용자·계정·알림 이력·장애 보안 이력·IIS 대량 로그 파서·IP 분석·관리자 감사 로그·이벤트 타임라인 화면의 로직을 partial code-behind로 나누고 서비스 응답 모델을 재사용해 중복 DTO를 제거. Aspire AppHost의 절대 경로 참조를 제거하고 솔루션 빌드에 포함. 분석 설정은 인스턴스별로 보유 | 진행 중 |
| 스키마 변경 | 현행 멱등 DDL을 기준 버전으로 기록하고, SQL Server 앱 잠금과 버전별 트랜잭션을 적용해 동시 시작 시 중복 DDL을 방지. 정리 실패가 원래 초기화 예외를 덮지 않게 둘 다 보존 | 진행 중 |

## 다음 우선순위

1. **설정 비밀값 저장 보호** — 앱이 직접 저장하는 SMTP·Webhook·SQL 대상 비밀값은 암호화했다. `appsettings.private.json` 및 환경설정 공급자의 ConnectionStrings·Agent API 키·Dooray/SMTP fallback 비밀값은 평문일 수 있으므로 운영에서는 환경 변수나 플랫폼 Secret 저장소 사용을 유지한다. 키 링은 같은 DataDirectory의 `protection-keys`를 영속 백업해야 한다.
2. **알림 전달 신뢰성** — 채널별 영속 아웃박스, 최대 5회 재시도·최종 격리, SQL Server 조건부 갱신을 이용한 3분 작업 임대를 적용했다. 외부 서비스가 `Idempotency-Key`를 지원하지 않거나 요청 성공 직후 앱이 종료되면 임대 만료 후 중복될 수 있다.
3. **스키마 마이그레이션** — 기존 설치를 현행 기준 버전으로 자동 등록하는 골격을 추가했다. 신규 EF 모델 변경도 버전별 마이그레이션으로 옮기고, 기존 DB 업그레이드·롤백 경로를 별도 검증한다.
4. **대형 화면 책임 분리** — 로그 파서의 마크업과 C# 코드를 분리했다. 화면 상태·UI 책임을 서비스와 컴포넌트 단위로 추가 분리한다.
5. **타임라인 중복 검토** — 이벤트 타임라인과 장애·보안 이력 화면의 검색·필터·페이지 처리와 항목 표시 중복을 비교하고 공유 서비스·컴포넌트로 통합할 범위를 정한다.

## 완료된 최근 항목

- **공통 외부 자산 점검** — 아이콘을 자체 호스팅으로 전환하고 Noto Sans KR 원격 스타일시트와 연결 사전 설정을 제거했다. 운영체제 한국어 글꼴을 우선 사용한다.

## 적용 시 참고

- 새 작업공간은 계정별 소유권을 저장한다. 소유자 메타데이터가 없는 이전 버전의 임시 작업공간은 새 버전에서 열 수 없으며, 기존 24시간 만료 정리 대상이다.
- 총 예약 용량은 `Monitoring:LogWorkspace:MaxTotalBytes`로 조정할 수 있으며, 기본값은 10GB다.
- CSV 수식 방지, 소유권 검사, 인증 세션 검증, 큐 상한, 파서 동작에 회귀 테스트를 추가했다.
- 이번 단계 검증: `IncidentTimeline`의 Razor C# 블록을 partial code-behind로 옮긴 뒤 원본 본문과 문자 단위 일치 확인, `dotnet build Monitoring.Blazor.csproj -c Release --no-restore` 성공(경고 0, 오류 0). 테스트는 실행하지 않음.
- 이번 단계 검증: `IisLogBatchParser`의 C# 블록을 Git 기준 원본과 문자 단위로 대조해 일치 확인, `dotnet build Monitoring.Blazor.csproj -c Release --no-restore` 성공(경고 0, 오류 0). 테스트는 실행하지 않음.
- 이번 단계 검증: `IpAnalysis`의 C# 블록을 Git 기준 원본과 문자 단위로 대조해 일치 확인, `dotnet build Monitoring.Blazor.csproj -c Release --no-restore` 성공(경고 0, 오류 0). 테스트는 실행하지 않음.
- 이번 단계 검증: `AdminAudit`의 C# 블록을 Git 기준 원본과 문자 단위로 대조해 일치 확인, `dotnet build Monitoring.Blazor.csproj -c Release --no-restore` 성공(경고 0, 오류 0). 테스트는 실행하지 않음.
- 이번 단계 검증: `EventsTimeline`의 C# 블록을 Git 기준 원본과 문자 단위로 대조해 일치 확인, `dotnet build Monitoring.Blazor.csproj -c Release --no-restore` 성공(경고 0, 오류 0). 테스트는 실행하지 않음.
- 통합 검증: `dotnet build monitoring-blazor.sln -c Release --no-restore` 성공(Blazor·Tests·AppHost 빌드, 경고 0, 오류 0). 두 타임라인은 심각도 정렬/필터와 사용자별 필터 저장 기능이 달라 병합 전 추가 설계가 필요하다.
- 배포 보안 검증: 실제 `dotnet publish` 출력에서 개발·로컬·비공개 설정 파일 3종이 제외되고 기본·Production·예제 설정만 포함되는 것을 확인했다.
- 운영 설정 검증: Production 설정 파일에서 연결 문자열을 제거하고, README에 `ConnectionStrings__MonitoringDb` 환경 변수 사용을 명시했다.
- 쿠키 보안: 운영·스테이징 쿠키는 `CookieSecurePolicy.Always`, 개발은 `SameAsRequest`로 구성했다.
- 타임라인 계산 최적화: 두 Razor 화면에서 필터 결과가 렌더 진입부에서 한 번만 계산되고, 반복 계산 속성은 제거했음을 참조 검색과 전체 솔루션 빌드로 확인했다.
- 응답 보안 헤더: 미들웨어 테스트에서 세 헤더와 파이프라인 진행을 확인(신규 테스트 RED→GREEN), 전체 테스트 127/127, 전체 솔루션 Release 빌드 경고 0·오류 0.
- 반응형 탐색 점검: 사이드바에 `overflow-y: auto`와 `overflow-x: hidden` 적용, 전체 솔루션 Release 빌드 성공(경고 0, 오류 0). 화면 캡처 기반 검증은 수행하지 않음.
- 최신 검증: Release 테스트 127개 통과, 전체 솔루션 빌드 경고 0개. EF Core·SQLite 10.0.16 및 Aspire AppHost SDK 13.6.5 갱신 후 세 프로젝트 모두 취약 패키지 없음. Docker Compose 구문과 DB healthy 의존성을 검증했다. 설정·관리자 사용자·계정·알림 이력 화면 분리 전후 C# 본문 일치, 분류 버튼 선택 상태의 접근성 속성, 홈 화면 partial 분리 전후 C# 본문 일치, SQL 진단 UI 추출 전후 마크업 일치(공백 제외), CSS 격리를 확인했다. 마이그레이션 정리 예외 보존 회귀 테스트와 SQL Server `tempdb` 스키마 잠금·이력 DDL도 확인했다. 앱 전체의 실제 SQL Server 마이그레이션 러너와 운영 DB는 별도 검증 대상이다.
