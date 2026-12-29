param(
  # 不给时按插件的算法算出构建号，输出到窗口的数据目录，文件名和插件以后找的一致。
  [string]$Out,
  [string]$Src = (Join-Path $PSScriptRoot '..\window'),
  # 编译完后启动它（--launch：让已在运行的旧窗口退出）。
  [switch]$Launch,
  # 回归测试与产品使用同一套源文件和引用；平时不传这两个参数。
  [string]$EntryPoint,
  [string[]]$ExtraSources = @()
)
# 用和插件 cscArgs 一致的参数编译窗口程序。
$ErrorActionPreference = 'Stop'
if (($EntryPoint -or $ExtraSources.Count -gt 0) -and (-not $Out -or $Launch)) {
  throw '回归构建必须明确指定 -Out，且不能使用 -Launch'
}
$Src = (Resolve-Path $Src).Path
# 数据目录的规则和窗口一样（App.cs 的 Options.Parse）：单独安装的有就用它，没有再看插件的。
$data = Join-Path $env:USERPROFILE '.session-board'
$claude = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { Join-Path $env:USERPROFILE '.claude' }
$plugin = Join-Path $claude 'plugins\data\session-board-session-board'
if (-not (Test-Path -LiteralPath $data) -and (Test-Path -LiteralPath $plugin)) { $data = $plugin }
if (-not $Out) {
  $id = node (Join-Path $PSScriptRoot 'build-id.js') $Src
  if ($LASTEXITCODE -ne 0) { throw '算不出构建号（要装 Node.js）' }
  $Out = Join-Path $data "window\SessionBoard-$id.exe"
}
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
# 和插件的 findCsc 一样先找 64 位的，32 位系统上只有另一个。
$fw = 'Framework64', 'Framework' | ForEach-Object { Join-Path $env:WINDIR "Microsoft.NET\$_\v4.0.30319" } |
  Where-Object { Test-Path -LiteralPath (Join-Path $_ 'csc.exe') } | Select-Object -First 1
if (-not $fw) { throw '找不到 Windows 自带的 .NET Framework 4 编译器（csc.exe）' }
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
# 编译时站在源文件的目录里，只写文件名：嵌资源的参数拿逗号分隔，路径里有逗号就会读错。别的路径先写成完整的。
$Out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)
$files = 'App.cs','Board.cs','Storage.cs','Tools.cs','Usage.cs','History.cs','Quota.cs','Tach.cs','Theme.cs','Native.cs','Ui.cs','Glass.cs','Composition.cs','MainWindow.cs','UsagePage.cs','IslandWindow.cs','Cards.cs','CardArt.cs','CardStage.cs','CardFace.cs','Pixels.cs','Bits.cs','Smash.cs','SmashPaint.cs','Sound.cs','StickerPage.cs'
$files += @($ExtraSources | ForEach-Object { (Resolve-Path -LiteralPath $_).ProviderPath })
# 嵌进 exe 的图和字体，程序里按文件名取。
$resources = 'stickers.png','cards.png','smash.png','names.ttf' | ForEach-Object { "/resource:$_" }
[string[]]$target = if ($EntryPoint) { @('/target:exe', "/main:$EntryPoint") } else { @('/target:winexe') }
Push-Location -LiteralPath $Src
& "$fw\csc.exe" /nologo @target /optimize+ /utf8output /codepage:65001 "/out:$Out" /win32manifest:app.manifest /win32icon:app.ico `
  "/r:$fw\WPF\PresentationFramework.dll" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\WindowsBase.dll" `
  "/r:$fw\System.Xaml.dll" `
  "/r:$fw\System.Runtime.dll" "/r:$fw\System.Runtime.WindowsRuntime.dll" "/r:$fw\System.Numerics.Vectors.dll" `
  "/r:$winmd\Windows.Foundation.winmd" "/r:$winmd\Windows.UI.winmd" `
  /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Numerics.dll @resources @files
Pop-Location
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Output $Out
if ($Launch) { Start-Process $Out -ArgumentList '--launch', '--data', "`"$data`"" }
