"""BORROW-FINAL-INTEGRATION-001: open soundness rows for accepted wrong code found on the integrated tree (by script).

Run from the integration worktree root, then the BP-R77 re-pin
(`python roadmap/assessments/borrow-core-001/integration-census-repin.py 6383be76b --apply`):

    python roadmap/assessments/borrow-final-integration-001/integration-soundness-census.py

Adds `soundness/collect-lending-spans-source-mutate` (coordinator order, 2026-10-21): a generic `Gather` that
collects a lending iterator's spans through a helper `GatherStep` (Change iterator, Change items), then a
`Reserve` of the source's buffer while the list lives. Main 6560eba58 rejects it SEM351 at the store
(`items.AddReserved(take item)`); the integrated tree (508fa3800, and CLOSEOUT-B ace0d931f) accepts it
(native 42; oracle build crash). Accepted wrong code: open, programme-owned, owner CLOSEOUT-B (FIXED-4),
REPAIR. The pin `tests/corpus/fail/memory-safety/collect-lending-spans-source-mutate.buk` expects the located
SEM351 and fails until the fix merges. Adds `soundness/fr04-element-read-after-in-body-write` (rev-residuals-2 r6 P1-1, BP-R252): FR-04 1a266cfee reads a
span element as the parameter's entry dependencies after an in-body write into the elements (n6c2 scratch UAF, oracle
build 221; n6g, n6h native 1); base 97be3c294 rejects each SEM351 in Copy. Owner RESIDUALS-W7, REPAIR. Three pins
under tests/corpus/fail/memory-safety/carried-loan-look-list-element-stored-*-before-iter*, red until the fix.
The BP-R253 row this script once added (`soundness/look-indexed-element-view-stored-into-change-param`) is
superseded by PLACES's `soundness/look-indexed-element-store-sink` with the same programs as pins
(`bp-r253-dedup-census.py` removes it).
Adds `soundness/nested-call-argument-retention-escape` (rev-places-s3 r2, BP-R256; a defect on main): a borrowing
call result passed directly to AddReserved on a Change List parameter escapes the callee's frame. Owner EXITS-W9.
Pins tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-{local,non-indexed}, red until the fix.
The cases are projected through `tools/borrow-matrix.ps1 census`.
Idempotent; recomputes the provisional accounting.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
WORK = '.buk/integration-soundness-census'


def git(*args):
    return subprocess.run(['git', *args], check=True, capture_output=True, text=True).stdout.strip()


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

def add(key, case_refs, owner, description, reason, trigger, contract=None):
    if key in rows:
        return
    census['rows'].append({
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': RECORD, 'historicalDescription': description,
                         'historicalTree': None, 'historicalDiagnosticIds': ['SEM351']},
        'censusKind': 'soundness', 'rowKind': 'production',
        'caseRefs': list(case_refs), 'historicalPins': [],
        'contractArgument': contract or {'path': 'language/borrowing.md', 'section': 'Boundary relations',
                                         'text': 'A generic template published result relations cover every value '
                                                 'its result can hold, including values of its open types.'},
        'unsafeTwinRefs': [],
        'partition': 'programme-owned', 'owner': owner,
        'mechanism': {'verdict': 'REPAIR', 'reason': reason + ' Nothing lands while it is open. Record: ' + RECORD + '.',
                      'trigger': trigger, 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['accepted-unsound'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', 'HEAD'), 'sourceChanges': True,
                             'baseTree': git('rev-parse', 'HEAD^{tree}')},
        'applicability': {'state': 'pending', 'candidateKind': 'soundness', 'censusRefs': [key],
                          'reason': 'Coordinator soundness order (2026-10-21); owned by ' + owner + '.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    rows[key] = census['rows'][-1]
    report.append('added row ' + key)


MS = 'tests/corpus/fail/memory-safety/'
add('soundness/collect-lending-spans-source-mutate', [MS + 'collect-lending-spans-source-mutate.buk'],
    'BORROW-PRECISION-001 CLOSEOUT-B',
    'Coordinator finding (2026-10-21, reviewer probe rev-closeout-b-1 lend-mutate): Collect of lending spans through a '
    "generic helper, then a write to the source's buffer while the list lives, is accepted on the integrated tree "
    '(native 42, oracle poison read); main 6560eba58 rejects it SEM351.',
    "Accepted wrong code introduced inside the programme: main rejects it SEM351 at GatherStep's store of the "
    "iterator's span into the Change list. Owned by CLOSEOUT-B-W4, fixed in FIXED-4. Pin SEM351 @ 28:26.",
    'BORROW-FINAL-INTEGRATION-001 coordinator soundness order 2026-10-21')
add('soundness/fr04-element-read-after-in-body-write',
    [MS + 'carried-loan-look-list-element-stored-set-before-iter-scratch.buk',
     MS + 'carried-loan-look-list-element-stored-index-store-before-iter.buk',
     MS + 'carried-loan-look-list-element-stored-set-before-iter.buk'],
    'BORROW-PRECISION-001 RESIDUALS',
    "rev-residuals-2 r6 P1-1 (2026-10-21): FR-04 (1a266cfee) resolves a span element read to the span parameter's "
    'entry dependencies even after the body wrote into those elements (Set, index store): n6c2 reads freed scratch '
    '(oracle build 221), n6g/n6h/n6c native 1. Base 97be3c294 rejects each SEM351 in Copy.',
    'Accepted wrong code introduced inside the programme by FR-04 (BorrowRecovery.elementStorageCore). Owned by '
    'RESIDUALS-W7, fixed under BP-R252. Pins SEM351 in Copy (13:40, 14:29, 14:29); the fix may re-pin them to a '
    'located caller SEM202.',
    'BORROW-FINAL-INTEGRATION-001 coordinator soundness order 2026-10-21 (BP-R252)')

BC = 'tests/corpus/fail/borrow-core/'
add('soundness/nested-call-argument-retention-escape',
    [BC + 'bp-r256-nested-call-arg-escape-local.buk', BC + 'bp-r256-nested-call-arg-escape-non-indexed.buk'],
    'BORROW-CORE-001 EXITS',
    'rev-places-s3 r2 (2026-10-21, BP-R256; a defect on main 6560eba58 too): a borrowing call result passed directly as '
    "the argument of AddReserved on a Change List parameter (`l.AddReserved(Id(b.AsSpan()))`, `l.AddReserved(ItemsB(b))`) "
    "keeps a span of the callee's frame in the caller's list: accepted, exit 7 after Clobber. The direct and let-bound "
    'forms are SEM351.',
    "Accepted wrong code on main: BorrowForwarding's retention of a nested borrowing call argument stored by a Change "
    'receiver (storesBorrowedResult reached through an argument). Owned by EXITS-W9, fixed under BP-R256 (a landing '
    'blocker). Pins SEM351 @ 17:77 and @ 17:89 at the AddReserved call, the position of the direct form.',
    'BORROW-FINAL-INTEGRATION-001 coordinator soundness order 2026-10-21 (BP-R256)',
    contract={'path': 'language/borrowing.md', 'section': 'Boundary relations',
              'text': 'A value that borrows from a callee local cannot reach storage the caller keeps.'})

# New cases through the borrow-matrix census projection.
known = {case['id'] for case in census['cases']}
wanted = sorted({ref for each in census['rows'] for ref in each['caseRefs']}
                | {item['caseId'] for each in census['rows'] for item in each['unsafeTwinRefs']})
new_paths = [path for path in wanted if path not in known and os.path.exists(path)]
missing = [path for path in wanted if path not in known and not os.path.exists(path)]
assert not missing, missing
if new_paths:
    os.makedirs(WORK, exist_ok=True)
    with open(WORK + '/new-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + new_paths[0]
                    + ' -CensusPaths ' + WORK + '/new-paths.json -Output ' + WORK + '/new-projection.json'],
                   check=True, capture_output=True)
    with open(WORK + '/new-projection.json', encoding='utf-8-sig') as handle:
        fresh_cases = {case['id']: case for case in json.load(handle)['cases']}
    for path in new_paths:
        fresh = fresh_cases[path]
        if fresh['kind'] == 'file' and path.startswith('tests/corpus/'):
            command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                       + os.path.basename(path)[:-4][:30] + '"')
        else:
            command = 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output ' + WORK + '/replay'
        census['cases'].append({
            'id': path, 'kind': fresh['kind'], 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': command, 'route': 'source', 'execution': None})
        report.append('new case ' + path)

accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
accounting['canonicalCases'] = len(census['cases'])
open_rows = [each for each in census['rows'] if each['applicability']['state'] != 'non-census'
             and each['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for each in open_rows for link in each['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for each in census['rows'] if each['applicability']['state'] == 'non-census')
kinds = {}
for each in census['rows']:
    kinds[each['censusKind']] = kinds.get(each['censusKind'], 0) + 1
accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0) for kind in accounting['candidateSourceRowsByKind']}
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for each in census['rows'] if each['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) if report else 'no change')
