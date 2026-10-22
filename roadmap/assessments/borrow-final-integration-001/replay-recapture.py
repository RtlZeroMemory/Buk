"""BORROW-FINAL-INTEGRATION-001: the BP-R234a/BP-R234b re-capture of the bounded replay collection.

Usage (integration worktree root, after the retaining test ran on the frozen tree):

    python roadmap/assessments/borrow-final-integration-001/replay-recapture.py \
        --artifacts .buk/test-artifacts/br-<id> --trx .buk/test-results/<id>/<file>.trx --test-log <log>

Writes, under roadmap/assessments/borrow-baseline-001/evidence/:
- replay-final-integration/: the actual collection of the 25 bounded cases (run 'replay-final-integration'), byte
  copies of the retaining test's artifacts and its TRX;
- replay-final-integration-faults/: the synthetic fault fixture (run 'replay-final-integration-faults', BP-R234b (2)):
  a copy of the actual run in which failure classes the actual run no longer contains are injected with raw facts
  the canonical judge assigns that class to (two wrong-code, two internal-error), and whose TRX copy records the
  retaining Fact as failed. The consumer tests use it to prove the consumer refuses every failure class; the
  actual run proves the actual collection enters the ledger;
- replay-run-manifest-<sha8>.json: the historical manifest (original-replay-run-manifest-7308e3f5.json, unchanged and
  kept) plus the two runs, named by its own SHA-256 prefix.
Every file is a byte copy or a deterministic rewrite; the script prints the manifest path and hash.
"""
import argparse
import collections
import copy
import hashlib
import json
import os
import re
import shutil

EV = 'roadmap/assessments/borrow-baseline-001/evidence'
OLD_MANIFEST = f'{EV}/original-replay-run-manifest-7308e3f5.json'
COMMAND = ("pwsh ./tools/buk.ps1 test -Filter 'FullyQualifiedName~all twenty five assessment source outcomes are "
           "retained before replay assertions'")
# Injected classes (BP-R234b (2)): each rewrites a case the actual run judges ok and that expects a rejection.
INJECT = [
    ('roadmap/assessments/borrow-baseline-001/fallible-probes/join-a-p-assign.buk', 'wrong-code'),
    ('roadmap/assessments/borrow-baseline-001/fallible-probes/join-b-tk2.buk', 'wrong-code'),
    ('roadmap/assessments/borrow-baseline-001/fallible-probes/join-a-p-letty.buk', 'internal-error'),
    ('roadmap/assessments/borrow-baseline-001/fallible-probes/join-b-tk3.buk', 'internal-error'),
]
SYNTHETIC_FAILURE = 'MIR062 synthetic internal failure injected by the BP-R234b consumer fault fixture'


def sha(path):
    return hashlib.sha256(open(path, 'rb').read()).hexdigest()


def dump(path, value):
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(json.dumps(value, indent=2, ensure_ascii=False) + '\n')


def replay_passed(record):
    return record['class'] in ('ok', 'unsupported') and record.get('knownFailure') is None


def case_facts(records):
    out = []
    for r in records:
        ids = [d['id'] for d in r.get('diagnostics') or []]
        ids += [m for m in re.findall(r'(?<![A-Za-z0-9])(?:MIR|HIR|CGN|SEM|LNK|PRJ)[0-9]{3}(?![0-9])', r.get('failure') or '')
                if m not in ids]
        out.append({'caseId': r['id'], 'inputSha256': r['inputSha256'], 'outcome': r['outcome'], 'oracleClass': r['class'],
                    'nativeExit': r.get('runExit'), 'snapshotStage': r.get('stage'), 'compilerPhase': None,
                    'diagnosticIds': ids, 'diagnosticIdEvidence': 'retained snapshot.diagnostics', 'failure': r.get('failure')})
    return out


def trx_counts(path):
    text = open(path, encoding='utf-8-sig').read()
    m = re.search(r'<Counters ([^>]*)/>', text)
    attrs = dict(re.findall(r'(\w+)="(\d+)"', m.group(1)))
    return {'attempted': int(attrs['executed']), 'passed': int(attrs['passed']),
            'failed': int(attrs['failed']) + int(attrs['error']) + int(attrs['aborted']) + int(attrs['timeout']),
            'skipped': int(attrs['notExecuted'])}


def failed_trx(source, target):
    """The retaining Fact recorded as failed: summary, counters and the one result agree (harness TRX reader)."""
    text = open(source, encoding='utf-8-sig').read()
    text = re.sub(r'(<ResultSummary outcome=")[A-Za-z]+(")', r'\1Failed\2', text, count=1)
    text = re.sub(r'(<Counters [^>]*\bpassed=")1(")', r'\g<1>0\2', text, count=1)
    text = re.sub(r'(<Counters [^>]*\bfailed=")0(")', r'\g<1>1\2', text, count=1)
    assert text.count('outcome="Passed"') == 1, 'expected one passed result'
    text = text.replace('outcome="Passed"', 'outcome="Failed"')
    open(target, 'w', encoding='utf-8', newline='').write(text)


