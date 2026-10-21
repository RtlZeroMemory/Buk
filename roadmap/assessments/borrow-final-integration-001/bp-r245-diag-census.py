"""BORROW-FINAL-INTEGRATION-001: the BP-R245 published-artifact diagnostic row (by script; coordinator order after rev-residuals-2 r5).

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r245-diag-census.py

Adds `diagnostic/bp-r245-collect-view-items-write-published-unlocated`: the matrix pair
`tests/borrow-matrix/bp-r245/sf-collect-view-items-write` is rejected SEM202 in both library modes, as its contract
requires, but in published-artifact mode the report and all its related spans carry no position (source-path
locates it at app/src/main.buk 12:5). The verdict is right, so the row is diagnostic quality: REPAIR, carried under
BP-R221 to BORROW-CLOSEOUT-002 C9 with follow-up BORROW-DIAG-REPORT-SPANS-001. Then recomputes the provisional
accounting. Idempotent.
"""
import json
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
KEY = 'diagnostic/bp-r245-collect-view-items-write-published-unlocated'
CASE = 'tests/borrow-matrix/bp-r245/sf-collect-view-items-write'
OWNER = 'BORROW-DIAG-REPORT-SPANS-001'


def git(*args):
    return subprocess.run(['git', *args], check=True, capture_output=True, text=True).stdout.strip()


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

if KEY not in rows:
    census['rows'].append({
        'id': KEY, 'sourceKey': KEY,
        'sourceRecord': {'sourceKey': KEY, 'sourcePath': RECORD,
                         'historicalDescription': ('Integration observation after the BP-R245 cherry-pick (73641c0b0 as 2bd025cbb): ' + CASE
                                                   + ' in published-artifact mode reports SEM202 with no position on the '
                                                   'report or its related spans (source-path: app/src/main.buk 12:5).'),
                         'historicalTree': None, 'historicalDiagnosticIds': ['SEM202']},
        'censusKind': 'diagnostic-stage', 'rowKind': 'production',
        # The case is not a census case; the description names it.
        'caseRefs': [], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
        'partition': 'programme-owned', 'owner': OWNER,
        'mechanism': {'verdict': 'REPAIR',
                      'reason': ('The verdict is right (SEM202: the collected list holds views of arr, BP-R245) in both '
                                 'library modes, but in published-artifact mode the report and its related spans carry '
                                 'no position. Diagnostic quality only, carried under BP-R221 to BORROW-CLOSEOUT-002 C9 '
                                 'with follow-up ' + OWNER + '. Record: ' + RECORD + '.'),
                      'trigger': 'BORROW-FINAL-INTEGRATION-001 BP-R245 cherry-pick', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['located-diagnostic'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', 'HEAD'), 'sourceChanges': True,
                             'baseTree': git('rev-parse', 'HEAD^{tree}')},
        'applicability': {'state': 'pending', 'candidateKind': 'diagnostic-stage', 'censusRefs': [KEY],
                          'reason': 'Integration observation (coordinator, after rev-residuals-2 r5 on BP-R245); carried with '
                                    + OWNER + '.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + KEY)
for member, empty in [('historicalPins', []), ('contractArgument', None), ('unsafeTwinRefs', [])]:
    row = next(row for row in census['rows'] if row['id'] == KEY)
    if member not in row:
        row[member] = empty
        report.append('member ' + member + ' ' + KEY)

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
