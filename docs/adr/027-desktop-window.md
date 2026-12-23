# ADR 027 — WinForms에서 전체 Archive를 전용 창으로 표시

채택. [기존 실행기](009-windows-launcher.md)는 트레이와 ASP.NET Core 수명을 소유한다. 브라우저의 앱 모드를 별도 프로세스로 실행하면 설치된 브라우저와 기존 사용자 프로필에 따라 중복 실행, 창 복원, 종료 전 입력 확인이 달라진다. 기존 메시지 루프에 [WinForms WebView2](https://learn.microsoft.com/microsoft-edge/webview2/get-started/winforms)를 붙여 같은 UI와 API를 사용한다. 별도 설치 프로그램과 새 서버는 추가하지 않는다.

## 수명과 자료

- 서버 준비 후 전용 창을 열고 재실행 신호와 트레이 열기는 같은 창을 복원한다. 창 닫기는 숨기기다. 트레이 종료 시 편집기의 취소 가능한 beforeunload 이벤트를 확인한다. 미저장 또는 확인 실패 시 직접 종료는 확인하고 갱신으로 인한 종료는 거부한다. 숨긴 창도 메모리를 사용하며 Windows 종료와 프로세스 장애에서 입력을 복구하지 못할 수 있다.
- 갱신 스크립트는 경로·사용자 세션·포트 소유자를 확인하고 해당 PID의 이벤트로 종료를 요청한다. 창이 없던 구형 실행기에서만 기존 메시지 루프 종료 절차를 사용한다. 제한 시간 안에 종료되지 않으면 교체를 중단한다.
- 앱 프로필은 사용자별 로컬 앱 데이터에 둔다. 기존 브라우저의 등록 쿠키나 임시 입력을 가져오지 않는다. WebView2의 데이터와 캐시는 보관함 백업에 포함하지 않는다. 런타임과 프로필 초기화 오류에는 재시도와 수동 브라우저 열기를 제공한다.

## 이동과 권한

[Microsoft의 WebView2 보안 지침](https://learn.microsoft.com/microsoft-edge/webview2/concepts/security)에 따라 호스트 객체, 웹 메시지, 외부 파일 드롭과 기본 컨텍스트 메뉴를 끈다. 페이지 이동은 서버와 같은 스킴·호스트·포트로 한정한다. 프레임 이동, 임의 프로토콜과 권한 요청을 차단한다. 로컬 페이지의 사용자 동작에서 발생한 새 창 요청 중 내부 링크는 같은 창에 표시하고 외부 HTTP(S) 링크는 OS 브라우저로 전달한다. 외부 콘텐츠의 하위 요청을 막고 이미지 미리보기 등 앱에서 생성한 데이터와 로컬 Blob을 허용한다.

[Microsoft.Web.WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50)는 실행기에서만 사용한다. 패키지의 [라이선스](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50/License)와 고지를 리소스에 포함한다. WPF 참조는 WinForms 빌드에서 제거한다. 실행과 실제 창 테스트에는 Windows x64용 WebView2 Runtime이 필요하다.
