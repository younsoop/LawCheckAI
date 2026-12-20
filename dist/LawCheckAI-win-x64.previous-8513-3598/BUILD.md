# Windows 빌드 및 테스트
.NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
WebView2 Runtime: https://developer.microsoft.com/microsoft-edge/webview2/
NuGet 패키지 복원 인터넷 연결 필요.
CMD에서 build.bat 실행 또는:
```
dotnet run --project tests/LawCheckAI.Tests/LawCheckAI.Tests.csproj -c Release
dotnet publish src/LawCheckAI/LawCheckAI.csproj -c Release -r win-x64 --self-contained true -o dist/LawCheckAI-win-x64
```
dist 폴더 내 파일 모두 필요. 비단일 self-contained 배포이며 WebView2 Runtime 별도 설치가 필요할 수 있음. build.bat은 테스트 실패 시 빌드 중단.
v0.1.0 사용자 빌드: 단위 테스트 10개 통과, 앱 컴파일 CS0246 오류 및 CS0108 경고 발생. v0.1.1은 명시적 네임스페이스 선언, Capture 이름 변경, 실행파일 존재 확인을 추가했다. 수정 환경은 Linux이며 .NET SDK 없음. 수정본 Windows 앱 빌드 및 실행 확인 필요. build.bat에서 Build complete가 표시되면 dist/LawCheckAI-win-x64/LawCheckAI.exe를 실행한다.
공식 연동 참고:
- https://open.law.go.kr/LSO/openApi/guideResult.do
- https://open.law.go.kr/
- https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create

v0.2.0: FREE_MODE.md의 로컬 AI 설정을 참고. 실제 .NET SDK/Windows/Ollama 실행 검증은 Windows PC에서 수행해야 한다. tests 프로젝트에 4개 모드 및 가상 HTTP 요청 테스트를 추가했다.

선택적으로 Node.js가 설치된 개발 PC에서 프로젝트 루트의 node tests/ui-mode-test.cjs 를 실행하여 모의 UI 상태 전환을 확인할 수 있다. 수정 환경에서 해당 검사, JS 구문, 프로젝트 XML 및 ZIP 무결성이 통과했다.

v0.2.1: 법령별 조회 묶음, 병렬 처리, 검토 후보/확인 사항 및 진행 시간 UI. Node 모의 UI 및 XML 검사는 통과. C# 신규 회귀 테스트는 사용자 PC에서 build.bat으로 검증해야 함.

v0.2.6: EXTERNAL_USE.md 참고. Node UI 모의 검사 및 XML 검사는 통과했으며 C# 빌드와 실제 Hwp/Word/Excel 단축키·클립보드 테스트는 Windows에서 필요.

- 한글 자체 단축키와 충돌한 Ctrl+Alt+L/D/V는 등록하지 않습니다. 새 단축키별 실제 Windows 등록 상태를 확인하고 실패 시 재등록을 시도할 수 있습니다. 실패 시 문단 선택 → Ctrl+C → LawCheck AI 열기 → 복사한 문단 가져오기를 이용합니다. 원래 창 자동 복귀는 수동 가져오기에서는 제공하지 않습니다.

## 사용자 단축키 설정
- 환경설정 → 공통 단축키에서 각 기능의 보조키와 실행 키를 선택하고 **단축키 적용**을 누릅니다. 일반 설정 저장과 별도로 즉시 저장·적용됩니다.
- Ctrl, Alt, Shift 조합 및 F1~F11, A~Z, 0~9 지원. 문자·숫자는 보조키 2개 이상 필요. Windows 예약키 및 F12 제외.
- 같은 조합 중복 불가. Windows 등록 실패 시 기존 등록 및 설정을 유지합니다. 기존 등록 상태가 실패였던 경우에도 그대로 표시합니다.
- 기본값 복원 → 단축키 적용으로 Ctrl+Shift+F9/F10/F11 복구. 본문 내 단축키 예시는 기본값이고, 프로그램 화면의 현재 등록 상태를 우선합니다.
- 재시작 후 사용자 단축키 설정을 불러옵니다. 실제 Windows 등록/교체 검증은 필요합니다.


