$ErrorActionPreference = 'Stop'
$oraclePrivate = '.buk/oracle/H08-window-001'
$oraclePublic = 'roadmap/assessments/borrow-baseline-oracle-001/evidence/H08-window-001'
$oracleWindow = Get-Content -LiteralPath (Join-Path $oraclePrivate 'window.json') -Raw | ConvertFrom-Json
$oracleAudit = Get-Content -LiteralPath (Join-Path $oraclePrivate 'restoration-audit.json') -Raw | ConvertFrom-Json
if (-not $oracleAudit.ordinaryRestorationEstablished -or $oracleAudit.originalWindowSha256 -cne (Get-FileHash (Join-Path $oraclePrivate 'window.json') -Algorithm SHA256).Hash.ToLowerInvariant()) { throw 'failed window retention requires exact immutable raw window and separate established ordinary-restoration audit' }
if ((Get-FileHash (Join-Path $oraclePrivate 'restoration-audit.json') -Algorithm SHA256).Hash.ToLowerInvariant() -cne '1c5d318e2e808e7946dd92a03377d97680d4b070b472f16cad2acf515f5831e7') { throw 'actual restoration audit bytes drifted' }
if (Test-Path -LiteralPath (Join-Path $oraclePublic 'index.json')) { throw 'H08 already has public retention; never replace an attempted window' }
if ((git rev-parse HEAD).Trim() -cne $oracleWindow.restoredCommit -or (git rev-parse 'HEAD^{tree}').Trim() -cne $oracleWindow.restoredTree -or @(git status --porcelain).Count) { throw 'retain H08 from its actual clean restored checkpoint before public evidence/docs change the tree' }
New-Item -ItemType Directory -Path $oraclePublic | Out-Null

# Project/fixture/stage logs and metadata are copied byte-for-byte; image bytes are deduplicated by their genuine hash.
foreach ($oracleFile in Get-ChildItem -LiteralPath $oraclePrivate -File) {
    Copy-Item -LiteralPath $oracleFile.FullName -Destination (Join-Path $oraclePublic $oracleFile.Name)
}
foreach ($oracleStage in @('control','normal')) {
    $oracleStageSource = Join-Path $oraclePrivate ('artifacts/' + $oracleStage)
    if (Test-Path -LiteralPath $oracleStageSource) {
        $oracleStageDestination = Join-Path $oraclePublic ('artifacts/' + $oracleStage)
        New-Item -ItemType Directory -Path $oracleStageDestination -Force | Out-Null
        Get-ChildItem -LiteralPath $oracleStageSource | Copy-Item -Destination $oracleStageDestination -Recurse
    }
    $oracleFocusedDirectory = '.buk/oracle/H08-' + $oracleStage + '-001'
    $oracleFocusedDestination = Join-Path $oraclePublic ('stages/' + $oracleStage)
    New-Item -ItemType Directory -Path $oracleFocusedDestination -Force | Out-Null
    foreach ($oracleName in @('run-focus.ps1','identity-before.json','identity-after.json','run.json','focus.log')) {
        $oracleStageFile = Join-Path $oracleFocusedDirectory $oracleName
        if (Test-Path -LiteralPath $oracleStageFile) { Copy-Item -LiteralPath $oracleStageFile -Destination (Join-Path $oracleFocusedDestination $oracleName) }
    }
    if (Test-Path -LiteralPath (Join-Path $oracleFocusedDirectory 'run.json')) {
        $oracleRun = Get-Content -LiteralPath (Join-Path $oracleFocusedDirectory 'run.json') -Raw | ConvertFrom-Json
        if ($oracleRun.trx -and (Test-Path -LiteralPath $oracleRun.trx)) { Copy-Item -LiteralPath $oracleRun.trx -Destination (Join-Path $oracleFocusedDestination 'focus.trx') }
    }
}
foreach ($oracleFile in @('.buk/oracle/H08-window-001/retain-failed.ps1','.buk/oracle/H08-control-001/run-window.ps1','.buk/oracle/H08-control-001/retain-window.ps1','.buk/oracle/h08-protocol.md','.buk/oracle/call-access-control.patch')) {
    Copy-Item -LiteralPath $oracleFile -Destination (Join-Path $oraclePublic ([IO.Path]::GetFileName($oracleFile)))
}

