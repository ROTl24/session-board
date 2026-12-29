param(
  # 程序放在哪里、快捷方式放在哪里；测试时换成临时目录。
  [string]$Program = (Join-Path $env:LOCALAPPDATA 'Programs\SessionBoard'),
  [string]$Shortcuts = [Environment]::GetFolderPath('Programs'),
  # 装好后不打开。
  [switch]$NoLaunch
)
# 不用 Claude，单独安装会话看板的窗口：用 Windows 自带的编译器编译，在开始菜单里放一个「会话看板」，再打开它。
# 平时双击仓库根目录的 install.cmd 运行，再运行一次就是更新。
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Program 'SessionBoard.exe'
$new = Join-Path $Program 'new.exe'

# 连着双击了两次时排队，前一个装完再轮到后一个。前一个没放手就结束了，系统会报一个异常，这时其实已经轮到了。
$turn = New-Object Threading.Mutex $false, 'Local\SessionBoard.install'
try { [void]$turn.WaitOne() } catch [Threading.AbandonedMutexException] { }

Write-Host '正在编译会话看板，要等几秒…'
$log = & (Join-Path $PSScriptRoot 'build-window.ps1') -Out $new
if ($LASTEXITCODE -ne 0) {
  $log | Write-Host
  Write-Host '编译没成功，原因在上面。'
  exit 1
}

# 正在运行的 exe 删不掉，但能改名：旧的挪到旁边，新的换上去，换不成时旧的还在原处。挪开的这次删不掉就留到下次。
if (Test-Path -LiteralPath $exe) { [IO.File]::Replace($new, $exe, (Join-Path $Program "old-$([Guid]::NewGuid().ToString('N')).exe")) } else { [IO.File]::Move($new, $exe) }
Get-ChildItem -LiteralPath $Program -Filter 'old-*.exe' | Remove-Item -Force -ErrorAction SilentlyContinue

# 脚本里常用的 WScript.Shell 只认系统默认编码里有的字，文件名、用户名里有别的字就建不了快捷方式。
# 资源管理器用的接口什么字都行，但只能改已经有的快捷方式，所以先放一个空的。
$name = '会话看板.lnk'
[IO.File]::WriteAllBytes((Join-Path $Shortcuts $name), [byte[]]@())
$link = (New-Object -ComObject Shell.Application).NameSpace($Shortcuts).ParseName($name).GetLink
$link.Path = $exe
$link.Arguments = '--launch'
$link.WorkingDirectory = $Program
$link.Save()

if (-not $NoLaunch) { Start-Process -FilePath $exe -ArgumentList '--launch' }
Write-Host '装好了，以后在开始菜单里打开「会话看板」。'
exit 0
