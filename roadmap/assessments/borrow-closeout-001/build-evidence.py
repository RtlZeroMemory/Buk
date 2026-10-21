"""BORROW-CLOSEOUT-001 CENSUS-TRIAGE: project the executed runs into committed, compact evidence.

Run from the worktree root after the runs listed in evidence/README.md:

    python roadmap/assessments/borrow-closeout-001/build-evidence.py <trx> [<trx> ...]

Reads the private run directories (.buk/triage/snap*, native*.json) and the TRX files named on the
command line, and writes:
- evidence/cases.json: per executed case its oracle-build outcome (accepted/rejected/internal), exit,
  oracle failure marker, diagnostic IDs with positions, matrix class, the corpus-header match where the
  case is a corpus file, and the ordinary native exit;
- evidence/tests.json: per test method of the selections its TRX outcome;
- evidence/row-cases.json: executed successor and probe cases for rows that cite none;
- evidence/identity.json: commit, tree, compiler image hash and the SHA-256 of every raw input.
"""
import hashlib
import json
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

HERE = 'roadmap/assessments/borrow-closeout-001/'
OUT = HERE + 'evidence/'
os.makedirs(OUT, exist_ok=True)


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True).stdout.strip()


def corpus_header(path):
    header = {'mode': None, 'exit': None, 'errors': []}
    for line in open(path, encoding='utf-8').read().split('\n'):
        text = line.strip()
        if not text:
            continue
        if not text.startswith('//'):
            break
        match = re.match(r'//\s*(corpus|expect-exit|expect-error):\s*(.*)$', text)
        if not match:
            continue
        key, value = match.groups()
        if key == 'corpus':
            header['mode'] = value.strip()
        elif key == 'expect-exit':
            header['exit'] = int(value.strip())
        else:
            m = re.match(r'([A-Z]+[0-9]{3})(?:\s*@\s*(?:(\S+):)?(\d+):(\d+))?', value.strip())
            header['errors'].append((m.group(1), (int(m.group(3)), int(m.group(4))) if m.group(3) else None))
    if header['mode'] == 'run' and header['exit'] is None:
        header['exit'] = 42
    return header


raw = {}
cases = {}
for run, suffix in (('.buk/triage/snap', ''), ('.buk/triage/snap2', ''), ('.buk/triage/snap2pa', '#published-artifact')):
    path = run + '/snapshot.json'
    if not os.path.exists(path):
        continue
    raw[path] = sha(path)
    snapshot = json.load(open(path, encoding='utf-8-sig'))
    for case in snapshot['cases']:
        diagnostics = case.get('diagnostics') or []
        record = {'outcome': case.get('outcome'), 'exit': case.get('runExit'), 'failure': case.get('failure'),
                  'ids': [d.get('id') for d in diagnostics],
                  'positions': ['%s@%s:%s' % (d.get('id'), (d.get('position') or {}).get('line'), (d.get('position') or {}).get('column'))
                                for d in diagnostics if isinstance(d.get('position'), dict)],
                  'class': case.get('class'), 'run': run}
        full = case['id']
        if full.startswith('tests/corpus/') and os.path.isfile(full):
            header = corpus_header(full)
            if header['mode'] == 'run':
                ok = record['outcome'] == 'accepted' and str(record['exit']) == str(header['exit']) and not record['failure']
                record['corpus'] = 'match' if ok else 'MISMATCH(run %s)' % header['exit']
            elif header['mode'] == 'fail':
                want = sorted(e[0] for e in header['errors'])
                ok = record['outcome'] == 'rejected' and sorted(record['ids']) == want
                for e, at in header['errors']:
                    if at and ('%s@%s:%s' % (e, at[0], at[1])) not in record['positions']:
                        ok = False
                record['corpus'] = 'match' if ok else 'MISMATCH(fail %s)' % ','.join(want)
        cases[full + suffix] = record
