param([switch]$Interactive)
$ErrorActionPreference = 'Stop'
# No application data, OC, document text or AI keys are accessed.
function Test-WebView2 {
    $key = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}'
    foreach ($path in @(
        "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\$key",
        "HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\$key",
        "HKCU:\SOFTWARE\Microsoft\EdgeUpdate\Clients\$key")) {
        $pv = (Get-ItemProperty -LiteralPath $path -Name pv -ErrorAction SilentlyContinue).pv
        $version = $null
        if ([version]::TryParse($pv,[ref]$version) -and $version -gt [version]'0.0.0.0') { return $true }
    }
    return $false
}
try {
    Write-Host 'LawCheck AI — 구성 요소 확인' -ForegroundColor Cyan
    if (!(Test-WebView2)) {
        Write-Host 'WebView2 Runtime 다운로드 및 설치...'
        $download = Join-Path $PSScriptRoot 'MicrosoftEdgeWebview2Setup.exe'
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -UseBasicParsing -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $download
            $sig = Get-AuthenticodeSignature -FilePath $download
            if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') {
                throw 'WebView2 설치 파일의 Microsoft 디지털 서명이 확인되지 않습니다. 실행하지 않았습니다.'
            }
            $p = Start-Process -FilePath $download -ArgumentList '/silent','/install' -PassThru -Wait
            if ($p.ExitCode -ne 0 -or !(Test-WebView2)) {
                throw "WebView2 설치 확인 실패 ($($p.ExitCode)). Microsoft 공식 설치 후 다시 시도하세요."
            }
        } finally { Remove-Item -LiteralPath $download -Force -ErrorAction SilentlyContinue }
    } else { Write-Host 'WebView2: 이미 설치됨' }
    Write-Host 'WebView2 준비 완료' -ForegroundColor Green
    exit 0
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    if ($Interactive) { [void](Read-Host '내용을 확인하고 Enter를 누르세요') }
    exit 1
}
