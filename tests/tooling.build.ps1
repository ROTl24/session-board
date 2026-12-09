$ErrorActionPreference = 'Stop'
$script = Join-Path (Split-Path $PSScriptRoot) 'tools\build-window.ps1'
$tokens = $null; $errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($script, [ref]$tokens, [ref]$errors)
if ($errors.Count -ne 0) { throw '构建脚本有语法错误' }
$assignment = $ast.Find({
  param($node)
  $node -is [Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -match '\$target$'
}, $true)
if ($null -eq $assignment) { throw '找不到构建目标参数赋值' }
$setTarget = [scriptblock]::Create($assignment.Extent.Text)

# 执行真实脚本里的参数赋值，并经过同样的 splat；单元素分支不能拆成字符。
foreach ($case in @(
  @{ EntryPoint = ''; Expected = @('/target:winexe'); Name = 'product' },
  @{ EntryPoint = 'SessionBoard.ExampleTests'; Expected = @('/target:exe', '/main:SessionBoard.ExampleTests'); Name = 'harness' }
)) {
  $actual = @(& {
    param($EntryPoint, $SetTarget)
    . $SetTarget
    & { $args } @target
  } $case.EntryPoint $setTarget)
  if (($actual -join '|') -ne ($case.Expected -join '|')) {
    throw "$($case.Name) 编译参数被错误展开：$($actual -join ', ')"
  }
  Write-Output "PASS $($case.Name) compiler argument boundaries"
}
exit 0
