# ADR 008 — C#과 ASP.NET Core 백엔드

상태는 채택이다. 사용자가 백엔드 변경과 P0 전환을 승인했다. P1 데이터 계층은 다음 단계에서 [별도 명세](../../specs/002-archive-data/spec.md)로 승인받아 구현했다.

## 배경

기존 Python·FastAPI 기반 서버는 상태 확인과 정적 UI 제공까지 구현했다. 아직 운영 문서나 색인 스키마가 없어 데이터 변환 없이 백엔드를 교체할 수 있다. Unity에서 익숙한 C#을 웹 API, 비동기 처리와 테스트에 활용하는 것이 이번 선택의 목적이다.

## 결정

- C#과 ASP.NET Core Minimal API로 HTTP 요청을 처리한다. Kestrel에는 IPv4 루프백 리스너 하나만 등록한다. 기존 상태 응답, 개발 프록시, 허용한 Host·Origin과 정적 UI 경계를 유지한다.
- 루트 [global.json](../../global.json)이 설치된 안정판 .NET 10 SDK를 선택한다. [SDK 선택 규칙](https://learn.microsoft.com/dotnet/core/tools/global-json)에 따라 같은 주·부 버전의 최신 설치 기능 밴드와 패치를 허용한다. 미리 보기 SDK는 제외한다.
- 앱은 ASP.NET Core 공유 프레임워크를 사용한다. 검증은 [xUnit v3와 Microsoft.Testing.Platform](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform)으로 실행한다. 두 프로젝트에 [NuGet 잠금 파일](https://learn.microsoft.com/nuget/consume-packages/package-references-in-project-files#locking-dependencies)을 둔다.
- C# 이름 규칙을 JSON이나 YAML에 강제하지 않는다. 이후 단계의 문서 필드, UUID, 파일명, 외부 편집과 정책은 [ADR 007](007-note-identity.md)과 개발 계획서의 계약을 유지한다.

## 영향과 재검토

개발 PC에는 .NET 10 SDK가 필요하다. 서버의 기존 실행 명령과 테스트 실행기는 [README](../../README.md)의 절차로 바뀐다. 정적 UI를 변경할 때만 Astro 빌드가 필요하다. 기존 로컬 가상환경은 사용하지 않으며 자동 삭제하지 않는다.

향후 YAML, SQLite, AI, MCP 패키지는 해당 단계에서 필요성과 호환성을 다시 검토한다. C#에서 지원되지 않는 필수 기능이 확인되면 별도 결정으로 대안을 검토한다. 이번 변경에 데이터 마이그레이션이나 외부 서비스 추가는 없다.
