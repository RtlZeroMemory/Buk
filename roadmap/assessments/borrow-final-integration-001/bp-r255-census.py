"""BORROW-FINAL-INTEGRATION-001: census changes of ruling BP-R255 (after the RESIDUALS BP-R252 merge), by script.

Run from the integration worktree root, then the BP-R77 re-pin
(`python roadmap/assessments/borrow-core-001/integration-census-repin.py 6383be76b --apply`), which re-projects the
moved case's identity and the re-pinned headers:

    python roadmap/assessments/borrow-final-integration-001/bp-r255-census.py

- `run/borrow-precision/r5-replace-spare-used-before` returns to REPAIRS's original pin
  `fail/borrow-precision/r5-replace-spare-used-before` (SEM358 @ 59:5): BP-R252's fail-closed guard (a parameter whose
  elements the body writes anywhere stays unresolved) sees the Replace's own write into `from`'s element, so the
  BP-R231 precision gain is lost. The case entry is renamed back and every row reference follows; its BP-R231 unsafe
  twins stay as they are. The row's reason records the loss and its owner, BORROW-CLOSEOUT-002 C4b.
- The four `fail/borrow-closeout/replace-span-payload-*` headers are re-pinned SEM358 -> SEM351 at the same location
  (diagnostic only); the re-pin re-derives their pins.
Idempotent.
"""
import json

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
ROW = 'internal-error/replace-return-explicit-contract-MIR062'
OLD = 'tests/corpus/run/borrow-precision/r5-replace-spare-used-before.buk'
NEW = 'tests/corpus/fail/borrow-precision/r5-replace-spare-used-before.buk'
TEXT = (' BP-R255: BP-R231 precision lost under BP-R252\'s flow-insensitive guard; the precise exemption of a '
        'Replace\'s own write from the read of its moved-out value is BORROW-CLOSEOUT-002 C4b. '
        'r5-replace-spare-used-before is SEM358 again (' + NEW + ').')

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

for case in census['cases']:
    if case['id'] == OLD:
        case['id'] = case['path'] = NEW
        case['reproductionCommand'] = case['reproductionCommand'].replace(OLD, NEW)
        report.append('case ' + OLD + ' -> ' + NEW)
for each in census['rows']:
    if OLD in each['caseRefs']:
        each['caseRefs'] = [NEW if ref == OLD else ref for ref in each['caseRefs']]
        report.append('refs ' + each['id'])
    for twin in each['unsafeTwinRefs']:
        if twin['caseId'] == OLD:
            raise SystemExit('the moved case is an unsafe twin: ' + each['id'])
    for observation in each['observations']:
        if observation.get('caseId') == OLD:
            raise SystemExit('an observation names the moved case: ' + each['id'])
row = rows[ROW]
if 'BP-R255:' not in row['mechanism']['reason']:
    row['mechanism']['reason'] += TEXT
    report.append('reason ' + ROW)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) if report else 'no change')