for path in ('.buk/triage/native.json', '.buk/triage/native2.json'):
    if os.path.exists(path):
        raw[path] = sha(path)
        for key, value in json.load(open(path, encoding='utf-8'))['cases'].items():
            if key in cases:
                cases[key]['native'] = value['native'] + (':%s' % value['exit'] if value['native'] == 'ran' else '')
json.dump(cases, open(OUT + 'cases.json', 'w', encoding='utf-8', newline='\n'), indent=0, sort_keys=True)

ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
tests = {}
for trx in sys.argv[1:]:
    raw[trx] = sha(trx)
    root = ET.parse(trx).getroot()
    for result in root.iter('{%s}UnitTestResult' % ns['t']):
        name = result.get('testName')
        outcome = result.get('outcome')
        previous = tests.get(name)
        tests[name] = outcome if previous in (None, outcome) else previous + '/' + outcome
json.dump(tests, open(OUT + 'tests.json', 'w', encoding='utf-8', newline='\n'), indent=0, sort_keys=True)

rowcases = json.load(open('.buk/triage/backlog-map.json'))
rowcases.update({
    'internal/closure-await-nonsuspends-HIR079': sorted('tests/corpus/fail/callable-execution/' + f for f in os.listdir('tests/corpus/fail/callable-execution')),
    'internal/opaque-call-result-field-return-MIR056': ['tests/corpus/fail/borrow-core/opaque-call-result-field-return.buk']
    + sorted('tests/corpus/run/borrow-core/' + f for f in os.listdir('tests/corpus/run/borrow-core') if f.startswith('view-struct-call-result-token-field')),
    'internal/view-replace-allocation-backed-holder-MIR062': sorted('roadmap/assessments/borrow-core-001/members/' + f
                                                                    for f in os.listdir('roadmap/assessments/borrow-core-001/members') if f.startswith('tv20-') and f.endswith('.buk')),
    'internal/imported-generic-pattern-lent-view-CMP001': ['roadmap/assessments/borrow-core-001/members/tv19b-imported-generic-change-receiver-unused-binding-CMP001',
                                                           'roadmap/assessments/borrow-core-001/members/tv19b-imported-generic-change-receiver-unused-binding-CMP001#published-artifact'],
    'diagnostic/sf-default-body-application-unlocated': ['tests/borrow-matrix/total-verify/tv4-sf-default-stated-violated',
                                                         'tests/borrow-matrix/total-verify/tv4-sf-default-stated-violated#published-artifact'],
    'soundness/era1-n9-list-token-for-take': sorted('tests/corpus/fail/view-write-landing/' + f for f in os.listdir('tests/corpus/fail/view-write-landing')
                                                    if f.startswith(('list-token-', 'smalllist-token-'))),
    'member-observation/SOLVER/C20-named-local-callable-MIR051': ['tests/fixtures/borrow-baseline/c20-take-callable-field.buk'],
})
json.dump(rowcases, open(OUT + 'row-cases.json', 'w', encoding='utf-8', newline='\n'), indent=1, sort_keys=True)

compiler = 'src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.dll'
# The runs executed the compiler built from the final-integration head; the triage commits add only records.
EXECUTED = '9d4f8c57f'
identity = {'commit': git('rev-parse', EXECUTED), 'tree': git('rev-parse', EXECUTED + '^{tree}'),
            'sourceUnchangedSince': not git('diff', '--name-only', EXECUTED, '--', 'src', 'lib', 'tests'),
            'compilerImage': compiler, 'compilerSha256': sha(compiler), 'verification': 'shadow-assert (BP-R142)',
            'runtimeOracle': 'poison-quarantine-v1 (the matrix engine builds every case with it, BP-R139)',
            'rawInputs': raw}
json.dump(identity, open(OUT + 'identity.json', 'w', encoding='utf-8', newline='\n'), indent=1, sort_keys=True)
print(len(cases), 'cases;', len(tests), 'test results')
