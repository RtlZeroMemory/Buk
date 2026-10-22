"""BORROW-FINAL-FIX-006: census row of ruling BP-R265 (rev-final-s1 r1 F1, BP-R256 incomplete), by script.

Run from the worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r265-census.py f25c87075

Extends the soundness row soundness/field-of-call-result-retention-escape (added red by FINAL-INT-11 with its i01 pin;
sibling of soundness/nested-call-argument-retention-escape): a field (or deeper projection) of a borrowing call result stored
straight into a Change input escaped the callee's frame. Its corpus pins, run twins and the source-free pair become
census cases through the borrow-matrix census projection (never by hand); the provisional accounting is recomputed as
the integration census scripts do. The row stays open for the integration's executed observation. Idempotent.
"""
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]
ROW = 'soundness/field-of-call-result-retention-escape'
FAIL = 'tests/corpus/fail/borrow-core/'
RUN = 'tests/corpus/run/borrow-core/'
REFS = [
    'tests/corpus/fail/memory-safety/field-of-call-result-retention-escape.buk',
    FAIL + 'bp-r265-field-field-of-call-arg-escape.buk',
    FAIL + 'bp-r265-field-of-call-store-escape.buk',
    FAIL + 'bp-r265-single-field-of-call-arg-escape.buk',
    FAIL + 'bp-r265-mixed-field-of-call-local-escape.buk',
    RUN + 'bp-r265-field-of-call-caller-span-valid.buk',
    RUN + 'bp-r265-field-of-call-store-caller-span-valid.buk',
    RUN + 'bp-r265-mixed-field-of-call-caller-valid.buk',
    RUN + 'bp-r265-plain-field-of-call-store-valid.buk',
    RUN + 'bp-r265a-plain-field-of-call-arg-valid.buk',
    RUN + 'bp-r265a-plain-field-of-call-caller-span-valid.buk',
    FAIL + 'bp-r265-crossed-field-of-call-escape.buk',
    FAIL + 'bp-r265-forwarded-call-field-escape.buk',
    FAIL + 'bp-r265-lending-field-of-call-escape.buk',
    FAIL + 'bp-r265-method-result-field-escape.buk',
    FAIL + 'bp-r265-nested-view-struct-field-of-call-escape.buk',
    FAIL + 'bp-r265-tuple-elem-of-call-arg-escape.buk',
    FAIL + 'bp-r265-tuple-elem-of-call-store-escape.buk',
    FAIL + 'bp-r265-tuple-elem-of-field-of-call-escape.buk',
    FAIL + 'bp-r265-union-field-of-call-escape.buk',
    FAIL + 'bp-r265-view-struct-field-of-call-whole-escape.buk',
    FAIL + 'bp-r265-view-struct-result-field-escape.buk',
    RUN + 'bp-r265-view-struct-result-disjoint-field-valid.buk',
    RUN + 'bp-r265a-nested-scalar-projection-caller-span-valid.buk',
    RUN + 'bp-r265a-nested-scalar-projection-of-call-valid.buk',
    RUN + 'bp-r265a-three-deep-scalar-projection-of-call-valid.buk',
    RUN + 'bp-r265a-tuple-scalar-projection-of-call-valid.buk',
    'tests/borrow-matrix/bp-r265/sf-field-of-call',
    'tests/borrow-matrix/bp-r265/sf-field-of-call-valid',
]
HISTORY = (
    "BP-R265 (rev-final-s1 r1 F1, BP-R256 incomplete): a field of a borrowing call result over the callee's local "
    "array stored straight into a Change input escaped the callee's frame: `l.AddReserved(Pk(a.AsSpan()).X)` (i01), "
    "`Pq(a.AsSpan()).P.X` (i01d), `h.S = Pk(a.AsSpan()).X` (i01e), a single-field struct result (i01g) and the "
    "field-precision twin `Pm(keep, a.AsSpan()).Z`: accepted on main 6560eba58 and f25c87075 in Production and "
    "shadow-assert, native and oracle build exit 7 after a stack Clobber; the source-free pair sf/i01-field-of-call was "
    "wrong-code in both library modes. The `let` form (i01b), a literal's field (i01c), a returned field (i01f), match "
    "and value-if forms (i02, i03) were already SEM351. Review rev-fix-36 r1 F4 (FINAL-FIX-8): eleven more base "
    "miscompiles closed by the same repair, native 7 / oracle 7 on f25c87075 (tuple elements e01/e02/e24, lending and "
    "crossed fields e07/e08, nested view-struct field e11, whole view-struct field e12, union field e13, method result "
    "field e15, forwarded call e21, view-struct result e26), pinned with the valid twin e27.")
