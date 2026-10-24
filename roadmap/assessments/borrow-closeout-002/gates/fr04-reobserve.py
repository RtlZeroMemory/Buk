"""BORROW-CLOSEOUT-002 (CO-INT): refresh the executed observations of one adjudicated row whose pins a member
re-pinned, by script.

Run from the integration worktree root, after the scoped snapshot (.buk/gates/fr04-snap.ps1):

    python roadmap/assessments/borrow-closeout-002/gates/fr04-reobserve.py [--apply]

soundness/fr04-element-read-after-in-body-write was adjudicated by the FINAL-INT re-triage; C4b (fae683520)
re-pinned its five cases (the rejection moved to the caller), so merge-census.py sent the row's observations to
history as stale and the ledger refuses an adjudicated row with no executed observation. This script writes fresh
observations for the row from the scoped snapshot, in the re-triage executor's own format (one evidence anchor,
the snapshot written LF-normalized into the evidence directory and hashed over those bytes). It never sets
`adjudicated` (BP-R90): the row
already holds that status; only its observations are refreshed, and only if every case still rejects with its
header's diagnostics. Dry run unless --apply. Idempotent.
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
ROW_ID = 'soundness/fr04-element-read-after-in-body-write'
SNAPSHOT = '.buk/retriage/fr04-snap/snapshot.json'
COMMAND = ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path <the five fr04 case paths> '
           '-Output .buk/retriage/fr04-snap (BUK_VERIFY=shadow-assert, BUK_RUNTIME_ORACLE=poison-quarantine-v1)')
DRIVER = 'tools/borrow-matrix.ps1'


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def expected_ids(path):
    ids = []
    for line in open(path, encoding='utf-8').read().split('\n'):
        m = re.match(r'^// expect-error: *([A-Z]+[0-9]{3})', line.rstrip('\r'))
        if m:
            ids.append(m.group(1))
    return ids


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--apply', action='store_true')
    a = ap.parse_args()
    census = json.load(open(CENSUS, encoding='utf-8'))
    snap = json.load(open(SNAPSHOT, encoding='utf-8-sig'))
    commit = snap['compiler']['commit']
    assert snap['compiler']['sourceChanges'] is False, snap['compiler']
    tree = subprocess.run(['git', 'rev-parse', commit + '^{tree}'], capture_output=True, text=True,
                          check=True).stdout.strip()
    anchor_id = 'closeout-retriage-' + commit[:9]
    evidence_dir = 'roadmap/assessments/borrow-closeout-002/gates/evidence/retriage-' + commit[:9]
    evidence = evidence_dir + '/snapshot.json'
    identity = {'sourceCommit': commit, 'tree': tree, 'compilerSha256': snap['compiler']['compilerSha256'],
                'assemblySha256': snap['engineBinary']['sha256'], 'driverSha256': sha(DRIVER),
                'verificationPolicy': 'shadow-assert', 'route': 'source'}
    row = next(r for r in census['rows'] if r['id'] == ROW_ID)
    assert row['status'] == 'adjudicated', row['status']
    cases = {c['id']: c for c in census['cases']}
    by_id = {c['id']: c for c in snap['cases']}
    obs = []
    for ref in row['caseRefs']:
        s = by_id[ref]
        assert s['outcome'] == 'rejected', (ref, s['outcome'])
        got = [d['id'] for d in s.get('diagnostics') or []]
        for want in expected_ids(ref):
            assert want in got, (ref, want, got)
        pin = cases[ref]['inputSha256']
        assert pin in (s.get('inputSha256'), s.get('wholeInputSha256')), (ref, pin, s.get('inputSha256'))
        obs.append({'phase': census['phase'], 'anchorId': anchor_id, 'caseId': ref, 'inputSha256': pin,
                    **identity, 'command': COMMAND, 'outcome': 'rejected', 'diagnosticIds': got,
                    'stage': None, 'exitCode': s.get('runExit'), 'evidencePath': evidence,
                    'classificationArgument': 'judged ok against the case header (corpus:fail)'})
    # The evidence file is committed with eol=lf; hash and write the LF-normalized bytes so the anchor
    # matches the committed blob on any checkout.
    ev_bytes = open(SNAPSHOT, 'rb').read().replace(b'\r\n', b'\n')
    anchor = {'id': anchor_id, **identity, 'command': COMMAND, 'evidencePath': evidence,
              'evidenceSha256': hashlib.sha256(ev_bytes).hexdigest(),
              'resultCounts': {'attempted': len(obs), 'passed': len(obs), 'failed': 0},
              'identityBefore': dict(identity), 'identityAfter': dict(identity),
              'evidenceKind': 'member-evidence',
              'limitation': ('BORROW-CLOSEOUT-002 CO-INT re-observation of ' + ROW_ID + ' after C4b (fae683520) '
                             're-pinned its cases: one in-process borrow-matrix snapshot of the row\'s five cases '
                             'on the merged tree, shadow-assert verification, native runs as oracle builds '
                             '(poison-quarantine-v1); judged against the corpus headers. The row keeps the '
                             'adjudicated status the FINAL-INT re-triage wrote; only its observations refresh.'),
              'routeProvenance': {'state': 'captured-source', 'physicalRoute': 'service-source',
                                  'identitySource': 'request',
                                  'qualification': 'in-process engine build and native execution of the merged commit'}}
    census['evidenceAnchors'] = [x for x in census['evidenceAnchors'] if x['id'] != anchor_id] + [anchor]
    row['observations'] = [o for o in row.get('observations') or [] if o['anchorId'] != anchor_id] + obs
    note = (f' Re-observed by CO-INT after the C4b re-pin (commit {commit[:9]}, anchor {anchor_id}): '
            f'{len(obs)} anchored observation(s), every case still rejected at the caller.')
    if 'Re-observed by CO-INT' not in (row['mechanism'].get('reason') or ''):
        row['mechanism']['reason'] = ((row['mechanism'].get('reason') or '') + note).strip()
    print('row', ROW_ID, 'observations', len(obs), 'anchor', anchor_id)
    if a.apply:
        os.makedirs(evidence_dir, exist_ok=True)
        with open(evidence, 'wb') as handle:
            handle.write(ev_bytes)
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')
        print('applied')


main()
