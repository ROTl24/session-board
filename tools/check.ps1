param(
  [string]$ClaudeExe = 'claude',
  # 仓库当前验证过的引擎版本。换引擎时显式指定，避免 PATH 漂移造成误判。
  [string]$ExpectedClaudeVersion = '2.1.337'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$run = Join-Path $repo ('artifacts\check\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
$total = [Diagnostics.Stopwatch]::StartNew()
$results = [Collections.Generic.List[string]]::new()
$current = '环境'
$log = Join-Path $run 'environment.log'

function Invoke-CheckStep([string]$Name, [scriptblock]$Action) {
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
  if ($claudeVersion -notmatch ('(?<![\d.])' + [regex]::Escape($ExpectedClaudeVersion) + '(?![\d.])')) {
    throw "Claude 版本不匹配：预期 $ExpectedClaudeVersion。请用 -ClaudeExe 指定匹配引擎；有意验证新版本时同时指定 -ExpectedClaudeVersion。"
  }

  Invoke-CheckStep 'tooling-data' { & $node (Join-Path $repo 'tests\tooling.data.js') (Join-Path $run 'tooling-data') }
  Invoke-CheckStep 'tooling-scripts' { & (Join-Path $repo 'tests\tooling.ps1') -OutDir (Join-Path $run 'tooling-scripts') }
  Invoke-CheckStep 'plugin-validate' { & $claude plugin validate . }
  Invoke-CheckStep 'plugin-tests' { & $claude plugin test . }
  Invoke-CheckStep 'window-build' { & (Join-Path $PSScriptRoot 'build-window.ps1') -Out (Join-Path $run 'SessionBoard.exe') }

  foreach ($test in @('BoardStoreTests', 'WindowInteractionTests')) {
    $current = "$test-build"
    $log = Join-Path $run ($current + '.log')
    $source = Join-Path $repo "tests\$test.cs"
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "缺少必需的回归测试：$source" }
    $exe = Join-Path $run "$test.exe"
    Invoke-CheckStep "$test-build" {
      & (Join-Path $PSScriptRoot 'build-window.ps1') -Out $exe -EntryPoint "SessionBoard.$test" -ExtraSources $source
    }
    Invoke-CheckStep $test {
      if ($test -eq 'BoardStoreTests') {
        & $exe (Join-Path $run "$test-data") (Join-Path $repo 'tests\ipc-contract.ts')
      } else {
        & $exe
      }
    }
  }
  $summary = @($environment) + @($results) + ('PASS all ({0:N2}s)' -f $total.Elapsed.TotalSeconds)
  $summary | Set-Content -LiteralPath (Join-Path $run 'summary.txt') -Encoding utf8
  Write-Host ('PASS all ({0:N2}s). 日志：{1}' -f $total.Elapsed.TotalSeconds, $run)
}
catch {
  $reason = $_.Exception.Message
  "FAIL $current : $reason" | Out-File -LiteralPath $log -Encoding utf8 -Append
  @($results) + "FAIL $current : $reason" | Set-Content -LiteralPath (Join-Path $run 'summary.txt') -Encoding utf8
  Write-Host "FAIL $current : $reason"
  if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 12 | ForEach-Object { Write-Host $_ } }
  Write-Host "日志：$run"
  exit 1
}
finally {
  Pop-Location
}
