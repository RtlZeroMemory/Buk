# INT-B4 D: builds one private test-only image from a git archive export of HEAD (BP-R60 / BP-R10(c)).
#   -Kind h08    : applies the tracked H08-window-002 Mir DefineConstants delta (today's #if define
#                  BUK_ORACLE_CALL_ACCESS_CONTROL), nothing else.
#   -Kind normal : the corpus/matrix suite request selects runtime instrumentation "none" instead of
#                  "poison-quarantine-v1" (the paired normal side of the oracle suite-time row).
# The worktree itself is never edited; roadmap/assessments is excluded from the export (no test
# in the selected populations reads it).
param([Parameter(Mandatory)] [ValidateSet('h08','normal')] [string] $Kind)
$ErrorActionPreference = 'Stop'
$wt = (git rev-parse --show-toplevel).Trim()
$root = Join-Path $wt ".buk/int-b4/img-$Kind"
if (Test-Path $root) { throw "fresh image directory required: $root" }
New-Item -ItemType Directory -Force $root | Out-Null
$commit = (git -C $wt rev-parse HEAD).Trim()
$tree = (git -C $wt rev-parse 'HEAD^{tree}').Trim()
$tar = Join-Path $wt ".buk/int-b4/export-$Kind.tar"
git -C $wt archive --format=tar -o $tar HEAD -- . ':(exclude)roadmap/assessments'
if ($LASTEXITCODE -ne 0) { throw 'git archive failed' }
tar -xf $tar -C $root
if ($LASTEXITCODE -ne 0) { throw 'tar failed' }
Remove-Item $tar
if ($Kind -eq 'h08') {
    $patch = Join-Path $wt 'roadmap/assessments/borrow-baseline-oracle-001/evidence/H08-window-002/call-access-control.patch'
    Push-Location $root
    try { git apply --ignore-whitespace $patch; if ($LASTEXITCODE -ne 0) { throw 'patch failed' } } finally { Pop-Location }
} else {
    $files = 'tests/Buk.Tests/NativeSupport.fs','tests/Buk.Tests/CorpusTests.fs','tests/Buk.Tests/BorrowMatrixArtifact.fs','tests/Buk.Tests/BorrowMatrixToolTests.fs','tools/borrow-matrix.ps1'
    foreach ($f in $files) {
        $p = Join-Path $root $f
        $text = [IO.File]::ReadAllText($p)
        $n = ([regex]::Matches($text, 'poison-quarantine-v1')).Count
        if ($n -lt 1) { throw "no instrumentation literal in $f" }
        [IO.File]::WriteAllText($p, $text.Replace('poison-quarantine-v1', 'none'))
        Write-Host "$f : $n literal(s) -> none"
    }
}
$diff = Join-Path $wt ".buk/int-b4/image-$Kind.diff"
$patched = if ($Kind -eq 'h08') { @('src/Buk.Mir/Buk.Mir.fsproj') } else { $files }
Remove-Item $diff -ErrorAction SilentlyContinue
foreach ($f in $patched) { git diff --no-index -- (Join-Path $wt $f) (Join-Path $root $f) | Out-File -Append $diff }
$env:MSBUILDDISABLENODEREUSE = '1'
dotnet build (Join-Path $root 'Buk.sln') -c Release 2>&1 | Tee-Object (Join-Path $wt ".buk/int-b4/image-$Kind-build.log") | Select-Object -Last 5
if ($LASTEXITCODE -ne 0) { throw "image build failed ($Kind)" }
[ordered]@{ kind = $Kind; sourceCommit = $commit; sourceTree = $tree; root = $root
  mir = (Get-FileHash (Join-Path $root 'tests/Buk.Tests/bin/Release/net10.0/win-x64/Buk.Mir.dll')).Hash
  tests = (Get-FileHash (Join-Path $root 'tests/Buk.Tests/bin/Release/net10.0/win-x64/Buk.Tests.dll')).Hash } | ConvertTo-Json | Set-Content (Join-Path $wt ".buk/int-b4/image-$Kind.json")
Write-Host "image $Kind ready at $root"
