# 법제처 OC 인증값 저장 (v0.2.8)

- 환경설정 → 법제처 OC 인증값 입력 → **OC 인증값 저장**을 누르거나 일반 설정 저장 시 새 입력값을 저장합니다. 입력칸을 비워두고 다른 설정을 변경해도 기존 인증값을 유지합니다.
- 저장 위치: %LOCALAPPDATA%\LawCheckAI\law_oc.dpapi. Windows DPAPI CurrentUser로 암호화한 바이너리만 저장하며 settings.json, 소스, 로그, WebView 메시지 응답에는 실제 OC가 포함되지 않습니다.
- 다음 실행에서 같은 Windows 사용자 계정으로 자동 불러옵니다. 다른 계정 또는 다른 PC에서는 일반적으로 다시 입력해야 합니다. 저장 파일을 다른 사람에게 공유하지 마세요.
- 환경변수 LAW_API_OC는 암호화 저장 값이 없는 경우에만 사용합니다. 저장된 OC 삭제 후에도 환경변수가 있으면 계속 사용됩니다. 기존 저장 값을 변경하려면 새 OC를 입력해 저장하세요.
- 저장 실패·파일 손상은 상태에 안내합니다. 인증값 자체의 유효성/승인 IP/서비스 권한은 법제처 요청이 성공해야 확인됩니다. 저장 성공이 법제처 API 인증 성공을 의미하지는 않습니다.
- OpenAI API 키는 종전처럼 메모리 또는 환경변수만 사용합니다.
- Microsoft System.Security.Cryptography.ProtectedData 8.0.0 패키지를 참조합니다. Windows 실기 암호화/재실행 검증 및 C# 테스트가 필요합니다. https://www.nuget.org/packages/System.Security.Cryptography.ProtectedData/8.0.0
