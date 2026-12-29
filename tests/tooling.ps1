param([string]$OutDir)
$ErrorActionPreference = 'Stop'
if (-not $OutDir) { $OutDir = Join-Path ([IO.Path]::GetTempPath()) ('session-board-script-tests-' + [Guid]::NewGuid().ToString('N')) }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$repo = Split-Path $PSScriptRoot
$passed = 0
function Assert([bool]$Condition, [string]$Message) {
  if (-not $Condition) { throw $Message }
}
# 另起一个同版本的 PowerShell 跑脚本，输出写进日志，退出码留在 $LASTEXITCODE。
# 这些脚本本来就该失败；5.1 在 Stop 下会把它们写到 stderr 的报错当成本脚本的异常，所以只在这里放宽。
function Invoke-Script([string]$Log, [string[]]$Arguments) {
  $ErrorActionPreference = 'Continue'
  & $shell -NoProfile -ExecutionPolicy Bypass -File @Arguments *> $Log
}

# 在复制出的真实调用者旁放失败编译器：它留下旧产物再退出 7，不能因此启动/渲染。
$fixture = Join-Path $OutDir 'failure-fixture'
$demo = Join-Path $fixture 'demo'
New-Item -ItemType Directory -Path $demo -Force | Out-Null
$temp = Join-Path $fixture 'temp'
$legacy = Join-Path $temp 'session-board-demo'
New-Item -ItemType Directory -Path $legacy -Force | Out-Null
Set-Content -LiteralPath (Join-Path $legacy 'SessionBoard-demo.exe') -Value 'previous run executable'
foreach ($name in 'common.ps1', 'screenshots.ps1', 'record.ps1') {
  Copy-Item -LiteralPath (Join-Path $repo "tools\demo\$name") -Destination (Join-Path $demo $name)
}
@'
param([string]$Out)
Set-Content -LiteralPath $Out -Value 'old executable sentinel'
Add-Content -LiteralPath (Join-Path $PSScriptRoot 'build-paths.txt') -Value $Out
exit 7
'@ | Set-Content -LiteralPath (Join-Path $fixture 'build-window.ps1') -Encoding utf8

