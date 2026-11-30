# Gemini OAuth 검증 기록 — 2026-11-16

## 대상과 범위

- 저장소: D:\Src\WorkBridge. PhonePilot은 문서만 참고했다.
- 대상 PC: NAJUNGHO. HomePC_AMD 실행 계정은 NT AUTHORITY\SYSTEM, 운영 WorkBridge은 1.9.12다.
- 본체/Setup 소스는 1.9.9, web-mcp package.json은 기존 1.9.8이다. 버전을 임의 변경하거나 전체 Setup을 재빌드하지 않았다.
- 기존 영상·캡처·빌드 등의 미커밋 변경을 보존했다. 이번 변경은 web-mcp 인증 코드·테스트와 관련 문서다.
- 운영 서비스·예약 작업·설정·인증 정보·포트를 변경하지 않았다. GitHub 커밋·푸시·릴리즈 업로드도 하지 않았다.

## 자동 검사

web-mcp에서 npm test 실행.

| 항목 | 결과 |
|---|---|
| 전체 | 78 |
| 통과 | 77 |
| 실패 / 취소 | 0 / 0 |
| 건너뜀 | 1 |
| 실행 시간 | 20,953.6883ms |

[전체 시험 로그](../artifacts/gemini-oauth-tests-20261116.log)

건너뛴 항목: actual SSHTunnel shared screen/OAuth/file routes and real HTTPS browser login.
명시적 환경 변수 RC_SSH_FIXTURE가 없어 실행하지 않았다. 실제 SSH 터널 통합 성공으로 보고하지 않는다.

검증 내용:

- 수정 전 Google 콜백 6개 DCR과 긴 state 거부 재현.
- 6개 콜백 등록·각 URI 승인, 미등록/혼합/중복/비정규 URI 거부.
- 코드 발급 URI 결합, secret·PKCE·resource·scope 검사, 코드 재사용 거부.
- 특수문자·비ASCII state, UTF-8 8KiB 경계, 최악 URL 인코딩 GET/POST, 암호화 대기 저장·재시작·만료.
- Google confidential refresh 유지, 새 access 발급, client 격리, 일시 오류·저장 실패·해제·재시작.
- 공개 Google·ChatGPT·Claude의 refresh 회전·재사용 감지, native loopback 임시 포트 호환.
- CSRF·동일 출처·비밀번호·취소, 등록 한도·고정 사유 진단·비밀값 미노출.
- 기존 공식 SDK·Windows fixture·LAN IP 분리·파일 전송/재개/무결성·소유권 회귀.
- 격리 Chrome + Caddy HTTPS + Windows fixture에서 Google DCR 기본 confidential 인증,
  로그인·취소·자동/수동 복귀, MCP pc_get_status와 refresh.

Google 콜백은 테스트 브라우저에서 가로챘다. 합성 자격 증명을 사용했으며 실제 Google 계정 승인이나 외부 Google 서버의 코드 교환은 수행하지 않았다.

## 패키지

공식 빌드_webmcp.ps1로 생성했다. 고정 Node/Caddy 해시와 Node의 OpenJS Foundation 서명을 검사하고 lockfile 기반으로 배포 의존성을 설치했다.

- [서버 ZIP](../dist/WorkBridge_WebMCP_Gemini_20261116.zip)
- [SHA-256 파일](../dist/WorkBridge_WebMCP_Gemini_20261116.zip.sha256)
- 크기: **58,530,682 바이트**
- SHA-256: 325338923b92f6b5a99510b7bd0a99713bb35cfd2ded3a6f375211c3ef336f65
- 표준 dist/WorkBridge_WebMCP.zip과 날짜가 붙은 ZIP의 바이트가 동일하다.
- ZIP 항목 3,684개를 공식 배포 허용 목록과 비교했다. 운영 설정·인증 저장소는 포함하지 않는다.
- gateway.mjs, auth-state.mjs, server.mjs, tailscale-server.mjs, private-server.mjs,
  README.md, package.json, package-lock.json의 ZIP 내부 SHA-256이 소스와 일치한다.
- [패키지 검증 기록](../artifacts/gemini-package-verification-20261116.json), [빌드 로그](../artifacts/gemini-webmcp-build-20261116.log)
- git diff --check 통과. 기존 혼합 줄바꿈은 유지하고 변경 줄만 정리했다.

이 ZIP은 **서버 배포용**이며 GPT/Gemini에 업로드하는 플러그인이나 Setup 설치 파일이 아니다.
운영 서버에는 적용하지 않았다. 본체 소스와 설치 버전의 차이를 정리하고 대상 설치본과 호환성을 확인한 뒤 적용해야 한다.
패키지에 새 전자서명을 추가하지 않았으며 실행 의존성 서명 검증과 ZIP 해시 검증을 수행했다.

## 남은 확인

수정본 적용 뒤 실제 Gemini에서 공개 HTTPS /mcp 주소로 DCR → 원격제어 로그인·승인 → token 교환 → pc_get_status까지 확인해야 한다.
별도 CIMD/CORS/인증 방식 문제가 관찰되면 실제 요청 근거로 분석한다.

[구현 설명과 Gemini 연결 방법](gemini-oauth-20261116.md)
