param(
  # 截图输出目录。
  [string]$Out = (Join-Path $PSScriptRoot '..\..\docs\images'),
  # 输出图相对设计尺寸（DIP）的倍数；界面按 2 倍渲染，再缩到这个倍数。
  [double]$Scale = 1.5
)
# 用模拟数据（data.js）把完整窗口和浮窗的各个状态离屏渲染成 PNG，再拼成 README 用的图。
# 渲染走窗口程序自己的 --render：画的是真实界面。完整窗口背后是纯色桌面；浮窗背后是和设计稿一样的桌面
# （条纹、色块、代码编辑器、文档），每块玻璃底下垫一块模糊过的桌面，模拟系统的背景模糊。需要 Node.js 22.13 以上。
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$work = New-DemoWork
$raw = Join-Path $work 'raw'
$exe = Join-Path $work 'SessionBoard-demo.exe'
$data = Join-Path $PSScriptRoot 'data.js'
New-Item -ItemType Directory -Force $raw, $Out | Out-Null

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class DemoPlate
{
    const double RenderScale = 2;

    /// <summary>
    /// 把几张渲染图各裁一块、圆角加细边，摆到透明画布上。尺寸和位置都按 DIP 给：
    /// crops 每块四个数 x、y、宽、高；spots 每块两个数 x、y。
    /// </summary>
    public static void Save(string path, double width, double height, string[] files, double[] crops, double[] spots,
        double scale, double radius, bool dark)
    {
        using (Bitmap canvas = new Bitmap(Px(width, scale), Px(height, scale), PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(canvas))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.Transparent);
            Color rim = dark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(22, 0, 0, 0);
            for (int i = 0; i < files.Length; i++)
            {
                RectangleF to = new RectangleF((float)(spots[2 * i] * scale), (float)(spots[2 * i + 1] * scale),
                    (float)(crops[4 * i + 2] * scale), (float)(crops[4 * i + 3] * scale));
                using (Bitmap src = new Bitmap(files[i]))
                using (Bitmap part = new Bitmap(Px(crops[4 * i + 2], scale), Px(crops[4 * i + 3], scale), PixelFormat.Format32bppArgb))
                {
                    using (Graphics pg = Graphics.FromImage(part))
                    {
                        pg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        pg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        RectangleF from = new RectangleF((float)(crops[4 * i] * RenderScale), (float)(crops[4 * i + 1] * RenderScale),
                            (float)(crops[4 * i + 2] * RenderScale), (float)(crops[4 * i + 3] * RenderScale));
                        pg.DrawImage(src, new RectangleF(0, 0, part.Width, part.Height), from, GraphicsUnit.Pixel);
                    }
                    // 用贴图画刷填圆角矩形：裁剪区域没有抗锯齿，填充有。
                    using (GraphicsPath shape = Rounded(to, (float)(radius * scale)))
                    using (TextureBrush brush = new TextureBrush(part, WrapMode.Clamp))
                    {
                        brush.TranslateTransform(to.X, to.Y);
                        g.FillPath(brush, shape);
                    }
                    float half = (float)(scale / 2);
                    RectangleF edge = RectangleF.Inflate(to, -half, -half);
                    using (GraphicsPath line = Rounded(edge, (float)(radius * scale) - half))
                    using (Pen pen = new Pen(rim, (float)scale))
                    {
                        g.DrawPath(pen, line);
                    }
                }
            }
            canvas.Save(path, ImageFormat.Png);
        }
    }

    static int Px(double dip, double scale)
    {
        return (int)Math.Round(dip * scale);
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = radius * 2;
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
'@

# 每次渲染：名字、场景、窗口程序的参数。浮窗的 --height 是场景（屏幕）的高度，按内容留够。
$renders = @(
  @{ Name = 'full';     Scenario = 'main';    Args = '--mode', 'full', '--idle-open' }
  @{ Name = 'usage';    Scenario = 'main';    Args = '--mode', 'full', '--view', 'usage' }
  @{ Name = 'stickers'; Scenario = 'main';    Args = '--mode', 'full', '--view', 'stickers', '--pick', 'snail' }
  @{ Name = 'stale';    Scenario = 'stale';   Args = '--mode', 'full', '--view', 'starred', '--idle-open' }
  @{ Name = 'empty';    Scenario = 'empty';   Args = '--mode', 'full' }
  @{ Name = 'stack';    Scenario = 'main';    Args = '--mode', 'island', '--island', 'open', '--height', '150' }
  @{ Name = 'alert';    Scenario = 'main';    Args = '--mode', 'island', '--island', 'alert', '--height', '150' }
  @{ Name = 'spread';   Scenario = 'main';    Args = '--mode', 'island', '--island', 'spread', '--height', '634' }
  @{ Name = 'hover';    Scenario = 'main';    Args = '--mode', 'island', '--island', 'hover', '--height', '380' }
  @{ Name = 'card';     Scenario = 'main';    Args = '--mode', 'island', '--island', 'card-poop', '--height', '420' }
  @{ Name = 'stuck';    Scenario = 'sticker'; Args = '--mode', 'island', '--island', 'spread', '--height', '634' }
  @{ Name = 'tb-main';  Scenario = 'main';    Args = '--mode', 'island', '--island', 'toolbar', '--height', '72' }
  @{ Name = 'tb-run';   Scenario = 'running'; Args = '--mode', 'island', '--island', 'toolbar', '--height', '72' }
  @{ Name = 'tb-calm';  Scenario = 'calm';    Args = '--mode', 'island', '--island', 'toolbar', '--height', '72' }
  @{ Name = 'dock-top'; Scenario = 'main';    Args = '--mode', 'island', '--island', 'docked', '--height', '128' }
  @{ Name = 'dock-pop'; Scenario = 'main';    Args = '--mode', 'island', '--island', 'docked-open', '--height', '128' }
  @{ Name = 'dock-l';   Scenario = 'main';    Args = '--mode', 'island', '--island', 'docked-left', '--height', '128' }
  @{ Name = 'dock-r';   Scenario = 'main';    Args = '--mode', 'island', '--island', 'docked-right', '--height', '128' }
  @{ Name = 'g-clear';  Scenario = 'main';    Args = '--mode', 'island', '--island', 'alert', '--height', '150', '--glass', 'clear' }
  @{ Name = 'g-frost';  Scenario = 'main';    Args = '--mode', 'island', '--island', 'alert', '--height', '150', '--glass', 'frosted' }
  @{ Name = 'b-codex';  Scenario = 'main';    Args = '--mode', 'full', '--brand', 'codex' }
  @{ Name = 'b-anti';   Scenario = 'main';    Args = '--mode', 'full', '--brand', 'antigravity' }
  @{ Name = 'b-open';   Scenario = 'main';    Args = '--mode', 'full', '--brand', 'opencode' }
  @{ Name = 'b-t3';     Scenario = 'main';    Args = '--mode', 'full', '--brand', 't3' }
)

# 拼图：输出名、画布大小（DIP），每块是 渲染名、裁剪 x y 宽 高、摆放 x y。
$gap = 16
$col = 460 + $gap
$boards = @(
  @{ Name = 'full';           Size = 460, 800;              Parts = @(, @('full', 0, 0, 460, 800, 0, 0)) }
  @{ Name = 'full-usage';     Size = 460, 800;              Parts = @(, @('usage', 0, 0, 460, 800, 0, 0)) }
  @{ Name = 'full-stickers';  Size = 460, 800;              Parts = @(, @('stickers', 0, 0, 460, 800, 0, 0)) }
  @{ Name = 'full-states';    Size = (460 + $col), 800;     Parts = @(@('stale', 0, 0, 460, 800, 0, 0), @('empty', 0, 0, 460, 800, $col, 0)) }
  @{ Name = 'island-stack';   Size = 460, 150;              Parts = @(, @('stack', 0, 0, 460, 150, 0, 0)) }
  @{ Name = 'island-alert';   Size = 460, 150;              Parts = @(, @('alert', 0, 0, 460, 150, 0, 0)) }
  @{ Name = 'island-spread';  Size = 460, 380;              Parts = @(, @('spread', 0, 0, 460, 380, 0, 0)) }
  @{ Name = 'island-hover';   Size = 460, 380;              Parts = @(, @('hover', 0, 0, 460, 380, 0, 0)) }
  @{ Name = 'island-card';    Size = 460, 800;              Parts = @(
      @('card', 0, 0, 460, 420, 0, 0), @('stuck', 0, 0, 460, (800 - 420 - $gap), 0, (420 + $gap))) }
  @{ Name = 'island-toolbar'; Size = (330 * 3 + $gap * 2), 72; Parts = @(
      @('tb-main', 65, 0, 330, 72, 0, 0), @('tb-run', 65, 0, 330, 72, (330 + $gap), 0), @('tb-calm', 65, 0, 330, 72, (660 + $gap * 2), 0)) }
  @{ Name = 'island-dock';    Size = (460 + $col), (128 * 2 + $gap); Parts = @(
      @('dock-top', 0, 0, 460, 128, 0, 0), @('dock-pop', 0, 0, 460, 128, $col, 0),
      @('dock-l', 0, 0, 460, 128, 0, (128 + $gap)), @('dock-r', 0, 0, 460, 128, $col, (128 + $gap))) }
  @{ Name = 'island-glass';   Size = (340 * 3 + $gap * 2), 150; Parts = @(
      @('g-clear', 60, 0, 340, 150, 0, 0), @('alert', 60, 0, 340, 150, (340 + $gap), 0), @('g-frost', 60, 0, 340, 150, (680 + $gap * 2), 0)) }
  @{ Name = 'full-brand';     Size = (196 * 5 + $gap * 4), 104; Parts = @(
      @('full', 40, 50, 196, 104, 0, 0), @('b-codex', 40, 50, 196, 104, (196 + $gap), 0), @('b-anti', 40, 50, 196, 104, ((196 + $gap) * 2), 0),
      @('b-open', 40, 50, 196, 104, ((196 + $gap) * 3), 0), @('b-t3', 40, 50, 196, 104, ((196 + $gap) * 4), 0)) }
  @{ Name = 'hero';           Size = (460 + $col), 800;     Parts = @(
      @('full', 0, 0, 460, 800, 0, 0), @('alert', 0, 0, 460, 150, $col, 0), @('spread', 0, 0, 460, (800 - 150 - $gap), $col, (150 + $gap))) }
)

foreach ($theme in 'light', 'dark') {
  foreach ($r in $renders) {
    $dir = Join-Path $work "data-$($r.Scenario)"
    # 每次渲染前重写数据，相对时间都从这一刻算。
    node $data $dir $r.Scenario
    if ($LASTEXITCODE -ne 0) { throw "写模拟数据失败：$($r.Scenario)" }
    $png = Join-Path $raw "$($r.Name)-$theme.png"
    $common = '--render', "`"$png`"", '--data', "`"$dir`"", '--projects', "`"$dir\projects`"", '--home', "`"$dir\home`"", '--theme', $theme
    $p = Start-Process $exe -ArgumentList ($common + $r.Args) -Wait -PassThru -NoNewWindow
    if ($p.ExitCode -ne 0) { throw "渲染失败：$($r.Name) $theme" }
  }
  foreach ($b in $boards) {
    $files = @(); $crops = @(); $spots = @()
    foreach ($part in $b.Parts) {
      $files += Join-Path $raw "$($part[0])-$theme.png"
      $crops += [double[]]$part[1..4]
      $spots += [double[]]$part[5..6]
    }
    $png = Join-Path $Out "$($b.Name)-$theme.png"
    [DemoPlate]::Save($png, $b.Size[0], $b.Size[1], $files, $crops, $spots, $Scale, 12, $theme -eq 'dark')
    Write-Output $png
  }
}
