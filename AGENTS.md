## HTTP 파일 업로드 호환 (v1.9.8)

- Web Crypto가 없는 HTTP 화면에서도 web-mcp/sha256.mjs의 공용 SHA-256으로 2MiB 조각을 검증한다. 네이티브 digest 실패도 같은 계산기로 처리하며 검증을 생략하지 않는다. 64KiB마다 이벤트 처리를 양보한다.
- 공유 모듈의 인증된 화면/파일 포털 경로와 본체 리소스·Web MCP 설치 복사 목록을 함께 유지한다. HTTP를 위해 기존 HTTPS/OAuth 정책을 완화하지 않는다.
- Test-Upload.ps1은 실제 비보안 HTTP 브라우저에서 crypto.subtle 부재와 130MiB 업로드·응답 유실 복구를 확인한다. 상세: docs/http-upload-198.md.

## 브릿지 MCP 중계 (v1.9.7)

- 외부 MCP는 메인의 HTTPS/OAuth 연결을 사용한다. 고정 POST /bridge/mcp는 기존 화면 브릿지 인증과 MCP 사용 설정을 요구하는 내부 중계 프로토콜이다. stdio/직접 LAN MCP listener는 복원하지 않는다. 브릿지 구간의 기존 HTTP는 신뢰된 LAN/VPN에서 사용한다.
- pc_list_bridge_pcs / pc_bridge_list_tools / pc_bridge_call은 등록된 bridge_id와 설정 revision으로 대상을 고정한다. 상태 외 호출은 하위 hostname을 실행 직전에 확인한다. 주소 변경·실패 시 로컬 또는 다른 PC로 폴백하거나 변형 요청을 자동 재전송하지 않는다.
- 양쪽 명령/화면 정책과 기존 파일 SHA/경로 검증을 유지한다. 프로세스/전송 소유권은 부모 MCP 로그인과 대상에 결합하며 하위 웹 로그인 갱신과 분리한다. 중첩 브릿지와 하위 브라우저 전송 링크는 지원하지 않는다.
- bench/Test-McpBridge.ps1은 별도 설정·임시 포트의 세 프로세스와 OAuth Web gateway로 중계/분리/복구를 확인한다. 운영 서비스를 시험용으로 재시작하지 않는다. 상세: docs/mcp-bridge-197.md.

## Web MCP 전용 연결 (v1.9.7)

- 외부 MCP 연결은 HTTPS/OAuth만 제공한다. stdio 클라이언트·MCPB·직접 LAN 포트 연결 UI/패키지를 복원하지 않는다.
- McpHost는 웹 중계용 내부 처리기로 127.0.0.1에만 독점 바인딩한다. 설정 mcp_port와 기존 인증 상태는 웹 중계 호환용으로 보존하며 외부 접속 주소로 안내하지 않는다. mcp_networks는 사용하지 않는다.
- Web MCP 설정은 사용 여부·작업공간·명령/화면 기능 및 외부/내부망 HTTPS 연결만 제공한다. 웹 연결 적용 성공 후 mcp_enabled를 함께 켠다. LAN HTTPS/OAuth는 유지한다.
- Setup은 WebMCP/WebPlugin만 포장하고 업그레이드 시 설치 폴더의 두 고정 구형 배포 패키지만 제거한다. 사용자의 다른 MCP 등록이나 인증 파일은 삭제하지 않는다.
- Test-Mcp는 실제 OAuth Web gateway와 내부 Windows 처리기를 이어 파일·명령을 검증한다. Test-WebOnly는 구형 진입점·패키지 미포함과 설정 화면을 검증한다.

## MCP 즉시 자동 시작 (v1.9.7)

- `Server.StartMcp()`는 화면 포트 및 디스플레이 초기화와 독립적으로 한 번 시작한다. MCP 사용 설정과 비밀번호 검사를 유지하고 `Stop()`에서 감시 타이머와 호스트를 함께 닫는다.
- `McpGatewayStartup`은 관리자/SYSTEM에서 설정된 기존 MCP 예약 작업과 HTTPS 서비스만 복구한다. 등록·활성화·설정 변경은 하지 않는다. 작업의 Disabled/Queued/Running 상태를 존중하고 LAN 공유 HTTPS 소유권을 유지한다. 인증 정보와 공개 주소를 로그에 넣지 않는다.
- 주소 heartbeat는 화면/UI 상태 타이머와 독립적으로 유지한다. 터널 감시는 Enable 때 즉시 깨우며 재시도 지연과 인증 검사는 유지한다.
- `bench/Test-McpStartup.ps1`은 격리 설정·임시 포트로 시작/충돌/재시도/비활성화/중복 방지와 게이트웨이 선택을 검증한다. 운영 서비스·작업·설정을 시험 목적으로 변경하지 않는다.

## 100MB 초과 브라우저 파일 업로드 개선 (v1.9.6)

- 웹 8MiB 초과 파일 업로드는 반드시 2MiB씩 multipart 분할 전송한다. Cloudflare 등 프록시가 100MB 단일 요청을 거부할 수 있다. 화면 WebSocket과 분리하여 파일 큐·기존 다운로드는 유지한다.
- FileChunkUpload 서버는 기존 인증 세션과 X-RC-Upload: 1 헤더를 요구하며, 업로드 ID 소유권, offset, 실제 수신 크기, 조각 SHA-256 검증 뒤에만 완료 위치를 갱신한다. 파일 최종 저장도 기존 파일을 덮어쓰지 않는다.
- 브라우저는 서버 상태 조회를 이용해 연결 유실 후 재개하고 성공할 때만 업로드 ID를 삭제한다. 사용자 취소 시 미완료 서버 데이터를 정리하고 완료 결과는 멱등이어야 한다.
- Bridge.Http에서 분할 업로드 헤더를 하위 PC로 전달하고 소켓 읽기 유휴 제한을 120초로 유지한다. 작업공간은 권한 제한이 아님. 상세: docs/large-upload-196.md.
- Test-Upload.ps1 및 UploadChunkHttpTest.js에서 격리 HTTP 130MiB, 100MB 요청 프록시, 조각 무결성, 재개, 중복 전송, 취소를 확인한다. v1.9.8부터 Chrome 도우미로 SYSTEM에서도 실제 비보안 HTTP 브라우저 시험을 실행한다. 시험이 실행되지 않으면 통과로 보고하지 않는다.

## 웹 원격 프라이버시 화면 (v1.9.5)

- 로그인된 `/ws`의 고정 `privacy` 명령만 물리 모니터 가림을 제어한다. HTTP의 비인증 가림 API는 만들지 않는다. 각 연결에 내부 토큰을 부여하고 가림을 켠 소켓이 끊기면 반드시 해제한다. 다른 인증 세션은 가림을 중지할 수 있지만 소유권을 탈취할 수 없다.
- `PrivacyScreen.cs`의 Opaque Layered/TopMost WinForms 창에서 WDA_EXCLUDEFROMCAPTURE(Windows 10 2004 이상)를 적용하고 확인한다. 캡처 스레드는 그대로 유지하며 물리 디스플레이의 전원을 끄지 않는다. PC의 기본 데스크톱(Default)에서만 시작한다.
- 실패 시 가림 성공을 주장하지 않으며 `Ctrl+Alt+Shift+F12` 긴급 복구, 세션 종료 및 서버 종료 복구, 다중 모니터 갱신을 유지한다. 트레이의 시작 알림을 재도입하지 않는다.
- bench/Test-PrivacyScreen.ps1, Test-StreamServer.ps1, Test-Control.ps1은 가림 창을 실제로 만들지 않고 테스트한다. 실제 그래픽 드라이버/가림 화면/원격 캡처 동작은 별도 수동 검증이 필요하다. 상세: docs/privacy-screen-195.md.

## PC 부팅 첫 텔레그램 접속 알림 (v1.9.4)

- `StartupNotify`는 SYSTEM 대리 프로세스에서 시작한다. `TunnelGuard.Healthy()`의 외부 공개 주소 왕복 검증 후 현재 화면/MCP 주소와 PC·원격계정·SSHTunnel 정보를 전송하며, 부팅 때 주소가 바뀌었으면 이전 주소를 함께 표시한다.
- `Win32_OperatingSystem.LastBootUpTime` 기반 부팅 ID와 chat ID를 `tg_boot_notice`에 보존한다. 서비스/에이전트/터널 재시작 알림 중복을 방지하고 다른 수신자 설정을 구별한다. 부팅 알림 성공 시 별도의 주소 변경 메시지를 중복 전송하지 않는다.
- 120초 내 접속 검증이 없으면 미확인 주소를 성공으로 주장하지 않고 대기 메시지를 보낸다. 나중에 공개 주소가 검증되면 완료 메시지를 보낸다. 실패한 전송은 완료로 기록하지 않는다.
- 토큰·비밀번호·SSH 인증키를 전송하거나 로그에 남기지 않는다. Windows 트레이 시작 알림을 다시 켜지 않는다. 실제 Telegram을 호출하지 않는 `bench/Test-StartupNotify.ps1` 및 기존 `bench/Test-NotifyMessages.ps1`를 유지한다.

## 업데이트 설치 파일 잠금 (v1.9.3)

- 이전 EXE의 텔레그램 상수 메타데이터는 `ReflectionOnlyLoad(File.ReadAllBytes(...))`로 읽는다. `ReflectionOnlyLoadFrom`은 설치 엔진 안에서 파일 잠금을 유지해 후속 EXE 교체를 실패시키므로 복원하지 않는다.
- 메타데이터 확인 중 구버전 본체·정적 생성자·속성 getter를 실행하지 않는다. 기존 DPAPI 자격 증명과 관리자/ACL 검증을 보존한다.
- `bench/Test-InstallerUpgrade.ps1`와 `-BuiltSetup`으로 같은 프로세스에서 이전 EXE 조회 → 교체/삭제를 검증한다. 후자는 실제 배포 엔진의 추출과 내장 본체 해시를 확인하며 운영 서비스·설정은 변경하지 않는다.
## MCP 작업공간 의미 (v1.9.2)

- `mcp_roots`는 기존 작업공간을 보존하는 저장 키다. 권한/허용 경로로 해석하거나 폴더 밖 접근을 차단하지 않는다. 첫 폴더는 생략된 cwd의 기본값이다.
- 상태 응답은 `workspace_directories`, `default_working_directory`, `workspaces_restrict_access:false`를 사용한다. `allowed_roots`라는 오해를 주는 출력은 복원하지 않는다.
- 실제 Windows 실행 계정의 권한과 인증·활성화 설정을 따른다. 파일 도구의 로컬 절대 경로·reparse 검증, 덮어쓰기 SHA-256, 전송 소유권은 유지한다.
- `ACCESS_DENIED`, `NOT_FOUND`, `INVALID_ARGUMENT`, `CAPABILITY_DISABLED`를 구분하고 폴더 목록만으로 권한 부족을 추측하지 않는다. LAN/웹 initialize 안내·도구 설명·UI·배포 스킬을 함께 유지한다.

## 보안 설정 / 자격 증명 경계 (v1.9.1)

- 아래 과거 기록의 Users:Modify 및 토큰 읽기 허용 설명은 더 이상 적용되지 않는다. `ConfigProtection`은 설치/서비스 공통 ACL 구현이다. 공용 루트·settings.txt·백업/임시 파일은 SYSTEM/Administrators만 수정한다. credentials는 읽기도 동일하게 제한한다.
- 인증/MCP/터널 정책을 사용자 UI 파일에서 읽거나 exe 옆/임시 폴더로 폴백하지 않는다. 권한/소유자/경로 검증 실패는 기본 인증으로 대체하지 않는다. 기존 비밀번호·DPAPI 암호문은 보존한다.
- 일반 UI는 읽기 전용 정책과 별도 사용자 창 위치 설정을 쓴다. 정책 변경은 `--admin-ui` UAC 경로에서 수행하며 명령줄로 비밀번호를 전달하지 않는다. 관리자 UI는 사용자 쓰기 가능한 UI 파일에 쓰지 않는다.
- NotifyBroker는 로컬 대화형 호출자의 `status`/`send-addresses`만 허용한다. 수신자·본문·토큰은 IPC 입력/출력에 포함하지 않는다. 테스트는 합성 발송 콜백만 사용한다.
- `bench/Test-SecurityPolicy.ps1`: 격리 폴더 + 기존 대화형 사용자의 비관리자 토큰으로 수정 전 재현/수정 후 거부/정상 로그인을 검사한다. 계정이나 운영 서비스는 만들거나 변경하지 않는다. 토큰을 확보하지 못하면 실패로 보고한다.
- `build/Use-GoToolchain.ps1`과 세 go.mod의 Go 1.27.3을 함께 유지한다. helper 빌드 버전 검증을 우회하지 않는다. npm은 lockfile로 설치하고 `npm audit fix --force`를 사용하지 않는다.

## GPU 영상 / JPEG 호환 경로 (v1.9.0)

