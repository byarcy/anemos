# Builds Anemos and runs the tests that need no hardware.
# Output: %LOCALAPPDATA%\Anemos\build (never inside the repository folder).

param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$repo   = Split-Path -Parent $PSScriptRoot
$dotnet = Join-Path $env:LOCALAPPDATA 'Anemos\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { throw 'SDK not found. Run tools\get-sdk.ps1 first.' }

# It goes inside the executable. Signed by Intel; checked here so that no other file can take its place.
$presentMon = Join-Path $env:LOCALAPPDATA 'Anemos\tools\PresentMon-2.6.1-x64.exe'
if (-not (Test-Path -LiteralPath $presentMon)) { throw "PresentMon not found. Save PresentMon-2.6.1-x64.exe from https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.1 as $presentMon." }
if ((Get-FileHash -LiteralPath $presentMon -Algorithm SHA256).Hash -ne '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a') { throw "$presentMon is not the expected file." }

# Keep the portable SDK self-contained and quiet.
$env:DOTNET_ROOT = Split-Path -Parent $dotnet
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:NUGET_PACKAGES = Join-Path $env:LOCALAPPDATA 'Anemos\nuget'

& $dotnet build (Join-Path $repo 'tests\Anemos.Tests\Anemos.Tests.csproj') --configuration Release --nologo
if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FAILED ($LASTEXITCODE)"; exit 1 }

$build = Join-Path $env:LOCALAPPDATA 'Anemos\build'
if (-not $SkipTests) {
    # Eight processes at the same time: most tests only wait.
    $parts = 1..8 | ForEach-Object {
        $output = Join-Path $build "tests-$_.txt"
        $process = Start-Process -FilePath (Join-Path $build 'Anemos.Tests\Anemos.Tests.exe') -ArgumentList '--part', $_, 8 -NoNewWindow -PassThru -RedirectStandardOutput $output
        $null = $process.Handle     # without it, the exit code is lost
        [pscustomobject]@{ Process = $process; Output = $output }
    }
    $failed = $false
    foreach ($part in $parts) {
        $part.Process.WaitForExit()
        Get-Content -LiteralPath $part.Output -Encoding UTF8
        if ($part.Process.ExitCode -ne 0) { $failed = $true }
    }
    if ($failed) { Write-Host 'TESTS FAILED'; exit 1 }
}

Get-ChildItem -LiteralPath (Join-Path $build 'Anemos') -Filter 'anemos-v*.exe' |
    ForEach-Object { Write-Host ('BUILD OK: {0} ({1:N0} KB)' -f $_.FullName, ($_.Length / 1KB)) }
