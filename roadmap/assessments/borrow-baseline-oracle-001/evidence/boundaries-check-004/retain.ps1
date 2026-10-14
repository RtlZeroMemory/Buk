$ErrorActionPreference = 'Stop'
$oraclePrivate = '.buk/oracle/boundaries-check-004'
$oraclePublic = 'roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-check-004'
$oracleCheck = Get-Content -LiteralPath (Join-Path $oraclePrivate 'check.json') -Raw | ConvertFrom-Json
if (Test-Path -LiteralPath $oraclePublic) { throw 'check retention already exists; preserve every attempt separately' }
if (-not $oracleCheck.identityStable -or -not $oracleCheck.originalNativeAssetsStable -or $oracleCheck.runtimeReplayed) { throw 'check identities differ; retain nonqualifying attempt separately' }
if ((git rev-parse HEAD).Trim() -cne $oracleCheck.identityAfter.sourceCommit -or (git rev-parse 'HEAD^{tree}').Trim() -cne $oracleCheck.identityAfter.tree) { throw 'current source is not actual completed check tuple' }
New-Item -ItemType Directory -Path $oraclePublic -Force | Out-Null
foreach ($oracleName in @('check.json','check.log','identity-before.json','identity-after.json','run-check.ps1','preparation.json','retain.ps1')) {
    Copy-Item -LiteralPath (Join-Path $oraclePrivate $oracleName) -Destination (Join-Path $oraclePublic $oracleName)
}
$oracleResultLines = @(Get-Content -LiteralPath (Join-Path $oraclePrivate 'check.log') | Where-Object { $_ -like 'Results File: *' })
$oracleTrxCounts = $null
if ($oracleResultLines.Count -eq 1) {
    $oracleTrx = $oracleResultLines[0].Substring('Results File: '.Length).Trim()
    Copy-Item -LiteralPath $oracleTrx -Destination (Join-Path $oraclePublic 'architecture.trx')
    [xml]$oracleReport = Get-Content -LiteralPath $oracleTrx -Raw
    $oracleRows = @($oracleReport.SelectNodes('//*[local-name()="UnitTestResult"]'))
    $oracleTrxCounts = [ordered]@{ attempted=$oracleRows.Count; passed=@($oracleRows | Where-Object outcome -ceq 'Passed').Count; failed=@($oracleRows | Where-Object outcome -ceq 'Failed').Count; skipped=@($oracleRows | Where-Object outcome -ceq 'NotExecuted').Count }
}
$oracleAuthentic = @(Get-ChildItem -LiteralPath $oraclePublic -File | Sort-Object Name | ForEach-Object { [ordered]@{ path=$oraclePublic+'/'+$_.Name; sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() } })
[ordered]@{ phase='provisional'; status=if($oracleCheck.exitCode -eq 0){'check-passed-retained'}else{'check-failed-retained'}; command=$oracleCheck.command; sourceCommit=$oracleCheck.identityBefore.sourceCommit; tree=$oracleCheck.identityBefore.tree; identityStable=$oracleCheck.identityStable; nativeAssetsStable=$oracleCheck.originalNativeAssetsStable; checkExitCode=$oracleCheck.exitCode; architectureActualTrx=$oracleTrxCounts; actualGateEvidence='authentic check.log, no guessed lock/gate numbers'; executionInputsEquivalent=$oracleCheck.sourceInputComparisonAfter.equivalentCompilerTestStdToolsAndOtherExecutionInputs; lexicalSource=$oracleCheck.lexicalSource; lexicalTree=$oracleCheck.lexicalTree; logicalSource=$oracleCheck.logicalSource; logicalTree=$oracleCheck.logicalTree; originalPinnedPackets=$oracleCheck.pinnedOriginals; runtimeReplayed=$false; authenticFiles=$oracleAuthentic; qualification='Fresh check only at the genuinely new assessment/attribute source tuple. All compiler/test/Std/tools/config execution inputs and actual original compiler/test/driver/tool/native object/executable images remain unchanged. Lexical3/six observations remain be5 tuple; logical3/five observations remain dc67. Previous build/check/source refusals stay immutable; no runtime reanchor or synthetic6/6 current-source claim. Independent reviewer reconciliation and final INT/performance/S3 qualification remain separate.' } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $oraclePublic 'index.json') -Encoding utf8NoBOM
Get-FileHash -LiteralPath (Join-Path $oraclePublic 'index.json') -Algorithm SHA256
