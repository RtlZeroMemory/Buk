"""BORROW-FINAL-INTEGRATION-001 FROZEN-3: surface 3 r4 P3-1, the published-artifact pin of the BP-R245 DIAG row.

Run from the integration worktree root, after a one-case snapshot of the matrix pair in published-artifact mode on
the clean candidate commit:

    pwsh ./tools/borrow-matrix.ps1 snapshot -Path tests/borrow-matrix/bp-r245/sf-collect-view-items-write \
        -LibraryMode published-artifact -Output <dir>   (BUK_VERIFY=shadow-assert, BUK_RUNTIME_ORACLE=poison-quarantine-v1)
    python roadmap/assessments/borrow-final-integration-001/p3-1-census.py --snapshot <dir>/snapshot.json [--apply]

`diagnostic/bp-r245-collect-view-items-write-published-unlocated` had no case reference, so the final re-triage never
executed it. This script pins the matrix pair as its census case (kind source-path: the ledger re-projects the
census in the default library mode; the execution mode is recorded in the command and the limitation), copies the
snapshot (LF) into evidence/p3-1-<commit9>/ as one hash-pinned anchor, and records the anchored observation. The row
closes (`adjudicated`) only when the published-artifact run is rejected with SEM202 located in consumer/main.buk (the
row's defect was the unlocated report, FINAL-FIX-4 ace009db4); otherwise it is left open and the script fails.
Dry run unless --apply. Idempotent.
"""
import argparse
import hashlib
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
ROW = 'diagnostic/bp-r245-collect-view-items-write-published-unlocated'
CASE = 'tests/borrow-matrix/bp-r245/sf-collect-view-items-write'
DRIVER = 'tools/borrow-matrix.ps1'
EVIDENCE_ROOT = 'roadmap/assessments/borrow-final-integration-001/evidence/'
COMMAND = ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + CASE + ' -LibraryMode published-artifact -Output '
           '.buk/fi13/p31-snap (BUK_VERIFY=shadow-assert, BUK_RUNTIME_ORACLE=poison-quarantine-v1)')


