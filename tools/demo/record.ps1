param(
  [ValidateSet('light', 'dark')]
  [string]$Theme = 'light',
  # 输出的 GIF。
  [string]$Out = (Join-Path $PSScriptRoot "..\..\docs\images\demo-$Theme.gif"),
  [int]$Fps = 20,
  # GIF 宽度（像素），高度按录屏区域的比例。默认等于录屏区域宽度，不缩放。
  [int]$Width = 0
)
# 录一段浮窗的演示 GIF：用模拟数据（data.js）启动真实的窗口程序，主显示器上铺一张假壁纸挡住桌面，
# 按下面的时间线改数据、移动和点击鼠标，ffmpeg 录下顶边正中这块区域再转成 GIF。
# 录制时会接管鼠标约 20 秒，期间不要动鼠标。需要 Node.js 和 ffmpeg。
$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class DemoInput
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int index);
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);

    public static void Down() { mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); }
    public static void Up() { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); }

    /// <summary>主显示器的缩放比例（每英寸点数 / 96）。</summary>
    public static double Scale()
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        try { return GetDeviceCaps(dc, 88) / 96.0; }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }
}
'@
# 之后的坐标都是物理像素。
[DemoInput]::SetProcessDPIAware() | Out-Null

$work = Join-Path ([IO.Path]::GetTempPath()) 'session-board-demo'
$exe = Join-Path $work 'SessionBoard-demo.exe'
$data = Join-Path $PSScriptRoot 'data.js'
$dir = Join-Path $work "live-$Theme"
$video = Join-Path $work "demo-$Theme.mp4"
# PATH 里可能有好几个 ffmpeg，挑带 gdigrab（GDI 录屏）的那个。
$ffmpeg = Get-Command ffmpeg -All -CommandType Application | ForEach-Object Source |
  Where-Object { (& $_ -hide_banner -devices 2>$null | Out-String) -match 'gdigrab' } | Select-Object -First 1
if (-not $ffmpeg) { throw '找不到带 gdigrab 的 ffmpeg' }
New-Item -ItemType Directory -Force $work, (Split-Path $Out) | Out-Null
& (Join-Path $PSScriptRoot '..\build-window.ps1') -Out $exe | Out-Null

# 录屏区域：主显示器顶边正中 640×460（DIP）。浮窗起初停在区域里偏上，后面拖到顶边吸住。
$s = [DemoInput]::Scale()
$screenW = [DemoInput]::GetSystemMetrics(0)
$screenH = [DemoInput]::GetSystemMetrics(1)
$regionW = 2 * [int](320 * $s); $regionH = 2 * [int](230 * $s)
if ($Width -le 0) { $Width = $regionW }
$regionX = [int](($screenW - $regionW) / 2)
# 浮窗窗口宽 376 DIP：卡片 316，两边各 30 留给投影。
$islandX = [int](($screenW - 376 * $s) / 2)
$islandY = [int](84 * $s)

function Write-Scene([string]$name) {
  node $data $dir $name
  if ($LASTEXITCODE -ne 0) { throw "写模拟数据失败：$name" }
}

# 浮窗里某处（相对浮窗窗口左上角的 DIP）在屏幕上的物理坐标。
function Spot([double]$x, [double]$y) {
  return @(($islandX + $x * $s), ($islandY + $y * $s))
}

$clock = [Diagnostics.Stopwatch]::new()
function At([int]$ms) {
  while ($clock.ElapsedMilliseconds -lt $ms) { Start-Sleep -Milliseconds 4 }
}

