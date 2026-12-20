param([switch]$WithOllama,[switch]$Interactive)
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
function Get-OllamaPath {
    # Only known per-user installation and the native application on PATH.
    $default = Join-Path $env:LOCALAPPDATA 'Programs\Ollama\ollama.exe'
    if (Test-Path -LiteralPath $default -PathType Leaf) { return $default }
    $command = Get-Command ollama.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    return $null
}
function Wait-Ollama([string]$exe,[int]$seconds) {
    for ($i=0; $i -lt $seconds; $i++) {
        try {
            $response = Invoke-RestMethod -Uri 'http://127.0.0.1:11434/api/tags' -TimeoutSec 2 -ErrorAction Stop
            if ($null -ne $response.models) { return $response }
        } catch {}
        Start-Sleep -Seconds 1
    }
    throw 'Ollama 로컬 서버에 연결하지 못했습니다. 기존 서버, 포트 및 기관 보안 정책을 확인하세요.'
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
    if ($WithOllama) {
        # This option explicitly configures the user's Ollama instance for local-only use.
        # Never forcibly terminate another application's Ollama process.
        $exe = Get-OllamaPath
        $oldCloud = [Environment]::GetEnvironmentVariable('OLLAMA_NO_CLOUD','User')
        $oldHost = [Environment]::GetEnvironmentVariable('OLLAMA_HOST','User')
        $running = @(Get-Process -Name 'ollama','ollama app' -ErrorAction SilentlyContinue)
        if ($running.Count -gt 0 -and ($oldCloud -ne '1' -or $oldHost -ne '127.0.0.1:11434')) {
            throw 'Ollama가 실행 중입니다. 트레이에서 완전히 종료한 후 다시 설치하세요. 실행 중인 프로그램을 강제 종료하지 않습니다.'
        }
        [Environment]::SetEnvironmentVariable('OLLAMA_NO_CLOUD','1','User')
        [Environment]::SetEnvironmentVariable('OLLAMA_HOST','127.0.0.1:11434','User')
        $env:OLLAMA_NO_CLOUD = '1'
        $env:OLLAMA_HOST = '127.0.0.1:11434'
        if (!$exe) {
            $winget = Get-Command winget.exe -CommandType Application -ErrorAction SilentlyContinue
            if (!$winget) { throw 'Windows 패키지 관리자(winget)가 없습니다. https://ollama.com/download/windows 에서 Ollama를 설치한 뒤 다시 시도하세요.' }
            Write-Host 'Ollama 설치 (Microsoft winget 공식 패키지)...'
            & $winget.Source install --id Ollama.Ollama --exact --source winget --scope user --accept-source-agreements --accept-package-agreements --disable-interactivity
            if ($LASTEXITCODE -ne 0) { throw "Ollama 설치 실패 (winget $LASTEXITCODE). 공식 설치 프로그램으로 설치 후 재시도하세요." }
            $exe = Get-OllamaPath
            if (!$exe) { throw 'Ollama 실행파일을 찾지 못했습니다. 설치 후 Setup을 다시 실행하세요.' }
        } else { Write-Host 'Ollama: 이미 설치됨' }
        try {
            $tags = Invoke-RestMethod -Uri 'http://127.0.0.1:11434/api/tags' -TimeoutSec 3
            if ($null -eq $tags.models) { throw 'Unexpected API response' }
        } catch {
            Write-Host 'Ollama 로컬 서버 시작...'
            Start-Process -FilePath $exe -ArgumentList 'serve' -WindowStyle Hidden
            $tags = Wait-Ollama $exe 45
        }
        $model = 'qwen2.5:7b'
        if (!(@($tags.models | Where-Object { $_.name -eq $model -or $_.model -eq $model }).Count)) {
            Write-Host "모델 다운로드: $model (약 4.7GB, 연결 상태에 따라 소요 시간이 달라집니다.)"
            & $exe pull $model
            if ($LASTEXITCODE -ne 0) { throw "모델 다운로드 실패 ($LASTEXITCODE). 저장 공간과 인터넷 연결을 확인하세요." }
        } else { Write-Host "모델 $model : 설치되어 있음" }
        $tags = Wait-Ollama $exe 10
        if (!(@($tags.models | Where-Object { $_.name -eq $model -or $_.model -eq $model }).Count)) { throw '모델 설치 결과를 확인하지 못했습니다.' }
        Write-Host '로컬 전용 환경변수 설정 완료. 기존 서버의 클라우드 비활성화 여부는 Ollama 로그에서 확인하고 필요 시 재시작하세요.'
    }
    Write-Host '구성 요소 준비 완료' -ForegroundColor Green
    exit 0
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    if ($Interactive) { [void](Read-Host '내용을 확인하고 Enter를 누르세요') }
    exit 1
}