## 백그라운드 검증 및 수정 문안 삽입
- 환경설정 → 공통 단축키 → 단축키 실행 후 처리: 백그라운드 검증 동의, 결과창 표시 또는 문단 아래 붙여넣기를 선택 후 **단축키 및 검증 방식 적용**.
- 기본값은 이전처럼 검증 전 확인창을 표시합니다. 로컬 AI/법제처 단독 모드에서만 저장된 확인 동의에 따라 즉시 검증합니다. 유료 OpenAI 및 ChatGPT 수동 연계는 기존 확인창과 건별 동의 유지.
- 문단 아래 붙여넣기는 로컬 AI의 검토용 수정 문안이 반환되고 대상 문단 및 위치가 확인된 경우에만 시행합니다. 검증 상태가 포함된 제목과 줄바꿈을 붙여 원래 문단은 남깁니다.
- UIA 지원 편집기는 원문 전체의 지문·문단 위치·포커스·사용자 입력 여부를 재확인합니다. 전체 텍스트 30,000자 초과 또는 부분 선택 등 위치 미확인 시 결과창으로 전환합니다.
- 한글 등 UIA 미지원 편집기는 별도의 실험적 선택 영역 붙여넣기 옵션을 켜고 문단 전체(마지막 문단 기호 및 줄바꿈 제외)를 블록 선택해야 합니다. 선택 내용을 재복사하여 비교하고 끝부분을 다시 확인합니다. 실제 한글의 선택 해제/서식 동작은 Windows 실기 확인 필요.
- 문서 전체 검증, 결과 없음, AI 분석 실패, 원문 위치 확인 실패 시 붙여넣지 않고 결과창 표시. 검증 중 다른 창에서 작업하거나 문서를 변경하면 자동 삽입은 보수적으로 중단됩니다.
- 붙여넣기는 일반 텍스트로 앞에 줄바꿈을 추가합니다. 편집기의 붙여넣기 동작과 서식은 제품별로 다르며 자동 확인되지 않습니다. 원본이 유지되는지 확인하고 필요 시 Ctrl+Z로 취소하세요. 붙여넣기를 요청한 수정 문안은 클립보드에 남기며, 시도 전 실패 시 이전 클립보드 복원을 시도합니다.
- 트레이에서 검증 취소 가능. 원문/AI 초안은 파일이나 로그에 남기지 않습니다. Windows 및 한글 실기 테스트는 미완료입니다.

## 업무 지침 검토 (v0.2.6)
환경설정 → 업무 지침 폴더 → 폴더 선택 → 저장 및 색인 갱신. GUIDELINE_USE.md 참고. PdfPig NuGet 복원 필요(.NET 8). C# 테스트 및 Windows 실행은 아직 미검증.

## v0.2.7
검토사항 박스(HTML 테두리 표 + 유니코드 텍스트 테두리), 트레이 및 결과창 복사 지원. 자동 삽입 모드에서 결과창 자동 표시 제거. Windows/HWP 실제 붙여넣기 및 C# 빌드 검증 필요.

## v0.2.8
한글 박스 문자 테두리 기본, RTF 표 실험 옵션. DPAPI CurrentUser로 OC만 암호화 저장, ProtectedData 8.0.0 NuGet 참조. 동일 Windows 사용자에서 재시작 시 자동 불러오기. UI 모의 테스트 통과, 실제 Windows 빌드·DPAPI·HWP 붙여넣기 확인 필요.

## v0.3.0
구버전 트레이에서 종료한 다음 build.bat을 실행. 테스트 성공 이후 임시 폴더에 배포하고 EXE 및 웹 UI 파일을 확인한 후 dist를 교체한다. Build complete 및 창 제목 LawCheck AI 0.3.0을 확인한다. v0.2.9에서 보고된 CS0136은 syntheticOc로 이름을 변경했다. DPAPI 호출은 Windows 검사 이후 실행된다. .NET SDK가 없는 수정 환경에서는 C# 컴파일 및 Windows 실행을 확인하지 못했다.

## v0.3.2
구버전 트레이 종료 후 build.bat 실행. C# 테스트에 흑백/컬러/기본/문자, A4 가로·세로 RTF 메타데이터, HTML 스타일, 편집기별 출력 형식 추가. 현재 작업 환경에서는 Node UI 모의 테스트·XML/ZIP 검사 수행, C# 실행과 Windows 실기는 필요.

## v0.3.5 확인
- build.bat 실행 시 신규 검색/정렬 모의 API C# 테스트가 수행됩니다. 실제 OC 환경에서 쳇_법령검색 불법건축물, 원상복구로 본문 검색 및 공식 원문 확인을 수행하세요. 창 제목 LawCheck AI 0.3.5 확인.

## v0.3.6 확인
- v0.3.5 빌드 오류 수정본입니다. 기존 프로그램을 트레이에서도 종료하고 build.bat를 실행하세요. 창 제목 LawCheck AI 0.3.6 확인.

## v0.3.7 확인
- build.bat 후 창 제목 LawCheck AI 0.3.7 확인. 공식 원문을 확인한 후 AI 검토 실패 시 검증 미완료 박스만 자동 삽입하는지 확인하세요.