# 先快后慢地移过去，和手移鼠标差不多。
function Move-To([double[]]$to, [int]$ms) {
  $p = New-Object DemoInput+POINT
  [DemoInput]::GetCursorPos([ref]$p) | Out-Null
  $t0 = $clock.ElapsedMilliseconds
  do {
    # 1.0 不能写成 1：PowerShell 会挑 Math.Min(int, int)，把进度四舍五入成 0 或 1。
    $k = [Math]::Min(1.0, [double]($clock.ElapsedMilliseconds - $t0) / $ms)
    $e = if ($k -lt 0.5) { 4 * $k * $k * $k } else { 1 - [Math]::Pow(2 - 2 * $k, 3) / 2 }
    [DemoInput]::SetCursorPos([int]($p.X + ($to[0] - $p.X) * $e), [int]($p.Y + ($to[1] - $p.Y) * $e)) | Out-Null
    Start-Sleep -Milliseconds 4
  } while ($k -lt 1)
}

function Click {
  [DemoInput]::Down()
  Start-Sleep -Milliseconds 70
  [DemoInput]::Up()
}

# 假壁纸：盖住整个主显示器并置顶，之后打开的浮窗在它上面。配色和 --render 的壁纸一致，圆斑按录屏区域摆。
$palette = if ($Theme -eq 'light') { '#EFE9DD', '#E59A7C', '#D58FA8', '#8DB5DD', '#A3B587' }
           else { '#121211', '#8A4630', '#7A3F57', '#2F4F72', '#4A5A36' }
