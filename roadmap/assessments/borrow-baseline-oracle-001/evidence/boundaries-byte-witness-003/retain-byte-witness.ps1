$ErrorActionPreference = 'Stop'
$oracleRoot = (Get-Location).Path
$oraclePublic = 'roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-byte-witness-003'
$oracleOriginal = 'roadmap/assessments/borrow-baseline-oracle-001/evidence/boundaries-003/index.json'
$oracleIndex = Get-Content -LiteralPath $oracleOriginal -Raw | ConvertFrom-Json
if (Test-Path -LiteralPath $oraclePublic) { throw 'byte witness already exists; never replace it' }
New-Item -ItemType Directory -Path (Join-Path $oraclePublic 'executables') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $oraclePublic 'images') -Force | Out-Null
function Save-OracleBytes([string] $Path, [string] $Expected, [string] $Destination) {
    $oracleActual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($oracleActual -cne $Expected) { throw "original recorded artifact bytes differ: $Path" }
    Copy-Item -LiteralPath $Path -Destination $Destination
    [ordered]@{ originalPath = $Path; sha256 = $Expected; portablePath = [IO.Path]::GetRelativePath($oracleRoot, (Join-Path $oracleRoot $Destination)).Replace('\', '/') }
}
$oracleExecutables = foreach ($oracleRow in $oracleIndex.observations) {
    $oracleObservation = Get-Content -LiteralPath $oracleRow.evidencePath -Raw | ConvertFrom-Json
    $oracleCompletedPath = Join-Path $oracleObservation.evidencePath 'native-link-completed.json'
    $oracleCompleted = Get-Content -LiteralPath $oracleCompletedPath -Raw | ConvertFrom-Json
    if ($oracleCompleted.State -cne 'completed' -or $oracleCompleted.ExitCode -ne 0 -or $oracleCompleted.ExecutableSha256 -cne $oracleObservation.executableSha256 -or $oracleObservation.executableSha256After -cne $oracleObservation.executableSha256 -or -not $oracleObservation.identityStable) { throw 'actual completed link and native executable identity disagree' }
    $oracleName = $oracleObservation.caseId + '-' + $oracleObservation.instrumentation
    [ordered]@{
        observation = $oracleRow.evidencePath
        observationSha256 = $oracleRow.evidenceSha256
        completedLinkPath = $oracleCompletedPath
        completedLinkSha256 = (Get-FileHash -LiteralPath $oracleCompletedPath -Algorithm SHA256).Hash.ToLowerInvariant()
        artifact = Save-OracleBytes $oracleCompleted.OutputPath $oracleObservation.executableSha256 (Join-Path $oraclePublic ('executables/' + $oracleName + '.exe'))
    }
}
$oracleImages = foreach ($oracleImage in $oracleIndex.identityBefore.runtimeImages) {
    Save-OracleBytes $oracleImage.path $oracleImage.sha256 (Join-Path $oraclePublic ('images/' + [IO.Path]::GetFileName($oracleImage.path)))
}
Copy-Item -LiteralPath '.buk/oracle/boundaries-003/retain-byte-witness.ps1' -Destination (Join-Path $oraclePublic 'retain-byte-witness.ps1')
$oracleFiles = @(Get-ChildItem -LiteralPath $oraclePublic -File -Recurse | Sort-Object FullName | ForEach-Object { [ordered]@{ path = [IO.Path]::GetRelativePath($oracleRoot, $_.FullName).Replace('\', '/'); sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() } })
[ordered]@{
    phase = 'provisional'
    status = 'authentic-boundaries-byte-witness-retained'
    noProgramExecuted = $true
    sourceCommit = $oracleIndex.sourceCommit
    tree = $oracleIndex.tree
    originalIndex = [ordered]@{ path = $oracleOriginal; sha256 = (Get-FileHash -LiteralPath $oracleOriginal -Algorithm SHA256).Hash.ToLowerInvariant() }
    executables = @($oracleExecutables)
    runtimeImages = @($oracleImages)
    authenticFiles = $oracleFiles
    qualification = 'Compiler-free copies of exact already-recorded executable and loaded runtime-image bytes. Native exits, plan/start/completion, input/object order and before/after identities remain on the boundaries-003 executed tuple. No new execution, normalization, repinning or all-scenario current tuple.'
} | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $oraclePublic 'index.json') -Encoding utf8NoBOM
Get-FileHash -LiteralPath (Join-Path $oraclePublic 'index.json') -Algorithm SHA256