def sha_bytes(data):
    return hashlib.sha256(data).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True).stdout.strip()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--snapshot', required=True)
    ap.add_argument('--apply', action='store_true')
    a = ap.parse_args()
    census = json.load(open(CENSUS, encoding='utf-8'))
    rows = {r['id']: r for r in census['rows']}
    cases = {c['id']: c for c in census['cases']}
    row = rows[ROW]
    raw = open(a.snapshot, 'rb').read().replace(b'\r\n', b'\n')
    snap = json.loads(raw.decode('utf-8-sig'))
    commit = snap['compiler']['commit']
    assert snap['compiler']['sourceChanges'] is False, snap['compiler']
    tree = git('rev-parse', commit + '^{tree}')
    anchor_id = 'final-int-p3-1-' + commit[:9]
    evidence = EVIDENCE_ROOT + 'p3-1-' + commit[:9] + '/snapshot.json'
    report = []

    # The census case, from the borrow-matrix census projection (source-path, as the ledger re-projects it).
    proj_dir = '.buk/census'
    os.makedirs(proj_dir, exist_ok=True)
    with open(proj_dir + '/p3-1-paths.json', 'w', encoding='utf-8', newline='\n') as handle:
        json.dump([], handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {CASE} -CensusPaths {proj_dir}/p3-1-paths.json '
                    f'-Output {proj_dir}/p3-1-projection.json'], check=True, capture_output=True)
    with open(proj_dir + '/p3-1-projection.json', encoding='utf-8-sig') as handle:
        entry = {c['id']: c for c in json.load(handle)['cases']}[CASE]
    assert entry['kind'] == 'source-path' and not entry['header']['problems'], entry
    if CASE not in cases:
        census['cases'].append({'id': CASE, 'kind': entry['kind'], 'path': CASE, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'],
                                'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 run -Path ' + CASE
                                                       + ' -LibraryMode published-artifact',
                                'route': 'source', 'execution': None})
        cases[CASE] = census['cases'][-1]
        report.append('case ' + CASE)
    if CASE not in row['caseRefs']:
        row['caseRefs'].append(CASE)
        report.append('ref ' + CASE)

    # The executed record: published-artifact, rejected SEM202, located in the consumer.
    [rec] = [c for c in snap['cases'] if c['id'] == CASE]
    assert rec['inputSha256'] == cases[CASE]['inputSha256'], 'input drift'
    assert rec['mode'] == 'published-artifact' and rec['execution']['sourceUnavailable'] is True, rec['execution']
    ids = [d['id'] for d in rec['diagnostics']]
    located = [d for d in rec['diagnostics']
               if d['id'] == 'SEM202' and d['position'] and d['position']['path'] == 'consumer/main.buk'
               and all(r['position'] for r in d['related'])]
    fixed = rec['outcome'] == 'rejected' and ids == ['SEM202'] and len(located) == 1 and rec['class'] == 'ok'
    pos = located[0]['position'] if located else None

    identity = {'sourceCommit': commit, 'tree': tree, 'compilerSha256': snap['compiler']['compilerSha256'],
                'assemblySha256': snap['engineBinary']['sha256'], 'driverSha256': sha_bytes(open(DRIVER, 'rb').read()),
                'verificationPolicy': 'shadow-assert', 'route': 'source'}
    anchor = {'id': anchor_id, **identity, 'command': COMMAND, 'evidencePath': evidence,
              'evidenceSha256': sha_bytes(raw),
              'resultCounts': {'attempted': 1, 'passed': 1 if rec['class'] == 'ok' else 0,
                               'failed': 0 if rec['class'] == 'ok' else 1},
              'identityBefore': dict(identity), 'identityAfter': dict(identity), 'evidenceKind': 'member-evidence',
              'limitation': ('surface 3 r4 P3-1 (FINAL-INT-13): one in-process borrow-matrix snapshot of the BP-R245 '
                             'matrix pair in published-artifact library mode (the consumer sees Probe.Lib only as its '
                             'artifact, sourceUnavailable) on the clean candidate commit, shadow-assert verification, '
                             'oracle builds (poison-quarantine-v1); route "source" names the in-process engine built '
                             'from that commit. driverSha256 hashes ' + DRIVER + '.'),
              'routeProvenance': {'state': 'captured-source', 'physicalRoute': 'service-source',
                                  'identitySource': 'request',
                                  'qualification': 'in-process engine build and native execution of the frozen commit'}}
    census['evidenceAnchors'] = [x for x in census['evidenceAnchors'] if x['id'] != anchor_id] + [anchor]
    obs = {'phase': census['phase'], 'anchorId': anchor_id, 'caseId': CASE, 'inputSha256': rec['inputSha256'],
           **identity, 'command': COMMAND, 'outcome': {'accepted': 'accepted', 'rejected': 'rejected',
                                                       'internal': 'internal-error'}[rec['outcome']],
           'diagnosticIds': ids, 'stage': None, 'exitCode': rec['runExit'], 'evidencePath': evidence,
           'classificationArgument': ('judged ' + rec['class'] + ' against the case header (matrix judge); '
                                      'published-artifact SEM202 located at '
                                      + (f"{pos['path']} {pos['line']}:{pos['column']}" if pos else 'no position')
                                      + ', every related span positioned')}
    row['observations'] = [o for o in row['observations'] if o['anchorId'] != anchor_id] + [obs]
    if fixed:
        row['status'] = 'adjudicated'
        row['openGaps'] = []
        note = (f' Closed by P3-1 (surface 3 r4, FINAL-INT-13, commit {commit[:9]}, anchor {anchor_id}): the '
                f'published-artifact run of {CASE} is rejected with SEM202 located at consumer/main.buk '
                f"{pos['line']}:{pos['column']} and every related span positioned (FINAL-FIX-4 ace009db4 restores the "
                'in-process consumer locations).')
        if 'Closed by P3-1' not in row['mechanism']['reason']:
            row['mechanism']['reason'] += note
        report.append('adjudicated ' + ROW)
    else:
        report.append('NOT FIXED ' + ROW + ' ' + json.dumps(ids))

    acc = census['provisionalAccounting']
    acc['sourceRows'] = len(census['rows'])
    acc['canonicalCases'] = len(census['cases'])
    open_rows = [r for r in census['rows'] if r['applicability']['state'] != 'non-census' and r['status'] == 'open']
    acc['applicableOpenSourceRows'] = len(open_rows)
    acc['linkedOpenObligationIds'] = len({x for r in open_rows for x in r['applicability']['censusRefs']})
    print('\n'.join(report) or 'no change')
    if a.apply:
        os.makedirs(os.path.dirname(evidence), exist_ok=True)
        with open(evidence, 'wb') as handle:
            handle.write(raw)
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')
    if not fixed:
        raise SystemExit(1)


main()
