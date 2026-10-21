"""BORROW-FINAL-INTEGRATION-001: census rows of the third integration round (BP-R200 Keep3 row; the CLOSEOUT-A
`is` probe move to the BP-R185 MIR061 row).

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r200-census.py

On the integrated tree, Keep3 (tests/corpus/fail/control/fallible-take-mutable-alias-aggregate-token.buk) is
SEM174: OWNERSHIP's BP-R61 retention rule (OwnershipObligations.carriesWriteAuthority) reads the write token
inside the taken aggregate and refuses the Committed(Keep3) disposition in the binder, before CLOSEOUT-C's
held-token store admission (BorrowForwarding.retainedHeldToken) is reached. Both members ran the program 42
natively and in a poison-quarantine oracle build with no violation, so SEM174 is a conservative false
rejection, not a soundness fix (ruling BP-R200, 2026-10-17). The row is precision, owned by the OWNERSHIP
successor (PARTIAL-MOVE part B: TakeConsumption / general disposition tracking); the program stays pinned at
SEM174 until part B decides it. Adds the row once (idempotent), then recomputes the provisional accounting.
"""
import json
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
ROW = 'false-rejection/keep3-aggregate-token-retention-sem174'
CASE = 'tests/corpus/fail/control/fallible-take-mutable-alias-aggregate-token.buk'
BASE = 'ce42fe61f'

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
assert any(case['id'] == CASE for case in census['cases']), CASE

description = ('BP-R200 (2026-10-17): Keep3, a MutView held inside a taken aggregate through which the callee keeps '
               'the Take owner in caller-local storage, is SEM174 on the integrated tree: OWNERSHIP\'s BP-R61 '
               'retention rule refuses Committed(Keep3) in the binder before CLOSEOUT-C\'s held-token store '
               'admission is reached. Both members ran it 42 natively and in an oracle build with no violation.')
if not any(row['id'] == ROW for row in census['rows']):
    tree = subprocess.run(['git', 'rev-parse', BASE + '^{tree}'], capture_output=True, text=True,
                          check=True).stdout.strip()
    commit = subprocess.run(['git', 'rev-parse', BASE], capture_output=True, text=True, check=True).stdout.strip()
    census['rows'].append({
        'id': ROW, 'sourceKey': ROW,
        'sourceRecord': {'sourceKey': ROW,
                         'sourcePath': 'roadmap/assessments/borrow-final-integration-001/integration-record.md',
                         'historicalDescription': description, 'historicalTree': None,
                         'historicalDiagnosticIds': ['SEM174']},
        'censusKind': 'false-rejection', 'rowKind': 'production', 'caseRefs': [CASE], 'historicalPins': [],
        'contractArgument': {
            'path': 'language/ownership.md', 'section': 'Buk Ownership and Resources',
            'text': 'Every fallible operation accepting a Take owner has one verified disposition for that owner on '
                    'every failure edge; a callee that keeps the owner in caller-local storage and leaves it to '
                    'the caller\'s reclaim publishes no false Committed when that keeping is tracked as a '
                    'disposition, so the program is valid.'},
        'unsafeTwinRefs': [], 'partition': 'programme-owned',
        'owner': 'BORROW-PRECISION-001 OWNERSHIP successor (PARTIAL-MOVE part B)',
        'mechanism': {'verdict': 'NEW',
                      'reason': 'Dated 2026-10-17 (BP-R200). The BP-R61 retention rule refuses every Committed '
                                'disposition through a write token held in a taken aggregate; telling a callee '
                                'that keeps the owner in caller-local storage apart from one that publishes it '
                                'needs general disposition tracking (TakeConsumption, PARTIAL-MOVE part B), a new '
                                'mechanism. Conservative: the program runs 42 with no oracle violation on both '
                                'member trees. Pinned at SEM174 until part B decides it.',
                      'trigger': 'BORROW-FINAL-INTEGRATION-001 BP-R200 (OWNERSHIP 442dde59c x CLOSEOUT-C 9b7dc3e19)',
                      'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['owning-repair-OWNERSHIP-part-B'],
        'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': commit, 'sourceChanges': True, 'baseTree': tree},
        'applicability': {'state': 'pending', 'candidateKind': 'false-rejection', 'censusRefs': [ROW],
                          'reason': 'New integration row (BP-R200).', 'reviewEvidence': None},
        'historicalObservations': []})
    print('added', ROW)

# CLOSEOUT-A's `is` form of the var-holder Box.Get read (was a corpus run case) is MIR061 on the integrated
# tree: it needs the BP-R117 (b) relaxation that TOTAL-MIR c185f48d8 reverted as unsound (verified on this tree:
# re-applying the relaxation makes it run 42). It is the open REPAIR row internal/list-span-box-token-call-MIR061
# (BP-R185 closes it). The corpus cannot pin an internal error, so the program moved to a member probe, as
# c185f48d8 did with the BP-R117 (b) cases; its case entry and refs leave the census.
IS_CASE = 'tests/corpus/run/borrow-closeout/var-holder-box-get-is.buk'
IS_PROBE = 'roadmap/assessments/borrow-closeout-001/probes/var-holder-box-get-is-mir061.buk'
census['cases'] = [case for case in census['cases'] if case['id'] != IS_CASE]
for row in census['rows']:
    row['caseRefs'] = [ref for ref in row['caseRefs'] if ref != IS_CASE]
    for variant in row.get('requiredVariants', []):
        variant['caseRefs'] = [ref for ref in variant['caseRefs'] if ref != IS_CASE]
rows = {row['id']: row for row in census['rows']}
note = (' Integrated tree (BORROW-FINAL-INTEGRATION-001, 2026-10-17): the CLOSEOUT-A `is` form of the var-holder '
        'Box.Get read is this row (MIR061; it ran only under the reverted BP-R117 (b) relaxation); probe ' + IS_PROBE + '.')
mir061 = rows['internal/list-span-box-token-call-MIR061']['mechanism']
if IS_PROBE not in mir061['reason']:
    mir061['reason'] += note
mir070 = rows['internal/var-holder-field-box-get-view-MIR070']['mechanism']
moved = (' Integrated tree: the `is` form is MIR061 (row internal/list-span-box-token-call-MIR061, probe '
         + IS_PROBE + '); the match, generic and reassigned forms run.')
if IS_PROBE not in mir070['reason']:
    mir070['reason'] += moved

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
