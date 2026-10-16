param([Parameter(Mandatory)][string] $Root, [Parameter(Mandatory)][string[]] $Trx, [Parameter(Mandatory)][string] $Assembly, [Parameter(Mandatory)][string] $Filter, [Parameter(Mandatory)][string] $Output)
$ErrorActionPreference = 'Stop'
$script:RepositoryRoot = $Root
. (Join-Path $Root 'tools/harness-state.ps1')
$taskEvidence = Read-TestRunEvidence $Trx $Filter $Assembly
[IO.File]::WriteAllText($Output,($taskEvidence | ConvertTo-Json -Depth 20),[Text.UTF8Encoding]::new($false))
[ordered]@{executed=$taskEvidence.executed;passed=$taskEvidence.passed;failed=$taskEvidence.failed;skipped=$taskEvidence.skipped} | ConvertTo-Json -Compress
