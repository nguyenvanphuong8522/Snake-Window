# Builds publish\Snake.exe and publish\Snake-Setup.exe. The version comes from Snake.csproj.
#   powershell -ExecutionPolicy Bypass -File installer\build.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'publish'
$work = Join-Path $root 'obj\setup'
New-Item -ItemType Directory -Force $out, $work | Out-Null

$version = ([xml](Get-Content (Join-Path $root 'Snake.csproj'))).SelectSingleNode('//Version').InnerText
if (-not $version) { throw 'Snake.csproj has no <Version>' }

# Build into obj first: publish\Snake.exe may be running and locked.
# .NET is packed into Snake.exe, so other people do not have to install anything.
dotnet publish (Join-Path $root 'Snake.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o "$work\app" -v q --nologo
if ($LASTEXITCODE) { throw 'dotnet publish failed' }

# The tuning window is for the author only. Stop if it ever ends up in the version other people get.
if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$work\app\Snake.exe")).Contains('TuneWindow')) { throw 'Snake.exe contains the tuning window' }

# Compressed only inside the installer; the installed program stays uncompressed so it starts fast and uses less memory.
$from = [IO.File]::OpenRead("$work\app\Snake.exe")
$to = New-Object IO.Compression.GZipStream([IO.File]::Create("$work\Snake.exe.gz"), [IO.Compression.CompressionLevel]::Optimal)
try { $from.CopyTo($to) } finally { $to.Dispose(); $from.Dispose() }

$info = "$work\AssemblyInfo.cs"
[IO.File]::WriteAllText($info, @"
using System.Reflection;
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
[assembly: AssemblyTitle("Nu\u00F4i r\u1EAFn - Setup")]
[assembly: AssemblyProduct("Nu\u00F4i r\u1EAFn")]
"@)

$csc = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$common = '/nologo', '/target:winexe', '/optimize+', '/codepage:65001', "/win32icon:$root\app.ico", "/win32manifest:$PSScriptRoot\setup.manifest",
    "/resource:$root\app.ico,app.ico", '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', "$PSScriptRoot\Setup.cs", $info
# The same program without Snake.exe inside can only uninstall. It is the small copy left on the computer.
& $csc "/out:$work\Uninstall.exe" $common
if ($LASTEXITCODE) { throw 'csc failed' }
& $csc "/out:$out\Snake-Setup.exe" "/resource:$work\Snake.exe.gz,Snake.exe.gz" "/resource:$work\Uninstall.exe,Uninstall.exe" $common
if ($LASTEXITCODE) { throw 'csc failed' }

try { Copy-Item "$work\app\Snake.exe" $out -Force }
catch { Write-Warning 'publish\Snake.exe is running, so it was not replaced. Snake-Setup.exe is up to date.' }
Get-Item "$out\Snake-Setup.exe" | Select-Object Name, Length, @{ n = 'Version'; e = { $_.VersionInfo.FileVersion } }
