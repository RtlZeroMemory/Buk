"""BORROW-FINAL-INTEGRATION-001 PRECHECK re-triage executor (BP-R168, BP-R90, BP-R257(d)).

Run from the integration worktree root after the re-triage snapshot of the frozen tree:

    python roadmap/assessments/borrow-final-integration-001/retriage-census.py --table <analysis.json> \
        --evidence-dir roadmap/assessments/borrow-final-integration-001/evidence/retriage-<commit9> [--snapshot <snapshot.json>] [--apply]

The snapshot (`tools/borrow-matrix.ps1 snapshot` over every census case path, BUK_VERIFY=shadow-assert, oracle
builds under poison-quarantine-v1, fresh compiler cache) is copied byte for byte into the evidence directory and
becomes one hash-pinned evidence anchor. Each executed case reference of an applicable open row gains one
anchored observation (outcome, diagnostic IDs, native exit, the class judged from the case's own header). Then:

- a row whose executed evidence shows its defect fixed (soundness: every program the row pins as unsafe is
  rejected and located; false-rejection: the valid program is accepted with its stated exit; internal-error: no
  internal outcome, every case meets its header; control/diagnostic/unclassified: every case meets its header)
  and that holds no gap other than the execution gaps, and meets the ledger's structural closure rules (a
  false-rejection row's safety argument and reviewed unsafe twins; a Sprint-1 contract row's reviewed repair),
  becomes `adjudicated`. A soundness row records only the rejecting observations (BP-R90); its accepted valid
  controls are named in the reason;
- every other executed row stays `open`: the execution gaps go, its other gaps stay, and a row whose defect
  still reproduces gains the gap `retriage-<commit9>-still-reproduces`;
- rows whose references are test methods only keep `current-execution-in-ledger` (the full suite executes them).
Never touches a row's partition, owner, twins or reviewed flags. Dry run unless --apply. Idempotent.
"""
import argparse
import hashlib
import json
import os
import shutil
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EXEC_GAPS = {'current-execution', 'current-execution-in-ledger', 'integration-executed-observation'}
# The anchor is the commit the snapshot's compiler was built from (FINAL-INT-12 reads it from the snapshot instead
# of a constant, so the f25c87075 dry run and the final run share one script).
STILL_GAP = None
UNJUDGED_GAP = None
ANCHOR_ID = None
COMMIT = None
TREE = None
COMMAND = ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path <every non-test-method census case path> '
           '-Output .buk/retriage/snap (BUK_VERIFY=shadow-assert, BUK_RUNTIME_ORACLE=poison-quarantine-v1)')