def run_entry(run_id, phase, payload, records, directory, trx, command):
    identity = payload['identityBefore']
    classes = collections.Counter(r['class'] for r in records)
    passed = sum(1 for r in records if replay_passed(r))
    artifacts = [{'path': f'{directory}/{name}', 'sha256': sha(os.path.join(directory, name))}
                 for name in sorted(os.listdir(directory)) if os.path.isfile(os.path.join(directory, name))]
    return {
        'id': run_id, 'phase': phase, 'command': command,
        **{k: identity[k] for k in ('sourceCommit', 'tree', 'compilerSha256', 'assemblySha256', 'driverSha256',
                                    'verificationPolicy', 'route')},
        'identityBefore': payload['identityBefore'], 'identityAfter': payload['identityAfter'],
        'evidencePath': f'{directory}/replay-evidence.json', 'evidenceSha256': sha(f'{directory}/replay-evidence.json'),
        'resultCounts': trx_counts(trx),
        'caseResultCounts': {'attempted': len(records), 'passed': passed, 'failed': len(records) - passed},
        'caseClassCounts': dict(sorted(classes.items())), 'validationFailures': payload['validationFailures'],
        'sourceNativeVerdictPassed': passed == len(records), 'replayResult': payload['replayResult'],
        'caseFacts': case_facts(records), 'artifacts': artifacts,
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--artifacts', required=True)
    ap.add_argument('--trx', required=True)
    ap.add_argument('--test-log', required=True)
    a = ap.parse_args()
    src = a.artifacts
    real = f'{EV}/replay-final-integration'
    faults = f'{EV}/replay-final-integration-faults'
    os.makedirs(real, exist_ok=True)
    os.makedirs(faults, exist_ok=True)
    for name in ('metadata-before.json', 'metadata-before.log', 'metadata-after.json', 'metadata-after.log',
                 'before.json', 'after.json', 'compare.log', 'snapshot.log', 'replay-evidence.json'):
        shutil.copyfile(os.path.join(src, name), os.path.join(real, name))
    for name in ('snapshot.json', 'engine.json', 'engine.log', 'execution-identity.json', 'inputs.json', 'plan.json'):
        shutil.copyfile(os.path.join(src, 'snapshot', name), os.path.join(real, name))
    for name in sorted(os.listdir(os.path.join(src, 'snapshot', 'cases'))):
        shutil.copyfile(os.path.join(src, 'snapshot', 'cases', name, 'outcome.json'),
                        os.path.join(real, f'outcome-{name}.json'))
    shutil.copyfile(a.trx, os.path.join(real, 'tests.trx'))
    shutil.copyfile(a.test_log, os.path.join(real, 'test.log'))
    payload = json.load(open(f'{real}/replay-evidence.json', encoding='utf-8'))
    snapshot = json.load(open(f'{real}/snapshot.json', encoding='utf-8'))
    assert payload['snapshotSha256'] == sha(f'{real}/snapshot.json')
    assert payload['cases'] == snapshot['cases'] and payload['collectionResult'] == 'passed'

    # synthetic fault fixture
    fsnap = copy.deepcopy(snapshot)
    by_id = {r['id']: r for r in fsnap['cases']}
    for case_id, cls in INJECT:
        r = by_id[case_id]
        assert r['class'] == 'ok' and r['outcome'] == 'rejected' and r['expected']['kind'] == 'verdict', case_id
        r['diagnostics'] = []
        if cls == 'wrong-code':
            r['outcome'], r['runExit'], r['failure'] = 'accepted', 42, None
        else:
            r['outcome'], r['runExit'], r['failure'] = 'internal', None, SYNTHETIC_FAILURE
        r['class'] = cls
    dump(f'{faults}/snapshot.json', fsnap)
    fpay = copy.deepcopy(payload)
    fpay['phase'] = 'synthetic-fault-fixture'
    fpay['cases'] = fsnap['cases']
    fpay['snapshotSha256'] = sha(f'{faults}/snapshot.json')
    passed = sum(1 for r in fsnap['cases'] if replay_passed(r))
    fpay['caseResultCounts'] = {'attempted': len(fsnap['cases']), 'passed': passed, 'failed': len(fsnap['cases']) - passed}
    fpay['replayFailures'] = [r['id'] + ': ' + r['class'] for r in fsnap['cases'] if not replay_passed(r)]
    fpay['replayResult'] = 'failed'
    fpay['syntheticInjection'] = [{'caseId': c, 'class': k} for c, k in INJECT]
    dump(f'{faults}/replay-evidence.json', fpay)
    for name in ('metadata-before.json', 'metadata-after.json'):
        shutil.copyfile(os.path.join(real, name), os.path.join(faults, name))
    failed_trx(a.trx, f'{faults}/tests.trx')

    manifest = json.load(open(OLD_MANIFEST, encoding='utf-8'))
    manifest['runs'] = manifest['runs'] + [
        run_entry('replay-final-integration', 'final-integration', payload, snapshot['cases'], real, f'{real}/tests.trx',
                  COMMAND),
        run_entry('replay-final-integration-faults', 'synthetic-fault-fixture', fpay, fsnap['cases'], faults,
                  f'{faults}/tests.trx',
                  COMMAND + ' (fault fixture: replay-recapture.py, BP-R234b)'),
    ]
    manifest['finalIntegrationRecapture'] = (
        'BP-R234a/BP-R234b: the collection re-captured on the final integration tree as run replay-final-integration; '
        'replay-final-integration-faults is its synthetic fault fixture (injected wrong-code and internal-error raw '
        'facts, failed TRX copy), used only by the consumer tests. replay-path-repair stays the historical run.')
    tmp = f'{EV}/replay-run-manifest.tmp.json'
    dump(tmp, manifest)
    h = sha(tmp)
    final = f'{EV}/replay-run-manifest-{h[:8]}.json'
    os.replace(tmp, final)
    print(final, h)
    for r in manifest['runs'][-2:]:
        print(r['id'], r['resultCounts'], r['caseResultCounts'], r['caseClassCounts'])


if __name__ == '__main__':
    main()
