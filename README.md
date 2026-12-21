# Jasbyte Archive

Jasbyte Archive는 내 PC에서 Markdown 기록을 보관하고 검색하기 위한 개인 지식 아카이브입니다. 현재 **P0 기반 환경**에서는 홈을 열어 로컬 API 연결을 확인할 수 있습니다. 문서 저장·검색과 AI 연동은 아직 제공하지 않습니다.

## 준비

[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)와 [Node.js 26 및 npm 11](https://nodejs.org/en/download)이 필요합니다. Windows x64에서 PowerShell 7.7.0, Git 2.55.0, .NET SDK 10.0.404, Node.js 26.13.1과 npm 11.20.0으로 확인했습니다. 모든 명령은 클론 루트에서 실행하세요. [global.json](global.json)이 설치된 안정판 .NET 10 SDK를 선택합니다.

### 처음 설치하거나 기존 백엔드에서 전환할 때

이미 프런트엔드를 설치했다면 `dotnet --version`과 `dotnet restore` 명령만 실행하세요. 서버는 기존 가상환경을 사용하지 않습니다.

```powershell
dotnet --version
node --version
npm.cmd --version
dotnet restore backend/JasbyteArchive.slnx --locked-mode
npm.cmd ci
npm.cmd run browser:install
```

처음에는 패키지와 테스트용 Chromium을 내려받습니다. `npm.cmd ci`는 이 프로젝트의 기존 `node_modules`를 교체합니다. 다른 작업이 있다면 새 클론에서 시작하세요. 설치 후에는 API 키, 개인 문서, 외부 인터넷 없이 실행할 수 있습니다.

## 빌드한 화면 열기

```powershell
$env:ASTRO_TELEMETRY_DISABLED = '1'
npm.cmd run build --workspace frontend
dotnet run --project backend/JasbyteArchive.Api --no-restore -- --mode built
```

[홈 열기](http://127.0.0.1:8000/)에서 **연결됨**을 확인합니다. ASP.NET Core 서버 하나가 UI와 API를 함께 제공합니다. 정적 화면이 바뀌지 않았다면 다음부터는 마지막 명령만 실행하세요. 종료할 때는 해당 터미널에서 **Ctrl+C**를 누릅니다.

## 개발 모드

빌드 없이 작업할 수 있습니다. 실행 중인 빌드 서버를 먼저 종료하고 PowerShell 창 두 개를 엽니다.

**창 A · API**

```powershell
dotnet run --project backend/JasbyteArchive.Api --no-restore -- --mode dev
```

**창 B · Astro**

```powershell
$env:ASTRO_TELEMETRY_DISABLED = '1'
npm.cmd run dev --workspace frontend
```

[개발 화면](http://127.0.0.1:4321/)을 엽니다. 브라우저는 상대 주소 `/api/v1/health`를 요청하고 Astro가 같은 경로로 API에 전달합니다. 새 터미널에서 다음 명령으로 직접 요청과 프록시 응답을 비교할 수 있습니다.

```powershell
Invoke-RestMethod http://127.0.0.1:8000/api/v1/health
Invoke-RestMethod http://127.0.0.1:4321/api/v1/health
Get-NetTCPConnection -State Listen -LocalPort 8000,4321
```

두 응답은 HTTP 200과 `{"status":"ok"}`이고 두 서버는 `127.0.0.1`에서만 수신합니다. 창 A에서 Ctrl+C를 누르고 개발 화면을 새로고침하면 **연결 실패**가 표시됩니다. A의 명령을 다시 실행한 뒤 **다시 시도**를 누르세요. 상태 확인은 페이지를 열거나 직접 재시도할 때 한 번만 실행됩니다. 종료 시 창 A와 B에서 각각 Ctrl+C를 누릅니다.

## 검증

8000번과 4321번 포트를 비운 뒤 실행하세요. 브라우저 검사는 빌드한 정적 화면을 사용하며 자체 서버를 시작하고 종료합니다.

```powershell
$env:ASTRO_TELEMETRY_DISABLED = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
dotnet build backend/JasbyteArchive.slnx --no-restore
dotnet test --solution backend/JasbyteArchive.slnx --no-restore
npm.cmd run lint --workspace frontend
npm.cmd run typecheck --workspace frontend
npm.cmd run test --workspace frontend
npm.cmd run build --workspace frontend
npm.cmd run test:e2e
```

- xUnit은 임시 루프백 포트에서 상태 응답, Host·Origin 제한과 API의 JSON 404를 검사합니다. Vitest는 잘못된 응답과 시간 초과를 확인합니다.
- Playwright는 Chromium에서 실제 빌드 화면과 API 연결을 확인하고 외부 요청이 발생하면 실패합니다.
- 의존성 변경 후 두 프로젝트의 `backend/*/packages.lock.json`과 루트 `package-lock.json`을 검토합니다. [xUnit v3](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform)는 Microsoft.Testing.Platform에서 실행합니다.

## 설정과 데이터 경계

P0는 기본값으로 동작합니다. [설정 예시](.env.example)는 참고용이며 백엔드가 `.env` 파일을 자동으로 읽지 않습니다. 설정이 필요하면 PowerShell 프로세스 환경을 사용합니다.

| 환경 변수 | P0 동작 |
|---|---|
| `APP_HOST`, `APP_PORT` | 각각 `127.0.0.1`, `8000`만 허용합니다. 개발 화면은 4321번을 사용합니다. |
| `AI_ENABLED` | `false`만 허용합니다. AI 공급자를 호출하지 않습니다. |
| `ARCHIVE_DATA_DIR` | 예약 항목입니다. 경로가 지정돼도 접근하거나 생성하지 않습니다. |

정적 파일은 `frontend/dist`에서만 제공합니다. 개인 문서, 백업, DB와 키는 저장소 밖에 보관하세요. 개발 서버를 공개하거나 외부 주소에 바인딩하지 마세요.

## 문제가 생기면

| 증상 | 확인할 내용 |
|---|---|
| 포트 충돌 | 위 포트 확인 명령으로 확인한 뒤 직접 실행한 이전 서버만 종료하세요. |
| 403 또는 연결 실패 | `localhost` 대신 위의 숫자 주소를 쓰고 API를 확인하세요. 응답을 5초 안에 받지 못하면 수동으로 다시 시도하세요. |
| UI 빌드 누락 또는 안전하지 않은 경로 | 링크가 없는 작업 사본에서 `npm.cmd run build --workspace frontend`를 실행하세요. |
| 잠금 파일 불일치 또는 실행 도구 누락 | 버전과 현재 폴더를 확인하고 최초 설치 절차를 다시 실행하세요. 잠금 파일을 임의로 삭제하지 마세요. |
| Chromium 실행 파일 누락 | `npm.cmd run browser:install`을 다시 실행하세요. |

[기획서](PRODUCT_SPEC.md) · [개발 계획](PLANS.md) · [P0 명세](specs/001-project-foundation/spec.md) · [백엔드 전환 결정](docs/adr/008-aspnet-core.md) · [P1 명세 초안](specs/002-archive-data/spec.md) · [진행 기록](docs/progress.md)
