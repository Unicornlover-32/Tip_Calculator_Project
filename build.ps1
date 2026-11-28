<#
.SYNOPSIS
    Tests, publishes and packages Tip Calculator into dist\TipCalculatorSetup.exe.

.DESCRIPTION
    1. Runs the automated tests (including the worked examples from the brief).
    2. Publishes a self-contained 64-bit build, so the user's PC needs no .NET or other tools.
    3. Wraps it into a single installer with Inno Setup.

    Needs the .NET 10 SDK and Inno Setup 6.3+ (or 7). The publish step works in a temporary folder
    outside OneDrive so that large build files are not synced.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\build.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\build.ps1 -Version 1.2.0
#>
param(
    [string]$Version = "1.1.0",
    [string]$Configuration = "Release",
    [string]$StagingDir = (Join-Path $env:TEMP "TipCalculatorBuild"),
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"

function Find-Tool([string]$name, [string[]]$candidates) {
    $onPath = Get-Command $name -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    throw "Couldn't find $name. See README.md (Building) for what to install."
}

# The first "dotnet" on the PATH may be a runtime-only install with no SDK, so use the first one that has an SDK.
function Find-DotnetSdk {
    $candidates = @((Get-Command dotnet -ErrorAction SilentlyContinue).Source,
        "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe", "$env:ProgramFiles\dotnet\dotnet.exe") |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique
    foreach ($candidate in $candidates) {
        $sdks = & $candidate --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and $sdks) { return $candidate }
    }
    throw "Couldn't find the .NET SDK. See README.md (Building) for what to install."
}

$dotnet = Find-DotnetSdk
$iscc = Find-Tool "ISCC" @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe")

if (-not $SkipTests) {
    Write-Host "== Running tests ==" -ForegroundColor Cyan
    & $dotnet test (Join-Path $root "tests\TipCalculator.Tests\TipCalculator.Tests.csproj") -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed - the installer was not built." }
}

Write-Host "== Publishing self-contained app ==" -ForegroundColor Cyan
$publish = Join-Path $StagingDir "publish"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
& $dotnet publish (Join-Path $root "src\TipCalculator.App\TipCalculator.App.csproj") `
    -c $Configuration -r win-x64 --self-contained true `
    -p:Version=$Version -p:DebugType=None -p:DebugSymbols=false `
    -o $publish --nologo
if ($LASTEXITCODE -ne 0) { throw "Publishing failed." }

Write-Host "== Building installer ==" -ForegroundColor Cyan
& $iscc "/DSourceDir=$publish" "/DAppVersion=$Version" (Join-Path $root "installer\TipCalculator.iss")
if ($LASTEXITCODE -ne 0) { throw "The installer couldn't be built." }

$setup = Get-Item (Join-Path $root "dist\TipCalculatorSetup.exe")
Write-Host ("== Done: {0} ({1:N1} MB) ==" -f $setup.FullName, ($setup.Length / 1MB)) -ForegroundColor Green