$ox = $regionX / $s
$blobs = @(
  @($palette[1], ($ox - 170), -170, 480),
  @($palette[2], ($ox + 480), 30, 230),
  @($palette[3], ($ox + 360), 280, 400),
  @($palette[4], ($ox - 110), 300, 300)
) | ForEach-Object { "@('{0}', {1}, {2}, {3})" -f $_[0], $_[1], $_[2], $_[3] }
# 假壁纸画出来后置位这个事件。它不在任务栏上，进程的 MainWindowHandle 一直是 0，没法拿来判断。
$readyName = 'Local\SessionBoardDemo.backdrop'
$ready = New-Object Threading.EventWaitHandle($false, 'ManualReset', $readyName)
$ready.Reset() | Out-Null
$backdropScript = @"
Add-Type -AssemblyName PresentationFramework
`$w = New-Object System.Windows.Window
`$w.WindowStyle = 'None'; `$w.ResizeMode = 'NoResize'; `$w.ShowInTaskbar = `$false; `$w.Topmost = `$true
`$w.Left = 0; `$w.Top = 0; `$w.Width = $($screenW / $s); `$w.Height = $($screenH / $s)
`$brushes = New-Object System.Windows.Media.BrushConverter
`$c = New-Object System.Windows.Controls.Canvas
`$c.Background = `$brushes.ConvertFromString('$($palette[0])')
foreach (`$b in @($($blobs -join ', '))) {
  `$e = New-Object System.Windows.Shapes.Ellipse
  `$e.Width = `$b[3]; `$e.Height = `$b[3]; `$e.Fill = `$brushes.ConvertFromString(`$b[0])
  [System.Windows.Controls.Canvas]::SetLeft(`$e, `$b[1]); [System.Windows.Controls.Canvas]::SetTop(`$e, `$b[2])
  `$c.Children.Add(`$e) | Out-Null
}
`$w.Content = `$c
`$ready = New-Object System.Threading.EventWaitHandle(`$false, 'ManualReset', '$readyName')
`$w.Add_ContentRendered({ `$ready.Set() | Out-Null })
`$w.ShowDialog() | Out-Null
"@

$home0 = New-Object DemoInput+POINT
[DemoInput]::GetCursorPos([ref]$home0) | Out-Null
$backdrop = $null; $app = $null; $rec = $null
[DemoInput]::timeBeginPeriod(1) | Out-Null
try {
  Get-Process -Name 'SessionBoard-demo' -ErrorAction SilentlyContinue | Stop-Process -Force
  Remove-Item -Recurse -Force $dir -ErrorAction SilentlyContinue
  Write-Scene 'live-0'
  Set-Content -Encoding ascii (Join-Path $dir 'window.json') "{`"mode`":`"island`",`"islandX`":$islandX,`"islandY`":$islandY}"

  $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($backdropScript))
  $backdrop = Start-Process powershell -ArgumentList '-NoProfile', '-STA', '-EncodedCommand', $encoded -WindowStyle Hidden -PassThru
  if (-not $ready.WaitOne(20000)) { throw '假壁纸窗口没能打开' }

  [DemoInput]::SetCursorPos($regionX + [int](0.82 * $regionW), [int](0.86 * $regionH)) | Out-Null
  $app = Start-Process $exe -ArgumentList '--data', "`"$dir`"", '--theme', $Theme -PassThru
  Start-Sleep -Milliseconds 2500

  $info = New-Object Diagnostics.ProcessStartInfo $ffmpeg
  $info.Arguments = "-y -loglevel error -f gdigrab -framerate 30 -draw_mouse 1 -offset_x $regionX -offset_y 0 " +
    "-video_size ${regionW}x${regionH} -i desktop -c:v libx264 -preset ultrafast -crf 6 -pix_fmt yuv444p `"$video`""
  $info.UseShellExecute = $false
  $info.RedirectStandardInput = $true
  $info.CreateNoWindow = $true
  $rec = [Diagnostics.Process]::Start($info)
  Start-Sleep -Milliseconds 400
  $clock.Start()

  # 一个会话跑完：铃铛摇、提醒卡片落下。
  At 700;   Write-Scene 'live-1'
  # 点铃铛打开卡片栈，再点卡片栈展开成列表。
  At 2600;  Move-To (Spot 240 33) 700
  At 3500;  Click
  At 4500;  Move-To (Spot 188 83) 500
  At 5200;  Click
  # 正在跑的会话报来新的动态；指针停在一个正在跑的会话上，露出关注、跳转、停止按钮。
  At 6300;  Write-Scene 'live-2'
  At 6500;  Move-To (Spot 188 260) 700
  # 收起列表，把工具条拖到屏幕顶边吸成胶囊。
  At 9000;  Move-To (Spot 240 33) 600
  At 9800;  Click
  # 抓状态图标和按钮之间的分隔线，到了马上按下：停在图标或按钮上 250 毫秒会弹出提示框，录进去不好看。
  At 10800; Move-To (Spot 150 33) 450
  At 11300; [DemoInput]::Down()
  Move-To @(($islandX + 150 * $s), (23 * $s)) 700
  Start-Sleep -Milliseconds 120
  [DemoInput]::Up()
  # 指针离开胶囊收回，移进去又展开。
  At 13200; Move-To @(($regionX + 0.72 * $regionW), (0.62 * $regionH)) 650
  At 15000; Move-To @(($screenW / 2), (8 * $s)) 650
  At 16900; Move-To @(($regionX + 0.3 * $regionW), (0.7 * $regionH)) 650
  At 18900
}
finally {
  if ($rec -ne $null -and -not $rec.HasExited) {
    $rec.StandardInput.Write('q')
    $rec.StandardInput.Close()
    if (-not $rec.WaitForExit(20000)) { $rec.Kill() }
  }
  if ($app -ne $null) { Get-Process -Name 'SessionBoard-demo' -ErrorAction SilentlyContinue | Stop-Process -Force }
  if ($backdrop -ne $null -and -not $backdrop.HasExited) { $backdrop.Kill() }
  [DemoInput]::SetCursorPos($home0.X, $home0.Y) | Out-Null
  [DemoInput]::timeEndPeriod(1) | Out-Null
}

# 调色板按整段视频统计，只重画变了的矩形区域，GIF 小一些。
$filter = "fps=$Fps,scale=${Width}:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=256:stats_mode=diff[p];[b][p]paletteuse=dither=sierra2_4a:diff_mode=rectangle"
& $ffmpeg -y -loglevel error -i $video -vf $filter -loop 0 $Out
if ($LASTEXITCODE -ne 0) { throw '转 GIF 失败' }
Write-Output (Resolve-Path $Out).Path
