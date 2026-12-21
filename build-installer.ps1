$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

# Any .NET 10 SDK is accepted (global.json rolls forward within 10.0.x).
$sdk = (& dotnet --version).Trim()
if (-not $sdk.StartsWith('10.')) { throw "Requires a .NET 10 SDK (found $sdk)." }

# Version comes from the .csproj only.
[xml]$proj = Get-Content .\ReturnLabelPrinter.csproj
$version = ($proj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'Version not found in ReturnLabelPrinter.csproj' }

@('bin','obj','publish') | ForEach-Object { $p = Join-Path $root $_; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }

dotnet restore .\ReturnLabelPrinter.csproj; if ($LASTEXITCODE) { throw 'restore failed' }
dotnet publish .\ReturnLabelPrinter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o .\publish
if ($LASTEXITCODE) { throw 'publish failed' }

# OpenCV's native library must sit next to the exe (PDF rendering now uses Windows itself - no pdfium.dll).
$cv = Join-Path $root 'publish\OpenCvSharpExtern.dll'
if (!(Test-Path $cv)) { $p = Get-ChildItem .\publish -Recurse -Filter OpenCvSharpExtern.dll | Select-Object -First 1; if ($p) { Copy-Item $p.FullName $cv } }
if (!(Test-Path $cv)) { throw 'OpenCvSharpExtern.dll missing from publish output' }

# The app never uses OpenCV's video I/O; leave its ~25 MB ffmpeg DLL out of the installer.
Get-ChildItem .\publish -Filter 'opencv_videoio_ffmpeg*.dll' | Remove-Item -Force

$paths = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
$iscc = $paths | Where-Object { Test-Path $_ } | Select-Object -First 1
if (!$iscc) { $c = Get-Command ISCC.exe -ErrorAction SilentlyContinue; if ($c) { $iscc = $c.Source } }
if (!$iscc) { throw 'ISCC.exe not found. Install Inno Setup 6.3 or newer.' }

# PNG wizard images need Inno Setup 6.3+. ISCC.exe often has no version info, so read it from
# Compil32.exe in the same folder; if no version can be found, warn and let ISCC report any problem.
$ver = $null
foreach ($exe in @((Join-Path (Split-Path $iscc) 'Compil32.exe'), $iscc)) {
  if (Test-Path $exe) {
    $vi = (Get-Item $exe).VersionInfo
    if ($vi.FileMajorPart -gt 0) { $ver = [version]"$($vi.FileMajorPart).$($vi.FileMinorPart)"; break }
  }
}
if ($ver -and $ver -lt [version]'6.3') { throw "Inno Setup 6.3 or newer is required (found $ver)." }
if (-not $ver) { Write-Warning 'Could not read the Inno Setup version; continuing (6.3+ is required).' }

& $iscc "/DMyAppVersion=$version" .\installer\ReturnLabelPrinter.iss
if ($LASTEXITCODE) { throw 'installer build failed' }
Write-Host "Built installer for version $version -> installer\output\ReturnLabelPrinter-Setup-$version.exe"
