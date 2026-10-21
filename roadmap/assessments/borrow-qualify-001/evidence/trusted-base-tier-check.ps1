# What this file is: the T5.4 review-tier check of the trusted-base inventory (BORROW-QUALIFY-001).
# What it does: extracts the one script-scope Get-ReviewTier from tools/harness-state.ps1 by AST,
# defines it alone in a fresh runspace, and prints the tier of each trusted path the inventory
# (compiler/trusted-base.md) names, one tab-separated line per path.
# Why and how: the inventory must be reviewed against the harness's C paths; running the real
# function, not a copy of its regexes, keeps the check exact when the floor changes.
# Usage (from the worktree root): pwsh -NoProfile -File roadmap/assessments/borrow-qualify-001/evidence/trusted-base-tier-check.ps1
$ErrorActionPreference = 'Stop'
$root = (git rev-parse --show-toplevel).Trim()
$source = Get-Content -Raw -LiteralPath (Join-Path $root 'tools/harness-state.ps1')
$ast = [Management.Automation.Language.Parser]::ParseInput($source, [ref] $null, [ref] $null)
$definitions = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq 'Get-ReviewTier' -and $n.Parent -eq $ast.EndBlock }, $true))
if ($definitions.Count -ne 1) { throw "expected one script-scope Get-ReviewTier, found $($definitions.Count)" }
$paths = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'trusted-base-paths.txt') | Where-Object { $_ -and -not $_.StartsWith('#') }
$ps = [PowerShell]::Create()
$script = "param([string[]] `$p, [string] `$r)`n" + $definitions[0].Extent.Text + "`n" + 'foreach ($x in $p) { if (-not (Test-Path -LiteralPath (Join-Path $r $x))) { throw "missing path: $x" }; "$(Get-ReviewTier @($x))`t$x" }'
[void]$ps.AddScript($script).AddArgument([string[]]$paths).AddArgument($root)
$out = $ps.Invoke()
if ($ps.HadErrors) { throw ($ps.Streams.Error | Out-String) }
$out
