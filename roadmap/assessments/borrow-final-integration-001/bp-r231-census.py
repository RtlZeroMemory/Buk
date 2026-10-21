"""BORROW-FINAL-INTEGRATION-001: census changes of the CLOSEOUT-B FIXED-3 merge (03e206594, BP-R231), by script.

Run from the integration worktree root after
`census-merge.py --apply --take-theirs internal-error/replace-return-explicit-contract-MIR062`, then the BP-R77 re-pin
(`python roadmap/assessments/borrow-core-001/integration-census-repin.py 6383be76b --apply`), which re-projects the
moved case's identity and header:

    python roadmap/assessments/borrow-final-integration-001/bp-r231-census.py

- The row `internal-error/replace-return-explicit-contract-MIR062` was adjudicated on both sides: REPAIRS (R5,
  BP-R153/BP-R175) on the integration branch and CLOSEOUT-B (the Span-payload s1 variant, BP-R231) on the member. The
  merge took the member's fields; this keeps the integration branch's case refs and appends its R5 reason, so both
  repairs stay recorded.
- `fail/borrow-precision/r5-replace-spare-used-before` is accepted and runs 42 (BP-R231, decision SPARE-REPLACE1):
  it moves to `run/borrow-precision/r5-replace-spare-used-before`. Its case entry is renamed, every row reference
  follows, and it is no longer an unsafe twin: CLOSEOUT-B's located fail twins `replace-span-payload-{stored,put,
  token-write}-before` (SEM358) are.
- Every unsafe twin of a row names the row's owner (the ledger's twin-mechanism rule).
Idempotent.
"""
import json
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
OURS = '7f9415bae'  # the integration branch before the merge (first parent)
ROW = 'internal-error/replace-return-explicit-contract-MIR062'
OLD = 'tests/corpus/fail/borrow-precision/r5-replace-spare-used-before.buk'
NEW = 'tests/corpus/run/borrow-precision/r5-replace-spare-used-before.buk'

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
ours = json.loads(subprocess.run(['git', 'show', f'{OURS}:{CENSUS}'], capture_output=True, check=True,
                                 encoding='utf-8').stdout)
ours_row = next(row for row in ours['rows'] if row['id'] == ROW)
rows = {row['id']: row for row in census['rows']}
report = []

row = rows[ROW]
for ref in ours_row['caseRefs'] + [NEW]:
    ref = NEW if ref == OLD else ref
    if ref not in row['caseRefs']:
        row['caseRefs'].append(ref)
        report.append('case ref ' + ref)
marker = ' Integration branch (REPAIRS R5, kept by the BP-R231 merge): '
if marker not in row['mechanism']['reason']:
    row['mechanism']['reason'] += (marker + ours_row['mechanism']['reason']
                                   + ' BP-R231: r5-replace-spare-used-before is accepted and runs 42 (' + NEW + ').')
    report.append('reason ' + ROW)

for case in census['cases']:
    if case['id'] == OLD:
        case['id'] = case['path'] = NEW
        case['reproductionCommand'] = case['reproductionCommand'].replace(OLD, NEW)
        report.append('case ' + OLD + ' -> ' + NEW)
for each in census['rows']:
    if OLD in each['caseRefs']:
        each['caseRefs'] = [NEW if ref == OLD else ref for ref in each['caseRefs']]
        report.append('refs ' + each['id'])
    kept = [twin for twin in each['unsafeTwinRefs'] if twin['caseId'] != OLD]
    if len(kept) != len(each['unsafeTwinRefs']):
        each['unsafeTwinRefs'] = kept
        report.append('twin dropped ' + each['id'])
    for observation in each['observations']:
        if observation.get('caseId') == OLD:
            raise SystemExit('an observation names the moved case: ' + each['id'])
    for twin in each['unsafeTwinRefs']:
        if twin['mechanism'] != each['owner']:
            twin['mechanism'] = each['owner']
            report.append('twin mechanism ' + each['id'])

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) if report else 'no change')
