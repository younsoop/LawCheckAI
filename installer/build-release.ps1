param([string]$OutputDirectory = '', [switch]$SmokeInstall)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$project = Get-Content -Raw (Join-Path $root 'src\LawCheckAI\LawCheckAI.csproj')
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+
function Assert-Exit([string]$step) {
    if ($LASTEXITCODE -ne 0) { throw "$step failed (exit $LASTEXITCODE)." }
}
$workspace = Join-Path ([IO.Path]::GetTempPath()) ('LawCheckAI-release-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $workspace 'LawCheckAI-win-x64'
$tests = Join-Path $workspace 'tests'
$source = Join-Path $workspace 'LawCheckAI'
$assets = Join-Path $workspace 'assets'
New-Item -ItemType Directory -Path $workspace,$source,$assets -Force | Out-Null
Push-Location $root
try {
    Write-Host "Building LawCheck AI v$version"
    & dotnet build 'tests/LawCheckAI.Tests/LawCheckAI.Tests.csproj' -c Release -o $tests -p:UseAppHost=false
    Assert-Exit 'Unit test build'
    & dotnet (Join-Path $tests 'LawCheckAI.Tests.dll')
    Assert-Exit 'Unit tests'
    & node 'tests/ui-mode-test.cjs'
    Assert-Exit 'UI mock tests'
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File 'installer/Repair-LocalAI.ps1' -SelfTest
    Assert-Exit 'Local AI PowerShell JSON tests'
    & node 'tests/local-ai-probe-test.cjs'
    Assert-Exit 'Local AI loopback integration tests'
    & dotnet publish 'src/LawCheckAI/LawCheckAI.csproj' -c Release -r win-x64 --self-contained true -o $publish -p:PublishSingleFile=false -p:UseAppHost=true
    Assert-Exit 'Windows publish'
    if (!(Test-Path (Join-Path $publish 'LawCheckAI.exe')) -or !(Test-Path (Join-Path $publish 'www/index.html'))) { throw 'Incomplete Windows publish' }
    if (!(Test-Path (Join-Path $publish 'Repair-LocalAI.ps1'))) { throw 'Repair helper missing' }
    if (!(Test-Path (Join-Path $publish 'Apply-Update.ps1'))) { throw 'Update helper missing' }
    $parseErrors=$null; $tokens=$null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Apply-Update.ps1'),[ref]$tokens,[ref]$parseErrors)
    if ($parseErrors.Count -gt 0) { throw 'Update helper syntax error' }
    Copy-Item 'ollama_local_start.bat' $publish
    Copy-Item 'FREE_MODE.md' $publish
    Copy-Item 'INSTALL.md' $publish
    $iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
    if (!(Test-Path $iscc)) {
        $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        if (!$cmd) { throw 'Inno Setup 6 is required. Install from https://jrsoftware.org/isdl.php' }
        $iscc = $cmd.Source
    }
    & $iscc "/DAppVersion=$version" "/DPublishDir=$publish" "/DOutputDir=$assets" (Join-Path $PSScriptRoot 'LawCheckAI.iss')
    Assert-Exit 'Installer compilation'
    $setup = Join-Path $assets 'LawCheckAI_Setup.exe'
    if (!(Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'Setup executable missing' }
    if ($SmokeInstall) {
        # On CI: install to a unique TEMP directory, with Ollama model download disabled.
        # Real app restart smoke runs only on the isolated GitHub Actions worker.
        $smoke = Join-Path $workspace 'smoke-install'
        $p = Start-Process -FilePath $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/MERGETASKS="!localai,!desktopicon"',"/DIR=`"$smoke`"" -PassThru -Wait
        if ($p.ExitCode -ne 0 -or !(Test-Path (Join-Path $smoke 'LawCheckAI.exe')) -or !(Test-Path (Join-Path $smoke 'www/index.html')) -or !(Test-Path (Join-Path $smoke 'Repair-LocalAI.ps1')) -or !(Test-Path (Join-Path $smoke 'Apply-Update.ps1'))) { throw "Installer smoke failed ($($p.ExitCode))" }
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File (Join-Path $smoke 'Apply-Update.ps1') -SelfTest -ExpectedVersion $version -TestInstalledDirectory $smoke
        Assert-Exit 'Update restart target validation'
        $p = Start-Process -FilePath $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/LAWUPDATE=1','/MERGETASKS="!localai,!desktopicon"' -PassThru -Wait
        if ($p.ExitCode -ne 0) { throw "Managed update installation smoke failed ($($p.ExitCode))" }
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File (Join-Path $smoke 'Apply-Update.ps1') -SelfTest -ExpectedVersion $version -TestInstalledDirectory $smoke
        Assert-Exit 'Managed update retained registered install directory'
        if ($env:GITHUB_ACTIONS -eq 'true') {
            $nonce=[guid]::NewGuid().ToString('N')
            $stageDir=Join-Path ([IO.Path]::GetTempPath()) ("LawCheckAI-update-"+$nonce)
            New-Item -ItemType Directory -Path $stageDir | Out-Null
            [IO.File]::WriteAllText((Join-Path $stageDir 'update.go'),'go')
            [IO.File]::WriteAllText((Join-Path $stageDir 'update.ready'),'ready')
            $app=$null
            try {
                $app=Start-Process -FilePath (Join-Path $smoke 'LawCheckAI.exe') -WorkingDirectory $smoke -ArgumentList '--update-ready',$nonce -PassThru
                $marker=Join-Path $stageDir 'update.started'
                $watch=[Diagnostics.Stopwatch]::StartNew()
                while (!(Test-Path -LiteralPath $marker) -and !$app.HasExited -and $watch.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 250 }
                if ($app.HasExited -or !(Test-Path -LiteralPath $marker) -or (Get-Content -LiteralPath $marker -Raw) -ne [string]$app.Id) { throw 'Installed application did not confirm WebView startup' }
                Start-Sleep -Seconds 2
                if ($app.HasExited) { throw 'Installed application exited after startup' }
                Write-Host 'PASS installed EXE actually restarted and confirmed WebView readiness'
            } finally {
                if ($app -and !$app.HasExited) { Stop-Process -Id $app.Id -Force; $app.WaitForExit() }
                Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        }


        $uninstall = Get-ChildItem -LiteralPath $smoke -Filter 'unins*.exe' | Select-Object -First 1
        if (!$uninstall) { throw 'Uninstaller missing' }
        $p = Start-Process -FilePath $uninstall.FullName -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -PassThru -Wait
        if ($p.ExitCode -ne 0 -or (Test-Path (Join-Path $smoke 'LawCheckAI.exe'))) { throw "Uninstall smoke failed ($($p.ExitCode))" }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($publish,(Join-Path $assets 'LawCheckAI-win-x64.zip'),[IO.Compression.CompressionLevel]::Optimal,$true)
    # Explicit source list, never copy old tracked dist, bin/obj, personal settings or model files.
    foreach ($file in Get-ChildItem -LiteralPath $root -File -Force) {
        if ($file.Extension -in '.md','.bat' -or $file.Name -in '.gitignore','.gitattributes') { Copy-Item -LiteralPath $file.FullName -Destination $source }
    }
    foreach ($dir in 'src','tests','installer','.github') {
        $from = Join-Path $root $dir
        foreach ($file in Get-ChildItem -LiteralPath $from -File -Recurse -Force) {
            $relative = $file.FullName.Substring($root.Length+1)
            if ($relative -match '(^|[\\/])(bin|obj|dist|\.vs|\.git|node_modules)([\\/]|$)') { continue }
            if ($file.Extension -notin '.cs','.csproj','.js','.cjs','.css','.html','.md','.ps1','.iss','.yml','.yaml','.py') { continue }
            $dest = Join-Path $source $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $dest
        }
    }
    [IO.Compression.ZipFile]::CreateFromDirectory($source,(Join-Path $assets "LawCheckAI_v${version}_Source.zip"),[IO.Compression.CompressionLevel]::Optimal,$true)
    Get-ChildItem -LiteralPath $assets -File | Sort-Object Name | ForEach-Object {
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $($_.Name)"
    } | Set-Content -LiteralPath (Join-Path $assets 'SHA256SUMS.txt') -Encoding ascii
    $expected = @('LawCheckAI-win-x64.zip','LawCheckAI_Setup.exe',"LawCheckAI_v${version}_Source.zip",'SHA256SUMS.txt')
    $actual = @(Get-ChildItem -LiteralPath $assets -File | Select-Object -ExpandProperty Name)
    if ($actual.Count -ne 4 -or @(Compare-Object $expected $actual).Count -ne 0) { throw 'Unexpected release asset set' }
    $parent = Split-Path -Parent $OutputDirectory
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    $delivery = Join-Path $parent ('.pending-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $delivery | Out-Null
    foreach ($name in $expected) {
        $from = Join-Path $assets $name
        $to = Join-Path $delivery $name
        Copy-Item -LiteralPath $from -Destination $to
        if ((Get-FileHash -LiteralPath $from).Hash -ne (Get-FileHash -LiteralPath $to).Hash) { throw "Copy hash mismatch: $name" }
    }
    if (Test-Path -LiteralPath $OutputDirectory) { throw "Output already exists: $OutputDirectory" }
    [IO.Directory]::Move($delivery,$OutputDirectory)
    $delivery = $null
    Write-Host "Release files: $OutputDirectory"
} finally {
    Pop-Location
    if ($delivery -and (Test-Path -LiteralPath $delivery)) { Remove-Item -LiteralPath $delivery -Recurse -Force -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}
) { throw 'Invalid project version' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root "release-output\v$version" }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw "Output already exists: $OutputDirectory. Move the existing folder aside before rebuilding." }
$delivery = $null
function Assert-Exit([string]$step) {
    if ($LASTEXITCODE -ne 0) { throw "$step failed (exit $LASTEXITCODE)." }
}
$workspace = Join-Path ([IO.Path]::GetTempPath()) ('LawCheckAI-release-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $workspace 'LawCheckAI-win-x64'
$tests = Join-Path $workspace 'tests'
$source = Join-Path $workspace 'LawCheckAI'
$assets = Join-Path $workspace 'assets'
New-Item -ItemType Directory -Path $workspace,$source,$assets -Force | Out-Null
Push-Location $root
try {
    Write-Host "Building LawCheck AI v$version"
    & dotnet build 'tests/LawCheckAI.Tests/LawCheckAI.Tests.csproj' -c Release -o $tests -p:UseAppHost=false
    Assert-Exit 'Unit test build'
    & dotnet (Join-Path $tests 'LawCheckAI.Tests.dll')
    Assert-Exit 'Unit tests'
    & node 'tests/ui-mode-test.cjs'
    Assert-Exit 'UI mock tests'
    & powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File 'installer/Repair-LocalAI.ps1' -SelfTest
    Assert-Exit 'Local AI PowerShell JSON tests'
    & node 'tests/local-ai-probe-test.cjs'
    Assert-Exit 'Local AI loopback integration tests'
    & dotnet publish 'src/LawCheckAI/LawCheckAI.csproj' -c Release -r win-x64 --self-contained true -o $publish -p:PublishSingleFile=false -p:UseAppHost=true
    Assert-Exit 'Windows publish'
    if (!(Test-Path (Join-Path $publish 'LawCheckAI.exe')) -or !(Test-Path (Join-Path $publish 'www/index.html'))) { throw 'Incomplete Windows publish' }
    if (!(Test-Path (Join-Path $publish 'Repair-LocalAI.ps1'))) { throw 'Repair helper missing' }
    if (!(Test-Path (Join-Path $publish 'Apply-Update.ps1'))) { throw 'Update helper missing' }
    $parseErrors=$null; $tokens=$null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'Apply-Update.ps1'),[ref]$tokens,[ref]$parseErrors)
    if ($parseErrors.Count -gt 0) { throw 'Update helper syntax error' }
    Copy-Item 'ollama_local_start.bat' $publish
    Copy-Item 'FREE_MODE.md' $publish
    Copy-Item 'INSTALL.md' $publish
    $iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
    if (!(Test-Path $iscc)) {
        $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
        if (!$cmd) { throw 'Inno Setup 6 is required. Install from https://jrsoftware.org/isdl.php' }
        $iscc = $cmd.Source
    }
    & $iscc "/DAppVersion=$version" "/DPublishDir=$publish" "/DOutputDir=$assets" (Join-Path $PSScriptRoot 'LawCheckAI.iss')
    Assert-Exit 'Installer compilation'
    $setup = Join-Path $assets 'LawCheckAI_Setup.exe'
    if (!(Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'Setup executable missing' }
    if ($SmokeInstall) {
        # On CI: install to a unique TEMP directory, with Ollama model download disabled.
        # Real app restart smoke runs only on the isolated GitHub Actions worker.
        $smoke = Join-Path $workspace 'smoke-install'
        $p = Start-Process -FilePath $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/MERGETASKS="!localai,!desktopicon"',"/DIR=`"$smoke`"" -PassThru -Wait
        if ($p.ExitCode -ne 0 -or !(Test-Path (Join-Path $smoke 'LawCheckAI.exe')) -or !(Test-Path (Join-Path $smoke 'www/index.html')) -or !(Test-Path (Join-Path $smoke 'Repair-LocalAI.ps1')) -or !(Test-Path (Join-Path $smoke 'Apply-Update.ps1'))) { throw "Installer smoke failed ($($p.ExitCode))" }
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File (Join-Path $smoke 'Apply-Update.ps1') -SelfTest -ExpectedVersion $version -TestInstalledDirectory $smoke
        Assert-Exit 'Update restart target validation'
        $p = Start-Process -FilePath $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/LAWUPDATE=1','/MERGETASKS="!localai,!desktopicon"' -PassThru -Wait
        if ($p.ExitCode -ne 0) { throw "Managed update installation smoke failed ($($p.ExitCode))" }
        & powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File (Join-Path $smoke 'Apply-Update.ps1') -SelfTest -ExpectedVersion $version -TestInstalledDirectory $smoke
        Assert-Exit 'Managed update retained registered install directory'
        if ($env:GITHUB_ACTIONS -eq 'true') {
            $nonce=[guid]::NewGuid().ToString('N')
            $stageDir=Join-Path ([IO.Path]::GetTempPath()) ("LawCheckAI-update-"+$nonce)
            New-Item -ItemType Directory -Path $stageDir | Out-Null
            [IO.File]::WriteAllText((Join-Path $stageDir 'update.go'),'go')
            [IO.File]::WriteAllText((Join-Path $stageDir 'update.ready'),'ready')
            $app=$null
            try {
                $app=Start-Process -FilePath (Join-Path $smoke 'LawCheckAI.exe') -WorkingDirectory $smoke -ArgumentList '--update-ready',$nonce -PassThru
                $marker=Join-Path $stageDir 'update.started'
                $watch=[Diagnostics.Stopwatch]::StartNew()
                while (!(Test-Path -LiteralPath $marker) -and !$app.HasExited -and $watch.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Milliseconds 250 }
                if ($app.HasExited -or !(Test-Path -LiteralPath $marker) -or (Get-Content -LiteralPath $marker -Raw) -ne [string]$app.Id) { throw 'Installed application did not confirm WebView startup' }
                Start-Sleep -Seconds 2
                if ($app.HasExited) { throw 'Installed application exited after startup' }
                Write-Host 'PASS installed EXE actually restarted and confirmed WebView readiness'
            } finally {
                if ($app -and !$app.HasExited) { Stop-Process -Id $app.Id -Force; $app.WaitForExit() }
                Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
            }
        }


        $uninstall = Get-ChildItem -LiteralPath $smoke -Filter 'unins*.exe' | Select-Object -First 1
        if (!$uninstall) { throw 'Uninstaller missing' }
        $p = Start-Process -FilePath $uninstall.FullName -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -PassThru -Wait
        if ($p.ExitCode -ne 0 -or (Test-Path (Join-Path $smoke 'LawCheckAI.exe'))) { throw "Uninstall smoke failed ($($p.ExitCode))" }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($publish,(Join-Path $assets 'LawCheckAI-win-x64.zip'),[IO.Compression.CompressionLevel]::Optimal,$true)
    # Explicit source list, never copy old tracked dist, bin/obj, personal settings or model files.
    foreach ($file in Get-ChildItem -LiteralPath $root -File -Force) {
        if ($file.Extension -in '.md','.bat' -or $file.Name -in '.gitignore','.gitattributes') { Copy-Item -LiteralPath $file.FullName -Destination $source }
    }
    foreach ($dir in 'src','tests','installer','.github') {
        $from = Join-Path $root $dir
        foreach ($file in Get-ChildItem -LiteralPath $from -File -Recurse -Force) {
            $relative = $file.FullName.Substring($root.Length+1)
            if ($relative -match '(^|[\\/])(bin|obj|dist|\.vs|\.git|node_modules)([\\/]|$)') { continue }
            if ($file.Extension -notin '.cs','.csproj','.js','.cjs','.css','.html','.md','.ps1','.iss','.yml','.yaml','.py') { continue }
            $dest = Join-Path $source $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $dest
        }
    }
    [IO.Compression.ZipFile]::CreateFromDirectory($source,(Join-Path $assets "LawCheckAI_v${version}_Source.zip"),[IO.Compression.CompressionLevel]::Optimal,$true)
    Get-ChildItem -LiteralPath $assets -File | Sort-Object Name | ForEach-Object {
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $($_.Name)"
    } | Set-Content -LiteralPath (Join-Path $assets 'SHA256SUMS.txt') -Encoding ascii
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    Copy-Item -Path (Join-Path $assets '*') -Destination $OutputDirectory -Force
    Write-Host "Release files: $OutputDirectory"
} finally {
    Pop-Location
    Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue
}