$shell = (Get-Process -Id $PID).Path
foreach ($name in 'screenshots', 'record') {
  $wrapper = Join-Path $fixture "$name-wrapper.ps1"
  @"
`$ErrorActionPreference = 'Stop'
`$env:TEMP = '$temp'
`$env:TMP = '$temp'
function Start-Process { Set-Content -LiteralPath '$fixture\started.txt' 'unexpected'; throw 'must not start' }
function Add-Type { Set-Content -LiteralPath '$fixture\desktop-api.txt' 'unexpected'; throw 'must not load desktop APIs' }
& '$demo\$name.ps1' -Out '$fixture\output'
"@ | Set-Content -LiteralPath $wrapper -Encoding utf8
  $failureLog = Join-Path $fixture "$name.log"
  Invoke-Script $failureLog $wrapper
  Assert ($LASTEXITCODE -ne 0) "$name 应在编译失败时返回非零"
  Assert ((Get-Content -LiteralPath $failureLog -Raw) -match '7') "$name 必须保留编译退出码"
  Assert (-not (Test-Path -LiteralPath (Join-Path $fixture 'started.txt'))) "$name 启动了旧产物"
  Assert (-not (Test-Path -LiteralPath (Join-Path $fixture 'desktop-api.txt'))) "$name 在失败后触碰了桌面 API"
  Write-Output "PASS $name failed-build blocks stale executable"
  $passed++
}
$outputs = @(Get-Content -LiteralPath (Join-Path $fixture 'build-paths.txt'))
Assert ($outputs.Count -eq 2 -and $outputs[0] -ne $outputs[1]) '每次演示必须使用唯一目录'
Assert ((Get-Content -LiteralPath (Join-Path $legacy 'SessionBoard-demo.exe') -Raw).Trim() -eq 'previous run executable') '不得触碰之前运行的产物'
foreach ($output in $outputs) {
  Assert ((Get-Content -LiteralPath $output -Raw).Trim() -eq 'old executable sentinel') '失败夹具中的旧产物未按预期保留'
}
Write-Output 'PASS independent demo directories'
$passed++

# 真正调用 check 入口的失败分支：假的引擎报得出版本，但 validate 返回 7。
# 检查必须在这里停下，不得继续跑 test/build，更不得输出 PASS all。
$checkTools = Join-Path $fixture 'tools'
$checkTests = Join-Path $fixture 'tests'
New-Item -ItemType Directory -Path $checkTools, $checkTests -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'tools\check.ps1') -Destination (Join-Path $checkTools 'check.ps1')
Set-Content -LiteralPath (Join-Path $checkTests 'tooling.data.js') -Value "console.log('fixture data passed')" -Encoding utf8
Set-Content -LiteralPath (Join-Path $checkTests 'tooling.ps1') -Value 'exit 0' -Encoding utf8
"Set-Content -LiteralPath '$fixture\check-build-called.txt' 'unexpected'" | Set-Content -LiteralPath (Join-Path $checkTools 'build-window.ps1') -Encoding utf8
@"
@echo off
if "%~1"=="--version" (
  echo 0.0.0
  exit /b 0
)
echo %*>>"$fixture\engine-calls.txt"
exit /b 7
"@ | Set-Content -LiteralPath (Join-Path $fixture 'claude-fixture.cmd') -Encoding ascii
$checkLog = Join-Path $fixture 'check-failure.log'
Invoke-Script $checkLog (Join-Path $checkTools 'check.ps1'), '-ClaudeExe', (Join-Path $fixture 'claude-fixture.cmd')
Assert ($LASTEXITCODE -ne 0) 'check 吞掉了 validate 的失败退出码'
Assert ((Get-Content -LiteralPath (Join-Path $fixture 'engine-calls.txt') -Raw).Trim() -eq 'plugin validate .') 'validate 失败后还执行了其他引擎命令'
Assert ((Get-Content -LiteralPath $checkLog -Raw) -notmatch 'PASS all') '失败的检查报告了全通过'
Assert (-not (Test-Path -LiteralPath (Join-Path $fixture 'check-build-called.txt'))) '失败的检查继续执行了构建'
Write-Output 'PASS check propagates failure'
$passed++

# 单独安装：程序和快捷方式都放进临时目录，不碰用户的开始菜单，也不打开窗口。
# 目录名里同时有中文和泰文，哪种系统默认编码都存不全；源文件在带逗号的目录里。
$installed = Join-Path $OutDir '安 装 กข'
$source = Join-Path $OutDir '源,码'
New-Item -ItemType Directory -Path (Join-Path $source 'tools') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'window') -Destination $source -Recurse
foreach ($name in 'install.ps1', 'build-window.ps1') { Copy-Item -LiteralPath (Join-Path $repo "tools\$name") -Destination (Join-Path $source 'tools') }
$program = Join-Path $installed '程序'
$shortcuts = Join-Path $installed '菜单'
$exe = Join-Path $program 'SessionBoard.exe'
New-Item -ItemType Directory -Path $shortcuts -Force | Out-Null
$installLog = Join-Path $installed 'install.log'
$install = (Join-Path $source 'tools\install.ps1'), '-Program', $program, '-Shortcuts', $shortcuts, '-NoLaunch'
# 真的用户名里有这些字时，临时目录的路径里也有。
$temps = $env:TEMP, $env:TMP
$env:TEMP = $env:TMP = $installed
Invoke-Script $installLog $install
$env:TEMP, $env:TMP = $temps
Assert ($LASTEXITCODE -eq 0) "安装失败：$(Get-Content -LiteralPath $installLog -Raw)"
$link = (New-Object -ComObject Shell.Application).NameSpace($shortcuts).ParseName('会话看板.lnk').GetLink
Assert ($link.Path -eq $exe -and $link.Arguments -eq '--launch' -and $link.WorkingDirectory -eq $program) "快捷方式不对：$($link.Path) $($link.Arguments) $($link.WorkingDirectory)"
Assert (((Get-ChildItem -LiteralPath $program, $shortcuts).Name -join ' ') -eq 'SessionBoard.exe 会话看板.lnk') '装完只该留下程序和快捷方式'
Write-Output 'PASS standalone install'
$passed++

# 更新时旧的常常正开着，也可能连着双击了两次。旧的按程序的方式映射进内存，和运行中的一样：能改名，删不掉；两个一起装。
Add-Type -Namespace SessionBoardTests -Name Image -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern System.IntPtr LoadLibraryEx(string file, System.IntPtr reserved, uint flags);
[System.Runtime.InteropServices.DllImport("kernel32")]
public static extern bool FreeLibrary(System.IntPtr module);
'@
Set-Content -LiteralPath (Join-Path $program 'old-1.exe') -Value '更早留下的'
$before = (Get-Item -LiteralPath $exe).LastWriteTimeUtc
$image = [SessionBoardTests.Image]::LoadLibraryEx($exe, [IntPtr]::Zero, 0x20)
Assert ($image -ne [IntPtr]::Zero) '没能映射旧的程序'
$start = New-Object Diagnostics.ProcessStartInfo $shell, "-NoProfile -ExecutionPolicy Bypass -File `"$($install[0])`" -Program `"$program`" -Shortcuts `"$shortcuts`" -NoLaunch"
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
try {
  $both = 1..2 | ForEach-Object { [Diagnostics.Process]::Start($start) }
  $both | ForEach-Object { $_.WaitForExit() }
}
finally { [void][SessionBoardTests.Image]::FreeLibrary($image) }
Assert (($both.ExitCode -join ' ') -eq '0 0') "旧的开着、两个一起更新时失败：$($both | ForEach-Object { $_.StandardOutput.ReadToEnd() })"
Assert ((Get-Item -LiteralPath $exe).LastWriteTimeUtc -gt $before) '没有换成新编译的'
$left = @(Get-ChildItem -LiteralPath $program | Where-Object Name -ne 'SessionBoard.exe')
Assert ($left.Count -eq 1 -and $left[0].LastWriteTimeUtc -eq $before) "只该留下还开着的那个旧程序：$($left.Name)"
Write-Output 'PASS update while the old program is in use'
$passed++

# 编译失败：原来装好的照旧，退出码非零，install.cmd 才会停下来让人看到原因。
Copy-Item -LiteralPath (Join-Path $repo 'tools\install.ps1') -Destination (Join-Path $fixture 'install.ps1')
$before = (Get-Item -LiteralPath $exe).LastWriteTimeUtc
Invoke-Script $installLog (Join-Path $fixture 'install.ps1'), '-Program', $program, '-Shortcuts', (Join-Path $installed '没有'), '-NoLaunch'
Assert ($LASTEXITCODE -eq 1) '编译失败时安装应返回 1'
Assert ((Get-Item -LiteralPath $exe).LastWriteTimeUtc -eq $before) '编译失败却动了原来的程序'
Write-Output 'PASS failed install keeps the old one'
$passed++

# 双击的 install.cmd：在 ZIP 里直接双击时旁边没有别的文件，要说清楚；脚本失败时停下来，不能一闪而过。
$entry = Join-Path $OutDir 'install-cmd'
New-Item -ItemType Directory -Path (Join-Path $entry '完 整\tools') -Force | Out-Null
foreach ($dir in $entry, (Join-Path $entry '完 整')) { Copy-Item -LiteralPath (Join-Path $repo 'install.cmd') -Destination $dir }
'exit [int]$env:SESSION_BOARD_EXIT' | Set-Content -LiteralPath (Join-Path $entry '完 整\tools\install.ps1') -Encoding utf8
$output = '' | & $env:ComSpec /d /c "`"$entry\install.cmd`""
Assert ($LASTEXITCODE -eq 1 -and ($output -join '') -match 'ZIP') '没解压就双击时要说先解压'
foreach ($code in 0, 3) {
  $env:SESSION_BOARD_EXIT = $code
  $output = '' | & $env:ComSpec /d /c "`"$entry\完 整\install.cmd`""
  Assert ($LASTEXITCODE -eq [Math]::Min($code, 1) -and [bool]($output -join '') -eq ($code -ne 0)) "install.cmd 没有照 $code 处理"
}
Write-Output 'PASS install.cmd'
$passed++

# 同名进程中只停止函数收到的那个进程对象；两个进程都是测试自己创建的隐藏休眠进程。
. (Join-Path $repo 'tools\demo\common.ps1')
$owned = $null; $other = $null
try {
  $owned = Start-Process $shell -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 60' -WindowStyle Hidden -PassThru
  $other = Start-Process $shell -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 60' -WindowStyle Hidden -PassThru
  Stop-DemoProcess $owned
  Assert ($owned.HasExited) '本次拥有的进程未结束'
  Assert (-not $other.HasExited) '误结束了另一个同名进程'
  Write-Output 'PASS process ownership'
  $passed++
}
finally {
  Stop-DemoProcess $owned
  Stop-DemoProcess $other
}

foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo 'tools'), (Join-Path $repo 'tests') -Filter '*.ps1' -Recurse) {
  $tokens = $null; $errors = $null
  [Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors) | Out-Null
  Assert ($errors.Count -eq 0) "PowerShell 语法错误：$($file.FullName)"
  # 没有 BOM 时 5.1 按系统代码页读中文，脚本直接报语法错误；PowerShell 7 看不出来，所以单独查。
  $bytes = [IO.File]::ReadAllBytes($file.FullName)
  $bom = $bytes.Count -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
  Assert ($bom -or -not ($bytes -gt 127)) "含中文的脚本必须存成带 BOM 的 UTF-8：$($file.FullName)"
}
Write-Output 'PASS PowerShell syntax and encoding'
$passed++
& (Join-Path $PSScriptRoot 'tooling.build.ps1')
if ($LASTEXITCODE -ne 0) { throw '构建参数回归失败' }
$passed += 2
Write-Output "$passed passed"
exit 0
