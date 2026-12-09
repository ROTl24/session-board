# 截图和录屏共用的副作用边界：每次独立构建，只有本次构建成功才能使用产物。
function New-DemoWork {
  $work = Join-Path ([IO.Path]::GetTempPath()) ('session-board-demo-' + [Guid]::NewGuid().ToString('N'))
  New-Item -ItemType Directory -Path $work | Out-Null
  $exe = Join-Path $work 'SessionBoard-demo.exe'
  $log = Join-Path $work 'build.log'
  & (Join-Path $PSScriptRoot '..\build-window.ps1') -Out $exe *> $log
  if ($LASTEXITCODE -ne 0) { throw "编译演示窗口失败（退出码 $LASTEXITCODE），日志：$log" }
  return $work
}

# 只接收本次 Start-Process 返回的对象，不按名称寻找或终止其他实例。
function Stop-DemoProcess([Diagnostics.Process]$Process) {
  if ($null -ne $Process -and -not $Process.HasExited) {
    $Process.Kill()
    $Process.WaitForExit()
  }
}
