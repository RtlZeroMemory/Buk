"""BORROW-FINAL-FIX-010: census row of ruling BP-R271 (rev-final-s1 r2 N1), by script.

Run from the worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r271-census.py 6b12fb819

Adds the soundness row soundness/closure-retention-frame-escape: a closure passed to a structured callback stored a
borrow of the enclosing frame's storage into a Change capture (a container mutator, a retaining call, a token Set, a
nested closure) and escaped the frame. Its corpus pins and run twins become census cases through the borrow-matrix
census projection (never by hand); the provisional accounting is recomputed as the integration census scripts do. The
row stays open for the integration's executed observation. Idempotent.
"""
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]
ROW = 'soundness/closure-retention-frame-escape'
FAIL = 'tests/corpus/fail/borrow-core/bp-r271-closure-'
RUN = 'tests/corpus/run/borrow-core/bp-r271-closure-'
REFS = [FAIL + name + '-escape.buk' for name in (
    'container-mutator', 'borrowing-call-arg', 'field-of-call', 'user-retaining-call', 'token-set', 'nested',
    'heap-span', 'scratch-span')] + [RUN + name + '-valid.buk' for name in (
    'field-of-caller-span', 'container-mutator-param', 'borrowing-call-param', 'user-retaining-call-param',
    'token-set-param', 'nested-param', 'slice-param', 'local-list-local-view', 'local-list-heap-view',
    'local-token-set', 'scratch-local')]
HISTORY = (
    "BP-R271 (rev-final-s1 r2 N1): a closure passed to a structured callback (`Apply(|| { ...; return 0; })`) stored "
    "a borrow of the enclosing frame's storage into a Change capture and escaped the frame: "
    "`l.AddReserved(a.AsSpan())` (x8c), `l.AddReserved(Id(a.AsSpan()))` (x8d), `l.AddReserved(Pk(a.AsSpan()).X)` "
    "(x8), a user retaining call `Hold(change l, a.AsSpan())` (x8i), a token `e.Set(a.AsSpan())` on an element of the "
    "capture (x8j), the same store from a nested closure (x8k): accepted on main 6560eba58 and 3ef4d764c, native and "
    "oracle 7 after a stack Clobber, Production and shadow-assert; a Fill-owned List's span (x8f) ran native 42 while "
    "the oracle build exited 127. The `let` form (x8b), the direct field store `h.S = a.AsSpan()` (x8e) and a Look "
    "parameter source (x8h) were already SEM351.")
CONTRACT = ("A value a closure stores into a Change capture is stored there by the body that invokes it: it is checked "
            "as that body's own store of it, so a borrow of the body's frame storage escapes as a direct store does "
            "(G2c2, BP-R271).")
REASON = (
    "The creator's callback recovery (BorrowRecovery.callbackNamedOrigins) read a retained or borrowed argument with "
    "its passing form (`MirPass(Take, a.AsSpan())`) and named it as the capture's own value, which carries no loan, "
    "instead of a view of the capture; a projection of a call result (`Pk(..).X`) was unnamed and never followed; a "
    "write through a token derived from the capture reached only the backing recovery, whose views "
    "rejectInvokedCaptureStores ignored. Repair: the origin is read without its passing form; a projection reads its "
    "call root through MirFacts.projectionChain with the one lent-path filter BorrowCalls.projectedResultBorrowSources "
    "(shared with storesBorrowedResult); rejectInvokedCaptureStores checks every value the closure stores into an "
    "outliving Change capture, a view of a capture too (BorrowRecovery.callbackStoredValues), with the direct-store "
    "check rejectUnretainedStore.")


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []

if ROW not in {row['id'] for row in census['rows']}:
    census['rows'].append({
        'id': ROW, 'sourceKey': ROW,
        'sourceRecord': {'sourceKey': ROW,
                         'sourcePath': 'roadmap/assessments/borrow-final-integration-001/final-fix-010.md',
                         'historicalDescription': HISTORY, 'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': 'soundness', 'rowKind': 'production', 'caseRefs': REFS, 'historicalPins': [],
        'contractArgument': {'path': 'language/borrowing.md', 'section': 'Boundary relations', 'text': CONTRACT},
        'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': 'BORROW-FINAL-FIX-010 (BP-R271, closure-retention frame escape)',
        'mechanism': {'verdict': 'REPAIR', 'reason': REASON, 'trigger': 'BORROW-FINAL-FIX-010 (BP-R271)',
                      'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['integration-executed-observation'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': base,
                             'sourceChanges': True, 'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': 'soundness', 'censusRefs': [ROW],
                          'reason': 'Member record row (BP-R271), open until the integration observes it.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + ROW)

known = {case['id'] for case in census['cases']}
new_paths = [path for path in REFS if path not in known]
if new_paths:
    os.makedirs('.buk/bp-r271-census', exist_ok=True)
    with open('.buk/bp-r271-census/census-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + new_paths[0]
                    + ' -CensusPaths .buk/bp-r271-census/census-paths.json'
                    + ' -Output .buk/bp-r271-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/bp-r271-census/census-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in new_paths:
        fresh = projected[path]
        directory = os.path.isdir(path)
        census['cases'].append({
            'id': path, 'kind': 'source-path' if directory else 'file', 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                    + ' -Output .buk/bp-r271-census/replay') if directory else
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
