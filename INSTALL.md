# LawCheck AI v0.5.3 설치 및 배포
## 새 PC (Windows 10/11 x64)
1. https://github.com/younsoop/LawCheckAI/releases 에서 최신 검증된 버전의 LawCheckAI_Setup.exe를 다운로드합니다. 공개 저장소에서는 로그인 없이 다운로드할 수 있습니다. v0.5.3은 프리릴리스(시험 배포)입니다.
2. 설치 실행 전 이전 LawCheck AI를 트레이에서 종료합니다. 설치 경로 기본값은 %LOCALAPPDATA%\Programs\LawCheckAI입니다. 사용자 계정별 설치이며 공유 설정/인증값을 복사하지 않습니다.
3. 설치 옵션에서 Ollama 로컬 AI 구성을 선택하면 필수 WebView2 확인 후 앱을 설치하고, 선택 옵션으로 Ollama 설치 및 qwen2.5:7b 모델 확인/다운로드를 진행합니다. 모델 약 4.7GB 및 인터넷 연결, 여유 공간이 필요합니다. Ollama가 필요 없으면 옵션을 해제합니다. **옵션 선택은 사용자 계정의 OLLAMA_NO_CLOUD=1, OLLAMA_HOST=127.0.0.1:11434 환경변수 설정을 포함합니다.** 기존 Ollama의 다른 사용에도 영향을 줄 수 있습니다.
4. 이미 설치된 WebView2/Ollama/기본 모델은 다시 설치하지 않습니다. 실행 중인 Ollama 설정 변경이 필요하면 강제 종료하지 않고 트레이 종료 후 다시 시도하라는 안내를 표시합니다. 기존 Ollama 서버의 실제 클라우드 비활성화 여부는 로그에서 확인하십시오. 필요시 재시작합니다.
5. winget이 없거나 설치가 차단되면 https://ollama.com/download/windows 에서 Ollama를 설치한 뒤 Setup을 다시 실행합니다. WebView2는 Microsoft 공식 서명이 확인된 파일만 실행합니다. 기관 보안 정책이 설치를 차단하면 관리자에게 문의하십시오. 우회하지 않습니다.
6. LawCheck AI에서 법제처 OC 인증값 입력·저장, 지침 폴더와 공문 참고자료 폴더 지정, 필요한 색인 생성, Ollama 로컬 AI 모델 qwen2.5:7b 연결 확인을 수행합니다. 다른 PC에는 OC와 사용자 자료가 자동 복제되지 않습니다.
7. 설치 완료 시 실행을 선택하면 검토 설정의 Windows 자동 시작 여부를 기존 값대로 적용합니다. 새 설정은 기본적으로 켜져 있습니다. 이후 트레이 또는 환경설정 진단 메뉴에서 **새 버전 확인 및 업데이트**를 사용합니다.
8. 제거 프로그램은 앱 파일/바로가기 및 해당 설치 경로의 자동 시작 등록만 제거합니다. %LOCALAPPDATA%\LawCheckAI 데이터와 Ollama/모델/WebView2는 삭제하지 않습니다.

## 배포 파일
- LawCheckAI_Setup.exe: 온라인 통합 설치 (Ollama를 이미 사용하면 중복 설치하지 않음)
- LawCheckAI-win-x64.zip: 독립 실행 폴더 (.NET 포함, 필요한 외부 런타임/AI 모델은 별도)
- LawCheckAI_v0.5.3_Source.zip: 전체 소스 및 빌드 스크립트 (이전 dist 제외)
- SHA256SUMS.txt: 파일별 SHA-256 해시. Windows PowerShell에서 Get-FileHash .\LawCheckAI_Setup.exe -Algorithm SHA256 으로 비교할 수 있습니다. 실행파일 자체는 코드서명 인증서로 서명되지 않은 시험 배포입니다. 보안 경고를 임의로 우회하지 마십시오.

## 개발자/관리자
Windows에서 .NET 8 SDK, Node.js, Inno Setup 6 (한국어 언어 파일 포함, 6.5 이상 권장) 설치 후 build_release.bat 실행. dist\release에 결과가 만들어집니다. installer/build-release.ps1 -SmokeInstall 옵션은 임시 폴더에 설치/제거를 검증하되 AI 선택 해제, 실제 문서/OC 및 앱 실행 검증은 하지 않습니다.
GitHub Actions의 Windows installer and release 워크플로는 main의 csproj 버전 변경 또는 수동 Run workflow에서 Windows 단위 테스트, UI 모의 테스트, exe 게시, Inno Setup 컴파일, 설치/제거 스모크를 성공한 뒤에만 동일 버전 태그 및 프리릴리스를 생성합니다. 기존 릴리스 덮어쓰기 금지. 기존 공개 설정 유지.

## v0.5.2: 로컬 AI 연결 실패 시
- 앱 설치 완료 후 로컬 AI 준비가 실패해도 LawCheck AI를 실행할 수 있습니다. 법제처 단독 모드를 선택하거나 환경설정 > 일반 > 로컬 AI > 설치 및 복구를 사용하세요. 트레이에도 동일 메뉴가 있습니다.
- 상태 확인은 기본 모델 qwen2.5:7b와 고정 로컬 서버만 검사하며 설정 변경이나 설치는 하지 않습니다. 다른 모델은 기존 연결 및 모델 확인 버튼에서 검사합니다.
- 복구는 기존 Ollama 실행 상태 확인, 필요한 경우 설치 직후 PATH 갱신, 로컬 서버 대기/재시도(대기 합계 최대 약 180초), 모델 설치 여부 확인을 수행합니다. 모델 다운로드 시간은 별도입니다.
- 다른 프로그램의 Ollama 프로세스는 강제로 종료하지 않습니다. 실행 중인 서버에서 로컬 전용 설정 변경이 필요한 경우 트레이에서 Ollama를 종료하고 다시 복구하세요.
- 연결 오류가 계속되면 Ollama 로그 %LOCALAPPDATA%\Ollama\server.log를 확인하세요. 기관 정책은 우회하지 않습니다.
- CI에서는 모의 로컬 HTTP 서버(빈 목록/모델 있음/잘못된 응답) 및 PowerShell 스크립트, 앱 설치·제거를 검사합니다. 실제 winget 설치/대용량 모델 다운로드는 대상 PC에서 확인해야 합니다.

## v0.5.3 프로그램 내 업데이트
- 공개 GitHub Releases 목록을 조회하여 숫자 버전 순서대로 비교합니다(시험 배포 포함). 변경 내역을 일반 텍스트로 표시합니다.
- 설치는 사용자가 선택한 경우에만 진행합니다. 지정 저장소의 Setup과 체크섬 파일만 다운로드하고 HTTPS, 크기, SHA-256 및 제공된 자산 digest를 확인합니다. 체크섬은 독립 코드서명이 아닙니다.
- 취소·검증 실패 시 설치하지 않습니다. 설치 시작을 승인하면 작업 중인 문안을 먼저 저장한 뒤 앱이 종료되고, 별도 도구가 설치파일 해시를 다시 검사하고 설치 마법사를 실행합니다. 무설치판이면 정규 설치로 전환합니다. Ollama 재설치 옵션은 업데이트 시 기본 해제합니다.
- v0.5.2 이하에서는 최신 Setup을 최초 한 번 직접 설치해야 내부 업데이트 기능을 사용할 수 있습니다.
- 새 버전 배포 전에 RELEASE_NOTES.md의 첫 줄 버전과 변경 내역을 수정하세요.