- `video-helper`는 인증된 뷰어별 전용 stdio 협상만 받는다. 별도 제어 HTTP 포트를 열거나 브라우저가 FFmpeg 경로·명령 인자를 지정하게 하지 않는다.
- 브라우저의 첫 표시 확인 전에는 JPEG를 중단하지 않는다. ICE 실패·영상 정지·화면 변경·숨김·보안 데스크톱·연결 해제 시 세션 Job Object로 자식까지 종료하고 JPEG 전체 갱신으로 돌아간다.
- FFmpeg H.264는 인밴드 SPS/PPS(`-flags -global_header`, `dump_extra`)와 1초 IDR을 유지한다. RTP 번호·시각은 비트레이트 재시작을 넘어 이어 가고 이전 인코더의 잔여 패킷은 버린다.
- Desktop Duplication의 move 목적지와 dirty 영역을 함께 읽는다. malformed 메타데이터는 전체 갱신으로 처리한다. 작은 전송 예산에서 1024픽셀 타일을 강제하지 않는다.
- `build/Build-Video.ps1`은 LGPL FFmpeg 아카이브와 EXE 해시, Go 모듈 고정값을 검증한다. 실제 자격 증명·장비 화면을 테스트 데이터로 넣지 않는다.
- `bench/MediaTest.js`, `bench/Test-VideoSession.ps1`, `video-helper/*_test.go` 및 기존 Control/Stream/Viewer 검사를 유지한다. GPU·브라우저 통합 검사는 명시적 환경 변수로만 실행하며 합성 패턴을 쓴다.
- 결과·범위는 `docs/video-performance-190.md`를 참조한다. loopback 합성 화면 결과를 실제 WAN 지연으로 보고하지 않는다. TURN은 자동 구축하지 않는다.

## Inno Setup / 텔레그램 입력 (v1.8.22)

- 공개 `dist/WorkBridge_Setup.exe`는 `installer/WorkBridge.iss`의 Inno 마법사다. `WorkBridge_SetupEngine.exe`는 기존 설치·제거·웹/LAN 설정과 패키지 엔진이며, 중복 제거 등록을 만들지 않는다. 패키지/IL 회귀 검사는 엔진을 읽는다.
- 토큰·chat_id는 선택 입력이며 빈 값은 기존 값을 보존한다. 명시 입력만 갱신한다. 토큰을 명령줄·설치 로그·공개 설치물에 넣지 않는다. Inno 입력은 관리자/SYSTEM 전용 임시 폴더로 전달하고 읽은 뒤 삭제한다.
- 토큰 저장은 `TelegramCredentials.SaveTo`의 DPAPI·소유자/ACL 검사·원자적 교체를 사용한다. 환경 변수 충돌/손상/권한 오류를 미등록으로 취급하지 않는다.
- 사용자가 명시적으로 요청한 개인용 PS1은 `tools/Export-TelegramToken.ps1`로 생성할 수 있다. 실제 토큰은 생성된 개인 파일에만 들어가며 소스/릴리스에는 포함하지 않는다. CMD는 해당 실행에만 RemoteSigned를 적용하고 영구 정책·그룹 정책을 변경하지 않는다.
- `bench/Test-TelegramSetup.ps1`은 가짜 토큰으로 입력·선택 설치·암호화·충돌 보존·원자적 교체·권한 거부·입력란 마스킹을 검증한다. 실제 메시지는 전송하지 않는다.

## 안전한 MCP 클라이언트 등록 (v1.8.21)

- LAN 연결 복사 창은 Claude Code 안전 등록(PowerShell)을 기본 형식으로 사용한다. 서버명은 영문으로 시작하며 숫자만 있는 포트 표기는 거부한다.
- 이름/URL/선택 콜백 포트는 별도 값과 인자 배열이다. /register 응답이나 오류 문자열을 client_id/서버명으로 재사용하지 않는다. 옵션은 모두 이름 앞에 위치한다.
- 기존 설정 조회 오류를 미등록으로 취급하지 않는다. 동일 설정은 중복 등록하지 않고, 충돌은 자동 삭제/덮어쓰기 없이 중단한다. 모든 CLI 종료 코드와 등록 후 URL/HTTP 타입을 검증한다.
- 인증 실패 시 임의 대체 등록/삭제/로그인을 이어서 실행하지 않는다. 스크립트 등록 완료는 OAuth 로그인 완료와 다르다.
- 템플릿은 SetupLanMcp.cs의 SafeMcpRegistration.Template이며 tools/Register-WorkBridgeMcp.ps1은 독립 배포본이다. 두 내용을 함께 유지하고 자동 시험에서 일치 여부를 확인한다.
- 제공된 터널 주소의 구체값과 비밀은 AGENTS에 기록하지 않는다. 외부 에이전트가 래퍼를 우회한 직접 CLI 실행까지 이 서버가 차단할 수는 없다.

## 시작 트레이 알림 제거 (v1.8.21)

- MainForm의 자동 시작(--tray) 알림 예약 플래그와 AnnounceTray 호출을 제거한다. Windows 전체 알림 설정은 변경하지 않는다.
- 트레이 아이콘/더블클릭 열기/접속자 상태, 수동 실행 창, 닫기·주소 복사 안내 및 오류/텔레그램 알림은 유지한다.
- bench/Test-StartupQuiet.ps1에서 실행 파일 IL과 소스를 검사하고 Test-NotifyMessages.ps1에서 기존 텔레그램 메시지 회귀를 검사한다.
- OAuth loopback(v1.8.20), 다중 IP/공개 CA 안내 및 보안 패키징 변경을 보존한다.

## Claude Code OAuth loopback (v1.8.20)

- 외부 WebMCP도 Claude Code의 HTTP localhost/127.0.0.1/[::1] callback을 허용한다. LAN은 계속 루프백 전용이며 CIMD fetch를 하지 않는다.
- callbackName의 공식 웹 콜백과 로컬 콜백 분류를 등록/인증/복귀 경로가 함께 사용한다. 임의 redirect, 사설 IP, query/fragment/userinfo를 허용하지 않는다.
- SDK의 루프백 포트 변경 검사는 유지하고 토큰 교환은 실제 인증 요청의 redirect_uri에 결합한다. PKCE S256, state, CSRF, client_id/resource 검증을 해제하지 않는다.
- 회귀 검사는 web-mcp/test/native-oauth.test.mjs와 browser-login.test.mjs에 있으며 docs/oauth-loopback-1820.md를 참조한다.
## 2026-10-15 Defender 조사 / v1.8.19

- Sabsik 탐지의 실제 원인과 오탐 여부는 미확정이다. 과거 백신/평판 설명을 현재 실측 결론으로 인용하지 않는다.
- Defender 예외 등록·비활성화·정의 롤백·격리 복원으로 우회하지 않는다. HomePC의 MAPSReporting=0과 실패한 클라우드 연결은 로컬 검사 한계이며, 조사 중 이 설정을 변경하지 않았다.
- 봇 토큰을 소스·EXE·기본 설치 파일에 내장하지 않는다. 실행 환경 또는 PC별 DPAPI 저장소를 읽는다. 업데이트는 구버전 상수 메타데이터만 읽어 기존 토큰을 보존한다. 토큰 재발급·설정 초기화는 하지 않는다.
- 다운로드는 build/dependencies.json의 공식 고정 해시, Node 발급자 서명, npm lockfile integrity를 검사한다. VDD는 고정 파일명/해시/서명만 허용한다. 디스크에 남은 임의 설치 스크립트 실행과 드라이버용 루트 인증서 추가를 되살리지 않는다.
- Go 모듈을 빌드 중 tidy하지 않는다. 보안 분석을 위해 Go 심볼 표를 보존한다. build/Write-BuildManifest.ps1의 입력·출력·내장 리소스 해시 증빙을 유지한다.
- 상세 및 원 신고 PC 증거 수집: docs/defender-investigation-20261015.md, bench/Collect-DefenderEvidence.ps1. 실제 신고 PC, 클라우드 판정, 독립된 깨끗한 Windows VM 설치 검증은 아직 필요하다.
## LAN 다중 IP 및 연결 설정 복사 (v1.8.18)

- LAN 설정은 기본 `mcp_lan_address`와 전체 `mcp_lan_addresses`를 보존한다. NIC 순서가 달라져도 저장한 기본 IP를 임의로 바꾸지 않는다. 실제 할당된 IPv4만 적용하고 서버 IP와 허용 클라이언트 CIDR을 구분한다.
- 적용 성공 후에만 해당 설정 snapshot으로 연결 명령·JSON·TOML을 복사한다. CA URL은 `/ca/WorkBridge-LAN-CA.crt`, 표시 SHA256은 공개 PEM 파일 바이트의 SHA256이다. 비밀번호·개인 키·프록시 키는 안내에 포함하지 않는다.
- `gateway.mjs`의 LAN `publicUrls`는 명시 Host만 허용하고 IP별 issuer/resource/OAuth·전송 상태를 분리한다. 기존 `data/auth-state.bin`, `clients.json`과 추가 `data/lan-origin-<SHA256(origin)>/` 저장소를 업데이트·재적용에서 보존한다.
- Caddy는 각 IP의 `tls internal`과 실제 연결 local IP로 인증서를 선택한다. 공유 HTTPS에 기본 IP의 `default_sni`를 다시 넣으면 SNI 없는 다른 IP 클라이언트의 인증서가 어긋난다. CA 파일은 정확한 GET/HEAD 경로와 클라이언트 CIDR 검사 아래에서만 제공한다.
- `web-mcp/test/lan-multi.test.mjs`는 IP별 OAuth·전송·기존 인증 유지·공유 제한을 검사한다. `bench/Test-LanWebMultiAddress.ps1`는 격리 loopback 두 IP의 엄격 no-SNI TLS·CA 파일/SHA256·공유 HTTPS를 검사한다. `bench/Test-LanConnection.ps1`는 실제 생성 설정과 성공/실패 상태를 검사한다. 프로덕션 NIC나 신뢰 저장소는 테스트를 위해 변경하지 않는다.

## 터널 주소 유지 및 알림 (v1.8.17)

- SSHTunnel 1.5.0 이상 SDK와 고정 서비스 식별자 workbridge을 유지한다. 실행 계정의 저장된 식별키를 삭제하거나 빌드·설치 시 초기화하지 않는다.
- Notify.ConnectionIdentity()는 PC명, 원격제어 로그인 ID, SSHTunnel 장비명·계정·서버를 알림에 표시한다. 비밀번호·인증키는 표시하지 않는다. SYSTEM은 로그인 ID가 아니다.
- 화면 주소 변경 알림은 이전/변경 주소를 표시한다. MCP 자동 알림은 같은 수신자에게 성공적으로 보낸 이전 주소를 함께 표시한다. 중복 방지·실패 재시도와 공개 접속 확인을 보존한다.
- bench/Test-NotifyMessages.ps1는 PC·계정 식별, 자격 증명 제외, 이전/새 주소, Tailscale의 이전 SSH 설정 제외를 검증하며 실제 메시지는 전송하지 않는다.

## 터널 주소 유지 (v1.8.16)

- 소스 SDK는 프로젝트의 형제 폴더 `SSHTunnel` 한 곳의 1.5.0 이상을 사용한다. 빌드에서 identity.go를 확인한다.
- helper는 Identity를 workbridge로 고정한다. 내부 MCP 프록시의 임시 포트, 화면 포트, 표시 이름으로 신원을 만들지 않는다.
- 식별키는 SDK 기본 실행 계정 설정 폴더에 유지한다. 설치/업데이트에서 삭제하거나 재발급하지 않는다. 구형 클라이언트 최초 전환 때만 새 주소가 한 번 발급된다.
- Test-SshTunnel.ps1의 38개 검사와 Test-SshPrivateMcp.ps1의 10개 검사로 프로세스 재시작, 포트/이름 변경, 실제 SSH 재연결, MCP 임시 포트 변경 뒤 주소 및 OAuth 유지가 확인되었다. 시험 신원은 임시 APPDATA로 격리한다.
## LAN IP / 폐쇄망 WebMCP (v1.8.15)

- `SetupLanMcp.cs`, `SetupLanForm.cs`는 독립 LAN 설정을 제공한다. `/lan-web-settings`는 본체 재설치 없이 적용한다.
- 기본 HTTPS 443, 내부 loopback 중계 59338. `mcp_lan_*` 설정은 외부 `mcp_web_*`와 별개다. 접속 URL은 `https://LAN_IP/mcp`이며 기본 포트를 생략한다.
- `web-mcp/Install-LanWebMcp.ps1`는 CA를 오프라인 생성하고 LocalService 예약 작업을 등록한다. 공개 CA만 클라이언트에 내보내며 개인 키·프록시 키·인증 상태는 보호된 폴더에 보존한다.
- `gateway.mjs`의 `mode:lan`은 IPv4 IP HTTPS, 명시된 접속 CIDR, DCR + PKCE 및 클라이언트 loopback callback만 허용한다. 공식 클라우드 CIMD도 조회하지 않는다.
- 외부 DDNS와 LAN이 443을 함께 쓰면 소유 HTTPS 서비스에서 SNI/Host를 분기한다. `LanWebMcpConfig.ps1`은 관리 블록만 합치고 제거한다. 외부 모드를 중지할 때 LAN HTTPS를 독립 작업으로 유지한다.
- CA와 인증 키는 LAN 갱신에서 보존한다. 동일 실행 이미지는 덮어쓰지 않아 Windows 종료 직후 이미지 잠금을 피한다.
- `test/lan.test.mjs`는 실제 NIC IP의 HTTPS, TLS 검증, 로컬 callback 브라우저 로그인, 공식 SDK, 파일 SHA-256, 재시작/갱신/해제를 검사한다. `bench/Test-LanWebInstall.ps1`는 OS 작업/방화벽/서비스 cmdlet을 fixture로 치환하고 실제 Node/Caddy 설치·갱신·공유·중지를 격리 검사한다.
- 폐쇄망 기능은 로컬 MCP 클라이언트용이다. 클라우드 ChatGPT/Claude가 사설 IP에 직접 접속하거나 인터넷 없이 모델을 실행한다는 뜻은 아니다. 상세: `docs/webmcp-lan-offline.md`.

