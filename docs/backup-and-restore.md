# Jasbyte Archive 백업과 복원

## 폴더와 즐겨찾기

정리 기능을 사용하면 전체 백업에 `organization/state.json`이 포함됩니다. 설정과 복원 결과에서 포함 여부를 확인하세요. 첫 문서 관계를 저장하면 정리 파일이 형식 2로 바뀌고 전체 백업은 형식 3으로 생성됩니다. 마지막 관계를 해제해도 유지됩니다. 새 앱은 이전 형식 2와 무버전 사본도 읽습니다. 관계를 지정하기 전에 기존 전체 백업을 보관하세요. 업데이트 전 사본을 보존하고 같은 저장 위치를 구버전 앱과 함께 사용하지 마세요.

기존 무버전 백업은 빈 폴더 목록과 별표가 없는 상태로 복원됩니다. **노트만 보존**할 때는 폴더·즐겨찾기·관계와 작업실을 제외합니다. 정리 정보 오류가 나면 원본 폴더를 그대로 보존하고 확인한 전체 사본을 별도 위치로 복원하세요. 정리 폴더 전체를 직접 삭제하면 재시작한 앱이 첫 사용으로 인식할 수 있습니다.

## 시작 전

실행기에서는 설정을 엽니다. API를 직접 사용할 때만 [문서 API 예시](guide.md#문서-api-사용하기)의 데이터 폴더 설정과 세션 발급을 진행합니다. 원본과 휴지통을 모두 포함하는 로컬 사본입니다. 암호화되지 않으며 파일명에 제목이 표시됩니다. 기존 폴더를 동기화하거나 다른 편집기로 편집하는 작업을 중지하세요.

## 1. 백업 만들기

앱의 **설정 → 백업 만들기**를 선택해 백업 ID와 검토 필요 여부를 확인하세요. API를 사용할 경우 터미널 B에서 다음 명령을 실행하세요.

```powershell
$backup = Invoke-RestMethod "$api/backups" -WebSession $archive -Headers $headers -Method Post
$backup | Select-Object id, documents, trash, needs_review, review_counts
```

`backups/<id>/`에는 `vault/notes/` 바로 아래의 Markdown, `vault/jasbyte-images/`의 PNG, `trash/<uuid>/`의 Markdown과 `manifest.json`이 생깁니다. manifest에는 ID, 생성 시각, 상대 경로, 파일별 SHA-256, 문서·휴지통 수와 검토 여부가 있습니다. 이미지 수는 문서 수에 포함되지 않습니다. 참조가 사라진 PNG도 함께 복사합니다. 이미지가 있는 사본은 이미지 기능이 포함된 버전으로 복원하세요. 기존 이미지 없는 사본도 복원할 수 있습니다. 다른 하위 폴더, SQLite 인덱스, 설정과 로그는 복사하지 않습니다.

작업실을 사용했다면 `blog/candidates.json`, `blog/drafts/<uuid>.md`, `blog/assets/<원고 UUID>/<이미지 UUID>.png`와 `blog/publications/<uuid>.json`도 포함합니다. 게시 이력에는 공개용 준비본과 직접 입력한 최종본, 글 주소, 기존 기록 연결, 미완료 작업이 들어갑니다. 비공개로 내린 글도 백업에 남습니다. 검토 ID·세션·파일 다운로드 권한과 임시 파일은 백업하지 않습니다.

새 이력이 있는 백업은 Velog 게시 이력을 지원하는 버전으로 복원하세요. 이전 백업은 게시 이력이 비어 있는 상태로 열립니다. 복원 자체로 미완료 작업이 실행되지 않습니다. [기존 글 연결](guide.md#기존-velog-글-연결)에서 복구할 내용을 직접 확인하세요.

- 생성 시 원본을 재검사하고 색인을 갱신합니다. `review_counts`에 누락 노트 수, 누락 PNG 수, 문서 오류 수를 표시합니다. 검사 결과는 해당 시점 기준입니다. 백업 생성만으로 복원이 검증되지는 않습니다.
- 설정에서 누락 노트 UUID를 대조하고 원본 복귀 후 재색인하세요. 직접 삭제했다면 **삭제 확인**으로 해당 UUID의 경고만 해제할 수 있습니다. 최초 비교 자료가 없던 과거 누락은 확인할 수 없습니다. [누락 확인 기준](adr/013-known-notes.md)을 참고하세요.
- PNG가 없으면 참조 문서와 휴지통을 확인하고 파일을 되돌리거나 본문을 수정하세요. 같은 PNG를 여러 번 참조해도 한 건입니다. 실제 파일이 없는 예전 사본은 정상 표시가 남아 있어도 복원할 수 없습니다.
- 이전 버전에서 만든 사본은 번호 목록이나 중첩 목록의 이미지 누락을 놓쳤을 수 있습니다. 최신 버전으로 재색인한 뒤 새 백업을 만들고 다른 폴더에 복원해 목록의 이미지도 열어 보세요. [이미지 검사 기준](adr/016-markdown-image-references.md)에 따라 코드 예시는 제외합니다. 문서 중첩이 너무 깊어 검사가 중단되면 원본을 별도로 보존한 뒤 Markdown 구조를 확인하세요.
- `needs_review`가 true이면 누락·형식 오류·ID 충돌 등을 포함한 사본입니다. CLI는 이 사본의 자동 복원을 거부합니다. 원본과 사본을 보존한 상태로 오류를 검토하고 재색인한 뒤 새 백업을 만드세요.
- 파일 복사 중 변경이나 오류가 발생하면 백업 완료로 표시하지 않습니다. `.partial-*` 폴더는 미완성 사본일 수 있습니다. 개인 데이터와 동일하게 보호하고 복원 대상으로 지정하지 마세요.
- 해시는 파일과 manifest 간 불일치를 검출합니다. 두 파일을 함께 변조한 경우까지 인증하는 서명이 아닙니다. 같은 디스크의 사본은 장치 고장에 대비한 별도 백업을 대신할 수 없습니다.

## 2. 새 폴더에 복원하기

백업 ID를 적어 두고 트레이의 **종료**를 누르거나 터미널에서 Ctrl+C로 서버를 중지하세요. 창을 닫아도 트레이에서 실행 중일 수 있습니다. .NET 10 SDK가 설치된 환경에서 프로젝트 소스 폴더를 열고 PowerShell로 실행하세요.

- 기본 실행기 위치는 `%USERPROFILE%\Documents\JasbyteArchiveData`입니다. 현재 세션에서 `$env:ARCHIVE_DATA_DIR`가 설정되지 않았는지 확인하세요.
- 직접 지정한 경우 실행기나 개발 서버에서 쓰던 동일한 폴더를 현재 세션의 `$env:ARCHIVE_DATA_DIR`에 지정하세요. 잘못된 위치에서 기본 폴더로 전환하거나 원본을 새로 만들지 않습니다.
- 대상은 원본과 겹치지 않으며 아직 없는 새 폴더의 절대 경로를 입력하세요. 기존 폴더는 비어 있어도 거부합니다.

```powershell
dotnet restore backend/JasbyteArchive.slnx --locked-mode
if ($LASTEXITCODE -ne 0) { throw '개발 의존성을 먼저 복원하세요.' }
$snapshot = Read-Host '백업 ID'
$target = Read-Host '복원할 새 폴더의 절대 경로'
dotnet run --project backend/JasbyteArchive.Api --no-restore -- restore --snapshot $snapshot --destination $target
if ($LASTEXITCODE -ne 0) { throw '복원 실패. 원래 데이터 경로를 유지하세요.' }
```

기존 폴더, 운영 데이터와 겹치는 경로, 코드 저장소, 네트워크 경로와 링크를 사용할 수 없습니다. 부모 디렉터리는 존재해야 합니다. CLI는 파일 집합과 해시, 원본 수, 휴지통 수, UUID와 문서 형식을 확인하고 별도 위치에서 SQLite를 재생성합니다. 검증을 통과한 경우에만 목적지 이름을 확정합니다. 기존 데이터 폴더나 서버 설정은 자동으로 교체하지 않습니다.

## 3. 복원 확인과 재시작

**복원 검증 완료**가 나온 뒤 새 폴더의 문서 수와 본문·휴지통·이미지·작업실 이력을 확인하세요. 실행기를 다시 열면 원래 위치를 사용합니다. 원본을 덮어쓰지 마세요.

복원본을 개발 서버로 직접 확인하려면 실행기를 종료한 상태에서 다음 명령을 사용하세요. 터미널 B의 API 주소와 헤더 설정은 [문서 API 예시](guide.md#문서-api-사용하기)를 따르세요.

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

색인이 ready이고 오류가 없으며 count와 휴지통 total이 백업 시점의 documents와 trash에 일치하는지 확인합니다. 작업실에서 원고의 출처 상태·이미지와 게시 이력·연결한 기록을 확인하고 필요한 경우 다시 검토하세요. 원래 폴더로 돌아가려면 서버를 종료하고 같은 터미널에서 `$env:ARCHIVE_DATA_DIR = $previous`로 바꾼 뒤 다시 시작하세요.

## 4. 게시 이력 손상 시 노트만 보존하기

`PUBLICATION_CORRUPT`가 발생하면 손상된 이력을 삭제하거나 원본을 덮어쓰지 마세요. 정상 백업이 있다면 먼저 2절 절차로 별도 폴더에 복원하세요. 현재 노트도 보존하려면 실행기와 서버를 멈추고 2절의 데이터 위치 및 SDK 준비를 마친 뒤 **또 다른 새 위치**를 지정하세요.

```powershell
$target = Read-Host '노트를 보존할 새 폴더의 절대 경로'
dotnet run --project backend/JasbyteArchive.Api --no-restore -- rescue-notes --destination $target
if ($LASTEXITCODE -ne 0) { throw '노트 보존 실패. 원본을 그대로 유지하세요.' }
```

**노트만 보존됨**과 함께 표시된 수를 확인하세요. `vault/notes`, `trash`와 미사용 파일을 포함한 `vault/jasbyte-images`만 복사합니다. 누락·손상이나 경로 문제가 있으면 중단합니다. 글감·원고·원고 이미지·게시 이력·미완료 작업은 제외하므로 기존 자료를 별도로 지키세요. 전체 백업 manifest가 없으며 자동 복원이나 병합에 사용할 수 없습니다.

두 명령 모두 성공은 종료 코드 0, 파일·경로·검증 실패는 1, 사용법 오류는 2입니다.
