"""BORROW-FINAL-INTEGRATION-001: BP-R221 record closures on the integrated tree (by script).

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r221-census.py <evidence> [<fr03 evidence>]

(1) verifier-gap/allocator-role-relabel: closed under BP-R170 (CLOSEOUT-TRUST); its MirVerifierTests method ran on
    the integrated tree (<evidence> names the TRX directories). Only the ledger execution gap remains.
(2) The two g10b2-overwritten-in-block-valid rows: BP-R148 reclassified the case as a correct rejection (the
    `out = Mk()` call can panic while `out` holds the scratch-backed List, and the panic cleanup drops `outer`
    through the freed scratch allocator). The matrix verdict is reject SEM351 with that adjudication in its header,
    the panic-free twins run 42, and the member review is done (BP-R221). The row's repair is that reclassification:
    no compiler change. member-review-pending becomes current-execution-in-ledger.
Idempotent; recomputes nothing else (row count and kinds are unchanged).
"""
import json
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
TRIGGER = 'BORROW-FINAL-INTEGRATION-001 BP-R221'
evidence = sys.argv[1]

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

row = rows['verifier-gap/allocator-role-relabel']
assert row['mechanism']['verdict'] == 'REPAIR', row['mechanism']
note = (' Re-executed on the integrated tree (BP-R221): the MirVerifierTests method passed in Production and under '
        'BUK_VERIFY=shadow-assert (' + evidence + ').')
if 'BP-R221' not in row['mechanism']['reason']:
    row['mechanism']['reason'] += note
    report.append('evidence verifier-gap/allocator-role-relabel')
assert row['openGaps'] == ['current-execution-in-ledger'], row['openGaps']

for key in ('live-matrix-mark/tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk',
            'qualification-residual/tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk'):
    row = rows[key]
    if row['mechanism']['trigger'] == TRIGGER:
        continue
    previous = row['mechanism']['reason']
    row['mechanism'] = {
        'verdict': 'REPAIR',
        'reason': ('BP-R148 (REPAIRS R2), member review done (BP-R221): a correct rejection, not a false one. '
                   '`out = Mk()` can panic while `out` holds the List retained from the scratch region; Panic is a '
                   'controlled cleanup exit, so the caller drops `outer` through the freed scratch allocator. The '
                   'repair is the reclassification: the matrix verdict is reject SEM351 with this adjudication in '
                   'the case header; the panic-free forms (g10b2-overwritten-in-block-nopanic-valid, '
                   'g10b2-overwritten-read-before-valid) run 42; the one-branch and loop twins stay SEM351. No '
                   'compiler change. Re-executed on the integrated tree (BP-R215 snapshot, shadow-assert): '
                   'rejected, located SEM351. Earlier reason: ' + previous),
        'trigger': TRIGGER,
        'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    row['openGaps'] = ['current-execution-in-ledger']
    report.append('closed ' + key)

# (3) The FR-03 family (BP-R221 item 3): closes after BP-R209 merged and the rev-residuals-2 recheck of BP-R233
#     (97be3c294) was CLEAR (r4). The FR1 failure-relation atom (RESIDUALS) states the borrowed failure payload,
#     so the failure-payload cases are accepted and run 42; <fr03> names the executed evidence on the integrated
#     tree. Only the ledger execution gap remains. Applied only when <fr03> is given.
FR03_TRIGGER = 'BORROW-FINAL-INTEGRATION-001 BP-R221 item 3'
if len(sys.argv) > 2:
    fr03 = sys.argv[2]
    for key in ('backlog/FR-03',
                'live-matrix-mark/tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk',
                'live-matrix-mark/tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk',
                'qualification-residual/tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk',
                'qualification-residual/tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk',
                'qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/f03-failure-payload-take.buk',
                'qualification-historical/roadmap/assessments/borrow-re-review-2026-09-astra-probes/c04-p51-stringmap-failure-payload.buk'):
        row = rows[key]
        if row['mechanism']['trigger'] == FR03_TRIGGER:
            continue
        previous = row['mechanism']['reason']
        row['mechanism'] = {
            'verdict': 'NEW',
            'reason': ('Delivered inside the programme by decision FR1 (BP-R184, RESIDUALS): the typed failure payload is '
                       "the function's second exit value with its own relation facts, so a borrowed or transferred failure "
                       'payload is stated and followed by callers. Closed under BP-R221 item 3 after BP-R209 merged and the '
                       'BP-R233 recheck (rev-residuals-2 r4, 97be3c294) was CLEAR. Executed on the integrated tree: '
                       + fr03 + '. Earlier reason: ' + previous),
            'trigger': FR03_TRIGGER,
            'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
        row['openGaps'] = ['current-execution-in-ledger']
        report.append('closed ' + key)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) if report else 'no change')