# 원격제어 (WorkBridge) v1.8.14


## 프라이빗 터널 MCP (v1.8.14)

- 웹 설정에서 프라이빗 터널 주소 자동 연결을 명시적으로 선택한다. DDNS 수동 주소는 보존하고 화면 터널 선택만으로 MCP 설정을 바꾸지 않는다.
- `sshtunnel-client/mcp.go`가 같은 발급 HTTPS 주소의 정확한 MCP·OAuth·discovery·전송 경로를 loopback 인증 중계로 라우팅한다. 화면/WebSocket 경로를 유지한다. 프록시 키는 stdin으로만 전달하고 화면 서버에는 전달하지 않는다. SSH 지문 검증과 서버가 생성한 Host·HTTPS·단일 클라이언트 IP 검사를 유지한다. SSHTunnel 서버는 수정하지 않는다.
- `PrivateMcp.cs`가 SYSTEM의 40초 주소 handoff를 10초마다 갱신한다. 별도 `WorkBridgePrivateMcp` LocalService 작업과 `private-server.mjs`는 주소 만료/변경에 따라 OAuth issuer를 구성한다. 공개 HTTPS 확인 후 URL/플러그인/기존 주소 알림에 반영한다. 새 랜덤 주소에서는 앱의 주소 재등록과 OAuth 로그인이 필요하다.
- `bench/Test-PrivateMcp.ps1`, helper Go 테스트, `web-mcp/test/private.test.mjs`, `bench/Test-SshPrivateMcp.ps1`에서 설정 보존·지연 완료·주소 변경·실제 SSH 경로의 OAuth·파일 전송을 격리 검증한다.

## WebMCP 전송 (v1.8.13)

- 기본 연결은 로컬·외부 공통 HTTPS `/mcp`이다. stdio 연결기는 기존 호환용으로만 유지한다. McpForm은 WebMCP URL 복사와 웹 설정을 제공한다.
- `McpTransfers.cs`: 인증 쿠키 소유의 파일/폴더 임시 업로드, 256KiB 조각, SHA-256, 명시적 완료, 덮어쓰기 백업, 24시간 업로드 재개. 파일 4GiB, 폴더 8GiB, 항목 10000, 동시 전송 32개. 폴더 다운로드 준비는 백그라운드에서 ZIP을 만든다. 심볼릭 링크·junction은 허용하지 않는다.
- `web-mcp/transfers.mjs`와 `transfer-client.mjs`: OAuth 연결에서 일회용 5분 링크 → 보안 쿠키의 1시간 브라우저 전송 화면. CSRF와 동일 Origin을 검사하며 다른 인증 연결의 전송에 접근하지 않는다. 브라우저 업로드는 스트리밍 SHA-256, 분할 업로드, 중단 후 수동 재개를 쓴다. 다운로드는 loopback 경로만 중계하며 Range를 지원한다.
- 공개 Tailscale 공유 경로에도 `/files` 관련 정확한 경로를 라우팅한다. 기존 화면 경로는 보존한다. 빌드와 패키지 검사에 두 전송 모듈을 포함한다.
- `web-mcp/test/transfers.test.mjs`가 실제 Windows fixture 및 브라우저/HTTPS에서 전송·재시작·무결성·인증·범위를 검증한다. 운영 서비스/계정/포트는 변경하지 않는다.

## SSHTunnel 웹 연결 (v1.8.11)

- 프라이빗 연결은 형제 폴더 `SSHTunnel` 1.5.0의 `pkg/tunnel` SDK를 사용한다. `protocol: http`로 랜덤 HTTPS URL을 발급받으며 고정 reverse 포트·OpenSSH·known_hosts를 쓰지 않는다.
- `sshtunnel-client/`와 `빌드_sshtunnel.ps1`에서 전용 helper를 빌드한다. `빌드.ps1`은 helper를 먼저 빌드해 본체에 임베드한다. `SshHelper.cs`는 SHA-256 확인과 보호된 실행 폴더를 사용한다.
- 연결 설정은 주소·SSH 포트(신규 기본 2222)·계정·인증키·SHA256 지문·터널 이름이다. 인증키는 DPAPI 두 사본으로 저장하고 helper stdin으로만 전달한다. 발급 URL을 수동 설정으로 대체하지 않는다.
- SSHTunnel 1.5.0 이상에서 고정 서비스 식별자를 사용하여 실제 SSH 종료·helper 재시작·MCP 임시 포트 변경 후에도 저장된 신원과 URL을 재사용한다. DNS·443·인증서 실패는 살아 있는 SSH와 발급 주소를 보존한다. 외부 `/ping` 확인 후에만 주소 알림을 보낸다. 서버의 와일드카드 DNS·HTTPS 개통은 별도이며 다른 프로그램의 80/443을 건드리지 않는다.
- `bench/Test-SshTunnel.ps1`은 실제 SSHTunnel 서버, 일회용 인증키·호스트 키, 임시 폴더·루프백 포트로 HTTP·WebSocket·전송·지문/계정 거부·주소 재발급·중지·취소를 검증한다. 운영 설정과 서비스는 수정하지 않는다.

## LAN MCP (v1.7.0)

- v1.8.10 Tailscale 자동 MCP도 기본 443을 선택할 수 있다. 같은 tsnet 443 리스너에서
  화면·파일·화면 로그인 경로는 기존 본체로, `/mcp`·OAuth·discovery 경로만 인증 중계로 보낸다.
  주소/플러그인/알림에는 `:443`을 생략한다. 기존 8443/10000 선택과 직접 입력 주소는 유지한다.
  새 자동 연결의 기본값은 443이며, 저장된 포트는 사용자가 변경하기 전까지 보존한다.
  `bench/Test-TailscalePublic.ps1`은 기본 443의 동일 화면/MCP 주소와 두 앱 OAuth를 별도 임시 노드로 검증한다.

- v1.8.9 웹 Caddy는 HTTP/1.1·HTTP/2만 제공하고 `Alt-Svc: clear`로 기존 HTTP/3 캐시를 해제한다.
  실제 공개 Claude 로그인 페이지를 HTTP/3로 반복 요청하면 `HTTPS proxy required` 403이 간헐적으로 발생했다.
  프록시 키·Host·HTTPS·클라이언트 IP 검사를 완화하지 않는다. 포트와 홈페이지 루트 이동도 유지한다.
  `bench/Probe-WebMcpBrowser.mjs --quic`은 격리 브라우저로 재현하고 기본 모드는 수정 후 반복 확인한다.
  `bench/Repair-WebMcpHttp3.ps1`은 소유 Caddy의 설정만 사전 검증·백업 후 적용하며 Node/OAuth 세션은 유지한다.

- v1.8.8 직접 입력 웹 연결은 [기본 HTTPS 포트(443) 사용] 선택을 지원한다. 주소에서는 `:443`을 생략한다.
  선택 해제 시 기존 사용자 지정 포트를 복원한다. 직접 입력/Tailscale 전환 시에도 선택을 보존한다.
  기본 사용자 지정 포트는 59334이며 Tailscale 자동 MCP는 계속 8443/10000이다.
  기존 소유 Caddy의 443 홈페이지 루트 이동은 같은 사이트에서 MCP 경로와 함께 보존한다.
  다른 프로그램의 443은 중지하거나 변경하지 않고 사전 검사에서 거부한다. 인증서 자동 발급은 하지 않는다.
  `bench/Test-WebMcpPorts.ps1`은 실제 생성 설정을 격리 포트로 옮겨 홈페이지/OAuth/MCP 동시 응답을 검사한다.

- v1.8.7은 웹 설정에서 **Tailscale 주소 자동 연결을 명시적으로 선택한 경우에만** 생성된 주소를
  MCP URL/플러그인에 반영한다. 화면용 Tailscale 사용만으로 직접 입력 MCP를 변경하지 않는다.
  직접 입력 모드는 `.ts.net` 주소도 그대로 보존한다. 모드 전환 중 늦게 끝난 자동 작업은
  `Config.SetManyIf`의 파일 잠금 아래 조건 검사로 수동 설정/플러그인 덮어쓰기를 막는다.
  같은 tsnet 노드의 화면 443은 유지하고 MCP는 8443 또는 10000을 쓴다. 로컬 중계 기본 포트는
  59335이며 지정 가능하다. `tsproxy/`와 `빌드_tsproxy.ps1`에서 전용 helper를 빌드한다.
  `WorkBridgeTailscaleMcp` 별도 LocalService 작업은 SYSTEM의 짧은 유효기간 주소 파일을 읽고
  공개 URL이 바뀌면 OAuth를 다시 구성한다. DDNS/Caddy/공유기 설정은 변경하지 않는다.
  공개 MCP 확인 후 텔레그램 자동 알림(성공한 주소 중복 방지), 알림 창의 [접속 주소 보내기]를 지원한다.
  `bench/Test-TailscaleMcp.ps1`은 직접 입력 보존·지연 완료·알림 실패 재시도·UI 버튼을 격리 검증한다.
  `bench/Test-TailscalePublic.ps1`은 별도 임시 노드와 가짜 PC로 공개 HTTPS 및 두 앱 OAuth 폼을 시험한다.

- v1.8.6 웹 연결은 설치 시 기본 미선택이다. 미선택이면 주소·포트·인증서 검증과 개통을 건너뛰고
  본체/LAN 패키지만 설치한다. 신규 웹 플러그인은 나중에 주소가 정해졌을 때 생성하며 기존 것은 보존한다.
  본체 [LLM / MCP 설정] → [웹 ChatGPT / Claude 설정]은 설치된 `uninstall.exe /web-settings`를 연다.
  이 모드는 본체 재설치 없이 웹 연결만 설정한다. `bench/Test-SetupOptionalWeb.ps1`로 빈 주소 설치,
  선택 전환, 기존 플러그인 보존, 나중 설정 및 다른 설정 보존을 격리 폴더에서 검증한다.

- v1.8.5 설치/제거 창은 `SetupLayout.cs`에서 DPI와 Windows 텍스트 크기에 맞춰 배치한다.
  본문은 세로 스크롤, 실행 버튼은 하단 고정이며 화면 작업 영역을 넘지 않는다.
  고정 좌표/높이로 새 항목을 추가하지 말고 `Row()`에 등록한다.
  `bench/Test-SetupLayout.ps1 -BuiltSetup`은 설치/제거/웹 설정 창을 30개 배율/화면 조건으로 검사한다.
  이 검사는 설치나 OS 디스플레이 설정 변경 없이 수행한다.

- v1.8.4 웹 OAuth는 ChatGPT와 Claude의 정확한 공식 callback/CIMD만 허용한다.
  Claude: `https://claude.ai/api/mcp/auth_callback`, `https://claude.ai/oauth/mcp-oauth-client-metadata`.
  로그인과 복귀 화면은 해당 앱 이름을 표시한다. Claude 원격 커넥터는 HTTPS 주소 등록, MCPB는 별도 LAN 확장이다.
  두 앱 각각 브라우저 자동/수동 복귀·PKCE·PC 정보 조회와 서로의 토큰 사용 거부를 시험한다.

- v1.8.3 웹 로그인은 성공 문서를 먼저 표시한 뒤 ChatGPT로 이동한다. 자동 이동과 수동 버튼을 실제 브라우저로 시험한다.
  Setup HTTPS 포트는 지정 가능(기본 59334). 80/443 자동 인증서 발급은 사용하지 않고 기존/선택 PEM 인증서를 쓴다.
  공유기 지정 포트 전달과 인증서 갱신은 별도다. 기존 홈페이지 복구 경로는 보존한다.
  포트/인증서 사전 검사 실패 시 본체와 실행 중인 웹 서비스를 멈추지 않는다.