CONTRACT = ("A value a call retains into a Change input keeps what it borrows past the call; a projection of a "
            "borrowing call result keeps what the call lends at the paths it selects, whether it is held in a local "
            "first or stored directly (G2c3, BP-R256, BP-R265).")
REASON = (
    "BorrowForwarding.storesBorrowedResult stripped the passing form and asked BorrowCalls.resolvedCall, which resolves "
    "no projection of a call result (`MirField(<call>, X)`), so the result's borrowed sources were never checked. "
    "Repair: the stored value is read through the one projection chain (MirFacts.projectionChain, also read by "
    "lentArgumentStorage) to its call, and the lending result paths the field selection overlaps are checked "
    "(BorrowCalls.resultBorrowTargets; a path that names no place of the result type is kept, fail closed); a "
    "projection that can hold no view keeps no borrow (BP-R254). BP-R265a (same area, false rejection on main): "
    "exactMaterialization's scalarProjectionOf reads a Take or Look pass of a scalar projection as that projection, so "
    "`l.AddReserved(Pk(a.AsSpan()).Y)` into List[i32] (and its caller-span form) is an exact consumption (run pins "
    "bp-r265a-*). rev-fix-36 r1 F5 (FINAL-FIX-8): only the projected leaf must hold no view; the field and "
    "case-payload reads under it may carry borrows, so `Pq(a.AsSpan()).P.Y` is exact too (e33 and twins). Record: roadmap/assessments/borrow-final-integration-001/final-fix-006.md.")


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []

rows = {row['id']: row for row in census['rows']}
if ROW not in rows:
    raise SystemExit('FINAL-INT-11 row missing: ' + ROW)
row = rows[ROW]
refs = row['caseRefs'] + [ref for ref in REFS if ref not in row['caseRefs']]
if (row['caseRefs'], row['mechanism']['reason']) != (refs, REASON):
    row['caseRefs'] = refs
    row['sourceRecord']['sourcePath'] = 'roadmap/assessments/borrow-final-integration-001/final-fix-006.md'
    row['sourceRecord']['historicalDescription'] = HISTORY
    row['contractArgument'] = {'path': 'language/borrowing.md', 'section': 'Boundary relations', 'text': CONTRACT}
    row['mechanism']['reason'] = REASON
    row['mechanism']['trigger'] = 'BORROW-FINAL-FIX-006 (BP-R265, BP-R265a, rev-fix-36 F4/F5)'
    # Repaired: the accepted-unsound gap closes; the row stays open for the integration's executed observation.
    row['openGaps'] = ['integration-executed-observation']
    row['applicability']['reason'] = 'Repaired by BORROW-FINAL-FIX-006 (BP-R265), open until the integration observes it.'
    report.append('extended row ' + ROW)

known = {case['id'] for case in census['cases']}
new_paths = [path for path in REFS if path not in known]
if new_paths:
    os.makedirs('.buk/bp-r265-census', exist_ok=True)
    with open('.buk/bp-r265-census/census-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + new_paths[0]
                    + ' -CensusPaths .buk/bp-r265-census/census-paths.json'
                    + ' -Output .buk/bp-r265-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/bp-r265-census/census-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in new_paths:
        fresh = projected[path]
        directory = os.path.isdir(path)
        census['cases'].append({
            'id': path, 'kind': 'source-path' if directory else 'file', 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                    + ' -Output .buk/bp-r265-census/replay') if directory else
                                   ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                    + os.path.basename(path)[:-4][:30] + '"'),
            'route': 'source', 'execution': None})
        report.append('new case ' + path)

accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
accounting['canonicalCases'] = len(census['cases'])
open_rows = [row for row in census['rows'] if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for row in open_rows for link in row['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for row in census['rows'] if row['applicability']['state'] == 'non-census')
kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0) for kind in accounting['candidateSourceRowsByKind']}
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) if report else 'no change')
