# Cửa sổ "Chơi thử": bấm một nút là build bản Tune, bật sân thử trên máy này rồi mở app. Thoát app 1 hoặc đóng cửa sổ này là tắt hết.
# Không đụng tới con rắn thật, tài khoản thật hay sân trên mạng. Tạo lại shortcut ngoài desktop: chạy file này kèm -Shortcut.
param([switch]$Shortcut)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$exe = Join-Path $root 'bin\Tune\net10.0-windows\Snake.exe'
$port = 8787

if ($Shortcut) {
    $desk = [Environment]::GetFolderPath('DesktopDirectory')
    $temp = Join-Path $desk 'Choi thu ran.lnk' # WScript.Shell không ghi được tên có dấu nên đổi tên sau
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($temp)
    $link.TargetPath = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
    $link.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$PSCommandPath`""
    $link.WorkingDirectory = $root
    $link.IconLocation = Join-Path $root 'app.ico'
    $link.WindowStyle = 7 # thu nhỏ, để khung đen của PowerShell không loé lên
    $link.Save()
    Move-Item $temp (Join-Path $desk 'Chơi thử rắn.lnk') -Force
    return
}

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace ChoiThu -Name Screen -MemberDefinition '[DllImport("user32")] public static extern bool SetProcessDPIAware();'
[void][ChoiThu.Screen]::SetProcessDPIAware()
[Windows.Forms.Application]::EnableVisualStyles()

$logs = (New-Item -ItemType Directory -Force (Join-Path $env:TEMP 'NuoiRan-ChoiThu')).FullName
$script:step = 'chon'; $script:build = $null; $script:server = $null; $script:app = $null; $script:apps = 1; $script:bots = 0; $script:since = Get-Date

function Get-Apps { @(Get-Process Snake -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) }
function Test-Port { [bool]([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object Port -eq $port) }
function Read-Log($name) {
    try {
        $file = [IO.File]::Open((Join-Path $logs $name), 'Open', 'Read', 'ReadWrite')
        $reader = New-Object IO.StreamReader($file, [Text.Encoding]::UTF8)
        try { $reader.ReadToEnd() } finally { $reader.Dispose() }
    } catch { '' }
}
function Start-Hidden($program, $arguments, $name) {
    $p = Start-Process $program $arguments -WorkingDirectory $root -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $logs "$name.txt") -RedirectStandardError (Join-Path $logs "$name-loi.txt")
    $null = $p.Handle # giữ lại để lúc nó thoát còn đọc được mã lỗi
    $p
}
# Node 24 trở lên: có sẵn trong PATH, hoặc bản đi kèm Visual Studio.
function Find-Node {
    @(Get-Command node -ErrorAction SilentlyContinue | ForEach-Object Source) +
    @(Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\*\*\MSBuild\Microsoft\VisualStudio\NodeJs\node.exe" -ErrorAction SilentlyContinue | ForEach-Object FullName) |
        Where-Object { (Get-Item $_).VersionInfo.FileMajorPart -ge 24 } | Select-Object -First 1
}

# ------------------------------------------------------------------ cửa sổ

$graphics = [Drawing.Graphics]::FromHwnd([IntPtr]::Zero); $k = $graphics.DpiX / 96; $graphics.Dispose()
function Px($n) { [int][math]::Round($n * $k) }
function Color($r, $g, $b) { [Drawing.Color]::FromArgb($r, $g, $b) }
function Font($size, $style = 'Regular') { New-Object Drawing.Font('Segoe UI', (Px $size), [Drawing.FontStyle]$style, [Drawing.GraphicsUnit]::Pixel) }
$ink = Color 38 48 38; $faint = Color 112 122 110; $leaf = Color 62 146 84; $alarm = Color 190 60 54

$form = New-Object Windows.Forms.Form -Property @{
    Text = 'Chơi thử · Nuôi rắn'; FormBorderStyle = 'FixedSingle'; MaximizeBox = $false; StartPosition = 'CenterScreen'
    BackColor = (Color 252 252 248); ForeColor = $ink; AutoScaleMode = 'None'; ClientSize = (New-Object Drawing.Size((Px 360), (Px 300)))
    Icon = (New-Object Drawing.Icon((Join-Path $root 'app.ico')))
}
$note = New-Object Windows.Forms.Label -Property @{
    Bounds = (New-Object Drawing.Rectangle((Px 20), (Px 186), (Px 320), (Px 98))); Font = (Font 13); ForeColor = $faint; UseMnemonic = $false
}
$form.Controls.Add($note)
function Say($text, $color = $faint) { if ($note.Text -ne $text) { $note.Text = $text }; $note.ForeColor = $color }
$hello = "Sân thử chạy ngay trên máy này, tách hẳn khỏi con rắn thật và sân trên mạng.`nĐóng cửa sổ này là tắt hết."

$buttons = foreach ($one in @(@('Hai app đấu với nhau', 2, 0), @('Một app với 6 rắn máy', 1, 6), @('Hai app và 6 rắn máy', 2, 6))) {
    $b = New-Object Windows.Forms.Button -Property @{
        Text = $one[0]; Tag = $one; Font = (Font 15 'Bold'); FlatStyle = 'Flat'; BackColor = $leaf; ForeColor = [Drawing.Color]::White
        Cursor = [Windows.Forms.Cursors]::Hand
    }
    $b.FlatAppearance.BorderSize = 0
    $b.Add_Click({
        param($sender)
        if (Get-Apps) { Say 'App thử đang mở sẵn rồi. Bấm chuột phải vào rắn của app 1, chọn Thoát, rồi bấm lại.' $alarm; return }
        $script:apps = $sender.Tag[1]; $script:bots = $sender.Tag[2]
        foreach ($x in $buttons) { $x.Enabled = $false; if ($x -ne $sender) { $x.BackColor = Color 214 220 208 } }
        Say 'Đang build…'
        $script:build = Start-Hidden 'dotnet' "build `"$(Join-Path $root 'Snake.csproj')`" -c Tune -v q -nologo -clp:NoSummary -nodeReuse:false" 'build'
        $script:step = 'build'
    })
    $form.Controls.Add($b)
    $b
}
for ($i = 0; $i -lt 3; $i++) { $buttons[$i].Bounds = New-Object Drawing.Rectangle((Px 20), (Px (20 + 54 * $i)), (Px 320), (Px 44)) }
Say $hello

# Hỏng ở bước nào thì báo rồi cho bấm lại.
function Fail($why) {
    if ($script:server -and -not $script:server.HasExited) { $script:server.Kill() }
    $script:server = $null; $script:step = 'chon'
    foreach ($x in $buttons) { $x.Enabled = $true; $x.BackColor = $leaf }
    Say $why $alarm
}

function Step {
    switch ($script:step) {
        'build' {
            if (-not $script:build.HasExited) { return }
            if ($script:build.ExitCode -ne 0) {
                $line = (Read-Log 'build.txt') -split "`r?`n" | Where-Object { $_ -match 'error' } | Select-Object -First 1
                Fail "Build lỗi: $($line -replace '^.*\\([^\\]+\(\d+,\d+\))', '$1' -replace '\s*\[[^\]]*\]\s*$')"; return
            }
            Remove-Item (Join-Path $logs 'san*.txt') -ErrorAction SilentlyContinue
            if (-not (Test-Port)) { # đang bật sẵn ở terminal thì dùng luôn sân đó
                $node = Find-Node
                if (-not $node) { Fail 'Không tìm thấy Node 24 trên máy này.'; return }
                $script:server = Start-Hidden $node "server/local.mjs $port $($script:bots)" 'san'
            }
            $script:since = Get-Date; $script:step = 'san'
        }
        'san' {
            if (-not (Test-Port)) {
                if ($script:server.HasExited -or ((Get-Date) - $script:since).TotalSeconds -gt 12) { Fail "Không bật được sân thử. $((Read-Log 'san-loi.txt') -split "`r?`n" | Where-Object { $_ -match 'Error' } | Select-Object -First 1)" }
                return
            }
            $env:SNAKE_LEADER = $PID; $env:SNAKE_APPS = $script:apps
            $script:app = Start-Process $exe -PassThru
            $script:step = 'choi'
        }
        'choi' {
            if ($script:app.HasExited) { $script:since = Get-Date; $script:step = 'tat'; return }
            $mail = @([regex]::Matches((Read-Log 'san.txt'), 'Thư giả gửi tới (?!app[12]@)(.+?): (\d{6})') | Select-Object -Last 2 | ForEach-Object { "$($_.Groups[1].Value)  →  $($_.Groups[2].Value)" })
            if ($mail) { Say "Mã xác nhận:`n$($mail -join "`n")`nThoát app 1 hoặc đóng cửa sổ này là tắt hết." $ink }
            elseif (-not $script:server) { Say "Đang dùng sân thử đã bật sẵn ở cửa sổ khác, số rắn máy theo sân đó.`nThoát app 1 hoặc đóng cửa sổ này là tắt app." }
            else { Say "Đang chạy. App đã tự đăng nhập, cứ bấm Đấu trường.`nThoát app 1 hoặc đóng cửa sổ này là tắt hết." }
        }
        'tat' { if (-not (Get-Apps) -or ((Get-Date) - $script:since).TotalSeconds -gt 10) { $form.Close() } } # app 2 thoát theo, chờ nó lưu xong
    }
}

$timer = New-Object Windows.Forms.Timer -Property @{ Interval = 250 }
$timer.Add_Tick({ $timer.Stop(); try { Step } catch { Fail "Có lỗi: $_" }; if (-not $form.IsDisposed) { $timer.Start() } })
$timer.Start()
try { [Windows.Forms.Application]::Run($form) }
finally {
    # App thấy cửa sổ này tắt thì tự lưu và thoát.
    foreach ($p in $script:build, $script:server) { if ($p -and -not $p.HasExited) { $p.Kill() } }
}