- 선택적 웹 연결은 `web-mcp/`의 별도 Node OAuth 중계와 Caddy HTTPS를 쓴다.
  `빌드_setup.ps1`이 웹 중계 ZIP도 빌드해 Setup EXE에 포함한다. 빌드에서는 설치하지 않는다.
  원격제어 본체/LAN 포트와 화면 터널은 바꾸지 않는다. 상세: `web-mcp/README.md`.
  비밀번호는 저장하지 않는다. MCP 인증은 `McpSessions.cs`의 Windows DPAPI 저장과 웹 `auth-state.mjs`의 AES-256-GCM 저장으로 재시작 후 복원한다. 화면 Auth.cs는 기존 8시간 정책을 유지한다. 로그아웃·비밀번호 변경 시 해제하고, 일시적인 통신 실패·5xx는 refresh token을 소모하거나 인증을 폐기하지 않는다.
  Setup은 `plugins/WorkBridge_WebPlugin.zip`을 입력 DDNS로 자동 생성한다.
  설치 창의 웹 연결 선택 시 HTTPS/자동 실행도 설치한다. ZIP 생성과 외부 개통은 별도 상태다.
  `bench/Test-SetupWebMcp.ps1`이 완성된 Setup의 리소스·실제 파일 배치를 격리 폴더에서 검증한다.
  웹 로그인은 실제 브라우저 폼으로 검증한다 (`web-mcp/test/browser-login.test.mjs`).
  `no-referrer`는 폼 POST의 Origin을 null로 만들어 로그인을 막는다. `same-origin`을 사용한다.
  CSP `form-action`은 303 이동도 검사하므로 정확한 ChatGPT callback을 함께 허용한다.
  같은 DDNS의 다른 HTTP 포트를 함께 쓰므로 HSTS를 켜지 않는다. HSTS는 포트별 설정이 아니다.
  v1.8.2는 `max-age=0`으로 이전 배포가 브라우저에 남긴 정책까지 해제한다.

- `McpHost.cs`는 HTTPS 중계 전용 localhost 처리기다. 파일·전송·명령 권한과 인증 검증은 유지한다.
- `McpTools.cs`, `McpProcesses.cs`의 작업공간은 기본 위치이며 접근 제한이 아니다. 작업당 1시간, 동시 8개, 출력 최근 128Ki 문자와 Job Object 자식 정리를 유지한다.
- `빌드_setup.ps1`은 본체와 WebMCP를 포장한다. 모든 배포물은 dist에만 둔다.
- `bench/Test-Mcp.ps1`은 격리 설정으로 실제 Web MCP 도구를 검증하며 운영 설정/서비스를 변경하지 않는다.

웹브라우저만으로 이 PC 를 보고 조작하는 프로그램. 받는 쪽은 아무것도 설치하지 않는다.
만드는 이야기가 아니라 **이미 동작하는 물건**이다. 아래는 그 구조와, 만들면서 실제로
부딪힌 것들의 기록이다.

합격 기준은 **빠르고 정확하게** (`요구사항.md`). 추측으로 고르지 말고 **재고 결정할 것.**

---

## 실행 모드 — exe 하나가 넷으로 동작한다

| 인자 | 하는 일 |
|---|---|
| (없음) | 창. 설정과 상태. **창이 뜬다** |
| `--tray` | 창 없이 트레이만. 로그인 자동 실행이 이걸 쓴다 |
| `--agent` | 대리 프로세스. 화면·입력·웹서버 전부 여기. 창 없음 |
| `--service` | 서비스. 대리 프로세스를 사람 세션에 밀어 넣는 일만 |
| `--install` / `--uninstall` / `--startsvc` | 서비스 등록·제거·시작 (관리자 권한) |

### 왜 서비스 + 대리 프로세스인가

잠금 화면(Winlogon 데스크톱)은 **SYSTEM 만** 열 수 있다. 보통 권한 프로그램은 그 화면을
캡처하지도, 거기에 키를 넣지도 못한다. 권한 문제라 코드로 우회가 없다.

그런데 서비스는 세션 0 에 갇히고 세션 0 에는 화면이 없다. 그래서:

```
서비스 (세션 0, SYSTEM)
   └─ 대리 프로세스 (사람이 있는 세션, SYSTEM)   ← CreateProcessAsUser + 토큰 세션 변경
        ├─ Desktops.Sync()  캡처·입력 직전에 지금 떠 있는 데스크톱으로 옮겨 붙음
        ├─ 화면 캡처 + 마우스/키보드
        ├─ HTTP/WebSocket 서버
        └─ tsproxy (외부망)
```

잠기거나 풀려도 **프로세스를 다시 띄우지 않는다.** 스레드만 옮겨 붙으므로 브라우저
연결이 안 끊긴다.

---

## 파일

```
src/
  Program.cs       창(MainForm) + Main 진입점 + 모드 분기
  ServiceHost.cs   서비스 본체, 대리 프로세스 관리, 세션 감시, 설치/제거
  Agent.cs         대리 프로세스. 설정 변경 추적(포트/비밀번호), 상태 파일
  Win.cs           세션 열거·선택, tscon, 토큰 복제, 서비스 제어 관리자 P/Invoke
  Desktops.cs      Default ↔ Winlogon 데스크톱 전환
  ScreenSource.cs  타일 분할 + 지문 비교 + JPEG. 축소 캡처. 커서 상태
  DesktopDup.cs    DXGI Desktop Duplication (COM 직접 선언). 실패하면 GDI 로 폴백
  Native.cs        BitBlt/StretchBlt/커서/DPI/SendInput
  InputInjector.cs 마우스·키보드 주입. 모든 SendInput 이 Desktops.Sync() 를 거침
  Display.cs       해상도 읽기/바꾸기. 모니터 없는 PC 대응
  Firewall.cs      포트에 맞춰 방화벽 규칙 유지
  Server.cs        HTTP 라우팅 + WebSocket + 스트림 루프
  WebSocket.cs     직접 구현 (핸드셰이크 + 프레이밍)
  Files.cs         파일 목록·받기(Range)·폴더 tar·올리기·클립보드
  Tar.cs           무압축 tar. 크기를 미리 셈해 Content-Length 를 정확히 준다
  Bridge.cs        하위 PC 목록·비밀번호(DPAPI)·대리 로그인·소켓 중계·HTTP 넘기기·랜 훑기
  BridgeForm.cs    하위 PC 관리 창 (넣기/고치기/연결 시험/랜에서 찾기)
  Pwa.cs           manifest·서비스 워커·아이콘 (.ico 에서 png 를 만들어 낸다)
  Auth.cs          PBKDF2 12만회, 상수시간 비교, 지수 잠금
  Config.cs        설정. ProgramData 에 둔다 (아래 참조)
  Tunnel.cs        tsnet 터널. 키 DPAPI 보관, 장비 신원 관리
  TunnelGuard.cs   외부망 지킴이. 공개 주소로 왕복해 보고 죽었으면 다시 연다
  Notify.cs        텔레그램 알림. 주소가 바뀌면 폰으로. 토큰 DPAPI 보관
  NotifyForm.cs    알림 설정 창 (봇 토큰, chat_id 자동 찾기, 시험 발송)
  Interop.cs       Job Object, 핸들 상속 차단
  Json.cs          최소 JSON
  AssemblyInfo.cs  exe 속성 창에 들어가는 회사·제품·버전. 비어 있으면 백신이 크게 본다

web/               viewer.html / viewer.js / login.html  (exe 안에 임베드)
bench/             실측 도구 (CaptureBench, BltBench, DupBench, DirtyBench, StreamBench, TransferBench)
빌드.ps1           본체 빌드 → dist/WorkBridge.exe (실행 중인 서비스 유지)
빌드_setup.ps1     본체 + 설치 파일 → dist/WorkBridge_Setup.exe (기본 키 제외)
Setup.cs           설치 관리자 (별도 어셈블리)
```

### 빌드

현재 저장소의 루트가 프로젝트 폴더이며 배포 파일은 그 아래 `dist`로 고정한다.

```powershell
.\빌드.ps1                          # dist/WorkBridge.exe
.\빌드_setup.ps1                    # 본체도 빌드하고 dist/WorkBridge_Setup.exe 생성
.\빌드_setup.ps1 -IncludeTailscaleKey # 기존 Tailscale 키·알림 설정을 포함할 때만 명시
```

기본 설치 파일은 Tailscale 키·chat_id를 포함하지 않는다. `-NoKey`는 기존 명령 호환용이다.
출력 경로를 바꾸는 `-OutputDirectory`, 외부 본체를 지정하는 `-AppPath`는 사용하지 않는다.
빌드에는 관리자 권한이 필요 없고 실행 중인 서비스·프로세스를 종료하지 않는다.
실제 설치는 `dist/WorkBridge_Setup.exe`를 실행한다. 설치 시에는 관리자 권한이 필요하다.


---

## 설정이 있는 곳

```
C:\ProgramData\WorkBridge\
  settings.txt    포트, 아이디, 비밀번호 해시, Tailscale 키, 장비 이름, 화면 크기
                  알림 받을 곳(tgchat), 알림 끔(tgoff), 마지막으로 알린 주소(tgurl)
                  ※ 텔레그램 봇 토큰은 여기 없다. src/Notify.cs 에 박혀 있다
  service.log     서비스·대리 프로세스 기록
  status.txt      대리 프로세스가 2초마다 쓰는 현재 상태 (창이 읽는다)
  tsnet\          Tailscale 장비 신원
  bin\            터널 중계(tsproxy.exe). v1.5.0 부터 여기 (예전엔 %TEMP%)
                  ※ 이 폴더만 사용자 쓰기 금지 — SYSTEM 이 실행하는 파일이라
                    바꿔칠 수 있으면 곧 권한 상승이다. Tunnel.Harden() 이 잠근다
```

**exe 옆에 두면 안 된다.** 설치하면 exe 는 Program Files 에 있고 그 폴더는 보통
사용자가 쓸 수 없다. 창에서 비밀번호를 바꿔도 조용히 저장에 실패한다.
게다가 창은 사용자 계정, 서비스는 SYSTEM 이라 계정 폴더도 못 쓴다.

설치 관리자와 대리 프로세스가 이 폴더에만 사용자 쓰기 권한을 준다.
**프로그램 폴더에는 절대 주지 않는다** — 거기에 쓸 수 있으면 SYSTEM 서비스가 실행하는
파일을 바꿔치기당한다.

---

## 실측값 (이 PC, 1920x1200, 모니터 3대)

| 항목 | 값 |
|---|---|
| GDI 화면 한 장 (BitBlt) | **36 ms** ← 예전 병목의 90% |
| ↳ CAPTUREBLT 빼도 | 36.8 ms (플래그 문제가 아니었다) |
| ↳ StretchBlt 2/3 축소 | 21 ms |
| Desktop Duplication `AcquireNextFrame` | **대기 5~10 ms — 이건 비용이 아니다** |
| ↳ `CopyResource` (GPU→staging) | **0.01 ms** (비동기 명령이라 사실상 공짜) |
| ↳ `Map` (전송 끝나기를 기다림) | 1.4 ~ 2.3 ms |
| ↳ 그림으로 옮기기 (전체) | 1.0 ms → **바뀐 자리만 옮기면 거의 0** |
| 바뀐 타일 찾기 (FNV-1a, 전체) | 2.7 ms → **바뀐 자리만 0.07~0.4 ms** |
| JPEG 인코딩 | 타일당 0.06 ms |
| 공개 주소 왕복 (지킴이) | 0.4 ~ 2.0 초, 2.3 KB → 60초마다 해도 부담 없음 |
| 텔레그램 API 왕복 | 첫 회 4.1초 (TLS·DNS 최초 설정), 이후 0.78초 |
| **전체 처리량** | GDI 25fps → **DD 56fps** |

**위 측정은 당시 1920x1200 조건이다.** 타일 하나의 인코딩 0.06ms를 4K 전체 비용으로 오해하지 말 것.
v1.6.3에서 복잡한 4K 합성 화면을 다시 재니 기존 타일 준비·압축 합계가 570ms였다.
반복 DrawImage 자르기 제거, 큰 타일 협상, 압축 병렬화로 약 37ms까지 줄였다.
코덱 변경의 이득도 전체 캡처·전송·디코딩을 재고 판단해야 한다. `docs/4k-performance.md` 참조.

**"DD 새 그림 13ms" 는 틀린 기록이었다** (v1.5.2 에서 바로잡음). 그 13ms 의 대부분은
`AcquireNextFrame` 이 다음 화면 갱신을 **기다린** 시간이다. 비용이 아니라 노는 시간이다.
쪼개 보면 이렇다 (`bench/DirtyBench.cs`):

```
가져오기 12.86 ms  =  기다림 10.32 + 복사 0.01 + Map 1.36 + 옮기기 1.01
```

**진짜 CPU 비용은 한 장에 5.1 ms** (Map 1.4 + 옮기기 1.0 + 지문 2.7). 그중 절반이
지문이었다. 바뀐 자리만 보게 고쳐 **2.4 ms** 로 줄였다.

### 파일 전송 (`bench/TransferBench.cs`, 512MB, NVMe)

| 항목 | 값 |
|---|---|
| 디스크 읽기 (캐시 끄고, 256KB 씩) | 1,043 MB/s |
| 디스크 읽기 (page cache 더움) | 6,352 MB/s |
| 루프백 소켓 | 2,473 MB/s |
| **`Files.Send` → 루프백** | **1,559 MB/s** |
| `Files.ReceiveMultipart` (올리기) | 897 MB/s |
| ↳ 경계 찾기를 뺀 그냥 쓰기 | 2,615 MB/s |
| `Tar.Write` — 큰 파일 하나 | 5,417 MB/s |
| **`Tar.Write` — 4KB 파일 10,000개** | **65 MB/s** ← 유일한 진짜 병목 |
| ↳ 파일 하나 여는 값 | 83 ~ 114 µs |
| `Tar.Plan()` — 파일 10,000개 | 130 ms (첫 바이트가 그만큼 늦는다) |

