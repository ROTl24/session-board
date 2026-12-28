param(
  # 不给时按插件的算法算出构建号，输出到插件数据目录，文件名和插件以后找的一致。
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
$data = Join-Path $env:USERPROFILE '.claude\plugins\data\session-board-session-board'
if (-not $Out) {
  $id = node (Join-Path $PSScriptRoot 'build-id.js') $Src
  if ($LASTEXITCODE -ne 0) { throw '算不出构建号（要装 Node.js）' }
  $Out = Join-Path $data "window\SessionBoard-$id.exe"
}
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$winmd = 'C:\Windows\System32\WinMetadata'
$files = 'App.cs','Board.cs','Storage.cs','Tools.cs','Usage.cs','History.cs','Quota.cs','Tach.cs','Theme.cs','Native.cs','Ui.cs','Glass.cs','Composition.cs','MainWindow.cs','UsagePage.cs','IslandWindow.cs','Cards.cs','CardArt.cs','CardStage.cs','CardFace.cs','Pixels.cs','Bits.cs','Smash.cs','SmashPaint.cs','Sound.cs','StickerPage.cs' | ForEach-Object { Join-Path $Src $_ }
$files += $ExtraSources
# 嵌进 exe 的图和字体，程序里按文件名取。
$resources = 'stickers.png','cards.png','smash.png','names.ttf' | ForEach-Object { "/resource:$(Join-Path $Src $_),$_" }
[string[]]$target = if ($EntryPoint) { @('/target:exe', "/main:$EntryPoint") } else { @('/target:winexe') }
& "$fw\csc.exe" /nologo @target /optimize+ /utf8output /codepage:65001 "/out:$Out" "/win32manifest:$(Join-Path $Src 'app.manifest')" "/win32icon:$(Join-Path $Src 'app.ico')" `
  "/r:$fw\WPF\PresentationFramework.dll" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\WindowsBase.dll" `
  "/r:$fw\System.Xaml.dll" `
  "/r:$fw\System.Runtime.dll" "/r:$fw\System.Runtime.WindowsRuntime.dll" "/r:$fw\System.Numerics.Vectors.dll" `
  "/r:$winmd\Windows.Foundation.winmd" "/r:$winmd\Windows.UI.winmd" `
  /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Numerics.dll @resources @files
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Output $Out
if ($Launch) { Start-Process $Out -ArgumentList '--launch', '--data', "`"$data`"" }
