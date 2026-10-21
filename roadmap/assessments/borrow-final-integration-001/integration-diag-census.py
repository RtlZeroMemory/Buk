"""BORROW-FINAL-INTEGRATION-001: diagnostic-quality census rows observed on the integrated tree (by script).

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/integration-diag-census.py

Adds `diagnostic/g4b2b3-fail-change-param-aggregate-unlocated`: after BP-R233 (RESIDUALS 97be3c294) the case
`tests/corpus/fail/memory-safety/g4b2b3-fail-change-param-aggregate.buk` is rejected SEM202, as its contract
requires, but the report is located at the whole `Main` declaration (13:1) instead of at the conflicting call
`W(e.Span)` on that line. The verdict is right, so the row is diagnostic quality: REPAIR, carried under BP-R221 with
follow-up BORROW-DIAG-REPORT-SPANS-001. Then recomputes the provisional accounting. Idempotent.
"""
import json
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
KEY = 'diagnostic/g4b2b3-fail-change-param-aggregate-unlocated'
CASE = 'tests/corpus/fail/memory-safety/g4b2b3-fail-change-param-aggregate.buk'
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
                         'historicalDescription': ('Integration observation after the BP-R233 merge: ' + CASE
                                                   + ' (and its matrix mirror) reports SEM202 at the Main '
                                                   'declaration (13:1), not at the conflicting call `W(e.Span)`.'),
                         'historicalTree': None, 'historicalDiagnosticIds': ['SEM202']},
        'censusKind': 'diagnostic-stage', 'rowKind': 'production',
        # The case is not a census case; the description names it.
        'caseRefs': [], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
        'partition': 'programme-owned', 'owner': OWNER,
        'mechanism': {'verdict': 'REPAIR',
                      'reason': ('The verdict is right (SEM202: the catch binding `e` holds the token the fail exit '
                                 'publishes, BP-R209/BP-R233) but the report is located at the whole Main declaration '
                                 '(13:1), not at `W(e.Span)`. Diagnostic quality only, carried under BP-R221 with '
                                 'follow-up ' + OWNER + '. Record: ' + RECORD + '.'),
                      'trigger': 'BORROW-FINAL-INTEGRATION-001 BP-R233 merge', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['located-diagnostic'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', 'HEAD'), 'sourceChanges': True,
                             'baseTree': git('rev-parse', 'HEAD^{tree}')},
        'applicability': {'state': 'pending', 'candidateKind': 'diagnostic-stage', 'censusRefs': [KEY],
                          'reason': 'Integration observation (coordinator, after the BP-R233 merge); carried with '
                                    + OWNER + '.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + KEY)
# Repairs a row the first version of this script wrote without these members.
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