**병목은 우리 코드가 아니라 회선이다.** 랜 1Gbps 가 119 MB/s 인데 `Files.Send` 는
1,559 MB/s 다. 읽기와 쓰기를 겹치는(미리 읽기) 시제품을 만들어 재 보니 루프백에서는
+32% 였지만 **119 MB/s 로 묶어 두면 차이가 0.0%** 였다. 회선이 먼저 막으므로 겹쳐 봐야
얻을 것이 없다 — 코드만 복잡해진다. 넣지 않았다.

`Chunk` 도 마찬가지다. 캐시를 끄고 재면 256KB 1,335 MB/s, 4MB 3,460 MB/s 로 큰 쪽이
빠르지만 **어느 쪽이든 회선의 10배가 넘는다.** 동시 접속마다 그만큼 메모리를 더 쓸
뿐이라 256KB 그대로 둔다. (다음 사람이 또 손대지 않도록 적어 둔다)

**고칠 값어치가 있는 곳은 작은 파일이 많은 폴더 하나뿐이다.** 4KB 짜리 10,000개를
묶으면 65 MB/s 로 **회선보다 느려진다.** 원인은 압축도 tar 도 아니고 파일 하나를
여는 데 드는 83~114 µs 다 (Defender 실시간 검사가 열 때마다 낀다). 고친다면 미리
열어 두어 여는 값과 보내는 값을 겹치는 쪽이다 — 아직 안 했다.

---

## 겪은 것들 — 다시 밟지 말 것

### 화면·입력

- **잠금 화면에서 멈춘 것처럼 보임** — 데스크톱이 Winlogon 으로 바뀌었는데 스레드는
  Default 에 묶여 있었다. BitBlt 이 실패하는 게 아니라 옛 내용을 계속 잡는다.
- **재기 전에 무엇을 재는지부터 봐야 한다** — "DD 새 그림 13ms" 를 오래 믿고 있었는데,
  쪼개 보니 복사는 0.01ms 이고 나머지가 전부 `AcquireNextFrame` **대기**였다.
  그 숫자를 보고 `CopySubresourceRegion` 으로 복사를 줄이려 했다면 위험한 vtable 작업을
  하고도 얻는 것이 0 이었다. **합계만 재면 엉뚱한 데를 고친다.**
- **바뀐 자리는 윈도우가 이미 알려 준다** (`GetFrameDirtyRects`) — 그걸 안 받아서 글자 한
  자를 쳐도 1920x1200 전체를 지문 계산했다 (2.7ms). 받아서 좁히니 0.07ms 다 (98% 절감).
  옮기기(memcpy)도 같은 자리만 하면 된다.
  - **배열로 받으면 안 된다** — `[Out] RECT[]` 로 선언하면 마샬러가 `E_INVALIDARG` 를
    **던진다**(`[PreserveSig]` 인데도). 옆의 `GetFrameMoveRects` 처럼 `IntPtr` 로 받아
    직접 읽어야 한다. 슬롯 순서는 그대로라 안전하다
  - **첫 장과 새 접속자는 반드시 전체를 훑어야 한다** — 지문 표가 비어 있는데 바뀐 자리만
    보면 나머지 타일이 "아직 안 보냄" 인 채로 영영 남는다 (`needFull`)
  - **그림 크기가 바뀌면 전체를 다시 채워야 한다** — 새 버퍼는 비어 있다. 부분만 옮기면
    안 바뀐 자리가 검은 채로 남는다 (`blitFw/blitFh`)
  - 맞는지 눈으로 알 수 없다. `DirtyBench` 가 **매 프레임 전체 옮기기와 픽셀 대조**한다
    (909장 전부 일치). 여기서 틀리면 화면에 찌꺼기가 남고 한참 뒤에야 안다
- **커서를 화면에 그려 넣으면 안 된다** — 마우스만 흔들어도 그 자리 타일이 계속 바뀐
  것으로 잡혀 프레임마다 다시 인코딩·전송한다. 위치만 보내고 브라우저가 그리게 한다.
- **커서가 자꾸 뒤로 끌려감** — 서버가 보낸 좌표는 회선을 건너오며 이미 과거다.
  손가락이 빠르면 늘 앞서 있어서 그걸 받아들이면 되감긴다.
  → 이동 명령에 번호를 붙이고, 서버가 그 번호까지 반영했을 때만 좌표를 받아들인다.
  서버는 **번호를 좌표보다 먼저** 읽어야 한다 (반대면 "옛 좌표 + 최신 번호" 가 나간다).
- **제스처는 시작할 때 한 번만 판정** — 매 프레임 새로 판단하면 손떨림 때문에
  확대/스크롤/이동이 수십 번 뒤바뀐다.
- **한글은 조합이 끝난 뒤에 가져가야 한다** — 조합 중인 입력칸을 비우면 자판이 조합을
  포기해 "코스피" 가 "ㅋㅗㅅㅡㅍㅣ" 가 된다. composition 이벤트를 자판마다 다르게
  주므로, **다 적은 뒤 한 번에 보내는 방식**이 가장 확실하다.

### 세션·화면 유지

- **원격 데스크톱(RDP)은 다른 세션이다** — 콘솔 세션만 보면 잠긴 화면만 잡는다.
  `Win.PickSession()` 으로 실제 Active 세션을 고른다.
- **끊긴 RDP 세션은 화면이 없다** — 윈도우가 더 이상 그리지 않는다. 모니터도 없으면
  어디에도 그려지는 화면이 없어 새까맣게 나온다.
  → `tscon <세션> /dest:console` 로 콘솔에 되돌린다 (`keepdesktop=0` 으로 끌 수 있다).
- **`tscon` 이 남의 RDP 접속을 끊는다** — 끊긴 세션을 콘솔로 되돌리는 기능이 접속 중인
  세션까지 뺏었다. 셋이 겹쳐서 터졌다.
  - 가드가 `WTSActive` **하나만** 봤다. RDP 는 붙는 동안 `Connected`(1) → `ConnectQuery`(2)
    를 몇 초 지나서야 `Active` 가 된다. 그 사이에는 "아무도 안 쓴다" 로 보인다
  - `OnSessionChange` 가 그 위험한 순간에 곧바로 검사를 돌렸다
  - **원래 "모니터 없는 PC" 용인데 그 조건이 빠져 있었다.** `LooksHeadless()` 를 기록에만
    썼다. 모니터가 있으면 콘솔 화면이 계속 그려지므로 tscon 은 얻는 것 없이 남의 RDP 만 끊는다
  → 모니터 있으면 아예 안 한다 + `Win.InUse()` 로 붙는 중까지 본다 + 세션 변경 후 10초 유예
    + 끊긴 채로 60초 지난 것만 (`ServiceHost.RescueDisconnected`)

- **모니터 없으면 1024x768** — 자동 모드는 화면이 작을 때만 1920x1080 으로 올린다.
  모니터 달린 PC 의 해상도를 멋대로 바꾸면 안 된다.

### 동시성·프로세스

- **락을 쥔 채 오래 기다리면 창이 언다** — `Tunnel.Start` 가 최대 150초 락을 쥐는데
  창의 1초 타이머가 `IsAlive()` 로 같은 락을 기다려 통째로 멈췄다.
  → 상태 읽기는 volatile 필드로, 락 없이.
- **중복 실행 = 포트 다툼** — 프로그램은 떠 있는데 접속이 안 되는, 원인을 찾기 어려운
  상태가 된다. 뮤텍스로 막고, 두 번째는 조용히 물러나며 **먼저 있던 창을 띄운다**.
- **`tsproxy` 를 이름만 보고 죽이면 안 된다** — 옆 프로젝트(FileSharer)도 같은 이름을
  쓴다. 실제로 남의 공유 터널을 두 번 끊었다. **우리가 놓은 자리의 것만** 고른다
  (`Tunnel.BinDirs()` — v1.5.0 부터 자리가 셋이다. 아래 [백신 오탐] 절).
- **`ms.SetLength(0)` 만 하면 쓰기 위치가 남는다** — 앞부분이 0 으로 채워져 프레임마다
  수십 KB 쓰레기가 붙는다. `ms.Position = 0` 도 같이.
- **C# 은 int 시프트 자릿수를 32로 나눈 나머지만 쓴다** — `n >> 32` 가 `n >> 0` 이다.
  WebSocket 길이 필드에서 이걸로 연결이 99ms 만에 끊겼다.

### 브릿지 (하위 PC 중계)

- **프레임을 뜯어보지 않는다. 이게 핵심이다** — WebSocket 은 클라이언트→서버 방향만
  마스킹한다. 손대지 않고 바이트만 흘려보내면 브라우저가 만든 마스킹 프레임이 하위 PC 에
  그대로 닿고(하위 PC 가 보기엔 멀쩡한 클라이언트), 하위 PC 의 비마스킹 프레임이
  브라우저에 그대로 닿는다(브라우저가 보기엔 멀쩡한 서버). 양쪽 다 규격에 맞는다.
  → 중계는 화면 프로토콜을 하나도 몰라도 되고, 프로토콜이 바뀌어도 `Bridge.cs` 는
  손댈 일이 없다. 뜯어 고쳐 다시 조립하는 방식이었다면 판이 어긋날 때마다 깨졌다.
- **브라우저의 `Sec-WebSocket-Key` 를 그대로 하위 PC 에 넘긴다** — 그래야 하위 PC 가 셈한
  `Sec-WebSocket-Accept` 가 브라우저가 기다리는 값과 같아진다. 응답 머리글까지 통째로
  흘려보낼 수 있다. 키를 새로 만들면 브라우저가 응답을 거부한다.
- **순서가 중요하다 — 실패할 수 있는 일을 브라우저에 쓰기 전에 끝낸다.** 하위 PC 와 101 을
  주고받기 전까지 브라우저 쪽에 한 글자도 쓰지 않는다. 그래야 실패했을 때 이쪽에서
  처음부터 핸드셰이크해 이유를 한 줄 보낼 수 있다. 먼저 핸드셰이크해 두면 하위 PC 의
  101 을 그대로 흘려보낼 수 없다. (이미 쓴 뒤에 끊긴 것은 실패로 돌려주면 안 된다 —
  부르는 쪽이 101 을 또 쓴다)
- **왜 알려 줘야 하나** — 하위 PC 의 기록은 원격에서 볼 수 없다. 여기서 이유를 안 보내면
  사람은 "화면이 안 나온다" 만 알고 끝이다. 그래서 실패는 `{"t":"fail"}` 로 보낸다.
  그리고 되풀이해 붙지 않는다 — 같은 곳에서 또 막힐 뿐이다.
- **`TcpClient.Connect` 를 그냥 쓰면 꺼진 PC 에 20초 넘게 매달린다.** `BeginConnect` +
  `WaitOne(5000)`. 실측 2.1초에 "닿지 않습니다" 로 돌아온다.
- **`X-Forwarded-For` 로 조작하는 사람의 IP 를 넘긴다** — 안 넘기면 하위 PC 기록에 늘 같은
  랜 주소만 남아 누가 들어왔는지 알 수 없다. 넘기기 전에 글자를 검사한다(머리글 주입).
- **하위 PC 세션을 반드시 `/logout` 으로 접는다** — 안 접으면 붙었다 끊길 때마다 그쪽에
  세션이 하나씩 쌓인다. 하나가 8시간을 산다.
- **지운 번호는 다시 쓰지 않는다** — 번호를 재사용하면 `?pc=3` 을 즐겨찾기해 둔 사람이
  어느 날 전혀 다른 PC 에 붙는다. 원격제어에서 그건 남의 PC 를 조작하게 되는 사고다.
- **마지막에 고른 PC 로 조용히 이어 붙이지 않는다** — 매번 묻는다. 잘못 고르면 남의 PC 를
  조작하게 된다. 대신 회선이 끊겨 다시 붙을 때는 반드시 **같은 곳**으로 간다.
- **갈아탈 때 옛 소켓의 `onclose` 가 되살아나면 안 된다** — 세대 번호를 올려 막는다.
  안 그러면 소켓 둘이 동시에 살아 두 PC 화면이 뒤섞인다.
- **포트 번호만 보고 판단하면 안 된다** — 5900 은 VNC 가 먼저 쓰던 자리라 랜을 훑으면
  VNC 서버가 같이 잡힌다. `/ping` 이 `ok` 를 돌려주는지까지 봐야 우리 것인지 갈린다.
- **비밀번호도 두 벌로 봉인한다** — 실제로 하위 PC 에 로그인하는 것은 대리 프로세스(SYSTEM)다.
  내 계정으로 잠근 것은 SYSTEM 이 못 푼다. `tskey` 와 똑같은 이유다.