DRIVER = 'tools/borrow-matrix.ps1'
# The ledger's sprintOneOpenSoundness keys (BorrowBaselineLedgerTests, BP-R32): closed only by a reviewed contract repair.
SPRINT_ONE = ('claim/C33/', 'fallible-join/a/', 'claim/C06/', 'integration-observation/BP-R32/',
              'integration-observation/BP-R45/', 'integration-observation/BP-R61/',
              'integration-observation/BP-R49/closure-token-scratch-escape',
              'integration-observation/BP-R28/consumer-generic-step-ABI002',
              'integration-observation/BP-R28/closure-capture-scratch-escape',
              'integration-observation/BP-R28/stated-contract-look-input-escape',
              'integration-observation/BP-R28/failure-payload-scratch-escape',
              'member-observation/SOLVER/raw/C06-coincident', 'claim/C05/T2b')


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--table', required=True)
    ap.add_argument('--snapshot', default='.buk/retriage/snap/snapshot.json')
    ap.add_argument('--evidence-dir', required=True)
    ap.add_argument('--apply', action='store_true')
    # A partial snapshot (FINAL-INT-13: the census cases of one merged fix row) names its path set and command here;
    # rows without an executed reference are skipped unchanged, as for the full snapshot.
    ap.add_argument('--scope', help="the snapshot's path set when it is not every census case path")
    ap.add_argument('--command', help='the snapshot command when --scope is given')
    a = ap.parse_args()
    global COMMAND
    if a.scope:
        assert a.command, '--scope needs --command'
        COMMAND = a.command

    census = json.load(open(CENSUS, encoding='utf-8'))
    table = {t['id']: t for t in json.load(open(a.table, encoding='utf-8'))}
    snap = json.load(open(a.snapshot, encoding='utf-8-sig'))
    global STILL_GAP, UNJUDGED_GAP, ANCHOR_ID, COMMIT, TREE
    COMMIT = snap['compiler']['commit']
    assert snap['compiler']['sourceChanges'] is False, snap['compiler']
    TREE = subprocess.run(['git', 'rev-parse', COMMIT + '^{tree}'], capture_output=True, text=True,
                          check=True).stdout.strip()
    ANCHOR_ID = 'final-int-retriage-' + COMMIT[:9]
    STILL_GAP = 'retriage-' + COMMIT[:9] + '-still-reproduces'
    UNJUDGED_GAP = 'retriage-' + COMMIT[:9] + '-executed-not-judged-fixed'
    evidence = a.evidence_dir.rstrip('/') + '/snapshot.json'
    if a.apply:
        os.makedirs(a.evidence_dir, exist_ok=True)
        shutil.copyfile(a.snapshot, evidence)
    ev_sha = sha(a.snapshot)
    judged = [f for t in table.values() for f in t['refs'] + t['twins'] if f['class'] not in ('test-method', 'not-executed')]
    by_case = {}
    for f in judged:
        by_case[f['case']] = f
    passed = sum(1 for f in by_case.values() if f['class'] in ('ok', 'unsupported'))
    identity = {'sourceCommit': COMMIT, 'tree': TREE, 'compilerSha256': snap['compiler']['compilerSha256'],
                'assemblySha256': snap['engineBinary']['sha256'], 'driverSha256': sha(DRIVER),
                'verificationPolicy': 'shadow-assert', 'route': 'source'}
    anchor = {'id': ANCHOR_ID, **identity, 'command': COMMAND, 'evidencePath': evidence, 'evidenceSha256': ev_sha,
              'resultCounts': {'attempted': len(by_case), 'passed': passed, 'failed': len(by_case) - passed},
              'identityBefore': dict(identity), 'identityAfter': dict(identity), 'evidenceKind': 'member-evidence',
              'limitation': ('final re-triage of BORROW-FINAL-INTEGRATION-001 (FINAL-INT-12, BP-R168, BP-R257(d)): one in-process '
                             'borrow-matrix snapshot of ' + (a.scope or 'every census case path') + ' on the frozen candidate, shadow-assert '
                             'verification, native runs as oracle builds (poison-quarantine-v1). Counts are distinct '
                             'case references of applicable open rows, judged against their own headers (matrix judge; '
                             'corpus headers for corpus files); driverSha256 hashes ' + DRIVER + '. Test-method '
                             'references are executed by the PRECHECK full suite, not by this anchor.'),
              'routeProvenance': {'state': 'captured-source', 'physicalRoute': 'service-source',
                                  'identitySource': 'request',
                                  'qualification': 'in-process engine build and native execution of the frozen commit'}}
    anchors = [x for x in census['evidenceAnchors'] if x['id'] != ANCHOR_ID] + [anchor]
    census['evidenceAnchors'] = anchors
    cases = {c['id']: c for c in census['cases']}
    report = {'adjudicated': [], 'open-still': [], 'open-gaps': [], 'test-method-only': [], 'no-cases': []}

    def observation(f):
        out = {'accepted': 'accepted', 'rejected': 'rejected', 'internal': 'internal-error'}[f['outcome']]
        return {'phase': census['phase'], 'anchorId': ANCHOR_ID, 'caseId': f['case'],
                'inputSha256': cases[f['case']]['inputSha256'], **identity, 'command': COMMAND, 'outcome': out,
                'diagnosticIds': f['ids'], 'stage': None,
                'exitCode': f['exit'], 'evidencePath': evidence,
                'classificationArgument': f"judged {f['class']} against the case header ({f.get('judge')})"}

    for row in census['rows']:
        t = table.get(row['id'])
        if t is None:
            continue
        executed = [f for f in t['refs'] if f['class'] not in ('test-method', 'not-executed')]
        if not executed:
            report['test-method-only' if t['refs'] else 'no-cases'].append(row['id'])
            continue
        for f in executed:
            assert f['inputMatch'], (row['id'], f['case'])
            assert f['outcome'] != 'internal' or f['ids'], ('internal without id', row['id'], f['case'])
        unexecuted = [f for f in t['refs'] if f['class'] in ('test-method', 'not-executed')]
        other = [g for g in row['openGaps'] if g not in EXEC_GAPS and g not in (STILL_GAP, UNJUDGED_GAP)]
        fixed = t['verdict'] in ('FIXED', 'HOLDS')
        structural = []
        if row['censusKind'] == 'false-rejection' and row['partition'] != 'shrinkage':
            ca = row.get('contractArgument')
            if not ca or not ca.get('text') or not ca.get('path'):
                structural.append('safety-argument')
            if not row['unsafeTwinRefs'] or not all(x.get('reviewed') for x in row['unsafeTwinRefs']):
                structural.append('unsafe-twin')
        if row['censusKind'] != 'false-rejection' and not all(x.get('reviewed') for x in row['unsafeTwinRefs']):
            structural.append('unsafe-twin')  # an adjudicated row's twins are reviewed (ledger "unreviewed twin")
        if (row['id'].startswith(SPRINT_ONE) or row['sourceKey'].startswith(SPRINT_ONE)) and not row.get('contractRepair'):
            structural.append('contract-repair')
        keep = list(dict.fromkeys(other + (['current-execution-in-ledger'] if unexecuted else [])))
        obs = [observation(f) for f in executed]
        if fixed and not keep and not structural:
            if row['censusKind'] == 'soundness':
                obs = [o for o in obs if o['outcome'] == 'rejected']
                controls = [f['case'] for f in executed if f['outcome'] == 'accepted']
            else:
                controls = []
            row['status'] = 'adjudicated'
            row['openGaps'] = []
            row['observations'] = [o for o in row['observations'] if o['anchorId'] != ANCHOR_ID] + obs
            note = (f' Re-triage executor (FINAL-INT-12, final commit {COMMIT[:9]}, anchor {ANCHOR_ID}): '
                    f'{len(obs)} anchored observation(s), defect no longer reproduces'
                    + (f'; valid controls accepted as stated: {", ".join(controls)}' if controls else '') + '.')
            reason = row['mechanism'].get('reason') or ''
            if 'Re-triage executor (FINAL-INT-12' not in reason:
                row['mechanism']['reason'] = (reason + note).strip()
            report['adjudicated'].append(row['id'])
        else:
            row['observations'] = [o for o in row['observations'] if o['anchorId'] != ANCHOR_ID] + obs
            # A defect that the execution shows reproducing gets STILL_GAP; an executed row whose cases can not be
            # judged fixed (no verdict header, a different located diagnostic) gets the weaker UNJUDGED_GAP.
            v = t['verdict']
            # An accepted program against a rejecting header reproduces the defect of a soundness or diagnostic row;
            # for a historical or unclassified row it is a stale expectation header, judged only.
            reproduces = (('wrong-code' in v.lower() and row['censusKind'] in ('soundness', 'diagnostic-stage'))
                          or v.startswith(('INTERNAL-ON', 'STILL-', 'ACCEPTED-NO', 'TWIN-'))
                          or (row['censusKind'] == 'false-rejection' and 'false-rejection' in v))
            label = [] if fixed else [STILL_GAP if reproduces else UNJUDGED_GAP]
            row['openGaps'] = list(dict.fromkeys(keep + structural + label))
            assert row['openGaps'], row['id']
            report['open-still' if not fixed else 'open-gaps'].append(row['id'])

    acc = census['provisionalAccounting']
    open_rows = [r for r in census['rows'] if r['applicability']['state'] != 'non-census' and r['status'] == 'open']
    acc['applicableOpenSourceRows'] = len(open_rows)
    acc['linkedOpenObligationIds'] = len({x for r in open_rows for x in r['applicability']['censusRefs']})
    for k, v in report.items():
        print(k, len(v))
    if a.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')
        json.dump(report, open(a.evidence_dir.rstrip('/') + '/retriage-report.json', 'w', encoding='utf-8'), indent=1)
    else:
        json.dump(report, open('.buk/retriage/dry-report.json', 'w', encoding='utf-8'), indent=1)


main()
