param([switch]$StatusOnly,[switch]$Interactive,[switch]$PauseOnError,[switch]$SelfTest,[string]$Model="qwen2.5:7b")
$ErrorActionPreference = 'Stop'
if ($Model.Length -gt 128 -or $Model -notmatch '\A[A-Za-z0-9][A-Za-z0-9_.-]*(?::[A-Za-z0-9][A-Za-z0-9_.-]*)?\z' -or $Model -match 'cloud|\.\.') { throw '지원하지 않는 로컬 모델명입니다.' }
if ($Model -notmatch ':') { $Model += ':latest' }
$script:LastProbe = '연결 시도 전'
function Convert-OllamaTags([string]$Json) {
    $result = ConvertFrom-Json -InputObject $Json -ErrorAction Stop
    if (!$result -or !$result.PSObject.Properties['models'] -or $null -eq $result.models -or $result.models -isnot [array]) {
        throw 'Ollama 모델 목록 형식이 아닙니다.'
    }
    return $result
}
function Has-Model($Tags,[string]$Name) {
    return @($Tags.models | Where-Object { ($_.name -ceq $Name -or $_.model -ceq $Name) -and !$_.remote_model -and !$_.remote_host -and $_.size -gt 0 }).Count -gt 0
}
if ($SelfTest) {
    $empty = Convert-OllamaTags '{"models":[]}'
    if ((Has-Model $empty $Model) -or $empty.models.Count -ne 0) { throw 'Empty model list test failed' }
    $full = Convert-OllamaTags '{"models":[{"name":"qwen2.5:7b","size":100}]}'
    if (!(Has-Model $full "qwen2.5:7b") -or (Has-Model $full 'different')) { throw 'Model presence test failed' }
    foreach ($bad in '{"oops":[]}','{"models":null}','{"models":"wrong"}') {
        $rejected = $false
        try { $null = Convert-OllamaTags $bad } catch { $rejected = $true }
        if (!$rejected) { throw 'Malformed model list accepted' }
    }
    Write-Host 'PASS local AI JSON: empty, installed, malformed'
    exit 0
}
# This script does not read user documents, OC, keys, or the LawCheckAI settings file.
# Local-only HTTP client ignores proxy only for the hard-coded loopback address.
Add-Type -AssemblyName System.Net.Http
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseProxy = $false
$handler.AllowAutoRedirect = $false
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(3)
function Probe-Ollama {
    try {
        $json = $client.GetStringAsync('http://127.0.0.1:11434/api/tags').GetAwaiter().GetResult()
        $tags = Convert-OllamaTags $json
        $script:LastProbe = '정상'
        return $tags
    } catch {
        # Do not persist endpoint response content or arbitrary exception text.
        $script:LastProbe = $_.Exception.GetBaseException().GetType().Name
        return $null
    }
}
function Get-OllamaPath {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Ollama\ollama.exe'),
        (Join-Path $env:ProgramFiles 'Ollama\ollama.exe')
    )
    foreach ($path in $candidates) { if (Test-Path -LiteralPath $path -PathType Leaf) { return $path } }
    $cmd = Get-Command ollama.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) { return $cmd.Source }
    return $null
}
function Get-OllamaProcesses {
    @(Get-Process -Name 'ollama','ollama app' -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq (Get-Process -Id $PID).SessionId })
}
function Wait-Ollama([int]$Seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $next = 0
    do {
        $tags = Probe-Ollama
        if ($null -ne $tags) { return $tags }
        if ($watch.Elapsed.TotalSeconds -ge $next) {
            Write-Host ("로컬 서버 대기 중... {0}초 / 최대 {1}초" -f [int]$watch.Elapsed.TotalSeconds,$Seconds)
            $next += 15
        }
        Start-Sleep -Seconds 2
    } while ($watch.Elapsed.TotalSeconds -lt $Seconds)
    return $null
}
function Start-Ollama([string]$Exe) {
    $app = Join-Path (Split-Path -Parent $Exe) 'ollama app.exe'
    if (Test-Path -LiteralPath $app -PathType Leaf) {
        Write-Host 'Ollama 앱 시작...'
        Start-Process -FilePath $app
    } else {
        Write-Host 'Ollama 로컬 서버 시작...'
        Start-Process -FilePath $Exe -ArgumentList 'serve' -WindowStyle Hidden
    }
}
$code = 1
$mutex = $null
$owned = $false
try {
    Write-Host 'LawCheck AI — 로컬 AI 상태 및 복구' -ForegroundColor Cyan
    $exe = Get-OllamaPath
    $tags = Probe-Ollama
    if ($StatusOnly) {
        if ($exe) { Write-Host 'Ollama 설치: 확인' } else { Write-Host 'Ollama 설치: 실행파일 미확인' }
        if ($null -ne $tags) {
            Write-Host '로컬 연결: 정상'
            if (Has-Model $tags $Model) { Write-Host "선택 모델 $Model : 준비 완료"; $code=0 }
            else { Write-Host "선택 모델 $Model : 미설치" }
        } else { Write-Host "로컬 연결: 실패 ($script:LastProbe)" -ForegroundColor Yellow }
        Write-Host '상태 확인은 설치나 설정을 변경하지 않습니다.'
    } else {
        $mutex = New-Object System.Threading.Mutex($false,'Local\LawCheckAI-LocalAIRepair')
        try { $owned = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $owned = $true }
        if (!$owned) { throw '이미 다른 로컬 AI 복구 작업이 진행 중입니다.' }
        $oldCloud = [Environment]::GetEnvironmentVariable('OLLAMA_NO_CLOUD','User')
        $oldHost = [Environment]::GetEnvironmentVariable('OLLAMA_HOST','User')
        if (@(Get-OllamaProcesses).Count -gt 0 -and ($oldCloud -ne '1' -or $oldHost -ne '127.0.0.1:11434')) {
            throw 'Ollama가 실행 중이며 로컬 전용 설정 변경이 필요합니다. 트레이에서 Ollama 종료 후 복구 버튼을 다시 누르세요. 강제 종료하지 않습니다.'
        }
        [Environment]::SetEnvironmentVariable('OLLAMA_NO_CLOUD','1','User')
        [Environment]::SetEnvironmentVariable('OLLAMA_HOST','127.0.0.1:11434','User')
        $env:OLLAMA_NO_CLOUD = '1'
        $env:OLLAMA_HOST = '127.0.0.1:11434'
        if (!$exe) {
            $winget = Get-Command winget.exe -CommandType Application -ErrorAction SilentlyContinue
            if (!$winget) { throw 'winget 미설치: https://ollama.com/download/windows 에서 설치한 뒤 복구를 다시 실행하세요.' }
            Write-Host 'Ollama 설치...'
            & $winget.Source install --id Ollama.Ollama --exact --source winget --scope user --accept-source-agreements --accept-package-agreements --disable-interactivity
            $installCode = $LASTEXITCODE
            # The installer may have started the app and changed the user PATH.
            $env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')
            for ($i=0; $i -lt 15 -and !$exe; $i++) { $exe = Get-OllamaPath; if (!$exe) { Start-Sleep -Seconds 2 } }
            if (!$exe) { throw "Ollama 실행파일 미확인 (winget 종료코드 $installCode). 공식 설치 후 복구를 다시 실행하세요." }
        } else { Write-Host 'Ollama: 이미 설치됨' }
        $tags = Probe-Ollama
        if ($null -eq $tags -and @(Get-OllamaProcesses).Count -gt 0) {
            Write-Host '이미 실행 중인 Ollama의 준비를 기다립니다.'
            $tags = Wait-Ollama 20
        }
        if ($null -eq $tags -and @(Get-OllamaProcesses).Count -eq 0) { Start-Ollama $exe }
        if ($null -eq $tags) { $tags = Wait-Ollama 140 }
        if ($null -eq $tags -and @(Get-OllamaProcesses).Count -eq 0) {
            Write-Host 'Ollama 앱이 종료되어 로컬 CLI 서버로 한 번 더 시도합니다.'
            Start-Process -FilePath $exe -ArgumentList 'serve' -WindowStyle Hidden
            $tags = Wait-Ollama 20
        }
        if ($null -eq $tags) {
            throw "로컬 서버 연결 실패 ($script:LastProbe). Ollama 트레이 상태, 로컬 포트 11434 및 보안 정책을 확인하세요. Ollama 로그 위치: %LOCALAPPDATA%\Ollama\server.log"
        }
        if (!(Has-Model $tags $Model)) {
            if (@($tags.models | Where-Object { ($_.name -ceq $Model -or $_.model -ceq $Model) -and ($_.remote_model -or $_.remote_host) }).Count -gt 0) { throw "원격 모델은 허용하지 않습니다. 다른 로컬 모델을 선택하세요." }
            Write-Host "선택 모델 다운로드: $Model"
            & $exe pull $Model
            if ($LASTEXITCODE -ne 0) { throw "모델 다운로드 실패 (종료코드 $LASTEXITCODE). 저장 공간 및 인터넷 연결을 확인한 뒤 복구하세요." }
        } else { Write-Host "선택 모델 $Model : 이미 설치됨" }
        $tags = Wait-Ollama 10
        if ($null -eq $tags -or !(Has-Model $tags $Model)) { throw '모델 목록에서 설치 결과를 확인하지 못했습니다.' }
        Write-Host '선택 모델 및 로컬 서버 연결 확인 완료' -ForegroundColor Green
        Write-Host '기존 서버의 클라우드 비활성화 여부는 Ollama 로그에서 확인하고 필요 시 재시작하세요.'
        $code=0
    }
} catch { Write-Host $_.Exception.Message -ForegroundColor Red }
finally {
    if ($owned) { $mutex.ReleaseMutex() }
    if ($mutex) { $mutex.Dispose() }
    $client.Dispose()
}
if ($Interactive -or ($PauseOnError -and $code -ne 0)) { [void](Read-Host '내용을 확인하고 Enter를 누르세요') }
exit $code