- 시험은 `bench/BridgeTest.cs` — `Config` 를 메모리 stub(`BridgeTestStub.cs`)으로 갈아끼워
  진짜 `Bridge.cs` 를 그대로 돌린다. 살아 있는 `settings.txt` 를 건드리지 않는다.
  가짜 브라우저와 가짜 하위 PC 를 양쪽에 세워 핸드셰이크·마스킹·되돌리기를 전부 확인한다.

  ```powershell
  $csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
  & $csc /nologo /target:exe /platform:x64 /langversion:5 /out:$env:TEMP\bt.exe `
        /r:System.dll /r:System.Core.dll `
        bench\BridgeTest.cs bench\BridgeTestStub.cs src\Bridge.cs
  & $env:TEMP\bt.exe
  ```

### 파일 주고받기 · 클립보드

- **화면(WebSocket)과 다른 소켓으로 나른다** — 같은 소켓에 파일을 실으면 큰 것을 받는
  동안 화면이 밀린다. 이 프로젝트의 1번 기준이 지연이다. 게다가 HTTP 라야 브라우저의
  기본 다운로드 창이 뜨고, 이어받기가 되고, 몇 GB 짜리도 된다. WebSocket 으로 받으면
  전부 메모리에 쌓았다가 Blob 으로 넘겨야 해서 큰 파일에서 통째로 죽는다.
- **하나면 그대로, 여럿이면 tar** — 파일 하나를 받을 때는 tar 가 아예 안 끼어든다.
  이름도 확장자도 원본 그대로다. 엑셀 파일 하나 받으려고 tar 를 풀게 하면 안 된다.
  폴더거나 둘 이상을 골랐을 때만 묶는다.
- **고른 목록은 주소에 싣지 않는다** — 몇십 개만 골라도 주소가 수 KB 가 된다.
  우리 서버는 머리글을 16KB 까지만 읽고, 그보다 앞서 브라우저와 중계기가 먼저 자른다.
  → 목록을 본문으로 한 번 맡기고(`POST /fs/pack`) 짧은 표로 받는다(`GET /fs/tar?id=`).
  브라우저의 기본 다운로드 창은 GET 으로만 뜨기 때문에 두 단계여야 한다.
