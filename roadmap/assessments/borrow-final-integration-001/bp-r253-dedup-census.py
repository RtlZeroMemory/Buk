"""BORROW-FINAL-INTEGRATION-001: fold the integration's BP-R253 soundness row into PLACES's (by script).

Run from the integration worktree root after the PLACES eaff65688 merge, then the BP-R77 re-pin
(`python roadmap/assessments/borrow-core-001/integration-census-repin.py 6383be76b --apply`):

    python roadmap/assessments/borrow-final-integration-001/bp-r253-dedup-census.py

The integration pinned rev-places-s3's s1 and t3w red as
`fail/borrow-precision/look-indexed-element-{,local-}view-stored-into-change-param` with the row
`soundness/look-indexed-element-view-stored-into-change-param` (integration-soundness-census.py). PLACES's fix pins
the same two programs, byte for byte below their headers, as `fail/borrow-precision/look-indexed-element-store-change-field`
and `-store-change-field-local-array`, with the row `soundness/look-indexed-element-store-sink`. The coordinator's
order: identical programs keep PLACES's files. The integration's two files are removed from git; this removes their
case entries and the integration's row, and recomputes the provisional accounting. Idempotent.
"""
import json

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
ROW = 'soundness/look-indexed-element-view-stored-into-change-param'
KEEP = 'soundness/look-indexed-element-store-sink'
GONE = ['tests/corpus/fail/borrow-precision/look-indexed-element-view-stored-into-change-param.buk',
        'tests/corpus/fail/borrow-precision/look-indexed-element-local-view-stored-into-change-param.buk']

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []
assert any(row['id'] == KEEP for row in census['rows']), KEEP
rows = [row for row in census['rows'] if row['id'] != ROW]
if len(rows) != len(census['rows']):
    census['rows'] = rows
    report.append('removed row ' + ROW)
cases = [case for case in census['cases'] if case['id'] not in GONE]
if len(cases) != len(census['cases']):
    census['cases'] = cases
    report.append('removed cases ' + ', '.join(GONE))
for row in census['rows']:
    for ref in GONE:
        assert ref not in row['caseRefs'] and ref not in [t['caseId'] for t in row['unsafeTwinRefs']], row['id']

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
