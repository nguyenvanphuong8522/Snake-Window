# Builds publish\Snake-Store.msix for Microsoft Store, from the same Snake.exe that build.ps1 makes.
#   powershell -ExecutionPolicy Bypass -File installer\build.ps1
#   powershell -ExecutionPolicy Bypass -File installer\store.ps1
# name, publisher and publisherDisplayName in store.json must be copied from Partner Center > Product identity.
# title must be the name reserved there, letter for letter.
# The package is not signed: the Store signs it. It cannot be installed directly before that.
param([string]$Exe, [string]$Out)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (-not $Exe) { $Exe = Join-Path $root 'obj\setup\app\Snake.exe' }
if (-not $Out) { $Out = Join-Path $root 'publish\Snake-Store.msix' }
if (-not (Test-Path $Exe)) { throw 'Run installer\build.ps1 first' }
$version = ([xml](Get-Content (Join-Path $root 'Snake.csproj'))).SelectSingleNode('//Version').InnerText
$built = (Get-Item $Exe).VersionInfo; $built = "$($built.FileMajorPart).$($built.FileMinorPart).$($built.FileBuildPart)"
if ($built -ne $version) { throw "Snake.exe is $built but Snake.csproj says $version. Run installer\build.ps1 again" }
$id = [IO.File]::ReadAllText("$PSScriptRoot\store.json") | ConvertFrom-Json

$work = Join-Path $root 'obj\store'
New-Item -ItemType Directory -Force $work, (Split-Path $Out) | Out-Null

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.IO; using System.Runtime.InteropServices; using System.Runtime.InteropServices.ComTypes;
public static class Msix {
  [ComImport, Guid("5842a140-ff9f-4166-8f5c-62f5b7b0c781")] class Factory { }
  [ComImport, Guid("beb94909-e451-438b-b5a7-d79e767b75d8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IFactory { IWriter CreatePackageWriter(IStream to, ref Settings settings); [return: MarshalAs(UnmanagedType.IUnknown)] object CreatePackageReader(IStream from); }
  [ComImport, Guid("9099e33b-246f-41e4-881a-008eb613f858"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IWriter { void AddPayloadFile([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string type, int compression, IStream from); void Close(IStream manifest); }
  [StructLayout(LayoutKind.Sequential)] struct Settings { public int Zip32; public IntPtr Hash; }
  [DllImport("urlmon", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void CreateUri(string uri, uint flags, IntPtr reserved, out IntPtr made);
  [DllImport("shlwapi", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateStreamOnFileEx(string file, uint mode, uint attributes, bool create, IntPtr template, out IStream stream);
  static IStream Open(string file, bool write) { IStream s; SHCreateStreamOnFileEx(file, write ? 0x1011u : 0x20u, 0, write, IntPtr.Zero, out s); return s; }
  /// files: name in the package, file on disk, content type
  public static void Pack(string to, string manifest, string[][] files) {
    var settings = new Settings { Zip32 = 1 }; CreateUri("http://www.w3.org/2001/04/xmlenc#sha256", 1, IntPtr.Zero, out settings.Hash);
    var stream = Open(to, true); var writer = ((IFactory)new Factory()).CreatePackageWriter(stream, ref settings);
    foreach (var f in files) { var from = Open(f[1], false); writer.AddPayloadFile(f[0], f[2], f[2] == "image/png" ? 0 : 1, from); Marshal.ReleaseComObject(from); }
    var m = Open(manifest, false); writer.Close(m); Marshal.ReleaseComObject(m); Marshal.ReleaseComObject(writer); stream.Commit(0); Marshal.ReleaseComObject(stream); Marshal.Release(settings.Hash);
  }
  /// Reads the package back: Windows checks the manifest, the block map and the file list.
  public static void Check(string file) { var s = Open(file, false); var r = ((IFactory)new Factory()).CreatePackageReader(s); Marshal.ReleaseComObject(r); Marshal.ReleaseComObject(s); }
  /// The biggest picture in app.ico, centred on a clear w x h image, filling the given part of the height.
  public static void Tile(string ico, string png, int w, int h, float part) {
    var b = File.ReadAllBytes(ico); int n = BitConverter.ToUInt16(b, 4), best = 0, size = 0; for (int i = 0; i < n; i++) { int o = 6 + 16 * i, s = b[o] == 0 ? 256 : b[o]; if (s > size) { size = s; best = o; } }
    using (var big = Image.FromStream(new MemoryStream(b, BitConverter.ToInt32(b, best + 12), BitConverter.ToInt32(b, best + 8)))) using (var to = new Bitmap(w, h, PixelFormat.Format32bppArgb)) using (var g = Graphics.FromImage(to)) {
      g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; float side = Math.Min(w, h) * part; g.DrawImage(big, (w - side) / 2, (h - side) / 2, side, side); to.Save(png, ImageFormat.Png); } }
}
'@

$tiles = @(@('StoreLogo', 50, 50, 1.0), @('Square44x44Logo', 44, 44, 1.0), @('Square150x150Logo', 150, 150, 0.7), @('Wide310x150Logo', 310, 150, 0.7))
foreach ($t in $tiles) { [Msix]::Tile("$root\app.ico", "$work\$($t[0]).png", $t[1], $t[2], $t[3]) }

$esc = { param($s) [Security.SecurityElement]::Escape($s) }
$title = & $esc $id.title
$about = "Con r$([char]0x1EAF)n nu$([char]0xF4)i tr$([char]0xEA)n m$([char]0xE0)n h$([char]0xEC)nh Windows"
$manifest = "$work\AppxManifest.xml"
[IO.File]::WriteAllText($manifest, @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap rescap">
  <Identity Name="$(& $esc $id.name)" Publisher="$(& $esc $id.publisher)" Version="$version.0" ProcessorArchitecture="x64" />
  <Properties>
    <DisplayName>$title</DisplayName>
    <PublisherDisplayName>$(& $esc $id.publisherDisplayName)</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.17763.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources>
    <Resource Language="vi-VN" />
  </Resources>
  <Applications>
    <Application Id="Snake" Executable="Snake.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="$title" Description="$about" BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png">
        <uap:DefaultTile Wide310x150Logo="Assets\Wide310x150Logo.png" />
      </uap:VisualElements>
    </Application>
  </Applications>
  <Capabilities>
    <Capability Name="internetClient" />
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
"@)

$files = @(, @('Snake.exe', $Exe, 'application/x-msdownload'))
foreach ($t in $tiles) { $files += , @("Assets\$($t[0]).png", "$work\$($t[0]).png", 'image/png') }
[Msix]::Pack($Out, $manifest, [string[][]]$files)
[Msix]::Check($Out)
Get-Item $Out | Select-Object Name, Length, @{ n = 'Version'; e = { "$version.0" } }