- **고른 것들의 공통 부모는 담지 않는다** — `D:\작업\2026\` 에서 셋을 골랐는데
  풀었더니 `작업/2026/` 부터 나오면 성가시다. 고른 그대로 나와야 한다.
- **폴더를 옮기면 고른 것을 비운다** — 안 비우면 보이지 않는 곳의 파일이 딸려 나가고,
  사람은 몇 개를 받는지 알 수 없게 된다.
- **드라이브에는 고르는 칸도 tar 단추도 없다** — C: 통째로를 실수로 누르면
  수백 GB 가 흘러나온다.
- **폴더는 zip 이 아니라 무압축 tar 다** — zip 은 목록이 끝에 붙어서 다 만들기 전에는
  전체 크기를 모른다. 크기를 모르면 브라우저가 진행률을 못 그린다. 옆 프로젝트는 그래서
  zip 을 통째로 만들어 임시 폴더에 캐시했다 — 디스크를 두 배 쓰고 큰 폴더는 첫 바이트가
  나가기까지 몇 분이 걸린다. tar 는 머리글이 앞에 붙고 크기가 정해져 있어 **보내기 전에
  전체 바이트 수를 정확히 셀 수 있다.** 임시 파일도 기다림도 없고 CPU 도 안 쓴다.
- **셈해 둔 만큼은 반드시 채운다** — 보내는 도중 파일이 짧아졌으면 0 으로 메우고,
  길어졌으면 잘라 낸다. 안 그러면 Content-Length 와 실제로 보낸 양이 어긋나 브라우저가
  끝나지 않는 다운로드를 붙잡는다. (FileSharer 에서 "공유한 뒤 파일이 바뀌면 다운로드가
  안 끝난다" 로 겪었다)
- **tar 는 `Accept-Ranges: none` 이다** — 흘려보내며 만드는 것이라 중간부터 줄 수 없다.
  시늉만 하면 브라우저가 이어받기를 시도했다가 엉뚱한 위치를 받아 **조용히 깨진 파일**이
  나온다. 처음부터 다시 받는 편이 낫다. (파일 하나 받기는 Range 를 지원한다)
- **이름은 PAX 로 적는다** — USTAR 이름 칸은 100글자뿐이고 인코딩이 규격에 없다.
  한글 이름을 그냥 밀어 넣으면 푸는 프로그램마다 다르게 깨진다. PAX 는 UTF-8 이 규격에
  박혀 있다. 윈도우 `tar`·7-Zip·GNU tar 모두 읽는다 (`bench/TarTest.cs` 로 실제로 풀어 봤다).
- **재분석 지점(junction/symlink)은 따라가지 않는다** — `C:\Documents and Settings` 같은
  것이 고리를 만들어 같은 곳을 무한히 돈다. 깊이 제한도 함께 둔다.
- **스크립트로 `input.click()` 을 부르면 안 된다** — 그건 악성코드가 몰래 파일을 올릴 때
  쓰는 수법이라 백신·EDR 이 막는다. 막히면 `change` 가 아예 안 떠서 **파일을 골라도
  아무 일도 안 일어난다.** 화면에 아무 말도 안 나와 고장인지 실수인지 알 수 없다.
  → `<label for="...">` 로 진짜 입력을 누르게 한다. 사람이 직접 누른 것이라 막힐 이유가 없다.
- **파일 입력을 `display:none` 으로 감추지 말 것** — 그 상태로는 못 여는 브라우저·보안
  제품이 있다. 화면 밖으로 밀어 두되(`position:fixed; left:-9999px`) 실체는 살려 둔다.
- **파일은 multipart 로 보낸다** — 본문에 날것으로 실으면(`xhr.send(File)`) 백신·DLP 가
  "정체 모를 이진 업로드" 로 보고 막는 일이 있다. **실제로 막혔다.** multipart 는 웹에서
  파일을 올리는 표준 모양이라 그런 제품들이 알아보고 통과시킨다.
  `Content-Type` 은 브라우저가 boundary 까지 붙여 알아서 넣는다 — 직접 넣으면 깨진다.
  (서버는 날것도 계속 받아 준다. curl 로 올릴 때 쓸 수 있다)
- **브릿지는 `Content-Type` 을 반드시 넘겨야 한다** — boundary 가 거기 들어 있다.
  안 넘기면 하위 PC 가 경계를 못 찾아 파일 앞뒤에 구분자가 섞인 채로 저장된다.
- **경계 찾기는 조각에 걸치는 것을 감안해야 한다** — 소켓은 절대 한 번에 다 주지 않는다.
  끝자락 (표시 길이 - 1) 바이트를 남겨 두고 다음 조각과 이어서 봐야 한다.
  진짜 경계는 앞에 `\r\n` 이 붙는다 — 그걸 빼먹으면 내용 안의 닮은 바이트에서 잘린다.
- **올릴 때 이름에서 경로를 떼어 낸다** — 안 떼면 `..\..\Windows\System32\...` 를 넣어
  아무 데나 쓸 수 있다. **대리 프로세스는 SYSTEM 으로 돌기 때문에 실제로 써진다.**
- **임시 이름으로 받아 다 받은 뒤 제 이름으로 바꾼다** — 중간에 끊겼을 때 반쯤 받은
  파일이 멀쩡한 이름을 달고 남아 있으면 그게 온전한 줄 알고 쓴다.
- **이미 있는 파일은 덮어쓰지 않고 이름을 비켜 준다** — 원격에서 남의 파일을 말없이
  덮어쓰면 되돌릴 방법이 없다.
- **클립보드는 STA 스레드에서만 열린다** — 서버 스레드는 MTA 라 그냥 부르면
  `ThreadStateException` 이 난다. 전용 스레드를 세우고, `Desktops.Sync()` 를 먼저 부른다
  (잠금 화면으로 넘어간 뒤 Default 에 묶인 채 부르면 빈 값이 나온다).
  다른 프로그램이 클립보드를 붙들고 있을 수 있으니 **제한 시간(3초)** 을 둔다 —
  무한정 기다리면 화면 연결 스레드가 통째로 멈춘다.
- **`navigator.clipboard` 는 https 에서만 열린다** — 사내망(http)으로 들어오면 막힌다.
  막히면 사람이 직접 Ctrl+C / Ctrl+V 할 칸을 내준다. "안 됩니다" 로 끝내면 정작
  사내망에서 제일 자주 쓰는데 못 쓰게 된다.
- **덮개(파일·클립보드·PC 고르기)가 떠 있으면 키를 원격으로 넘기지 않는다** — 넘기면
  파일 이름을 치는 동안 그 글자가 원격 PC 에 들어가고, `preventDefault` 때문에
  Ctrl+V·Ctrl+C 도 안 먹는다.
- 브릿지로 하위 PC 의 파일도 다룰 수 있다. `Bridge.Http()` 가 요청을 그대로 넘기고
  응답을 그대로 돌려준다 — 뜯어보지 않으므로 Range 도 tar 스트리밍도 그대로 통한다.
  **세션 토큰은 20분 캐시한다** — 목록을 볼 때마다 새로 로그인하면 하위 PC 가 PBKDF2 를
  12만 회씩(약 50ms) 돌린다. 세션이 죽으면 **한 번만** 다시 받는다. 되풀이하면 비밀번호가
  틀렸을 때 하위 PC 의 잠금이 걸릴 때까지 두들기게 된다.

### 앱 모드 (PWA)

- **서비스 워커는 일부러 아무것도 캐시하지 않는다** — 원격제어는 화면을 실시간으로 받는
  것이라 회선이 끊기면 캐시가 있어도 할 수 있는 일이 없다. 반대로 캐시가 남으면 새 판을
  올려도 옛 `viewer.js` 가 계속 돌아, **고쳤는데 안 고쳐지는** 고장이 된다.
  `fetch` 를 받아만 두고 대답하지 않으면 브라우저가 평소대로 망에서 가져온다.
  설치 조건은 채우면서 끼어들지는 않는 상태다.
- **`manifest`·`sw.js`·아이콘은 로그인 없이 내준다** — 브라우저가 그것들을 가져갈 때
  쿠키를 붙이지 않기 때문이다(규격이 그렇다). 로그인을 걸면 설치가 아예 제안되지 않는다.
  대신 거기에는 비밀이 없다 — 이름과 아이콘뿐이고 로그인 화면에 이미 크게 적혀 있다.
- **`Icon.ToBitmap()` 은 요즘 .ico 에서 터진다** — 큰 항목을 PNG 로 압축해 담는데
  (`workbridge.ico` 는 여덟 항목 전부 PNG), .NET Framework 의 `Icon` 은 그걸 옛 BMP 로
  알고 읽다가 `ArgumentOutOfRangeException` 을 낸다. 128x128 까지 객체는 만들어지는데
  `ToBitmap()` 에서 죽는다. 예외를 삼키면 아이콘이 조용히 0바이트로 나가고 휴대폰 홈
  화면에 빈 사각형이 박힌다. → 디렉터리를 직접 읽어 PNG 조각을 꺼낸다.
- **`Image.FromStream` 의 스트림은 살려 둬야 한다** — `Image` 는 자기가 만들어진 스트림을
  계속 붙들고 있다. `using` 으로 닫으면 나중에 그릴 때 "일반적인 GDI+ 오류" 가 난다.
- **maskable 아이콘은 가운데 66% 안에만 그린다** — 안드로이드가 동그랗게·모나게 잘라 낸다.
  가장자리까지 차 있으면 잘려 나간다.
- **로그인 화면에도 머리글을 단다** — 앱으로 설치하면 거기가 첫 화면이다. 뷰어에만 달면
  홈 화면에서 열었을 때 아이콘도 이름도 없는 맨 브라우저 창이 뜬다.
- **사내망(http)에서는 서비스 워커가 등록되지 않는다** — 보안 컨텍스트가 아니다.
  안드로이드 설치는 외부망(https) 주소에서만 뜬다. iOS 의 [홈 화면에 추가] 는 `apple-`
  머리글만 보므로 http 에서도 된다.

### 백신 오탐 (`Trojan:Win32/Bearfoos.B!ml`)

원격제어는 하는 일 자체가 백신이 감시하는 목록과 거의 겹친다 — 화면 캡처, 키·마우스
주입, 서비스 등록, 자동 실행, 포트 열기, 외부로 나가는 터널. **기능은 못 줄인다.**
줄일 수 있는 것은 "급조된 악성코드처럼 보이는 겉모양" 뿐이고, 그것만으로도 판정이 바뀐다.

- **`!ml` 이 붙은 이름은 클라우드 기계학습 판정이다** — 정해진 시그니처가 아니라
  **평판(얼마나 널리 쓰이는 파일인가)** 을 크게 본다. 그래서 **내 PC 에서 아무리 돌려도
  안 잡히는데 남에게 준 순간 잡힌다.** 내 PC 의 파일은 수십 번 실행돼 로컬 평판이 쌓였고,
  받은 쪽 파일은 평판 0 에 MOTW(인터넷에서 받음 표시)까지 붙어 있다.
  → **"내 PC 에서는 멀쩡한데" 는 반증이 아니다.** 받는 쪽 조건에서 봐야 한다.
- **버전 정보가 비면 크게 잡힌다** — v1.4.0 까지 `AssemblyInfo.cs` 가 아예 없어서
  FileVersion 이 `0.0.0.0`, 회사·제품이 빈칸, 설명은 공백 한 칸이었다. 속성 창의
  [자세히] 탭이 통째로 비어 있는 exe 다. 정상 프로그램은 거의 다 채우고 급조된 것은
  거의 다 비어 있어서, 이 하나가 큰 신호가 된다. → `src/AssemblyInfo.cs`.
- **없는 회사 이름을 지어내면 안 된다** — "Microsoft Corporation" 같은 것을 넣으면
  오탐이 주는 게 아니라 **사칭으로 잡힌다.** 만든 사람 이름을 그대로 적는다.
- **`%TEMP%` 에 실행 파일을 풀어서 실행하는 것이 교과서적 트리거다** — 드로퍼(dropper)가
  꼭 그렇게 한다. v1.4.0 까지 `tsproxy.exe` 를 `%TEMP%\WorkBridgeTs\` 에 풀어 실행했다.
  → `ProgramData\WorkBridge\bin\` 으로 옮겼다. "설치된 프로그램" 의 모양이 된다.
- **옮길 때 권한 구멍을 새로 내지 말 것** — 설정 폴더에는 창(사용자 계정)이 비밀번호를
  저장해야 해서 사용자 쓰기 권한이 있다. 그런데 tsproxy 를 실제로 실행하는 것은 대리
  프로세스(SYSTEM)다. 그 자리에 그냥 두면 보통 권한 사용자가 파일을 바꿔치기하고
  SYSTEM 이 그것을 실행한다 — **오탐을 피하려다 진짜 권한 상승 구멍을 내는 셈이다.**
  → `bin` 만 상속을 끊고 SYSTEM·관리자만 쓰게 잠근다(`Tunnel.Harden`).
- **권한이 없으면 잠그려 들지 말 것** — 보통 권한으로 만든 폴더를 자기가 잠가 버리면
  자기가 자기 폴더에 못 쓴다. 단독 실행 모드가 그 자리에서 멈춘다.
  잠글 수 없는 상황이면 SYSTEM 서비스도 없다는 뜻이라 잠글 이유도 없다.
- **옛 자리를 치워야 실제로 없어진다** — 판만 올리면 `%TEMP%` 에 v1.4.0 이 푼 exe 가
  그대로 남는다. 신호도 그대로 남는다. `KillOrphans()` 가 접고 폴더째 지운다.
- **제거할 때 지우는 차례가 바뀌었다** — `bin` 이 이제 설정 폴더 **안**이다. 중계가 아직
  돌고 있으면 그 exe 가 잠겨서 설정 폴더 삭제가 통째로 실패하고 설정·기록·장비 신원이
  몽땅 남는다. 중계부터 지운다 (`Setup.cs` 의 제거 부분).
- **`tsproxy` 를 이름만 보고 죽이면 안 된다는 규칙은 그대로다** — 자리가 셋(공용·계정·옛
  임시)으로 늘었을 뿐이다. `Tunnel.BinDirs()` · `Setup.OurTsDirs` 가 같은
  목록을 들고 있어야 한다. 한쪽만 고치면 제거할 때 중계가 살아남는다.
- **이 PC 의 Defender 기록으로 확인하려 들지 말 것** — 잡힌 적이 없으니 아무것도 안 나온다.
  `MpCmdRun.exe -Scan -ScanType 3 -File <경로>` 로 직접 물어보는 편이 빠르다.
- **남은 것은 돈과 시간이 드는 두 가지다** (코드로 못 고친다)
  - **코드 서명** — 서명 없음 + 평판 0 이 가장 큰 신호다. 인증서를 붙이면 판정이 크게
    달라진다. 자체 서명은 소용없다 (체인을 못 믿으므로).
  - **오탐 신고** — `!ml` 오탐의 정식 경로는 Microsoft 에 제출하는 것이다.
    https://www.microsoft.com/en-us/wdsi/filesubmission — 보통 며칠 안에 정의가 갱신된다.
- **아직 남겨 둔 신호** — 제거할 때 `%TEMP%` 에 `rc_cleanup.bat` 을 써서 자기 폴더를 지우는
  것(자가 삭제도 흔한 수법이다), exe 안의 8.8MB 고엔트로피 압축 덩어리. 둘 다 위의 것들보다
  약하고, 고치면 잃는 것이 있어 그대로 뒀다.

### 터널

- **DNS 음성 캐시 오염** — 이름이 퍼지기 전에 조회하면 통신사 DNS 가 "없는 이름" 으로
  캐시해 한동안 아무도 못 들어온다. 장비 이름을 고정하고, 주소를 넘기기 전에
  권한 네임서버에 직접 확인한다.
- **포트를 바꾸면 터널도 옮겨야 한다** — `BACKEND=127.0.0.1:옛포트` 로 남아서
  안에서는 되는데 밖에서만 502 가 나온다.
- **키를 바꾸면 장비 신원을 버려야 한다** — 옛 계정 신원으로 로그인하려 들어 실패한다.
  옛 계정 폴더까지 지워야 한다 (안 지우면 자동 이전 로직이 되살린다).
- **중계가 살아 있어도 터널은 죽어 있을 수 있다** — tsproxy 는 Go 프로세스 안에
  Tailscale 노드를 품고 있다. 그 노드가 관제쪽에서 떨어져 나가도 프로세스는 멀쩡하다.
  `IsAlive()` 는 계속 true 인데 밖에서는 아무도 못 들어온다.
  → 프로세스가 아니라 **공개 주소로 실제로 한 바퀴 다녀와서** 판정한다.
- **.NET Framework 기본 TLS 는 아직 SSL3 + TLS 1.0 이다** (실측). 그대로 HttpWebRequest 를
  쓰면 ts.net 에 "SSL/TLS 보안 채널을 만들 수 없습니다" 로 끝난다. 터널은 멀쩡한데
  지킴이가 고장이라고 우기게 된다. `SecurityProtocol |= 3072` 를 반드시 켠다.
- **회선이 끊긴 것과 터널이 죽은 것을 구별해야 한다** — 회선이 튀었을 때 다시 여는 것은
  헛수고일 뿐 아니라, 등록을 반복해 장비 신원이 새로 생기면 공개 주소까지 바뀐다.
  왕복 실패 → 관제쪽(controlplane.tailscale.com:443)에 붙어 보고, 붙을 때만 고장으로 친다.
- **받은 장비 이름을 적어 두지 않으면 주소가 떠돈다** — 부탁한 이름이 이미 쓰이고 있으면
  Tailscale 이 `-1` 을 붙인다. 그것을 안 적어 두면 다음에 또 원래 이름을 부탁하는데,
  그 사이 옛 노드가 없어졌으면 이번엔 그 이름을 그냥 받는다. 즉 밖에 알려 준 주소가
  어느 날 죽는다. 저장된 노드 이름과 실제 발급된 이름이 다를 수 있으므로 연결 결과로 검증한다.
  → **왕복이 확인된 주소일 때만** 그 이름을 설정에 굳힌다. 열리다 만 이름을 굳히면 더 나쁘다.
- **`Tunnel.Stop()` 이 락을 기다리면 창이 언다** — `Start` 가 최대 150초 락을 쥔다.
  뒤에서 지킴이가 여는 동안 사람이 [외부망 닫기] 를 누르면 그 자리에서 얼어붙는다.
  → Stop 은 세대 번호만 올리고 바로 돌아온다. 여는 중이던 Start 가 끝날 때 그 번호를
  보고 자기가 띄운 중계를 스스로 접는다.

### 알림

- **"바뀌었나" 의 비교 기준은 설정 파일에 둔다** — 프로세스 메모리에 두면 제일 중요한
  경우를 통째로 놓친다. PC 를 껐다 켜는 사이에 주소가 바뀌는 것 말이다. 다시 뜬 직후엔
  "이전 주소" 가 비어 있어 바뀐 줄을 모르고 지나간다. 재부팅이야말로 주소가 바뀌기
  딱 좋은 때다.
- **알림은 "열렸다" 가 아니라 "밖에서 들어와졌다" 일 때 보낸다** — 열리다 만 주소를
  알려 주면 사람이 그걸 붙여 넣고 안 된다고 헤맨다. 왕복이 확인된 한 곳에서만 알린다.
- **못 보냈으면 "알린 주소" 를 적지 않는다** — 적어 버리면 다음부터 같은 주소라
  판단해서, 주소가 바뀐 사실이 영영 묻힌다.
- **`disable_web_page_preview` 를 켜야 한다** — 안 그러면 텔레그램 서버가 미리보기를
  만들려고 우리 공개 주소를 직접 가져간다. 알림 한 번에 모르는 곳에서 접속이 하나씩 붙는다.
- **실패 알림은 상태가 바뀔 때만** — 5분마다 실패한다고 5분마다 보내면 사람이 알림을
  꺼 버린다. 그러면 정작 주소가 바뀌었을 때도 못 받는다. 알림 기능이 통째로 죽는 셈이다.
- **토큰도 두 벌로 봉인한다** — 실제로 보내는 것은 대리 프로세스(SYSTEM)다.
  내 계정으로 잠근 것은 SYSTEM 이 못 푼다. `tskey` 와 똑같은 이유다.
- **봇 토큰은 소스에 박고, 쓰는 사람은 chat_id 만 정한다** — 봇은 만드는 사람 것이고
  쓰는 사람은 몰라도 된다. 설정 창에 토큰 칸을 두면 물어볼 것만 늘어난다.
  `Notify.BotToken` 한 줄이 전부다. DPAPI 봉인도, 설치 파일로 나를 것도 없어졌다.
  - 대가: exe 안에 글자 그대로 들어간다. `strings` 로 뽑힌다. `-NoKey` 로도 안 빠진다.
    받은 사람이 그 봇으로 글을 보낼 수 있다. 곤란해지면 @BotFather `/revoke` 로 갈고 다시 빌드.
- **`getUpdates` 는 남의 chat_id 를 물어 온다** — 봇 하나를 여럿이 쓰면 [찾기] 를 눌렀을 때
  다른 사람 것이 잡힐 수 있다. 그대로 저장하면 **내 원격제어 주소가 남에게 간다.**
  → 찾은 chat_id 옆에 이름(`first_name`/`@username`)을 같이 보여 주고 사람이 확인하게 한다.
- **텔레그램 첫 왕복은 4초다** (이후 0.78초). TLS·DNS 를 처음 세우는 값이라 어쩔 수 없다.
  창을 여는 스레드에서 부르면 4초 굳는다. 반드시 배경 스레드에서.
- **봇 @이름은 `getMe` 로 물어봐야 안다** — 이름을 모르면 텔레그램에서 그 봇을 찾아갈 수가
  없다. 창을 열 때 한 번 물어 `t.me/<이름>` 으로 바로 갈 수 있게 한다.
- **토큰이 소스에 있으면 설정을 지우는 것만으로는 못 끈다** — 지운 다음 순간 되살아난다.
  껐다는 사실을 따로 적어야 한다 (`tgoff`).
- **카카오톡은 쓰지 않았다** — OAuth 토큰을 주기적으로 갱신해야 해서 사람이 없는 PC 에서
  언젠가 조용히 죽는다. 텔레그램 봇 토큰은 만료가 없다.

### UI

- **같은 정보를 두 군데 쓰지 말 것** — 주소를 위아래 둘 다 쓰다가 한쪽이 낡아서
  "외부망 닫힘" 과 주소가 동시에 보였다. 사용자는 뭘 믿어야 할지 알 수 없다.
- **비어 있을 때는 "왜" 를 적을 것** — "(중지됨)" 만 보면 뭘 해야 할지 모른다.
- **오래 걸리는 일은 초를 세어 보여줄 것** — 20~40초 동안 표시가 없으면 멈춘 줄 안다.
- **단추에 이름표를 꼭 붙일 것** — [화질] 단추가 "보통" 만 띄웠다. 옆에 "속도 보통" 이
  있어서 둘이 같은 기능인 줄 알았다. 값만 적으면 무엇의 값인지 알 수 없다
- **안 먹는 단추를 띄워 두지 말 것** — [속도] 는 트랙패드 커서 감도라 `moveBy` 를 지나는
  터치에서만 뜻이 있다. 마우스 PC 에서는 눌러도 아무 일이 없는데 계속 보였다.
  게다가 이름이 "속도" 라 화면 전송 속도로 읽혔다 → 터치일 때만, 이름은 "커서"

- **창 없이 시작하는 것은 자동 실행일 때만** — 아이콘을 눌렀는데 아무것도 안 보이면
  고장으로 보인다. 몇 번을 눌러야 겨우 뭔가 나오는 상태였다.

---

## 배포 환경 확인

- 실제 장비 이름·터널 주소·알림 수신자·봇 식별자와 운영 상태는 공개 문서에 기록하지 않는다.
- 서비스 상태와 연결 주소는 대상 PC에서 확인한다. 테스트에는 합성 화면과 가짜 식별자를 사용한다.

### 이 폴더에 설정 파일은 없다

`settings.txt` 를 여기서 찾지 말 것. `C:\ProgramData\WorkBridge\settings.txt` 다.
공개 설치 파일은 기본값 또는 `-NoKey`로 빌드하여 실제 인증 키·알림 수신 정보를 포함하지 않는다.

---

## 판 기록

**v1.6.3**
- 4K에서 ACK가 빠른 연결은 타일을 128 → 1024로 협상한다(510 → 12개). 느려지면 128로 돌아간다. 구버전 뷰어는 128 유지.
- 타일마다 큰 원본을 DrawImage로 자르는 대신 잠근 원본 픽셀을 직접 JPEG로 인코딩. 큰 변화만 최대 4개 작업으로 압축한다.
- 16KB 고정 전송을 8~512KB 자동 조절로 변경. 기본 RTT와 추가 대기를 구분하며 미확인 묶음은 여전히 최대 2개.
- 캡처 주기와 전송 대기를 분리하고 ACK 도착 시 송신을 깨운다. 빠른 망에서 남은 타일을 먼저 보내 재압축에 밀리지 않게 한다.
- 갱신/s는 패킷 개수가 아닌 브라우저 갱신 주기를 센다. DD/GDI 표시는 실제 캡처 후 갱신한다.
- `bench/Test-4K.ps1 -TileSize 1024`: 합성 4K 전체 픽셀 대조와 실제 Edge 디코딩. `Test-FrameTransport.ps1`: 전송만 별도 비교.

**v1.6.2**
- 파일 여러 개, 폴더 선택, 여러 폴더 끌어 놓기. 하위 경로와 끌어 놓은 빈 폴더를 보존한다.
- 전송 대상 PC·폴더는 시작할 때 고정한다. PC 전환은 전송을 취소하며 늦은 응답을 무시한다.
- 전체 진행률·완료 개수·실패 목록·취소. 같은 이름의 파일은 기존처럼 덮어쓰지 않는다.
- 폴더 업로드의 상대 경로·Windows 장치 이름·junction 검사. 구버전 하위 PC에는 폴더 지원을 확인한 뒤 전송한다.
- `bench/Test-Upload.ps1`: 실제 제품의 HTTP 파일 수신, 격리된 Edge 파일/폴더 선택, 전송 취소·경로 검증.

**v1.5.2**
- **화면 전송 최적화 — 바뀐 자리만 본다.** 윈도우가 주는 `GetFrameDirtyRects` 를 받아
  지문 계산과 그림 옮기기를 그 자리로 좁혔다
  - 한 장 CPU **5.1 ms → 2.4 ms** (실측, 1920x1200)
  - 지문 2.7 ms → **0.07 ms** (작은 변화) / 0.43 ms (창 하나)
  - 바뀐 타일 수는 전체를 훑을 때와 **정확히 같다** — 놓치는 것 없음
  - 부분 옮기기는 전체 옮기기와 **909장 전부 픽셀 일치**로 확인
- 프레임 상한 20ms(50장) → **16ms(62장)**. 남은 CPU 여유를 장수로 돌린다
- **`CopySubresourceRegion` 은 넣지 않았다** — `CopyResource` 가 0.01ms 라 고칠 게 없다.
  위험한 vtable 작업인데 얻을 것이 0이다 (`AGENTS.md` 의 옛 13ms 기록이 오해를 불렀다)
- `bench/DirtyBench.cs` — 화면 변화량 세 가지(작은 변화·창 하나·거의 전체)로 나눠 재고,
  부분 옮기기를 매 프레임 픽셀 대조한다

**v1.5.1**
- **원격 데스크톱(RDP)이 끊기던 것 수정** — `tscon` 이 접속 중인 세션까지 콘솔로 뺏었다
  (위 [세션·화면 유지] 절). 모니터가 있으면 아예 실행하지 않는다
- 뷰어 위 막대 정리 — [화질] 에 이름표를 붙이고, 마우스 PC 에서는 뜻이 없는
  [커서 감도] 를 숨긴다 (예전 이름 "속도" 는 화면 전송 속도로 읽혔다)

**v1.5.0**
- **백신 오탐(`Trojan:Win32/Bearfoos.B!ml`) 대응** — 기능은 그대로 두고 "급조된
  악성코드처럼 보이는 겉모양" 만 걷어냈다 (위 [백신 오탐] 절)
- exe 에 회사·제품·설명·버전을 넣었다 (`src/AssemblyInfo.cs`). 판 번호는
  `MainForm.Version` 한 곳만 고치면 파일 버전까지 따라온다
- 설치 파일 버전이 본체와 어긋나 있던 것을 고침 (본체 1.4.0 / 설치 파일 1.2.3 이었다.
  [프로그램 추가/제거] 에도 1.2.3 으로 남았다)
- **터널 중계를 `%TEMP%` 에서 `ProgramData\WorkBridge\bin` 으로** 옮기고, 그 폴더만
  상속을 끊어 SYSTEM·관리자만 쓰게 잠근다. SYSTEM 이 실행하는 파일을 사용자가 바꿔칠 수
  있는 자리에 두면 그 자체가 권한 상승 구멍이다
- 판을 올리면 `%TEMP%` 에 남아 있던 옛 중계를 접고 폴더째 지운다
- 제거할 때 중계를 먼저 지운다 (`bin` 이 설정 폴더 안으로 들어와 차례가 중요해졌다)
- **파일 전송을 실측했다** (`bench/TransferBench.cs`) — 병목은 우리 코드가 아니라 회선이다.
  읽기·쓰기 겹치기는 랜 속도에서 이득이 0.0% 라 넣지 않았고, `Chunk` 256KB 도 그대로 뒀다.
  고칠 값어치가 있는 곳은 작은 파일이 많은 폴더의 tar(65 MB/s) 하나뿐이다
- `bench/TunnelPlaceTest.cs` — 중계가 `%TEMP%` 가 아닌 곳에 놓이는지, 진짜 PE 인지,
  두 번 불러도 다시 쓰지 않는지 확인한다

**v1.4.0**
- **파일 받기** — 제어 화면 위 [파일] 로 상대 PC 의 드라이브·폴더를 훑고 받는다.
  내 컴퓨터(드라이브 목록)에서 시작해 눌러서 들어간다. Range 이어받기 지원
- **여러 개 골라 받기** — 줄마다 체크박스, [모두] 로 한 번에. 하나만 고르면 원본 그대로,
  여럿이면 tar 로 묶어서. 목록은 `POST /fs/pack` 으로 맡기고 짧은 표로 받는다
- **폴더 통째로 받기** — 무압축 tar 로 흘려보낸다. 임시 파일 없이 첫 바이트가 즉시 나가고,
  크기를 미리 셈해 브라우저가 진행률을 그린다. 한글 이름은 PAX 로 담는다
- **파일 올리기** — [올리기] 또는 창에 끌어다 놓기. 하나씩 차례로, 진행률 표시.
  임시 이름으로 받아 다 받은 뒤 바꾼다. 같은 이름이 있으면 비켜서 저장한다
- **클립보드** — 위 막대의 [클립 ↑] 내 것을 원격에 넣기 / [클립 ↓] 원격 것을 가져오기.
  https 가 아니면 브라우저가 막으므로, 그때는 직접 Ctrl+C·Ctrl+V 할 칸을 내준다
- 브릿지 너머 하위 PC 의 파일도 그대로 다뤄진다 (`Bridge.Http`, 세션 토큰 20분 캐시)
- 시험: `bench/TarTest.cs` — 셈한 크기 = 실제 크기, 윈도우 `tar` 로 실제 해제,
  한글·긴 경로·빈 파일·3MB 바이트 일치·전송 중 파일 축소까지 확인

**v1.3.0**
- **브릿지** — 이 PC 를 문으로 삼아 같은 랜의 다른 PC 를 제어한다. 밖으로 난 문은 하나만
  두고 나머지는 그 뒤에 숨긴다 (PC 마다 터널을 열면 공개 주소가 그만큼 늘고, 그 자체가 위험)
- 로그인한 뒤 **어느 PC 를 볼지 고르는 창**이 화면 한가운데에 뜬다. 하위 PC 가 없으면
  뜨지 않고 바로 붙는다 (고를 것이 하나뿐인데 매번 누르게 하면 걸리적거리기만 한다)
- 창의 [하위 PC] 에서 넣기·고치기·연결 시험. [랜에서 찾기] 로 대역을 훑어 한꺼번에 등록
- 하위 PC 비밀번호는 DPAPI 두 벌 봉인. 대리 프로세스(SYSTEM)가 대신 로그인한다
- 하위 PC 기록에 브릿지 IP 가 아니라 **실제로 조작하는 사람의 IP** 가 남는다
- 창에 "이 화면 N명 / 하위 PC 로 N명 지나가는 중" 을 나눠 표시 (뭉뚱그리면 잘못 읽힌다)
- **앱 모드(PWA)** — 브라우저에서 앱으로 설치된다. 주소창과 탭이 걷혀 화면이 그만큼 넓어진다.
  아이콘은 `workbridge.ico` 에서 그때그때 만든다 (png 를 따로 두면 한쪽만 고쳐진다)
- 서비스 워커는 아무것도 캐시하지 않는다 — 설치만 되게 하고 끼어들지 않는다

**v1.2.3**
- 텔레그램 봇 토큰을 소스 상수(`Notify.BotToken`)로 고정. 설정 창에서 뺐다
- 쓰는 사람이 정하는 것은 chat_id 하나. [봇 열기]·[내 chat_id 찾기]로 손으로 칠 것 없음
- 찾은 chat_id 옆에 누구 것인지 표시 (봇 하나를 여럿이 쓰면 남의 것이 잡힌다)
- 설치 파일 preset 은 chat_id 만 나른다. `preset.txt` 를 이름=값 여러 줄로 바꿈
  (옛 형식 — 키 한 줄 — 도 그대로 읽는다)

**v1.2.2**
- 외부망 주소가 바뀌면 텔레그램으로 알림. 오래 닫혀 있어도, 돌아와도 알림
- 알림 설정 창 — 봇 토큰, [내 chat_id 찾기], [시험 발송]
- 판단 기준을 설정 파일(`tgurl`)에 둬서 재부팅 사이의 주소 변경도 잡는다

**v1.2.1**
- 외부망 지킴이. 공개 주소로 1분마다 왕복해 보고, 죽었으면 알아서 다시 연다
  (프로세스만 보면 안 된다 — 중계가 살아 있는데 터널만 죽는 고장이 있다)
- 회선이 끊긴 것과 터널이 죽은 것을 구별. 회선이 없으면 다시 열지 않는다
- 다시 열기 실패는 15 → 30 → 60 → 120 → 300초로 늦춘다 (관제쪽을 두들기지 않게)
- 왕복이 확인된 장비 이름을 설정에 굳혀 공개 주소가 떠도는 것을 막음
- `Tunnel.Stop()` 이 더 이상 락을 기다리지 않는다 (여는 도중 닫으면 창이 얼던 것)
- 인증 없는 `/ping` 추가 (지킴이 왕복용, 2바이트)
- 외부망이 왜 닫혀 있는지 창에 한 줄로 보여 줌

**v1.2.0**
- 원격 데스크톱(RDP) 세션 추적. 콘솔만 보다가 잠긴 화면만 잡던 것을 고침
- 끊긴 RDP 세션을 콘솔로 되돌려 검은 화면 방지 (`tscon`, 끌 수 있음)
- 화면 해상도: 창에서 선택 + 브라우저에서 원격 변경 + 5초마다 유지
- 가상 모니터 드라이버를 설치 파일에 포함 (모니터 없는 PC 용, 기본 꺼짐)
- 포트를 바꾸면 서버·방화벽·터널이 함께 따라감
- 설정을 ProgramData 로 옮기고 사용자 쓰기 권한 부여
- 터널 개통 중 창이 얼던 데드락 수정, 진행 상황 표시
- 아이콘을 눌렀는데 창이 안 뜨던 것 수정 (`--tray` 로 구분)

**v1.1.0**
- Desktop Duplication 캡처 (25fps → 56fps), 축소 전송, 커서 분리
- 모바일 트랙패드 조작, 제스처 재설계, 한글 일괄 입력
- 잠금 화면 제어 (서비스 + SYSTEM 대리 프로세스)
- 트레이 아이콘, 중복 실행 차단

## 사용자

한국어로 답한다. **추측하지 말고 실측한다** — 이 프로젝트는 "빠를 것 같다" 로 고른
선택이 측정에서 전부 뒤집힌 이력이 있다. 벤치를 먼저 만들고 숫자로 결정한다.

코드 주석은 "무엇" 이 아니라 **"왜"** 를 적는다. 특히 겪어서 알게 된 것은
그 사고를 주석에 남긴다 — 다음 사람이 같은 곳에서 넘어지지 않도록.

되돌리기 어려운 일(서비스 설치, 키 폐기, 파일 삭제)은 하기 전에 확인받는다.


