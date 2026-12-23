# ADR 025 — 프로젝트 절차와 산출물 구분

채택. [선언 v1](023-harness-convention.md)의 참조에는 선후 또는 승인 조건이 없다. 규칙에 따라 명세가 늘어날수록 전체 파일을 한 번에 배치한 그래프에서 작업 경로를 읽기 어려워진다. 절차를 작성자가 별도로 기술하고 탐색 화면을 세 부분으로 나눈다. 규칙을 바꾸면 절차와 참조 행을 함께 유지해야 한다.

## 절차 파일 v1

[기본 선언 예시](../harness/shared.yaml)와 [절차 예시](../harness/shared.workflow.yaml)를 각각 harness.yaml, harness.workflow.yaml로 사용한다. 기본 선언의 키를 확장하지 않아 기존 독자도 파일 관계를 읽을 수 있다. [제한된 YAML 입력](../../backend/JasbyteArchive.Api/Services/HarnessYaml.cs)을 그대로 적용한다. UTF-8 단일 문서, 최대 64 KiB, 한 줄 스칼라, 중복 키·태그·앵커·별칭 금지다.

| 위치 | 의미 |
|---|---|
| version, project, routes | 정수 1, 기본 선언의 프로젝트 ID, 요청 유형 1~8개 |
| routes의 id, agent, title, steps | 고유 ID, 선언된 codex 또는 claude-code, 도구별 고유 이름 40자, 순서대로 1~12단계 |
| 선택 focus | 처음 선택할 단계 ID. 생략하면 첫 단계 |
| 단계의 id, title, summary, description | 경로 안에서 고유한 ID, 이름 40자, 카드 설명 60자, 상세 설명 200자 |
| 단계의 refs | 1~6개. 해당 도구의 instruction, skill:ID 또는 선언의 rule:ID, check:ID. 선택적으로 끝에 @와 양의 행 번호를 붙인다. 같은 대상과 행의 중복은 거부한다. |
| 선택 next | 다음 단계로 진행하는 조건 12자. 마지막 단계에는 지정하지 않는다. |
| 선택 branch | when 조건 12자, title 이름 32자, description 설명 200자. resume에 현재 또는 앞 단계 ID를 주면 해당 위치로 돌아가며 생략하면 종료한다. |
| 선택 options | 위험도 예시 최대 4개. 각 항목은 고유 label 16자, description 200자, check에 선언된 검사 ID를 쓴다. 첫 항목은 초기 예시다. |

ID는 v1 규칙을 따른다. 표시 문자열의 길이는 UTF-16 단위이며 [역할 문구](024-harness-flow.md)의 허용 문자만 쓴다. 문구에 기밀 정보나 개인 경로를 넣지 않는다. 행 번호는 작성자가 알려 준 위치이며 실제 본문을 열어 내용이나 유효성을 검증하지 않는다. 다음 단계나 복귀는 표시용 이동이다. 사용자 선택에 따라 코드를 실행하거나 승인을 기록하지 않는다.

## 읽기 범위와 호환성

[분석 서비스](../../backend/JasbyteArchive.Api/Services/HarnessWorkflow.cs)는 유효한 기본 선언이 선택된 경우에만 같은 루트 바로 아래의 고정 파일 하나를 확인한다. 독립 분석 후 남은 시간과 조회·바이트 예산 안에서 기존 보호 핸들로 읽는다. 다른 폴더로 대체하지 않는다. 유효한 기본 선언이 없거나 절차 파일이 없으면 workflow는 비어 있다. 파일이 있으면 분석 응답의 workflow.status가 valid, invalid, unreadable, limit 중 하나다. invalid는 고정 진단과 가능한 경우 위치를 표시한다. 실패한 절차의 일부를 표시하지 않는다.

성공하면 routes에서 참조와 예시 검사를 현재 응답의 항목 번호로 연결한다. 비교, 진단, 보관 프레임과 변경 판정에는 새 절차를 추가하지 않는다. 동일 절차에서 선택 변경은 화면 안에서만 처리한다. 과거 절차는 복원할 수 없다.

[분류 함수](../../frontend/src/lib/harness-sections.ts)는 기본 선언을 그대로 두고 UI에서만 명세·계획·작업을 분리한다. 구성 요소는 기존 React Flow를 유지하고 단계는 순서가 보존되는 버튼으로 배치한다. 산출물은 명세를 기준으로 묶고 검사에서 역방향으로도 연다. 같은 파일을 공유하는 여러 명세와 원래의 근거 행을 보존한다.
