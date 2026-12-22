# Jasbyte Archive 사용 및 개발 안내

## Windows에서 더블클릭으로 실행

1. 클론 안의 **`backend\JasbyteArchive.exe`**를 더블클릭하세요. 콘솔 창 없이 서버가 시작되고 기본 브라우저로 [홈](http://127.0.0.1:8000/)이 열립니다.
2. 브라우저를 닫아도 실행기는 유지됩니다. 다시 열려면 실행 파일을 한 번 더 실행하거나 시계 옆 트레이의 Jasbyte Archive 아이콘을 더블클릭하세요. 아이콘이 안 보이면 숨겨진 아이콘을 펼치세요.
3. 입력한 내용을 저장한 뒤 트레이 아이콘을 오른쪽 클릭하고 **종료**를 선택하세요. 개발 서버를 시작하거나 빌드를 갱신하기 전에도 종료하세요.

기본 데이터 폴더는 `%USERPROFILE%\Documents\JasbyteArchiveData`입니다. 처음 실행할 때 필요한 하위 폴더를 만들고 이후에도 같은 위치를 사용합니다. 실행기에 전달된 `ARCHIVE_DATA_DIR`가 있으면 해당 기존 폴더를 우선합니다. 유효하지 않으면 실행을 중단합니다. 이전에 다른 폴더를 사용했다면 기존 데이터가 자동으로 이동하지 않습니다. PowerShell에서만 설정한 환경 변수는 탐색기에서 더블클릭할 때 전달되지 않습니다.

이 실행 파일은 Windows x64용이며 .NET 10 Desktop 및 ASP.NET Core 런타임과 클론의 `backend/JasbyteArchive.slnx`, `frontend/dist`를 사용합니다. 파일은 `backend` 안에 두세요. 바탕화면에서 사용하려면 바로 가기를 만들 수 있습니다. 실행 파일은 Git에서 제외하므로 새 클론에서는 아래 준비와 실행 파일 생성이 한 번 필요합니다.

## 준비

[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)와 [Node.js 26 및 npm 11](https://nodejs.org/en/download)이 필요합니다. Windows x64에서 PowerShell 7.7.0, Git 2.55.0, .NET SDK 10.0.404, Node.js 26.13.1과 npm 11.20.0으로 확인했습니다. 모든 명령은 클론 루트에서 실행하세요. [global.json](../global.json)이 설치된 안정판 .NET 10 SDK를 선택합니다.

### 처음 설치하거나 기존 백엔드에서 전환할 때

기존 클론에서도 `package-lock.json`이 바뀌었다면 `npm.cmd ci`를 다시 실행하세요. Markdown 미리보기는 [Marked](https://marked.js.org/)의 토큰에서 허용한 요소만 생성합니다.

```powershell
dotnet --version
node --version
npm.cmd --version
dotnet restore backend/JasbyteArchive.slnx --locked-mode
npm.cmd ci
npm.cmd run browser:install
```

처음에는 패키지와 테스트용 Chromium을 내려받습니다. `npm.cmd ci`는 이 프로젝트의 기존 `node_modules`를 교체합니다. 다른 작업이 있다면 새 클론에서 시작하세요. 설치 후에는 API 키, 개인 문서, 외부 인터넷 없이 실행할 수 있습니다.

### Windows 실행 파일 생성 및 갱신

실행기를 종료하고 클론 루트의 PowerShell 7.4 이상에서 다음 명령을 실행하세요. [빌드 스크립트](../Build-Launcher.ps1)가 .NET 잠금 파일을 확인하고 정적 화면과 Release 실행 파일을 빌드합니다.

```powershell
.\Build-Launcher.ps1
```

기존 설치를 갱신할 때는 작업 내용을 저장하고 `.\Update-Launcher.ps1`로 대상만 확인할 수 있습니다. 검증한 커밋에서 `.\Update-Launcher.ps1 -Apply`를 실행하면 별도 사본에서 먼저 빌드하고 두 DLL과 공개 파일을 검사합니다. 이 클론과 로그인 세션, 127.0.0.1의 8000번 포트 소유자가 일치할 때만 트레이 앱에 정상 종료를 요청합니다. 강제 종료하거나 자동 재실행하지 않습니다.

교체에 실패하면 기존 화면을 되돌립니다. 성공 시 출력한 `previous` 폴더에 이전 EXE와 `dist`가 남습니다. 수동으로 되돌릴 때도 앱을 종료하고 두 항목을 같이 복구하세요. 최초 설치에는 기존 빌드 명령을 사용합니다. `.\tests\launcher-update.ps1`은 합성 파일과 가짜 프로세스로 교체·복구를 검사합니다.

## 데이터 폴더 선택

이 절부터는 개발·테스트를 위해 직접 서버를 실행하는 방법입니다. 더블클릭으로 사용하는 경우에는 생략하세요.

PowerShell에서 아래 두 방법 중 하나를 선택하고 같은 창에서 서버를 실행하세요. 설정을 생략하면 연결 상태만 확인할 수 있습니다. 테스트에는 새 임시 폴더를 사용하세요.

```powershell
$env:ARCHIVE_DATA_DIR = [IO.Directory]::CreateTempSubdirectory('jasbyte-demo-').FullName
```

계속 보관할 때는 저장소 밖에 전용 로컬 폴더를 미리 만들고 매번 **같은 경로**를 입력하세요. 기존 Obsidian 보관함을 직접 지정하지 마세요. 아래 명령은 이번 PowerShell 세션에만 적용됩니다.

```powershell
$env:ARCHIVE_DATA_DIR = Read-Host '전용 데이터 폴더의 절대 경로'
```

## 빌드한 화면 열기

```powershell
$env:ASTRO_TELEMETRY_DISABLED = '1'
npm.cmd run build --workspace frontend
dotnet run --project backend/JasbyteArchive.Api --no-restore -- --mode built
```

[홈 열기](http://127.0.0.1:8000/)에서 **연결됨**을 확인합니다. ASP.NET Core 서버 하나가 UI와 API를 함께 제공합니다. 정적 화면이 바뀌지 않았다면 다음부터는 마지막 명령만 실행하세요. 종료할 때는 해당 터미널에서 **Ctrl+C**를 누릅니다.

## 첫 기록부터 복구까지

1. 홈이나 공통 메뉴에서 **빠른 기록**을 열고 한 줄을 저장하세요. 제목을 생략하면 첫 비공백 줄로 파일명을 만듭니다. 민감한 내용이 있다면 별도 제목을 입력하세요.
2. **검색**에서 한글 일부나 `C#` 같은 단어를 입력하세요. 여러 단어를 모두 포함한 문서가 먼저 나옵니다. 검색과 전체 기록 모두 검색어 없이 분류·태그·상태·유형으로 찾을 수 있습니다. 태그는 정확한 이름을 입력하고 Enter를 누르세요. 검색어가 있으면 관련도순으로 표시하고, 지우면 선택했던 목록 정렬로 돌아갑니다.
3. 문서를 열어 **편집**에서 속성을 바꾸거나 다른 문서를 제목으로 찾아 연결하세요. **미리보기**에서 코드와 표를 확인한 뒤 저장하세요. 원격 이미지는 대체 텍스트만 표시합니다.
4. 문서 상세의 목차에서 원하는 절로 이동하세요. 좁은 창에서는 **목차**를 눌러 펼칩니다. 코드 블록의 **복사**를 누르면 들여쓰기와 빈 줄을 유지해 복사합니다. C# 표기(`cs`, `csharp`, `c#`)가 있는 블록은 로컬에서 구문을 강조합니다.
5. **더보기**에서 보관·보관 해제, 내보내기, 휴지통 이동을 선택합니다. 보관과 해제는 편집 화면에서 저장할 때 적용됩니다. **보관**한 문서는 상태 필터에서 찾습니다. **휴지통으로 이동**한 문서는 휴지통에서 복구합니다. **Markdown 내보내기**는 YAML과 연결 ID를 포함하므로 공개 전에 내려받은 파일을 검토하세요.
6. **설정**에서 [외부 편집 후 재색인](#obsidian에서-기존-문서-편집하기)과 [백업·복원](backup-and-restore.md)을 확인하세요. 백업은 꺼내 쓸 수 있도록 별도 장치에도 안전하게 보관하세요.

탐색 중에는 **Ctrl+K**로 검색창에 커서를 놓을 수 있습니다. 브라우저가 단축키를 먼저 처리하면 메뉴의 **검색**을 사용하세요. 편집기 본문에서는 기존 링크 삽입 단축키가 유지됩니다. 검색 결과의 태그를 누르면 다른 조건은 유지한 채 해당 태그로 다시 찾습니다.

검색이나 전체 기록에서 문서를 열고 뒤로 가면 최신 결과에서 읽던 위치로 돌아갑니다. 탭의 세션 저장소에는 최근 목록 10개의 적용 조건과 위치만 보관합니다. 마지막 사용 후 30분이 지나면 다음 조회 때 정리하며, **초기화**로 현재 목록의 조건을 지울 수 있습니다. 브라우저에서 탭 저장소를 차단하면 복원 없이 사용할 수 있습니다.

저장 응답을 받지 못했다면 현재 화면을 유지한 채 다른 탭에서 최근 문서를 먼저 확인하세요. 브라우저를 닫으면 저장하지 않은 입력은 사라집니다.

## 개발 경험을 한 줄부터 남기기

1. 홈 입력란에 증상 한 줄을 적고 **미정리에 저장**을 누르세요. 제목이나 서식이 필요하면 **편집기 펼치기**로 이어서 씁니다. 이미지를 붙여 넣어도 편집기가 펼쳐집니다. 빠른 기록의 첫 비공백 줄은 제목과 파일명에 쓰일 수 있으니 오류 로그의 개인 경로와 비밀 값을 먼저 지우세요.
2. **기록 열기 → 편집 → 기록 양식**에서 문제 해결, 기술 결정, 적용 기록 중 하나를 고르세요. 유형이 어떻게 바뀌는지 확인한 뒤 **본문 끝에 추가**합니다. 적용 직후 **추가 취소**는 본문과 유형을 함께 복원합니다. Ctrl+Z는 본문에만 적용됩니다. 일반 메모는 양식 없이도 저장할 수 있습니다.
3. **출처 메모**로 자료 이름이나 실험 버전을 추가하세요. 앞뒤 공백을 제거한 뒤 1~500자의 한 줄을 받습니다. 줄바꿈·제어 문자·백틱·내부 이미지 경로는 사용할 수 없습니다. 입력한 주소나 커밋은 문자로 남습니다. 내부 기록을 연결하려면 본문에서 `[[`를 입력하세요.
4. 저장한 뒤 미정리 상세에서 **정리 완료**를 확인하면 상태가 검토 완료로 바뀝니다. 폴더·별표는 유지됩니다. 해결 여부는 본문에 직접 적으세요. 미정리 목록에서 열었다면 **미정리로 돌아가기**로 이어서 정리할 수 있습니다.
5. 검색에 오류 일부(예를 들어 `OnHit`)를 입력하고 유형을 **문제 해결**로 좁혀 보세요. 이전에 실패한 방법과 당시 검증 결과를 읽고 지금과 다른 조건을 확인하세요.

출처 메모는 본문의 일부로 개인 사본과 원고에 포함될 수 있습니다. 공개 전 직접 확인하세요. 저장 결과를 못 받으면 같은 화면에서 재시도하세요. 정리 완료의 결과가 불확실하면 앱이 최신 상태를 먼저 조회합니다. 미저장 입력은 브라우저를 닫거나 새로고침하면 사라질 수 있습니다.

## 폴더와 즐겨찾기

사이드바에서 **폴더 만들기**를 누르고 이름과 상위 폴더를 선택하세요. 폴더 이름은 1~60자, 트리는 최대 8단계와 500개입니다. 폴더 왼쪽 화살표로 하위 항목을 펼치고 제목을 누르면 직접 속한 기록을 봅니다. 오른쪽 **⋯**에서 이름과 상위 폴더를 바꿀 수 있습니다.

**전체 기록**에서 문서 옆의 별표를 누르거나 **폴더 이동**을 선택하세요. 위치는 하나만 지정할 수 있습니다. **폴더 없음**으로 되돌려도 파일과 분류는 유지됩니다. 미정리는 상태가 inbox인 문서입니다. 폴더 배치나 별표만으로는 미정리에서 빠지지 않습니다. 상태는 기존 편집 화면에서 변경하세요.

검색과 전체 기록에서 폴더, 하위 폴더 포함, 즐겨찾기만, 기존 필터를 조합할 수 있습니다. 보관한 기록은 상태를 보관으로 지정해 읽고, 보관 해제 후 위치를 변경하세요. 휴지통과 누락된 기록의 위치도 유지합니다. 삭제할 폴더에 하위 폴더나 숨은 기록이 있으면 먼저 복구하고 옮기세요. 원본이 영구히 누락된 경우 연결을 강제로 해제할 수 없습니다.

다른 창에서 변경했거나 응답을 받지 못하면 **최신 상태 확인**으로 먼저 확인하세요. 이름·이동·별표는 원본과 별도로 저장합니다. [백업과 복원](backup-and-restore.md)에서 버전 호환성과 제외 범위를 확인하세요.

## 본문에서 문서 연결하기

1. 빠른 기록이나 편집 화면의 본문에서 `[[`를 입력하고 제목을 검색한다. 동명 문서는 폴더, 분류와 본문 일부로 구분한다.
2. ↑·↓로 고른 뒤 Enter를 누르거나 후보를 누른다. Esc로 닫으면 입력한 글자는 남는다. 코드나 기존 링크 안에서는 후보를 띄우지 않는다.
3. 저장하고 본문 링크로 이동한다. 대상의 **이 기록을 참조한 문서**에서 출처를 누르면 첫 인용 위치로 돌아간다. 직접 연결만 있거나 원문이 달라졌다면 문서 처음부터 확인한다.

같은 문서를 여러 번 언급해도 **연결한 문서**에는 한 번만 표시된다. 직접 연결을 해제해도 본문 참조는 남는다. 연결을 완전히 없애려면 본문의 해당 링크도 지운다.

- 저장 형식은 `[표시 문구](#jasbyte-note-문서UUID)`다. 제목이나 폴더가 바뀌어도 같은 문서를 열며 작성 당시의 문구는 유지된다. `[[제목]]` 자체는 연결로 변환하지 않는다.
- 보관한 출처는 참조 목록에 나오지 않는다. 휴지통에 있거나 식별할 수 없는 대상은 열 수 없다. 같은 이름의 다른 문서로 대체하지 않는다.
- Obsidian에서 편집할 때는 내부 주소와 문서 ID를 유지하고 앱에서 재색인한다. 앱 밖에서는 이 주소로 문서를 탐색할 수 없다.
- Markdown 다운로드는 내부 주소를 포함하는 개인 사본이다. Velog용 원고에서는 내부 링크를 문구로 바꾸거나 공개 가능한 HTTPS 주소로 교체한 후 다시 검토한다.

## Markdown 편집기

빠른 기록과 새 문서·편집 화면에서 본문을 선택하고 서식 버튼을 누르세요. **H1·H2·H3**는 현재 줄의 제목 수준을 바꿉니다. 여러 줄을 선택해 인용, 글머리 목록, 번호 목록을 넣을 수도 있습니다. 코드 블록에 언어를 지정하려면 여는 백틱 뒤에 `csharp`처럼 언어 이름을 적으세요.

| 동작 | Windows 단축키 |
|---|---|
| 굵게 | Ctrl+B |
| 기울임 | Ctrl+I |
| 취소선 | Ctrl+Shift+X |
| 링크 | Ctrl+K |
| 이미지 붙여넣기 | Ctrl+V |
| 저장 | Ctrl+S |

이미 입력한 글자를 선택한 뒤 링크를 누르면 주소 부분이 선택됩니다. 주소를 붙여넣으면 됩니다. 서식 단축키는 본문에서, 저장은 편집 폼에서 작동합니다. 저장하기 전에 화면을 닫으면 입력이 사라질 수 있습니다.

넓은 창에서는 **나란히**로 원문과 미리보기를 비교하고 **작성**이나 **미리보기**로 한쪽을 넓게 볼 수 있습니다. 창 너비가 1024px 미만이면 작성과 미리보기를 전환하세요. 본문 아래 **상세 설정**에서 분류, 유형, 상태, 태그와 관련 문서를 편집하세요. 접으면 작성하던 위치로 돌아오며 변경한 속성은 그대로 저장됩니다. AI 정책은 **고급 설정**에 있습니다. 제목 아래에서 현재 분류와 전송 허용 여부를 확인할 수 있습니다.

태그는 **Enter** 또는 **추가**로 확정하고, 표시된 태그의 ×를 눌러 제거합니다. 여러 줄을 붙여 넣으면 한 줄씩 추가됩니다. 공백과 쉼표가 들어간 태그도 한 개로 처리합니다. 태그는 하나당 40자, 문서마다 20개까지 가능합니다. 마지막 태그를 입력한 직후 **Ctrl+S**를 눌러도 함께 저장됩니다.

화면 위쪽에 **미저장**이 보이면 **저장**을 눌러야 변경 내용이 기록됩니다. 관련 문서를 검색만 하거나 내용을 원래대로 되돌리면 이탈 경고가 표시되지 않습니다. **저장 확인 필요**가 보이면 재시도 전에 다른 탭에서 최근 문서를 확인하세요.

### 이미지 붙여넣기

1. Windows에서 **Win+Shift+S**로 캡처하거나 이미지를 복사하세요.
2. 본문에서 원하는 위치를 클릭하고 **Ctrl+V**를 누르세요. 선택한 글자가 있다면 이미지로 바뀝니다. 미리보기에서 확인하고 대괄호 안의 ‘이미지’를 설명으로 바꿀 수 있습니다.
3. **Ctrl+S**로 저장하세요. 저장 전에 실행 취소하거나 경로를 지우면 해당 파일을 저장하지 않습니다.

클립보드의 PNG·JPEG·WebP 한 장을 PNG로 변환합니다. 변환 전후 각각 최대 8 MiB, 가로·세로 각각 최대 8192px, 전체 16,777,216픽셀까지 지원합니다. 이미지 주소만 복사하면 텍스트로 붙습니다. 외부 이미지와 HTML은 자동으로 불러오지 않습니다.

이미지는 문서 저장 시 `vault/jasbyte-images/`에 먼저 기록합니다. 문서 저장이 실패하거나 나중에 링크를 지워도 이미 기록된 파일은 유지되며 [백업](backup-and-restore.md)에 포함됩니다. Markdown 한 개를 다운로드하면 이미지 경로만 들어갑니다. 다른 도구로 옮길 때는 `vault/notes/`와 `vault/jasbyte-images/`를 함께 복사하세요.

## 개발 모드

빌드 없이 작업할 수 있습니다. 실행 중인 빌드 서버를 먼저 종료하고 PowerShell 창 두 개를 엽니다.

**창 A · API** — 데이터 폴더를 선택한 창에서 실행하세요.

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

## 문서 API 사용하기

데이터 폴더는 명시적으로 지정합니다. 비워 두면 홈과 상태 확인은 사용할 수 있고 인증된 데이터 요청은 503을 반환합니다. 첫 데이터 요청이 폴더 아래에 `vault/notes`, `trash`, `index`를 준비합니다. 첫 재색인에서 `integrity/known-notes.json`에 비교용 UUID를 기록합니다. 이 파일을 지우지 마세요. 백업할 때 `backups`가 추가됩니다. 일반 Markdown을 자동으로 가져오지 않습니다.

**터미널 A**에서 기존 서버를 종료하고 아래 명령을 실행합니다. 예시는 테스트 전용 임시 폴더를 새로 만듭니다. 보관할 기록은 저장소 밖의 별도 로컬 폴더를 미리 만들고 매번 같은 절대 경로를 지정하세요.

```powershell
$env:ARCHIVE_DATA_DIR = [IO.Directory]::CreateTempSubdirectory('jasbyte-demo-').FullName
dotnet run --project backend/JasbyteArchive.Api --no-restore -- --mode dev
```

**터미널 B**에서 세션을 열고 한 줄을 작성해 보세요. 제목을 생략하면 첫 비공백 줄의 최대 200자가 제목과 파일명에 사용됩니다. 민감한 내용이 있다면 별도 제목을 지정하세요.

```powershell
$origin = 'http://127.0.0.1:8000'
$api = "$origin/api/v1"
$session = Invoke-RestMethod "$api/session" -SessionVariable archive
$headers = @{ Origin = $origin; 'X-CSRF-Token' = $session.csrf_token }
$json = @{ body = '연습용 기록' } | ConvertTo-Json
$note = Invoke-RestMethod "$api/documents" -Method Post -Headers $headers -WebSession $archive -ContentType 'application/json; charset=utf-8' -Body $json
$note | Select-Object id, title, ai_policy, index_state
$detail = Invoke-RestMethod "$api/documents/$($note.id)" -WebSession $archive -ResponseHeadersVariable responseHeaders
$etag = $responseHeaders.ETag[0]
```

문서 수정과 삭제에는 직전에 읽은 ETag가 필요합니다. 다음 예시는 위에서 만든 기록의 제목만 변경하며 다른 속성을 유지합니다.

```powershell
$edit = $detail | Select-Object title, category, tags, type, status, ai_policy, related_ids, body
$edit.title = '수정한 연습 기록'
$updated = Invoke-RestMethod "$api/documents/$($note.id)" -Method Put -Headers ($headers + @{ 'If-Match' = $etag }) -WebSession $archive -ContentType 'application/json; charset=utf-8' -Body ($edit | ConvertTo-Json -Depth 4)
```

| 경로 | 사용 방법 |
|---|---|
| `GET /session` | HttpOnly·SameSite=Strict 쿠키와 CSRF 토큰을 발급합니다. 서버 재시작 후 다시 발급하세요. |
| `GET /documents`, `GET /trash` | 기본 page=1, limit=20, 최대 100입니다. 문서 목록은 category, tag, type, status로 필터링하고 sort=updated_at 또는 title로 정렬합니다. 기본 목록은 보관 문서를 제외합니다. |
| `POST /documents`, `GET /documents/{id}` | 생성과 상세 조회입니다. 한 줄 생성은 Inbox, inbox, knowledge, local_only로 시작합니다. 본문은 UTF-8 기준 256 KiB까지입니다. |
| `PUT /documents/{id}`, `DELETE /documents/{id}` | 전체 수정 또는 휴지통 이동입니다. `If-Match`에는 따옴표를 포함한 단일 ETag를 보냅니다. |
| `POST /trash/{id}/restore` | 원래 이름과 ID가 비어 있을 때 복구합니다. |
| `GET /index/status`, `POST /index/rebuild` | 마지막 검사 결과 조회와 로컬 재색인입니다. `issues`의 `MISSING`과 `missing_images`의 이미지 ID·참조 문서·휴지통 여부를 확인하세요. |
| `POST /index/missing/{id}/acknowledge` | 직접 삭제한 기록만 한 건씩 확인합니다. 최신 `missing_revision`을 큰따옴표로 감싸 `If-Match`로 보냅니다. 본문은 비웁니다. 형식 오류는 422, 원본 복귀·상태 변경은 409입니다. |
| `GET /search` | [검색 API](#문서-검색-api)로 제목·본문·태그를 검색합니다. |
| `GET /documents/{id}/export` | [다운로드 API](#markdown-다운로드-api)에 검토한 버전의 `If-Match`를 보냅니다. |
| `PUT /images/{id}` | 세션·Origin·CSRF와 Content-Length가 포함된 `image/png`를 전송합니다. 새 UUID 또는 동일 바이트 재시도는 204, 충돌은 409, 크기 초과는 413, 형식 오류는 422입니다. |
| `GET /images/{id}` | 세션이 필요합니다. 성공하면 PNG를 반환하고 파일이 없으면 404입니다. |
| `POST /backups` | 201은 사본 생성 결과입니다. `needs_review`와 `review_counts`를 확인하고 [새 폴더에 복원](backup-and-restore.md)해 검증하세요. |

모든 경로에는 `/api/v1`을 붙입니다. 상태 확인과 세션 발급 외에는 세션이 필요합니다. 변경 요청은 같은 출처의 Origin과 해당 세션의 `X-CSRF-Token`을 추가합니다. 생성·수정 외 요청은 본문을 비워 둡니다. 이는 로컬 브라우저 요청 보호이며 계정 로그인 기능은 없습니다.

- **새 기록 저장**은 같은 작성 화면에서 다시 시도하세요. [작성 시도별 UUID](adr/014-create-retry.md)를 `POST /documents`의 `Idempotency-Key`에 보냅니다. 최초 201, 같은 입력의 재시도 200, 기존 원본과 불일치·휴지통·누락 409, 잘못된 키 422입니다. 새 작성 화면을 열거나 별도 저장을 선택하면 새로운 기록입니다.
- **누락 확인**은 파일을 삭제하지 않습니다. 해당 UUID를 비교 대상에서 제외하므로 직접 삭제한 사실이 확실할 때만 확인하세요. `INTEGRITY_UNAVAILABLE`이면 비교 파일을 임의로 초기화하지 마세요.
- **게시 이력 손상**은 503 `PUBLICATION_CORRUPT`로 구분합니다. 이력에 의존하는 연결·등록·전체 백업은 중단합니다. [노트만 따로 보존](backup-and-restore.md#4-게시-이력-손상-시-노트만-보존하기)할 수 있습니다.
- **외부 편집**은 기존 파일의 본문·지원 속성과 이름만 변경하세요. UUID와 필수 YAML을 보존하고 편집기를 닫은 뒤 재색인하세요. 웹과 외부 편집기에서 동시에 저장하면 마지막 확인과 파일 교체 사이에 변경이 유실될 수 있습니다.
- **충돌**로 409가 오면 원본을 다시 읽고 비교하세요. 이름을 바꿨다면 먼저 재색인합니다. 삭제·오류 대상의 연결은 남고 제목은 숨겨집니다.
- **저장 응답이 dirty**이면 원본은 저장됐습니다. 같은 문서를 다시 생성하지 말고 재색인하세요. 복구 전에는 목록과 변경이 제한됩니다. 503이면 저장소 경로·권한과 색인 상태를 확인하세요.

## 검증

### 반복 개발 중 선택 검사

Windows에서 [Test-Changes.ps1](../Test-Changes.ps1)에 실패 시 영향을 기준으로 검사 범위를 지정하세요. 파일 이름만으로 위험을 판단하지 않습니다. 실제 사용자 입력, 화면 배치와 별도 수동 검사는 직접 확인하세요.

```powershell
# 동작을 보존하는 문구·스타일 수정은 타입 검사
.\Test-Changes.ps1 -Risk Low
# 일반 기능은 Web(타입·lint·단위·빌드·공개 검사), Server(.NET), Both 중 선택
.\Test-Changes.ps1 -Risk Medium -Area Both -Flow foundation.spec.ts
# 저장·복원·형식·보안 변경은 커밋 후 깨끗한 사본에서 전체 검사
.\Test-Changes.ps1 -Risk High
```

사용자 흐름이 바뀌면 `-Flow`에 `tests/e2e` 아래 관련 파일을 쉼표로 구분해 지정하세요. 생략하면 Medium에서 브라우저 검사는 실행하지 않습니다. High는 기존 [Verify.ps1](../Verify.ps1)을 실행합니다. 출력된 전체 검사 사본은 확인 후 정리할 수 있습니다.

[Prepare-Dev.ps1](../Prepare-Dev.ps1)은 개별 검사에 필요한 환경만 임시 Git 사본에 준비합니다. `.\Prepare-Dev.ps1 -Web`, `-Server`, `-Browser`로 따로 준비할 수도 있습니다. 첫 설치에는 네트워크가 필요할 수 있습니다. 검토한 새 파일만 먼저 `git add` 하세요. 추적 파일의 미커밋 변경은 `git stash create`로 작업 트리와 stash 목록을 바꾸지 않고 복사합니다. 무시된 파일과 개인 자료는 복사 대상에 넣지 마세요.

검사 사본은 편집용이 아닙니다. 설치 입력과 도구 버전이 같으면 의존성을 재사용합니다. 사본에 변경이 있어 중단되면 `git rev-parse --git-path jasbyte-dev.path`가 가리키는 파일에서 위치를 확인하세요. 사본의 작업을 보존하고 이 경로 기록 파일만 다른 이름으로 바꾸면 다음 실행에서 새 사본을 만듭니다. 기존 수동 명령도 그대로 사용할 수 있습니다.

### 수동 검사와 전체 검사

Windows x64의 깨끗한 Git 사본에서 PowerShell 7.4 이상으로 `.\Verify.ps1`을 실행하면 [Windows 자동 검사](../.github/workflows/windows.yml)와 같은 순서로 검사합니다. .NET 10 SDK와 Node.js 26, npm 11이 필요합니다. 의존성을 잠금 파일로 다시 설치하고 Chromium을 준비하므로 네트워크가 필요할 수 있습니다. 기존 `node_modules`와 정적 빌드는 교체됩니다.

`node tests/check-public.mjs`는 루트 원고, 사본, 글감, 게시 이력과 개인 문서 경로가 추적되는지 확인하고 현재 작업 파일과 정적 산출물의 일부 키·개인 경로 표식을 검사합니다. 과거 이력과 모든 민감한 내용을 탐지할 수는 없습니다. 운영 자료는 항상 저장소 밖에 두세요.

브라우저 검사마다 별도 임시 폴더와 Windows가 할당한 루프백 포트를 사용합니다. 기존 서버와 데이터를 공유하지 않습니다. 정적 화면을 빌드할 때 실행 중인 앱의 파일이 교체될 수 있으므로 별도 코드 사본에서 검증하는 것을 권장합니다.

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

- xUnit은 격리한 임시 폴더와 루프백 포트에서 연결·세션·출처, 문서와 색인, 충돌 보존, 백업·복원을 검사합니다. Vitest는 잘못된 응답과 시간 초과를 확인합니다.
- Playwright는 Chromium에서 실제 빌드 화면과 API 연결을 확인하고 외부 요청이 발생하면 실패합니다.
- 의존성 변경 후 각 프로젝트의 `backend/*/packages.lock.json`과 루트 `package-lock.json`을 검토합니다. [xUnit v3](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform)는 Microsoft.Testing.Platform에서 실행합니다.

## 설정과 데이터 경계

상태 확인은 기본값으로 동작합니다. [설정 예시](../.env.example)는 참고용이며 백엔드가 `.env` 파일을 자동으로 읽지 않습니다. 설정이 필요하면 PowerShell 프로세스 환경을 사용합니다.

| 환경 변수 | 동작 |
|---|---|
| `APP_HOST`, `APP_PORT` | 각각 `127.0.0.1`, `8000`만 허용합니다. 개발 화면은 4321번을 사용합니다. |
| `AI_ENABLED` | `false`만 허용합니다. AI 공급자를 호출하지 않습니다. |
| `ARCHIVE_DATA_DIR` | 저장소 밖에 미리 만든 데이터 폴더의 로컬 절대 경로입니다. 상태 조회나 세션 발급만으로는 접근하지 않습니다. |

정적 파일은 `frontend/dist`에서만 제공합니다. 개인 문서, 백업, DB와 키는 저장소 밖에 보관하세요. 개발 서버를 공개하거나 외부 주소에 바인딩하지 마세요.

## 문제가 생기면

| 증상 | 확인할 내용 |
|---|---|
| 업데이트 후 글자와 아이콘만 크게 표시됨 | 기존 탭에 작성 중인 내용을 보존한 뒤 Ctrl+Shift+R로 새로고침하세요. 업데이트 전 캐시에 남은 화면은 한 번 새로 받아야 할 수 있습니다. |
| 실행기를 열어도 브라우저가 안 열림 | 트레이에 아이콘이 있으면 [홈](http://127.0.0.1:8000/)을 직접 여세요. 아이콘이 없으면 설정과 화면 빌드, .NET 런타임을 확인하세요. |
| 포트 충돌 | 위 포트 확인 명령으로 확인한 뒤 직접 실행한 이전 서버만 종료하세요. |
| 403 또는 연결 실패 | `localhost` 대신 위의 숫자 주소를 쓰고 API를 확인하세요. 응답을 5초 안에 받지 못하면 수동으로 다시 시도하세요. |
| UI 빌드 누락 또는 안전하지 않은 경로 | 링크가 없는 작업 사본에서 `npm.cmd run build --workspace frontend`를 실행하세요. |
| 잠금 파일 불일치 또는 실행 도구 누락 | 버전과 현재 폴더를 확인하고 최초 설치 절차를 다시 실행하세요. 잠금 파일을 임의로 삭제하지 마세요. |
| Chromium 실행 파일 누락 | `npm.cmd run browser:install`을 다시 실행하세요. |

## 설계 결정

[문서 ID와 파일명](adr/007-note-identity.md) · [ASP.NET Core 백엔드](adr/008-aspnet-core.md) · [Windows 실행기](adr/009-windows-launcher.md) · [이미지 저장](adr/010-local-images.md)

## 기록 정리 API

`GET /api/v1/organization`으로 트리와 정리 버전을 읽습니다. 아래 변경에는 기존 세션과 Origin, CSRF 토큰 및 정리 응답의 ETag를 `If-Match`로 보냅니다. 문서 원본의 ETag는 정리 버전 대신 쓰지 않습니다.

| /api/v1/organization 아래 경로 | 요청 JSON |
|---|---|
| POST /folders · PUT /folders/{id} | name과 parent_id. 최상위 부모는 null |
| DELETE /folders/{id} | 본문 없이 빈 폴더만 삭제 |
| PUT /documents/{id}/placement | document_revision과 folder_id. 위치 해제는 null |
| PUT /documents/{id}/favorite | document_revision과 favorite(true 또는 false) |

**관계 추가**에서 기존 연결이나 제목으로 상대를 고른 뒤 종류와 방향을 확인하세요. 적용함을 상대에서 읽으면 적용 사례, 해결함은 해결 방법, 검증함은 검증 근거로 보입니다. 비교함은 방향 없이 한 번만 저장합니다. 의존함과 파생됨은 출발점을 확인하세요. 해제해도 일반 링크와 다른 관계는 남습니다. [백업 형식 변경](backup-and-restore.md)을 먼저 확인하세요.

**빠른 열기**를 누르거나 Tab으로 선택해 Enter를 누르세요. 제목을 입력하고 방향키와 Enter로 선택합니다. 입력이 비어 있으면 최근 열람이 나옵니다. 편집 중에는 글을 읽고 Esc로 후보와 편집기에 차례로 돌아옵니다. 검색이나 상세에서는 글을 열고 브라우저 뒤로 가기로 돌아옵니다. Ctrl+K는 기존 검색·링크 삽입으로 유지됩니다.

**최근 열람**에는 현재 탭에서 직접 연 기록을 최근 30분 동안 최대 10건 표시합니다. 미리보기, 편집과 저장 후 자동 이동은 제외합니다. 비우기는 이 탭의 열람 목록만 지웁니다. 저장소를 차단하면 이력이 남지 않습니다. 서버는 `POST /navigation/recent`에서 instance_id와 최대 10개 ids를 확인해 현재 활성 기록의 요약만 돌려줍니다.

**문서 관계 API** — `GET /documents/{id}`의 relations와 `GET /organization/documents/{id}/relations?page=1`은 상대별로 20건씩 보여 줍니다. page 대신 peer_id로 활성 상대 한 건을 확인할 수 있습니다. `PUT /organization/relations`는 정리 버전 If-Match와 source_id, target_id, source_revision, target_revision, kind, present를 받습니다. kind는 applies, solves, compares, depends_on, verifies, derived_from 중 하나입니다. 충돌 시 양쪽과 정리 정보를 다시 확인하세요. `POST /navigation/titles`는 세션에서 받은 instance_id, 제목 검색어 q와 page를 받아 본문 없이 5건씩 반환합니다.

기존 문서 목록과 검색에 `folder`(UUID 또는 none), `include_descendants=true`(폴더 UUID 지정 시), `favorite=true`를 선택적으로 추가할 수 있습니다. 응답의 organization이 없으면 위치를 임의로 판단하지 마세요. 버전 충돌은 409, 정리 정보 손상은 503으로 응답합니다.

## 문서 검색 API

세션 발급 후 `GET /api/v1/search?q=C%23&category=Programming&page=1&limit=20`으로 검색합니다. `q`는 양 끝 공백을 제거한 후 1~200자로 제한합니다. `URLSearchParams` 등으로 기호를 인코딩하세요. `scope=title`은 제목만 검색합니다. 기본 범위는 제목·태그·본문입니다. `category`, `tag`, `status`, `type` 필터와 최대 100개씩 페이지 조회를 지원합니다. 보관 문서는 `status=archived`로 따로 찾습니다.

응답 예시는 `{"items":[],"total":0,"page":1,"limit":20}`입니다. 각 결과의 `id`로 상세를 열고 `excerpt`는 텍스트로 표시합니다. 입력 오류는 422, 세션 누락은 403, 재색인이 필요하면 503입니다. 검색에는 [Unicode 17.0의 기본 전체 대소문자 매핑](https://www.unicode.org/Public/17.0.0/ucd/CaseFolding.txt)에서 C와 F 항목을 추출해 사용합니다. [라이선스](../backend/JasbyteArchive.Api/Unicode/LICENSE.txt)를 함께 배포합니다.

## 문서 연결 API

`GET /api/v1/documents/{id}`의 `connections`에서 나가는 연결과 참조 목록 첫 20건을 받는다. 다음 쪽은 같은 세션으로 `GET /api/v1/documents/{id}/backlinks?page=2`에 대상 문서의 ETag를 `If-Match`로 보낸다. 참조 목록은 출처 수정일 내림차순, 동률이면 문서 ID 순이다. `first_ordinal`은 원문의 전체 본문 링크 중 0부터 센 첫 인용 순번이며 직접 연결만 있으면 null이다. `reindex_required`는 재색인, `unavailable`은 다시 조회가 필요하다. 두 상태 모두 빈 목록과 구분한다.

## Markdown 다운로드 API

세션을 발급하고 `GET /api/v1/documents/{id}`의 ETag를 따옴표까지 그대로 `If-Match` 헤더에 넣어 `GET /api/v1/documents/{id}/export`를 요청하세요. 200 응답은 YAML과 본문을 포함한 원본 파일입니다. 다운로드 이름은 `<uuid>.md`입니다. 경로 지정과 버전 누락은 422, 삭제·누락은 404, 중복 ID·버전 충돌은 409입니다. 충돌 시 최신 원본을 다시 열어 검토하세요. 자동 게시는 없습니다.

## Obsidian에서 기존 문서 편집하기

데이터 폴더 안의 `vault`를 Obsidian에서 열고 `notes` 바로 아래에 앱이 만든 Markdown을 선택합니다. 본문이나 파일명을 바꿀 수 있습니다. YAML의 ID와 기존 필드를 유지하세요. 앱과 동시에 저장하거나 같은 ID를 복제하지 마세요. 하위 폴더와 일반 Markdown 가져오기는 지원하지 않습니다.

저장 후 앱의 **설정 → 재색인**을 누르고 정상 수와 제외된 파일을 확인하세요. 상태가 최신으로 표시되어도 외부 편집은 직접 재색인해야 합니다. 오류 파일을 보존하고 중복 ID나 형식을 확인하세요. 충돌하면 편집 중인 내용을 복사한 뒤 최신 원본을 다시 열어 반영하세요.

## 블로그 작업실

기록 상세에서 **글감으로 표시**를 누르세요. **블로그 작업실**에서 활성 기록 1~20개를 선택하고 **원고 만들기**를 누르면 비공개 빈 원고가 열립니다. 글감 표시를 해제해도 원고의 출처와 기록 원본은 그대로 남습니다.

1. **출처**를 열고 원문에서 필요한 부분만 선택해 삽입하세요. 사진은 **사본 넣기**로 가져옵니다. 본문에 Ctrl+V로 새 이미지를 붙여넣을 수도 있습니다. 본문 이미지마다 대체 텍스트를 작성하세요.
2. 제목과 쉼표로 구분한 공개 태그를 입력하세요. 이전 원고의 요약·프로젝트·주소 이름·대표 선택은 로컬에 유지됩니다.
3. Ctrl+S 또는 **저장**을 누르고 ‘저장됨’을 확인하세요. 자동 저장은 없습니다. 실패하면 창을 유지한 채 재시도하세요. 충돌 시 두 버전을 비교하세요. **내 입력 다시 적용** 후 저장하면 최신본을 내 입력으로 교체합니다.
4. 원문을 외부에서 바꿨다면 설정에서 재색인하고 원고를 다시 여세요. 변경된 원문을 읽고 **출처 확인** 후 저장하세요. 원고 본문은 직접 고칩니다. 누락되거나 보관된 출처는 복구하거나 다른 글감으로 교체하세요.
5. **Velog 검토**에서 제목·공개 태그·본문과 본문에 사용한 이미지만 확인하세요. 이전 원고의 대표 전용 이미지는 제외됩니다.
6. 차단 위치를 확인하고 원고를 고친 뒤 저장해 다시 검토하세요. 원격 이미지나 HTML을 피하고 외부 링크는 HTTPS로 작성하세요. 코드와 사진을 확대해 민감 정보와 공개 권한을 직접 확인하세요. 자동 검사로 모든 민감 정보를 찾을 수는 없습니다.

**검토 완료 후에도 원고는 비공개입니다.** 작업실에서 외부로 전송하지 않습니다. 원고는 데이터 폴더의 `blog/`에 보관하며 [백업과 복원](backup-and-restore.md)에 포함됩니다. 작업실 파일은 앱에서만 편집하세요.

### Velog에 옮기고 결과 남기기

1. 원고를 저장하고 **Velog로 내보내기**를 누릅니다. 단순 검토와 독립된 작업입니다. 제목·태그·본문·이미지·링크를 살피고 두 확인란을 체크한 뒤 **사본 만들기**를 누르세요.
2. 제목·태그·본문을 각각 복사하세요. 복사가 차단되면 선택된 텍스트를 Ctrl+C로 복사합니다. **Markdown 저장**으로 받은 `post.md`에는 같은 본문만 들어갑니다. 기록 상세의 원본 다운로드에는 비공개 정보가 포함되므로 게시에 사용하지 마세요.
3. 이미지가 있다면 **이미지 저장**을 눌러 PNG를 받으세요. Velog 편집기에서 `[이미지 01 삽입 — 결과 화면]` 자리에 `image-01.png`를 직접 올리고 설명을 반영한 뒤 표식을 지우세요. 같은 번호가 반복되면 각 위치에 같은 이미지를 넣습니다. 10분이 지났거나 원고·출처·이미지가 바뀌었거나 앱을 재시작했다면 다시 검토하고 내보내세요.
4. Velog에서 공개 범위와 미리보기를 확인한 뒤 직접 게시합니다. 앱은 계정에 로그인하거나 글을 보내지 않습니다. 클립보드와 저장한 파일은 회수할 수 없습니다.
5. **게시 결과 기록** 또는 작업실의 **Velog 게시 이력**에서 사용한 준비본을 고르고 실제 글 주소를 입력하세요. 이미지 교체 이외에 수정한 내용이 있다면 체크한 뒤 최종 제목·태그·본문을 입력해 대조합니다. 게시 확인은 사용자가 입력한 시점의 기록입니다. 게시한 뒤 원고를 바꿔도 이전 확인본이 남습니다.
6. 수정하거나 비공개로 돌린 뒤에는 같은 이력에서 **수정 확인**이나 **내림 확인**을 기록하세요. 주소를 변경하면 이전 주소도 같은 이력에 남습니다. 다른 창에서 먼저 저장했다면 현재 입력을 유지한 채 최신 이력을 열어 대조하세요.

### 기존 Velog 글 연결

작업실에서 **기존 Velog 글 연결**을 펼치고 본인의 글 주소·제목·본문을 직접 넣으세요. **연결 미리보기**에서 이전 게시본과 달라진 부분을 검토합니다. 이미지 주소는 텍스트로만 보관하며 이미지 파일을 가져오지 않습니다.

- **새 비공개 기록으로 저장**은 Inbox에 `local_only` 기록을 만듭니다. **선택한 기록에 연결**은 선택한 기록의 본문과 설정을 그대로 둡니다.
- 같은 글을 다시 넣을 때는 기존 연결을 확인하세요. **게시본만 갱신**은 로컬에서 고친 기록에 영향을 주지 않습니다. 작업실 원고로 만든 글은 해당 게시 이력에서 갱신합니다.
- 저장 중 연결이 끊기면 작업실의 **연결 미완료** 항목에서 **기존 글 연결 재개**를 누르세요. 제목과 본문을 다시 확인하고 **연결 복구**를 선택합니다. 기록을 보관하거나 삭제했다면 먼저 복구하세요. 검색에 보이지 않으면 설정에서 재색인하고 확인하세요.

### 작업실 API

기본 경로는 `/api/v1/blog`입니다. 모든 요청에는 로컬 세션이 필요하고 변경 요청은 Origin과 CSRF 토큰을 검사합니다. 응답은 `no-store`입니다. 원고 생성과 기존 글 미리보기를 제외한 변경 요청에는 해당 목록·원고·게시 이력의 ETag를 따옴표까지 `If-Match`로 전송합니다.

| 요청 | 용도 |
|---|---|
| `GET /candidates`, `PUT /candidates/{noteId}` | 글감 목록을 읽거나 `selected`를 지정합니다. |
| `GET /drafts`, `POST /drafts` | 원고 목록을 읽거나 고정 UUID `id`와 출처의 `id`·`revision` 목록 `sources`로 생성합니다. 생성 응답을 잃으면 같은 ID로 확인합니다. |
| `GET /drafts/{id}`, `PUT /drafts/{id}` | 상세 조회와 저장에 사용합니다. PUT 본문은 상세 응답의 `content` 형식입니다. 본문 한도는 UTF-8 256 KiB입니다. |
| `GET /drafts/{id}/images/{imageId}`, `PUT /drafts/{id}/images/{imageId}` | 원고 전용 PNG 사본을 읽거나 등록합니다. 장당 8 MiB까지 허용합니다. |
| `POST /drafts/{id}/preview` | `channel`에 `velog`를 지정합니다. 차단 사유가 없으면 공개 필드와 내부 검토 정보, 10분간 유효한 검토 ID를 받습니다. |
| `POST /drafts/{id}/review` | 같은 채널과 `review_id`, 두 확인 값 `rights_checked`와 `sensitive_checked`를 전송합니다. 서버가 저장본과 출처·이미지를 다시 대조합니다. |
| `POST /drafts/{id}/prepare` | 원고 버전과 빈 JSON 객체로 공개 항목을 검토합니다. 성공하면 `prepare_id`를 받습니다. |
| `POST /drafts/{id}/export` | 준비 ID와 `request_id`, 두 확인 값을 보내면 준비본을 로컬에 저장합니다. |
| `GET /drafts/{id}/exports/{exportId}/images/{number}` | 승인한 세션에서만 1부터 시작하는 순번으로 PNG 사본을 받습니다. |
| `GET /publications`, `GET /publications/{id}` | 본문 없는 목록과 비교용 상세 이력을 읽습니다. |
| `POST /publications/{id}/confirm` | 이력 버전, `action`, `verified`, 요청 UUID를 보냅니다. 게시·수정은 `url`, `export_id`, `same`과 필요한 경우 `final`·`replaced`·`change_url`을 받습니다. 기존 글은 준비본 없이 최종본을 입력합니다. |
| `POST /velog/import-preview` | `owner_checked`, `url`, `title`, `body`로 확인 ID와 이력 버전을 받습니다. |
| `POST /velog/import` | 이력 버전과 `article`, `preview_id`, 요청 UUID, `mode`(new/link/refresh/resume)를 보냅니다. link에는 `note_id`와 `note_revision`도 필요합니다. |

변경 대상의 버전은 `If-Match`로, 내보내기·게시 결과·연결의 요청 UUID는 `request_id`로 보냅니다. 재시도에는 같은 요청 UUID와 입력을 사용하세요. [게시 이력의 보존과 복구 기준](adr/012-velog.md)을 참고하세요.

세션 만료(403)는 재연결, 충돌·검토 만료(409)는 저장본 확인 후 재시도가 필요합니다. 입력 오류(422)와 크기 초과(413)는 내용을 수정하세요. [원고 보관과 검토 설계](adr/011-local-drafts.md)에서 세부 기준을 확인할 수 있습니다.

### Velog 게시 태그

기존 글을 다시 입력할 때는 이전 게시 태그를 유지합니다. 태그를 바꾸려면 ‘태그 교체’에서 쉼표로 구분해 입력하거나 ‘태그 전체 삭제’를 선택하세요. 미리보기에서 반영할 태그를 확인하세요. 연결한 개인 기록의 태그는 바뀌지 않습니다. 외부 HTTPS 주소의 이미지 경로를 입력해도 앱이 해당 주소를 조회하지 않습니다.

### 이미지와 저장 실패

일반 기록은 본문에 경로가 남은 새 이미지만 저장합니다. 원고는 본문에서 빼더라도 사본을 보관합니다. 아직 전송하지 않은 원고 이미지는 본문에서 경로를 지운 뒤 ‘저장에서 제외’를 누르세요. 이미 전송한 파일은 편집을 취소해도 남을 수 있고 백업에도 포함될 수 있습니다. 실제로 내보낼 이미지는 Velog 검토에서 확인하세요.

연결 실패 시 ‘다시 시도’는 연결만 확인합니다. 작성 중이던 입력을 확인한 뒤 직접 저장하세요.

## 2주 실사용 점검

앱을 열어 둔 채 홈과 다른 화면에서 각각 첫 글자를 입력하기까지 10초 이내인지, 첫 문서 작성 시작부터 검색 결과 확인까지 3분 이내인지 직접 측정합니다. 2주간 직접 작성 10개, 검색 10회, 연결을 통한 이동 1회를 목표로 합니다. 미뤘던 기록이나 찾기 어려웠던 상황을 회고하세요. 실제 문서·검색어·개인 경로는 공개 저장소에 남기지 마세요.

## 합성 성능 측정

잠금 복원과 화면 빌드 후 `dotnet build backend/JasbyteArchive.TestHost --no-restore`와 `node tests/measure.mjs`를 차례로 실행하세요. 테스트 호스트가 매번 만든 임시 데이터만 사용합니다. 브라우저 렌더링을 제외한 Debug API 경과 시간과 서버 CPU 시간은 ms 단위입니다. `first`를 제외한 이후 `n`회의 올림 순위로 p95를 구합니다. `scans`와 `copies`는 구간 전체의 원본 스캔 및 PNG 변환 횟수입니다. 동시 요청의 누적 대기 시간은 구간 경과 시간을 초과할 수 있습니다.
