# Jasbyte Archive 백업과 복원

## 시작 전

[문서 API 예시](guide.md#문서-api-사용하기)에서 터미널 A의 데이터 폴더 설정과 터미널 B의 세션 발급까지 진행합니다. 원본과 휴지통을 모두 포함하는 로컬 사본입니다. 암호화되지 않으며 파일명에 제목이 표시됩니다. 기존 폴더를 동기화하거나 다른 편집기로 편집하는 작업을 중지하세요.

## 1. 백업 만들기

앱의 **설정 → 백업 만들기**를 선택해 백업 ID와 검토 필요 여부를 확인하세요. API를 사용할 경우 터미널 B에서 다음 명령을 실행하세요.

```powershell
$backup = Invoke-RestMethod "$api/backups" -WebSession $archive -Headers $headers -Method Post
$backup | Select-Object id, documents, trash, needs_review
```

`backups/<id>/`에는 `vault/notes/` 바로 아래의 Markdown, `vault/jasbyte-images/`의 PNG, `trash/<uuid>/`의 Markdown과 `manifest.json`이 생깁니다. manifest에는 ID, 생성 시각, 상대 경로, 파일별 SHA-256, 문서·휴지통 수와 검토 여부가 있습니다. 이미지 수는 문서 수에 포함되지 않습니다. 참조가 사라진 PNG도 함께 복사합니다. 이미지가 있는 사본은 이미지 기능이 포함된 버전으로 복원하세요. 기존 이미지 없는 사본도 복원할 수 있습니다. 다른 하위 폴더, SQLite 인덱스, 설정과 로그는 복사하지 않습니다.

작업실을 사용했다면 `blog/candidates.json`, `blog/drafts/<uuid>.md`, `blog/assets/<원고 UUID>/<이미지 UUID>.png`와 `blog/publications/<uuid>.json`도 포함합니다. 게시 이력에는 공개용 준비본과 직접 입력한 최종본, 글 주소, 기존 기록 연결, 미완료 작업이 들어갑니다. 비공개로 내린 글도 백업에 남습니다. 검토 ID·세션·파일 다운로드 권한과 임시 파일은 백업하지 않습니다.

새 이력이 있는 백업은 Velog 게시 이력을 지원하는 버전으로 복원하세요. 이전 백업은 게시 이력이 비어 있는 상태로 열립니다. 복원 자체로 미완료 작업이 실행되지 않습니다. [기존 글 연결](guide.md#기존-velog-글-연결)에서 복구할 내용을 직접 확인하세요.

- `needs_review`가 true이면 내용 오류나 ID 충돌이 있는 원본도 보존한 사본입니다. CLI는 이 사본의 자동 복원을 거부합니다. 원본과 사본을 보존한 상태로 오류를 검토하고 재색인한 뒤 새 백업을 만드세요.
- 파일 복사 중 변경이나 오류가 발생하면 백업 완료로 표시하지 않습니다. `.partial-*` 폴더는 미완성 사본일 수 있습니다. 개인 데이터와 동일하게 보호하고 복원 대상으로 지정하지 마세요.
- 해시는 파일과 manifest 간 불일치를 검출합니다. 두 파일을 함께 변조한 경우까지 인증하는 서명이 아닙니다. 같은 디스크의 사본은 장치 고장에 대비한 별도 백업을 대신할 수 없습니다.

## 2. 새 폴더에 복원하기

터미널 A에서 Ctrl+C로 서버를 중지하세요. 같은 터미널에는 원래의 `ARCHIVE_DATA_DIR`가 남아 있어야 합니다. 아래 명령은 해당 폴더의 형제 경로에 새 이름을 만듭니다. 백업 ID는 앞 단계에서 확인한 UUID입니다.

```powershell
$snapshot = Read-Host '백업 ID'
$parent = Split-Path -Parent $env:ARCHIVE_DATA_DIR
$target = Join-Path $parent ("jasbyte-recovered-" + [guid]::NewGuid().ToString('N'))
dotnet run --project backend/JasbyteArchive.Api --no-restore -- restore --snapshot $snapshot --destination $target
if ($LASTEXITCODE -ne 0) { throw '복원 실패. 원래 데이터 경로를 유지하세요.' }
```

기존 폴더, 운영 데이터와 겹치는 경로, 코드 저장소, 네트워크 경로와 링크를 사용할 수 없습니다. 부모 디렉터리는 존재해야 합니다. CLI는 파일 집합과 해시, 원본 수, 휴지통 수, UUID와 문서 형식을 확인하고 별도 위치에서 SQLite를 재생성합니다. 검증을 통과한 경우에만 목적지 이름을 확정합니다. 기존 데이터 폴더나 서버 설정은 자동으로 교체하지 않습니다.

## 3. 확인 후 전환하기

원래 설정을 남겨 두고 복원본으로 서버를 실행합니다. 터미널 A에서 복원 명령의 성공을 확인한 뒤 진행하세요.

```powershell
$previous = $env:ARCHIVE_DATA_DIR
$env:ARCHIVE_DATA_DIR = $target
dotnet run --project backend/JasbyteArchive.Api --no-restore -- --mode dev
```

터미널 B에서 세션을 다시 발급하고 결과를 비교하세요.

```powershell
$session = Invoke-RestMethod "$api/session" -SessionVariable archive
$headers = @{ Origin = $origin; 'X-CSRF-Token' = $session.csrf_token }
Invoke-RestMethod "$api/index/status" -WebSession $archive
(Invoke-RestMethod "$api/trash" -WebSession $archive).total
```

색인이 ready이고 오류가 없으며 count와 휴지통 total이 백업 시점의 documents와 trash에 일치하는지 확인합니다. 작업실에서 원고의 출처 상태·이미지와 게시 이력·연결한 기록를 확인하고 필요한 경우 다시 검토하세요. 원래 폴더로 돌아가려면 서버를 종료하고 같은 터미널에서 `$env:ARCHIVE_DATA_DIR = $previous`로 바꾼 뒤 다시 시작하세요.
