# Downloads the portable .NET SDK used to build Anemos. No installer, no admin rights.
# Everything goes to %LOCALAPPDATA%\Anemos\dotnet: delete that folder to undo it.
# The built program does not need it: it runs on the .NET Framework 4.8 included in Windows.

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$version = '10.0.405'
$sha512  = '0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282'
$url     = "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-win-x64.zip"

$root   = Join-Path $env:LOCALAPPDATA 'Anemos'
$target = Join-Path $root 'dotnet'
$temp   = Join-Path $root 'download'
$zip    = Join-Path $temp 'dotnet-sdk.zip'

if (Test-Path -LiteralPath (Join-Path $target "sdk\$version")) {
    Write-Host "SDK $version is already in $target"
    exit 0
}
if (Test-Path -LiteralPath $target) { throw "$target exists but does not contain SDK $version. Delete it and run this again." }

New-Item -ItemType Directory -Path $temp -Force | Out-Null
Write-Host "Downloading $url"
& "$env:SystemRoot\System32\curl.exe" --fail --location --silent --show-error --output $zip $url
if ($LASTEXITCODE -ne 0) { throw "Download failed (curl exit code $LASTEXITCODE)." }

$actual = (Get-FileHash -LiteralPath $zip -Algorithm SHA512).Hash
if ($actual -ne $sha512) {
    Remove-Item -LiteralPath $zip
    throw "SHA-512 mismatch. Expected $sha512, got $actual."
}
Write-Host 'SHA-512 verified. Extracting...'

# Extract next to the target and rename at the end, so a partial copy is never mistaken for a good one.
$partial = Join-Path $root 'dotnet.partial'
if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Recurse -Force }
New-Item -ItemType Directory -Path $partial | Out-Null
& "$env:SystemRoot\System32\tar.exe" -xf $zip -C $partial
if ($LASTEXITCODE -ne 0) { throw "Extraction failed (tar exit code $LASTEXITCODE)." }
Move-Item -LiteralPath $partial -Destination $target
Remove-Item -LiteralPath $temp -Recurse -Force

Write-Host "Ready: SDK $version in $target"
