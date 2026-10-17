"""BORROW-FINAL-INTEGRATION-001: census changes after the Sprint 2 re-merge (origin/main 6560eba58, BP-R202 e2b644f70).

Run from the integration worktree root, then the BP-R77 re-pin
(`python roadmap/assessments/borrow-core-001/integration-census-repin.py 6383be76b --apply`), which re-projects
the moved case's identity and header:

    python roadmap/assessments/borrow-final-integration-001/remerge-census.py

- `fail/borrow-core/view-replace-result-into-list` (TM-34's scratch-free twin, sound as written) is accepted on the
  integrated tree and runs 42 natively and in an oracle build in both verification modes; it moves to
  `run/borrow-core/view-replace-result-into-list-valid`. The case entry is renamed, row refs follow, and the
  BP-R28 move-replace-slot row records the move.
- Every unsafe twin of a row names the row's owner (the ledger's twin-mechanism rule): the re-merge took a row owner
  from one side and twins from the other.
Idempotent.
"""
import json

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
OLD = 'tests/corpus/fail/borrow-core/view-replace-result-into-list.buk'
NEW = 'tests/corpus/run/borrow-core/view-replace-result-into-list-valid.buk'
ROW = 'integration-observation/BP-R28/move-replace-slot-MIR032'
NOTE = (' Integrated tree (BORROW-FINAL-INTEGRATION-001, after the Sprint 2 re-merge): view-replace-result-into-list is'
        ' accepted and runs 42 natively and in an oracle build in both modes (sound: both lists are the caller\'s); it moved'
        ' to ' + NEW + '. The scratch twins stay SEM351.')

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
for case in census['cases']:
    if case['id'] == OLD:
        case['id'] = case['path'] = NEW
        case['reproductionCommand'] = 'pwsh ./tools/buk.ps1 test -Filter "DisplayName~run/borrow-core/view-replace-result-into-list-valid"'
        print('moved', OLD)
for row in census['rows']:
    row['caseRefs'] = [NEW if ref == OLD else ref for ref in row['caseRefs']]
    for variant in row.get('requiredVariants', []):
        variant['caseRefs'] = [NEW if ref == OLD else ref for ref in variant['caseRefs']]
    for twin in row.get('unsafeTwinRefs', []):
        if twin['mechanism'] != row['owner']:
            print('twin mechanism', row['id'], twin['caseId'])
            twin['mechanism'] = row['owner']
    if row['id'] == ROW and NEW not in row['mechanism']['reason']:
        row['mechanism']['reason'] += NOTE
with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
