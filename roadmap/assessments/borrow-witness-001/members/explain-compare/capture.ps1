# BP-R128 re-capture of the explain-borrow half of the perf-parity goldens (recorded commands).
# Run from the worktree root after a Release build. Each command rewrites its golden in place
# (the `#` notes are kept); the harness then refuses test evidence because tracked content changed,
# which is expected for a capture. The integration that holds EXPLAIN and SOLVER re-runs this once.
# The two t4-5 partitions run one after another: each rewrites only its own t3-7 rows of t4-5.json.
# The `#explain-borrow` note was added once by add-notes.py (idempotent); a capture keeps it.
$ErrorActionPreference = 'Stop'
$env:BUK_PERF_PARITY_CAPTURE = '1'
try {
    pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~DenseParityTests.pinned'                 # t3-7.json
    pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~PathologyParityTests.borrow'             # t4-11d.json
    pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~MirRenumberingDense1ParityTests'         # t4-5.json, t3-7 rows 0/2
    pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~MirRenumberingDense2ParityTests'         # t4-5.json, t3-7 rows 1/2
}
finally {
    Remove-Item Env:BUK_PERF_PARITY_CAPTURE
}
