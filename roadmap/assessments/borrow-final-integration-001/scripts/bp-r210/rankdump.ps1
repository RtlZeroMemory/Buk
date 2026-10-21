param([string]$Out, [switch]$NoRank)
$ErrorActionPreference = 'Continue'
$env:DOTNET_PROCESSOR_COUNT = '2'; $env:MSBUILDDISABLENODEREUSE = '1'
New-Item -ItemType Directory -Force $Out | Out-Null
$o = (Resolve-Path $Out).Path
pwsh ./tools/buk.ps1 build *> "$o/build.log"; "BUILD exit $LASTEXITCODE"
pwsh ./tools/buk.ps1 grants *> "$o/grants.log"; "GRANTS exit $LASTEXITCODE"
if (-not $NoRank) { $env:BUK_RANK_DUMP = "$o/rows" }
$env:BUK_DENSE_DUMP = "$o/dense1"
pwsh ./tools/buk.ps1 test -Filter 'Category=RankDump' *> "$o/test1.log"; "TEST1 exit $LASTEXITCODE"
Remove-Item Env:BUK_RANK_DUMP -ErrorAction SilentlyContinue
$env:BUK_DENSE_DUMP = "$o/dense2"
pwsh ./tools/buk.ps1 test -Filter 'Category=RankDump' *> "$o/test2.log"; "TEST2 exit $LASTEXITCODE"
Remove-Item Env:BUK_DENSE_DUMP
