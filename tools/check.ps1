param([string]$ClaudeExe = 'claude')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$run = Join-Path $repo ('artifacts\check\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
$total = [Diagnostics.Stopwatch]::StartNew()
$results = [Collections.Generic.List[string]]::new()
$current = '环境'
$log = Join-Path $run 'environment.log'

function Invoke-CheckStep([string]$Name, [scriptblock]$Action) {
  # Windows PowerShell 5.1 在 Stop 下会把外部程序写到 stderr 的普通输出当成异常；这里只看退出码。
  # 被调用的脚本各自设了 Stop，里面的 throw 照样会中断。
  $ErrorActionPreference = 'Continue'
  $script:current = $Name
  $script:log = Join-Path $run ($Name + '.log')
  $watch = [Diagnostics.Stopwatch]::StartNew()
  $global:LASTEXITCODE = 0
  & $Action *> $script:log
  if ($LASTEXITCODE -ne 0) { throw "$Name 退出码 $LASTEXITCODE" }
  $line = 'PASS {0} ({1:N2}s)' -f $Name, $watch.Elapsed.TotalSeconds
  $results.Add($line)
  Write-Host $line
}

Push-Location $repo
# 引擎、Node.js 和测试程序都输出 UTF-8；5.1 默认按系统代码页解码，日志里的中文会乱码。
$consoleEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [Text.Encoding]::UTF8
try {
  $claude = (Get-Command $ClaudeExe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
  $node = (Get-Command node -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
  $claudeVersion = (& $claude --version | Out-String).Trim()
  if ($LASTEXITCODE -ne 0) { throw '无法读取 Claude 版本' }
  $nodeVersion = (& $node --version | Out-String).Trim()
  if ($LASTEXITCODE -ne 0) { throw '无法读取 Node.js 版本' }
  $environment = @(
    "Claude: $claudeVersion ($claude)",
    "Node.js: $nodeVersion ($node)",
    "PowerShell: $($PSVersionTable.PSVersion)",
    "csc: $((Get-Item 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe').VersionInfo.FileVersion)",
    "Output: $run"
  )
  $environment | Set-Content -LiteralPath $log -Encoding utf8
  $environment | ForEach-Object { Write-Host $_ }

  Invoke-CheckStep 'tooling-data' { & $node (Join-Path $repo 'tests\tooling.data.js') (Join-Path $run 'tooling-data') }
  Invoke-CheckStep 'tooling-scripts' { & (Join-Path $repo 'tests\tooling.ps1') -OutDir (Join-Path $run 'tooling-scripts') }
  Invoke-CheckStep 'plugin-validate' { & $claude plugin validate . }
  Invoke-CheckStep 'plugin-tests' { & $claude plugin test . }
  Invoke-CheckStep 'window-build' { & (Join-Path $PSScriptRoot 'build-window.ps1') -Out (Join-Path $run 'SessionBoard.exe') }

  foreach ($test in @('BoardStoreTests', 'ToolTests', 'UsageMeterTests', 'CardTests', 'SmashTests', 'WindowInteractionTests')) {
    $current = "$test-build"
    $log = Join-Path $run ($current + '.log')
    $source = Join-Path $repo "tests\$test.cs"
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "缺少必需的回归测试：$source" }
    $exe = Join-Path $run "$test.exe"
    Invoke-CheckStep "$test-build" {
      & (Join-Path $PSScriptRoot 'build-window.ps1') -Out $exe -EntryPoint "SessionBoard.$test" -ExtraSources $source
    }
    Invoke-CheckStep $test {
      switch ($test) {
        'BoardStoreTests' { & $exe (Join-Path $run "$test-data") (Join-Path $repo 'tests\ipc-contract.ts') }
        { $_ -in 'SmashTests', 'WindowInteractionTests' } { & $exe }
        default { & $exe (Join-Path $run "$test-data") }
      }
    }
  }
  $summary = @($environment) + @($results) + ('PASS all ({0:N2}s)' -f $total.Elapsed.TotalSeconds)
  $summary | Set-Content -LiteralPath (Join-Path $run 'summary.txt') -Encoding utf8
  Write-Host ('PASS all ({0:N2}s). 日志：{1}' -f $total.Elapsed.TotalSeconds, $run)
}
catch {
  $reason = $_.Exception.Message
  @($results) + "FAIL $current : $reason" | Set-Content -LiteralPath (Join-Path $run 'summary.txt') -Encoding utf8
  Write-Host "FAIL $current : $reason"
  if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 12 | ForEach-Object { Write-Host $_ } }
  Write-Host "日志：$run"
  exit 1
}
finally {
  [Console]::OutputEncoding = $consoleEncoding
  Pop-Location
}
