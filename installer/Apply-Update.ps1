param([string]$Installer,[string]$ExpectedSha256,[int]$ParentPid,[string]$ExpectedVersion,[switch]$SelfTest,[string]$TestInstalledDirectory)
$ErrorActionPreference='Stop'
$logRoot=Join-Path $env:LOCALAPPDATA 'LawCheckAI'
$log=Join-Path $logRoot 'update_debug.log'
function Write-UpdateLog([string]$Message) {
    try {
        New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
        Add-Content -LiteralPath $log -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')+' '+$Message) -Encoding UTF8
    } catch {}
}
function Read-AppVersion([string]$Exe) {
    if (!(Test-Path -LiteralPath $Exe -PathType Leaf) -or (Split-Path -Leaf $Exe) -ne 'LawCheckAI.exe') { throw '설치 실행파일을 찾지 못했습니다.' }
    $v=[Diagnostics.FileVersionInfo]::GetVersionInfo($Exe)
    return ('{0}.{1}.{2}' -f $v.FileMajorPart,$v.FileMinorPart,$v.FileBuildPart)
}
function Get-InstalledExe([string]$Version) {
    $key=Get-ItemProperty -LiteralPath 'HKCU:\Software\LawCheckAI\Installer' -Name InstallPath
    $path=Join-Path ([IO.Path]::GetFullPath([string]$key.InstallPath)) 'LawCheckAI.exe'
    if ((Read-AppVersion $path) -ne $Version) { throw '설치된 실행파일의 버전이 요청한 버전과 다릅니다.' }
    return $path
}
function Start-CheckedApp([string]$Exe,[string]$Version,[string]$Nonce="") {
    if ((Read-AppVersion $Exe) -ne $Version) { throw '실행할 프로그램 버전이 일치하지 않습니다.' }
    Write-UpdateLog "프로그램 재실행 시작: $Version"
    if ($Nonce) {
        $marker=Join-Path (Join-Path ([IO.Path]::GetTempPath()) ("LawCheckAI-update-"+$Nonce)) 'update.started'
        $app=Start-Process -FilePath $Exe -WorkingDirectory (Split-Path -Parent $Exe) -ArgumentList '--update-ready',$Nonce -PassThru
    } else {
        $app=Start-Process -FilePath $Exe -WorkingDirectory (Split-Path -Parent $Exe) -PassThru
    }
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 500
        $app.Refresh()
        if ($app.HasExited) { throw "재실행한 프로그램이 종료되었습니다 (종료코드 $($app.ExitCode))." }
        $isReady=if ($Nonce) { (Test-Path -LiteralPath $marker) -and ((Get-Content -LiteralPath $marker -Raw) -eq [string]$app.Id) } else { $app.MainWindowHandle -ne [IntPtr]::Zero }
        if ($isReady) {
            Start-Sleep -Seconds 2
            $app.Refresh()
            if ($app.HasExited) { throw "재실행한 프로그램이 종료되었습니다 (종료코드 $($app.ExitCode))." }
            Write-UpdateLog "재실행 확인: $Version"
            return
        }
    } while ($timer.Elapsed.TotalSeconds -lt 45)
    throw '프로그램 프로세스는 시작되었으나 화면 준비를 확인하지 못했습니다. 작업 표시줄 또는 시스템 트레이를 확인하세요.'
}
if ($SelfTest) {
    if ($ExpectedVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'SelfTest requires version' }
    $exe=Get-InstalledExe $ExpectedVersion
    $expectedExe=Join-Path ([IO.Path]::GetFullPath($TestInstalledDirectory)) 'LawCheckAI.exe'
    if ($exe -ne $expectedExe) { throw 'Registered install path differs from smoke install path' }
    $rejected=$false
    try { $null=Get-InstalledExe '99.99.99' } catch { $rejected=$true }
    if (!$rejected) { throw 'Incorrect expected version accepted' }
    Write-Host 'PASS update restart target: registered actual installation path and exact version; mismatched version rejected'
    exit 0
}
$stage='준비'
$oldExe=$null
$oldVersion=$null
$parentExited=$false
$installationSucceeded=$false
try {
    Write-UpdateLog '설치 도구 시작'
    $full=[IO.Path]::GetFullPath($Installer)
    $dir=Split-Path -Parent $full
    $temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ((Split-Path -Leaf $full) -ne 'LawCheckAI_Setup.exe' -or (Split-Path -Parent $dir) -ne $temp -or (Split-Path -Leaf $dir) -notmatch '^LawCheckAI-update-[a-f0-9]{32}$' -or $ExpectedSha256 -notmatch '^[a-fA-F0-9]{64}$' -or $ExpectedVersion -notmatch '^\d+\.\d+\.\d+$') { throw '설치파일 경로, 버전 또는 해시 형식 오류' }
    $parent=Get-Process -Id $ParentPid -ErrorAction Stop
    if ($parent.ProcessName -ne 'LawCheckAI') { throw '종료 대기 프로세스가 다릅니다.' }
    $oldExe=$parent.Path
    $oldVersion=Read-AppVersion $oldExe
    if ([version]$ExpectedVersion -le [version]$oldVersion) { throw '업데이트 버전이 현재 버전보다 높지 않습니다.' }
    if (!(Test-Path -LiteralPath $full -PathType Leaf) -or (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash -ne $ExpectedSha256) { throw '설치파일 무결성 재검증 실패' }
    $ready=Join-Path $dir 'update.ready'
    $go=Join-Path $dir 'update.go'
    $abort=Join-Path $dir 'update.abort'
    [IO.File]::WriteAllText($ready,'ready')
    Write-UpdateLog '무결성 확인 완료 · 앱 종료 승인 대기'
    $watch=[Diagnostics.Stopwatch]::StartNew()
    while (!(Test-Path -LiteralPath $go)) {
        if ((Test-Path -LiteralPath $abort) -or $parent.HasExited -or $watch.Elapsed.TotalSeconds -gt 35) { throw '앱 종료 승인이 확인되지 않아 설치하지 않았습니다.' }
        Start-Sleep -Milliseconds 100
    }
    if (Test-Path -LiteralPath $abort) { throw '업데이트 준비가 취소되었습니다.' }
    $stage='기존 프로그램 종료 대기'
    if (!$parent.WaitForExit(30000)) { throw 'LawCheck AI가 종료되지 않아 설치를 시작하지 않았습니다.' }
    $parentExited=$true
    # Verify again after the old app has closed, immediately before launching Setup.
    if ((Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash -ne $ExpectedSha256) { throw '설치파일 무결성 재검증 실패' }
    $stage='통합 설치'
    Write-UpdateLog "기존 프로그램 종료 · 설치 시작: $ExpectedVersion"
    # Interactive installation, no security-warning bypass. Do not reinstall Ollama.
    $setupLog=Join-Path $logRoot 'update_setup.log'
    $p=Start-Process -FilePath $full -ArgumentList '/MERGETASKS="!localai"','/LAWUPDATE=1',('/LOG="'+$setupLog+'"') -PassThru -Wait
    Write-UpdateLog "설치 종료코드: $($p.ExitCode)"
    if ($p.ExitCode -ne 0) { throw "설치 취소 또는 실패 (종료코드 $($p.ExitCode))." }
    $installationSucceeded=$true
    $stage='설치 결과 확인'
    $newExe=Get-InstalledExe $ExpectedVersion
    $stage='새 버전 재실행'
    Start-CheckedApp $newExe $ExpectedVersion ((Split-Path -Leaf $dir).Substring("LawCheckAI-update-".Length))
    # Remove only the staging files created by this updater.
    foreach($name in 'LawCheckAI_Setup.exe','update.ready','update.go','update.abort','update.started','Apply-Update.ps1') {
        Remove-Item -LiteralPath (Join-Path $dir $name) -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath $dir -ErrorAction SilentlyContinue
    exit 0
} catch {
    $message=$_.Exception.Message
    Write-UpdateLog "실패 단계: $stage · $message"
    # On installation failure/cancel, try to restore the old application only when its original version remains.
    if ($parentExited -and !$installationSucceeded -and $oldExe -and $oldVersion) {
        try {
            if ((Read-AppVersion $oldExe) -eq $oldVersion) {
                Start-CheckedApp $oldExe $oldVersion
                $message += "`r`n기존 버전을 다시 실행했습니다."
            }
        } catch { Write-UpdateLog '기존 버전 재실행 확인 실패' }
    }
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show("$stage 실패 또는 중단`r`n$message`r`n`r`n진단 로그: $log`r`n시작 메뉴의 LawCheck AI 또는 통합 설치파일로 확인하세요.",'LawCheck AI 업데이트 안내')
    exit 1
}
