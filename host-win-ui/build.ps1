# Build LanScreen.exe with the .NET Framework 4.8 compiler shipped with Windows.
# No .NET SDK required.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }

# Build the Go host first if Go is available.
$go = 'C:\Program Files\Go\bin\go.exe'
$hostProj = Join-Path $here '..\host-win'
if (Test-Path $go) {
    Push-Location $hostProj
    & $go build -trimpath -ldflags '-s -w' -o LanScreenHost.exe .
    $goCode = $LASTEXITCODE
    Pop-Location
    if ($goCode -ne 0) { throw "Go build failed ($goCode)" }
}

# Generate app.ico from IconGen.cs (same artwork as the in-app icon).
$iconTool = Join-Path $env:TEMP 'lanscreen-icongen'
New-Item -ItemType Directory -Force -Path $iconTool | Out-Null
& $csc /nologo /target:exe /r:System.Drawing.dll "/out:$iconTool\IconGen.exe" "$here\IconGen.cs"
if ($LASTEXITCODE -ne 0) { throw "IconGen build failed ($LASTEXITCODE)" }
$ico = Join-Path $here 'app.ico'
& "$iconTool\IconGen.exe" ico $ico
if ($LASTEXITCODE -ne 0) { throw "app.ico generation failed" }

$out = Join-Path $here 'LanScreen.exe'
$refs = @(
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Management.dll'
)

& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
    "/win32manifest:$here\app.manifest" `
    "/win32icon:$ico" `
    "/out:$out" @refs `
    "$here\Program.cs" "$here\Theme.cs" "$here\Art.cs" "$here\Displays.cs" `
    "$here\Vdd.cs" "$here\HostRunner.cs" "$here\Settings.cs" "$here\MainForm.cs"

if ($LASTEXITCODE -ne 0) { throw "C# build failed ($LASTEXITCODE)" }

# Copy the host exe next to the UI so the folder can be shipped as a whole.
$hostExe = Join-Path $hostProj 'LanScreenHost.exe'
if (Test-Path $hostExe) { Copy-Item $hostExe (Join-Path $here 'LanScreenHost.exe') -Force }

Write-Host ("OK: " + $out) -ForegroundColor Green
