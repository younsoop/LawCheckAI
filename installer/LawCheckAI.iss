; Compile from this folder using installer/build-release.ps1.
#ifndef AppVersion
  #define AppVersion "0.5.1"
#endif
#ifndef PublishDir
  #error Supply /DPublishDir
#endif
#ifndef OutputDir
  #error Supply /DOutputDir
#endif
[Setup]
AppId={{FB2C9791-2F6D-4921-8188-57BA7DF1C051}
AppName=LawCheck AI
AppVersion={#AppVersion}
AppPublisher=LawCheck AI
AppPublisherURL=https://github.com/younsoop/LawCheckAI
AppUpdatesURL=https://github.com/younsoop/LawCheckAI/releases
DefaultDirName={localappdata}\Programs\LawCheckAI
DefaultGroupName=LawCheck AI
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
AppMutex=Local\LawCheckAI
CloseApplications=no
RestartApplications=no
OutputDir={#OutputDir}
OutputBaseFilename=LawCheckAI_Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\LawCheckAI.exe
SetupLogging=yes
[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
[Tasks]
Name: "desktopicon"; Description: "바탕 화면 바로가기 만들기"; GroupDescription: "추가 작업:"
Name: "localai"; Description: "Ollama 및 Qwen2.5:7b 설치/확인 (약 4.7GB 모델 다운로드, Ollama 로컬 전용 설정 적용)"; GroupDescription: "AI 실행 환경:"; Flags: checkedonce
[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Ensure-Dependencies.ps1"; Flags: dontcopy
[Icons]
Name: "{group}\LawCheck AI"; Filename: "{app}\LawCheckAI.exe"
Name: "{userdesktop}\LawCheck AI"; Filename: "{app}\LawCheckAI.exe"; Tasks: desktopicon
Name: "{group}\Ollama 로컬 서버 시작 (필요시)"; Filename: "{app}\ollama_local_start.bat"; WorkingDir: "{app}"
Name: "{group}\새 버전 확인"; Filename: "https://github.com/younsoop/LawCheckAI/releases"
[Run]
Filename: "{app}\LawCheckAI.exe"; Description: "LawCheck AI 실행"; Flags: nowait postinstall skipifsilent
[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Params: String;
  Code: Integer;
begin
  Result := '';
  if not FileExists(ExpandConstant('{tmp}\Ensure-Dependencies.ps1')) then
    ExtractTemporaryFile('Ensure-Dependencies.ps1');
  Params := '-NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "' + ExpandConstant('{tmp}\Ensure-Dependencies.ps1') + '"';
  if WizardIsTaskSelected('localai') then Params := Params + ' -WithOllama';
  if not WizardSilent then Params := Params + ' -Interactive';
  WizardForm.StatusLabel.Caption := '필수 구성 요소 확인 및 설치 중... 별도 창을 확인하세요.';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Params, ExpandConstant('{tmp}'), SW_SHOWNORMAL, ewWaitUntilTerminated, Code) then
    Result := '필수 구성 요소 확인을 시작하지 못했습니다. Windows PowerShell 또는 기관 보안 정책을 확인하세요.'
  else if Code <> 0 then
    Result := '필수 구성 요소 준비에 실패했습니다. 표시된 설치 안내를 확인한 뒤 재시도하세요. Ollama를 설치하지 않으려면 이전 단계에서 해당 옵션을 해제하세요.';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var CurrentRun, ExpectedRun: String;
begin
  if CurUninstallStep = usUninstall then begin
    ExpectedRun := '"' + ExpandConstant('{app}\LawCheckAI.exe') + '" --tray';
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LawCheckAI', CurrentRun) then
      if CompareText(CurrentRun, ExpectedRun) = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LawCheckAI');
  end;
end;
