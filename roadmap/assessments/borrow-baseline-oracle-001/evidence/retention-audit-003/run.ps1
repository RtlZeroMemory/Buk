$ErrorActionPreference = 'Stop'
$oracleRoot = (Get-Location).Path
$oracleEvidence = 'roadmap/assessments/borrow-baseline-oracle-001/evidence'
$oraclePublic = Join-Path $oracleEvidence 'retention-audit-003'
$oracleCommit = (git rev-parse HEAD).Trim()
$oracleTree = (git rev-parse 'HEAD^{tree}').Trim()
$oracleGit = (Get-Command git).Source
if (Test-Path -LiteralPath $oraclePublic) { throw 'retention audit already exists; keep each audit immutable' }
$oracleDeclarations = @()
$oraclePackets = @(Get-ChildItem -LiteralPath $oracleEvidence -Filter index.json -File -Recurse | Where-Object { $_.Directory.Parent.Name -ceq 'evidence' } | Sort-Object FullName)
foreach ($oraclePacket in $oraclePackets) {
    $oracleIndex = Get-Content -LiteralPath $oraclePacket.FullName -Raw | ConvertFrom-Json
    $oracleIndexPath = [IO.Path]::GetRelativePath($oracleRoot, $oraclePacket.FullName).Replace('\', '/')
    $oracleDeclarations += [pscustomobject][ordered]@{ packet = $oraclePacket.Directory.Name; path = $oracleIndexPath; sha256 = (Get-FileHash -LiteralPath $oraclePacket.FullName -Algorithm SHA256).Hash.ToLowerInvariant(); boundary = 'packet-index-byte-witness' }
    foreach ($oracleRow in $oracleIndex.authenticFiles) {
        # The two original compiler-build packets declare filenames relative to
        # their packet directory; later packets declare repository-relative paths.
        $oracleDeclaredPath = $oracleRow.path.Replace('\', '/')
        $oracleResolvedPath = if ($oraclePacket.Directory.Name -in @('L8-build-001', 'L8-build-002')) { [IO.Path]::GetRelativePath($oracleRoot, (Join-Path $oraclePacket.Directory.FullName $oracleDeclaredPath)).Replace('\', '/') } else { $oracleDeclaredPath }
        $oracleDeclarations += [pscustomobject][ordered]@{ packet = $oraclePacket.Directory.Name; path = $oracleResolvedPath; declaredPath = $oracleDeclaredPath; sha256 = $oracleRow.sha256; boundary = 'original-declared-authentic-file' }
    }
}
function Get-OracleRawBlobHash([string] $Path) {
    $oracleStart = [Diagnostics.ProcessStartInfo]::new($oracleGit)
    $oracleStart.UseShellExecute = $false
    $oracleStart.CreateNoWindow = $true
    $oracleStart.RedirectStandardOutput = $true
    $oracleStart.RedirectStandardError = $true
    $oracleStart.ArgumentList.Add('cat-file')
    $oracleStart.ArgumentList.Add('blob')
    $oracleStart.ArgumentList.Add($oracleCommit + ':' + $Path)
    $oracleProcess = [Diagnostics.Process]::Start($oracleStart)
    try {
        $oracleErrorTask = $oracleProcess.StandardError.ReadToEndAsync()
        $oracleHash = [Security.Cryptography.SHA256]::Create()
        try { $oracleRawHash = [Convert]::ToHexString($oracleHash.ComputeHash($oracleProcess.StandardOutput.BaseStream)).ToLowerInvariant() } finally { $oracleHash.Dispose() }
        $oracleProcess.WaitForExit()
        [ordered]@{ sha256 = $oracleRawHash; exitCode = $oracleProcess.ExitCode; standardError = $oracleErrorTask.GetAwaiter().GetResult() }
    } finally { $oracleProcess.Dispose() }
}
$oracleRows = foreach ($oracleGroup in $oracleDeclarations | Group-Object path | Sort-Object Name) {
    $oracleExpected = @($oracleGroup.Group.sha256 | Sort-Object -Unique)
    if ($oracleExpected.Count -ne 1) { throw 'two retained declarations disagree about the same file bytes' }
    $oracleWorking = if (Test-Path -LiteralPath $oracleGroup.Name -PathType Leaf) { (Get-FileHash -LiteralPath $oracleGroup.Name -Algorithm SHA256).Hash.ToLowerInvariant() } else { $null }
    $oracleBlob = Get-OracleRawBlobHash $oracleGroup.Name
    [pscustomobject][ordered]@{
        path = $oracleGroup.Name
        declaredBy = @($oracleGroup.Group.packet)
        expectedSha256 = $oracleExpected[0]
        workingSha256 = $oracleWorking
        rawCommittedBlobSha256 = $oracleBlob.sha256
        gitExitCode = $oracleBlob.exitCode
        gitStandardError = $oracleBlob.standardError
        matches = $oracleBlob.exitCode -eq 0 -and $oracleWorking -ceq $oracleExpected[0] -and $oracleBlob.sha256 -ceq $oracleExpected[0]
    }
}
$oracleFailures = @($oracleRows | Where-Object { -not $_.matches })
New-Item -ItemType Directory -Path $oraclePublic -Force | Out-Null
Copy-Item -LiteralPath '.buk/oracle/retention-audit-003/run.ps1' -Destination (Join-Path $oraclePublic 'run.ps1')
Copy-Item -LiteralPath (Join-Path $oracleEvidence '.gitattributes') -Destination (Join-Path $oraclePublic 'evidence.gitattributes')
[ordered]@{
    phase = 'provisional'
    status = if ($oracleFailures.Count) { 'FAILED-retention-audit' } else { 'all-declared-authentic-files-match-raw-committed-blobs' }
    noProgramExecuted = $true
    auditedCommit = $oracleCommit
    auditedActualTree = $oracleTree
    git = [ordered]@{ path = $oracleGit; sha256 = (Get-FileHash -LiteralPath $oracleGit -Algorithm SHA256).Hash.ToLowerInvariant() }
    rawBlobCommand = 'git cat-file blob <actual-audited-commit>:<declared-path>; SHA256 of raw StandardOutput.BaseStream'
    packetCount = $oraclePackets.Count
    declaredFileReferences = $oracleDeclarations.Count
    uniqueFiles = @($oracleRows).Count
    matchedFiles = @($oracleRows | Where-Object matches).Count
    failures = $oracleFailures
    rows = @($oracleRows)
    qualification = 'Compiler-free byte/portability audit of every top-level retained packet index and every declared authenticFiles entry at the actual committed tree. No filters/normalization/native execution/repinning; old incomplete execution provenance remains incomplete. Duplicate references are counted separately and unique raw blobs once. This new audit and later readiness docs are not self-referential source/execution claims.'
} | ConvertTo-Json -Depth 9 | Set-Content -LiteralPath (Join-Path $oraclePublic 'index.json') -Encoding utf8NoBOM
[ordered]@{ commit = $oracleCommit; actualTree = $oracleTree; packets = $oraclePackets.Count; references = $oracleDeclarations.Count; uniqueFiles = @($oracleRows).Count; matched = @($oracleRows | Where-Object matches).Count; failures = $oracleFailures.Count; indexSha256 = (Get-FileHash -LiteralPath (Join-Path $oraclePublic 'index.json') -Algorithm SHA256).Hash.ToLowerInvariant() } | ConvertTo-Json
if ($oracleFailures.Count) { throw 'portable committed-byte audit failed; retain and repair precise missing/drift paths' }
