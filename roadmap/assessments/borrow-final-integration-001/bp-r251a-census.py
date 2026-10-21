"""BORROW-FINAL-INTEGRATION-001: the lend-mutate soundness row after CLOSEOUT-B FIXED-4 (by script).

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r251a-census.py

`soundness/collect-lending-spans-source-mutate` (integration-soundness-census.py) was opened as accepted wrong code.
CLOSEOUT-B-W5 FIXED-4 `c2694f939` (BP-R251a: CRS1's escape half restored; merged at `5e1bc8cce`) rejects it: the pin
`tests/corpus/fail/memory-safety/collect-lending-spans-source-mutate.buk` passes, SEM351 @ 28:26, in Production and
under shadow-assert (rep26 TRX `9d4cf9f49a8a449b9dee6b455863644b`, `d47ff5b9a4044f70a754e8b345325f19`), and the probe
re-run is SEM351 in both modes. The ledger closes a soundness row (`adjudicated`) only on an anchored executed
observation that rejects its program (BP-R90), which the PRECHECK re-triage executor records. Until then the row
follows the other fixed programme rows: open, gap `integration-executed-observation` in place of `accepted-unsound`,
and the fix and its evidence in the reason. Idempotent.
"""
import json

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
KEY = 'soundness/collect-lending-spans-source-mutate'
TEXT = (' Fixed: CLOSEOUT-B-W5 FIXED-4 c2694f939 (BP-R251a, CRS1\'s escape half restored), merged at 5e1bc8cce; the pin '
        'passes SEM351 @ 28:26 in Production and shadow-assert (rep26 TRX 9d4cf9f49a8a449b9dee6b455863644b, '
        'd47ff5b9a4044f70a754e8b345325f19) and the probe re-run is SEM351 in both modes. Closure awaits the PRECHECK '
        're-triage observation (BP-R90).')

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
row = next(row for row in census['rows'] if row['id'] == KEY)
report = []
if row['openGaps'] != ['integration-executed-observation']:
    row['openGaps'] = ['integration-executed-observation']
    report.append('gaps ' + KEY)
if 'BP-R251a' not in row['mechanism']['reason']:
    row['mechanism']['reason'] = row['mechanism']['reason'].replace(' Nothing lands while it is open.', '') + TEXT
    report.append('reason ' + KEY)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) if report else 'no change')
