"""BORROW-FINAL-INTEGRATION-001: flip OWNERSHIP's three TV-19 probes to their executed verdict.

Run from the integration worktree root, once TOTAL-VERIFY's TV-19 fix (MirLowering
.patternProjectionType, 0bcbee785, through CORE-INT 630977f90) and OWNERSHIP's probes are both on
the tree, after the runs recorded in the integration record (native and poison-quarantine-v1
builds, Production and shadow-assert: 42, 41, 41):

    python roadmap/assessments/borrow-final-integration-001/tv19-flip.py

1. rewrites each probe's `expect-verdict` header from `unsupported current internal error MIR022`
   to `accept <exit>`;
2. records the repair on census row
   internal-error/generic-payload-projection-change-receiver-MIR022 the way the programme records
   a repaired row (the n9 and h27 rows): mechanism reason "Fixed by ...", the open gap
   `current-execution-in-ledger`; status stays `open` until the qualification closes it.
Then run borrow-core-001/integration-census-repin.py, which re-derives the cases' headers and pins.
Idempotent.
"""
import json

PROBES = {
    'mir022-is-binding': 42,
    'mir022-match-binding': 41,
    'mir022-nested-branch': 41,
}
DIRECTORY = 'roadmap/assessments/borrow-precision-001/members/probes/'
CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
ROW = 'internal-error/generic-payload-projection-change-receiver-MIR022'

for name, exit_code in PROBES.items():
    path = DIRECTORY + name + '.buk'
    with open(path, encoding='utf-8', newline='') as handle:
        lines = handle.read().split('\n')
    lines = [f'// expect-verdict: accept {exit_code}' if line.startswith('// expect-verdict:') else line
             for line in lines]
    with open(path, 'w', encoding='utf-8', newline='') as handle:
        handle.write('\n'.join(lines))

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
row = next(row for row in census['rows'] if row['id'] == ROW)
row['mechanism']['reason'] = (
    'Fixed by BORROW-CORE-001 TOTAL-VERIFY (TV-19, 0bcbee785): '
    'ExecutionBodyDependencies.PatternProjections makes the instantiation request the lent view of '
    'an unused pattern binding, and MirLowering.patternProjectionType fails closed instead of '
    'falling back to the bare payload type. On the integrated tree the three probes compile and run '
    '42, 41 and 41 natively and in poison-quarantine-v1 builds, in Production and shadow-assert '
    '(the used-binding control runs 41). Probe headers are accept verdicts. Pinned by '
    "tests/Buk.Tests/BorrowBaselineLedgerTests.fs#soundness integration census probes retain today's outcome "
    '(mir022-is-binding runs 42).')
row['openGaps'] = ['current-execution-in-ledger']
with open(CENSUS, 'w', encoding='utf-8', newline='') as handle:
    handle.write(json.dumps(census, indent=2, ensure_ascii=False) + '\n')
print('flipped', ', '.join(PROBES), 'and recorded', ROW)
