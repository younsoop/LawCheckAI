param([Parameter(Mandatory=$true)][string]$Installer,[Parameter(Mandatory=$true)][string]$ExpectedSha256,[Parameter(Mandatory=$true)][int]$ParentPid)
$ErrorActionPreference='Stop'
try {
    $full=[IO.Path]::GetFullPath($Installer)
    $dir=Split-Path -Parent $full
    $temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ((Split-Path -Leaf $full) -ne 'LawCheckAI_Setup.exe' -or (Split-Path -Parent $dir) -ne $temp -or (Split-Path -Leaf $dir) -notmatch '^LawCheckAI-update-[a-f0-9]{32}$' -or $ExpectedSha256 -notmatch '^[a-fA-F0-9]{64}$') { throw '설치파일 경로 또는 해시 형식 오류' }
    $parent=Get-Process -Id $ParentPid -ErrorAction SilentlyContinue
    if ($parent) {
        if ($parent.ProcessName -ne 'LawCheckAI') { throw '종료 대기 프로세스가 다릅니다.' }
        if (!$parent.WaitForExit(30000)) { throw 'LawCheck AI가 종료되지 않아 설치를 시작하지 않았습니다.' }
    }
    if (!(Test-Path -LiteralPath $full -PathType Leaf) -or (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash -ne $ExpectedSha256) { throw '설치파일 무결성 재검증 실패' }
    # No silent installation, no security-warning bypass. Avoid reinstalling optional AI by default.
    $p=Start-Process -FilePath $full -ArgumentList '/MERGETASKS="!localai"' -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "설치 취소 또는 실패 (종료코드 $($p.ExitCode)). 기존/새 버전은 시작 메뉴에서 확인하세요." }
    Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $dir -ErrorAction SilentlyContinue
    exit 0
} catch {
    Add-Type -AssemblyName System.Windows.Forms
    [void][System.Windows.Forms.MessageBox]::Show($_.Exception.Message,'LawCheck AI 업데이트 안내')
    exit 1
}