$oracleImageRows = [Collections.Generic.List[object]]::new()
foreach ($oraclePhase in @('ordinary-before','control','control-after-test','ordinary-restored','ordinary-after-rejections')) {
    $oracleImageRoot = Join-Path $oraclePrivate ('images/' + $oraclePhase)
    $oracleIdentityFile = Join-Path $oracleImageRoot 'identity.json'
    if (-not (Test-Path -LiteralPath $oracleIdentityFile)) { continue }
    $oracleIdentity = Get-Content -LiteralPath $oracleIdentityFile -Raw | ConvertFrom-Json
    $oracleImageDestination = Join-Path $oraclePublic ('images/' + $oraclePhase)
    New-Item -ItemType Directory -Path $oracleImageDestination -Force | Out-Null
    Copy-Item -LiteralPath $oracleIdentityFile -Destination (Join-Path $oracleImageDestination 'identity.json')
    $oracleFiles = @($oracleIdentity.compilerImage | ForEach-Object { [ordered]@{ name = $_.name + '.dll'; expectedSha256 = $_.sha256 } })
    $oracleFiles += [ordered]@{ name = 'Buk.Tests.dll'; expectedSha256 = $oracleIdentity.assemblySha256 }
    $oracleFiles += [ordered]@{ name = 'RuntimeOracleTests.fs'; expectedSha256 = $oracleIdentity.driverSha256 }
    foreach ($oracleImageFile in $oracleFiles) {
        $oracleActual = Join-Path $oracleImageRoot $oracleImageFile.name
        $oracleHash = $null
        $oraclePortable = $null
        $oracleStatus = 'stage-image-bytes-absent'
        if (Test-Path -LiteralPath $oracleActual) {
            $oracleHash = (Get-FileHash -LiteralPath $oracleActual -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($oracleHash -ceq $oracleImageFile.expectedSha256) {
                $oraclePortable = Join-Path $oraclePublic ('image-bytes/' + $oracleHash + '/' + $oracleImageFile.name)
                New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($oraclePortable)) -Force | Out-Null
                if (-not (Test-Path -LiteralPath $oraclePortable)) { Copy-Item -LiteralPath $oracleActual -Destination $oraclePortable }
                if ((Get-FileHash -LiteralPath $oraclePortable -Algorithm SHA256).Hash.ToLowerInvariant() -cne $oracleHash) { throw 'deduplicated image bytes differ from their observed hash' }
                $oracleStatus = 'authentic-stage-image-bytes-retained'
            } else { $oracleStatus = 'original-stage-image-bytes-drifted' }
        }
        $oracleImageRows.Add([ordered]@{ phase = $oraclePhase; name = $oracleImageFile.name; sourceCommit = $oracleIdentity.sourceCommit; tree = $oracleIdentity.tree; expectedSha256 = $oracleImageFile.expectedSha256; currentSha256 = $oracleHash; status = $oracleStatus; portablePath = $oraclePortable })
    }
}
$oracleFiles = @(Get-ChildItem -LiteralPath $oraclePublic -File -Recurse | Sort-Object FullName | ForEach-Object { [ordered]@{ path = [IO.Path]::GetRelativePath((Get-Location), $_.FullName).Replace('\','/'); sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() } })
$oraclePublicObjects = [Collections.Generic.List[object]]::new()
$oracleControlArtifacts = Get-Content -LiteralPath (Join-Path $oraclePrivate 'artifacts/control/index.json') -Raw | ConvertFrom-Json
foreach ($oracleObject in $oracleControlArtifacts.retainedOrderedObjects) {
    $oracleHash = $null
    $oraclePortable = $null
    $oracleStatus = 'original-control-bytes-unavailable'
    if ($oracleObject.portablePath) {
        $oracleRelative = [IO.Path]::GetRelativePath((Join-Path (Get-Location) $oraclePrivate), $oracleObject.portablePath)
        if ($oracleRelative.StartsWith('..',[StringComparison]::Ordinal) -or [IO.Path]::IsPathFullyQualified($oracleRelative)) { throw 'retained ordered object escaped the explicit private H08 window' }
        $oraclePortable = Join-Path $oraclePublic $oracleRelative
        if (Test-Path -LiteralPath $oraclePortable) {
            $oracleHash = (Get-FileHash -LiteralPath $oraclePortable -Algorithm SHA256).Hash.ToLowerInvariant()
            $oracleStatus = if ($oracleHash -ceq $oracleObject.expectedSha256) { 'authentic-ordered-control-bytes-retained' } else { 'retained-control-bytes-drifted' }
        }
    }
    $oraclePublicObjects.Add([ordered]@{ mode = $oracleObject.mode; ordinal = $oracleObject.ordinal; originalPath = $oracleObject.originalPath; expectedSha256 = $oracleObject.expectedSha256; retainedSha256 = $oracleHash; status = $oracleStatus; portablePath = $oraclePortable })
}
$oraclePortableComplete = @($oracleImageRows | Where-Object status -cne 'authentic-stage-image-bytes-retained').Count -eq 0 -and @($oraclePublicObjects | Where-Object status -cne 'authentic-ordered-control-bytes-retained').Count -eq 0
if ($oracleWindow.accepted -and @($oracleImageRows.phase | Select-Object -Unique).Count -ne 5) { $oraclePortableComplete = $false }
[ordered]@{ phase = 'provisional'; status = if ($oraclePortableComplete) { 'failed-control-ordinary-restoration-audited' } else { 'portable-retention-incomplete' }; accepted = $oracleWindow.accepted -and $oraclePortableComplete; originalWindowAccepted = $oracleWindow.accepted; portableRetentionComplete = $oraclePortableComplete; restorationComplete = $oracleAudit.ordinaryRestorationEstablished; originalWindowRestorationFlag = $oracleWindow.restorationComplete; restorationAudit = $oracleAudit; controlSourceCommit = $oracleWindow.controlCommit; controlTree = $oracleWindow.controlTree; restoredSourceCommit = $oracleWindow.restoredCommit; restoredTree = $oracleWindow.restoredTree; actualRestoredTreeEqualsBefore = $oracleWindow.actualTreeEqualsBefore; before = $oracleWindow.before; control = $oracleWindow.controlIdentity; restored = $oracleWindow.restoredIdentity; retainedStageImageBytes = $oracleImageRows.ToArray(); retainedOrderedObjects = $oraclePublicObjects.ToArray(); authenticFiles = $oracleFiles; qualification = 'Failed first H08 control before commit/build/native; exact normal restoration and two-mode SEM202 are established by a separate immutable metadata audit. Original raw window flags and failures remain unchanged. Same source, genuine per-mode observations, canonical ordered native inputs and actual link commands stay on their original tuples. Normal SEM202 rejection makes no native-execution claim. Any failed control remains failed even after successful normal restoration. Final qualification remains dependent.' } | ConvertTo-Json -Depth 14 | Set-Content -LiteralPath (Join-Path $oraclePublic 'index.json') -Encoding utf8NoBOM
Get-FileHash -LiteralPath (Join-Path $oraclePublic 'index.json') -Algorithm SHA256
