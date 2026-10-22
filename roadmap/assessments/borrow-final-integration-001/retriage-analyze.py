"""Re-triage analysis (read-only): join the census rows with the frozen-tree snapshot.

python roadmap/assessments/borrow-final-integration-001/retriage-analyze.py <snapshot.json> <out.json>
Prints counts and every BLOCKER candidate; writes the per-row table.
"""
import collections
import json
import re
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EXEC_GAPS = {'current-execution', 'current-execution-in-ledger', 'integration-executed-observation'}
DEFECT = {'wrong-code', 'false-rejection', 'wrong-diagnostic', 'internal-error', 'twin-mismatch', 'tool-error',
          'known-failure'}

census = json.load(open(CENSUS, encoding='utf-8'))
snap = json.load(open(sys.argv[1], encoding='utf-8-sig'))
obs = {c['id']: c for c in snap['cases']}
cases = {c['id']: c for c in census['cases']}


def corpus_header(path):
    mode, exitc, errors = None, 42, []
    for line in open(path, encoding='utf-8').read().split(chr(10)):
        m = re.match(r'^// (corpus|expect-exit|expect-error): *(.*)$', line.rstrip(chr(13)))
        if not m:
            continue
        k, v = m.group(1), m.group(2).strip()
        if k == 'corpus':
            mode = v
        elif k == 'expect-exit':
            exitc = int(v)
        else:
            mm = re.match(r'^([A-Z]+[0-9]{3})(?: *@ *([0-9]+):([0-9]+))?', v)
            errors.append((mm.group(1), int(mm.group(2)) if mm.group(2) else None, int(mm.group(3)) if mm.group(3) else None))
    return mode, exitc, errors


def corpus_class(path, o):
    mode, exitc, errors = corpus_header(path)
    if o['outcome'] == 'internal':
        return 'internal-error', mode
    if mode == 'run':
        if o['outcome'] != 'accepted':
            return 'false-rejection', mode
        return ('ok' if o.get('runExit') == exitc else 'wrong-exit'), mode
    if mode == 'check':
        return ('ok' if o['outcome'] == 'accepted' else 'false-rejection'), mode
    if mode == 'fail':
        if o['outcome'] == 'accepted':
            return 'wrong-code', mode
        got = sorted((d['id'], (d.get('position') or {}).get('line'), (d.get('position') or {}).get('column'))
                     for d in o.get('diagnostics') or [])
        exp = sorted(errors)
        if len(got) != len(exp):
            return 'wrong-diagnostic', mode
        for (gi, gl, gc), (ei, el, ec) in zip(sorted(got), exp):
            if gi != ei or (el is not None and (gl, gc) != (el, ec)):
                return 'wrong-diagnostic', mode
        return 'ok', mode
    return 'no-verdict', mode


def fact(cid):
    c = cases[cid]
    if c['kind'] == 'test-method':
        return {'case': cid, 'kind': 'test-method', 'class': 'test-method'}
    o = obs.get(c['path'])
    if o is None:
        return {'case': cid, 'kind': c['kind'], 'class': 'not-executed'}
    if o['outcome'] == 'tool-error':
        return {'case': cid, 'kind': c['kind'], 'class': 'not-executed', 'toolError': (o.get('failure') or '')[:200]}
    cls, judge = o['class'], 'matrix'
    if cls == 'no-verdict' and c['path'].startswith('tests/corpus/') and c['path'].endswith('.buk'):
        cls, mode = corpus_class(c['path'], o)
        judge = 'corpus:' + str(mode)
    return {'case': cid, 'kind': c['kind'], 'class': cls, 'judge': judge, 'outcome': o['outcome'], 'exit': o.get('runExit'),
            'ids': sorted({d['id'] for d in o.get('diagnostics') or []}
                          | set(re.findall(r'(?<![A-Za-z0-9])(?:MIR|HIR|CGN|SEM|LNK|PRJ)[0-9]{3}(?![0-9])', o.get('failure') or ''))),
            'located': all(d.get('position') for d in o.get('diagnostics') or []),
            'expected': o['expected'], 'inputMatch': o['inputSha256'] == c['inputSha256'],
            'failure': (o.get('failure') or '')[:200]}


def verdict(row, refs, twins):
    kind = row['censusKind']
    ex = [f for f in refs if f['class'] not in ('test-method', 'not-executed')]
    if not ex:
        return 'NOT-EXECUTED' if refs else 'NO-CASES'
    classes = {f['class'] for f in ex}
    internal = any(f.get('outcome') == 'internal' or f['class'] == 'internal-error' for f in ex)
    # An unsafe twin must stay rejected (located); its header class is secondary.
    twin_bad = [t for t in twins if t['class'] not in ('test-method', 'not-executed')
                and (t.get('outcome') != 'rejected' or not t.get('located'))]
    if twin_bad:
        return 'TWIN-DEFECT'
    if kind == 'internal-error':
        if internal:
            return 'STILL-INTERNAL'
        if classes <= {'ok', 'unsupported'}:
            return 'FIXED'
        if classes & DEFECT:
            return 'DEFECT-' + '+'.join(sorted(classes & DEFECT))
        return 'ICE-GONE-UNADJUDICATED'
    if internal:
        return 'INTERNAL-ON-' + kind
    if 'wrong-code' in classes:
        return 'WRONG-CODE'
    if kind == 'soundness':
        # A soundness row whose references are only valid controls (its unsafe programs are twins) is not judged
        # fixed here: adjudication needs its own rejecting observations and reviewed twins (ledger).
        rejected = [f for f in ex if f.get('outcome') == 'rejected']
        if classes <= {'ok'} and rejected and all(f['located'] for f in rejected):
            return 'FIXED'
        if any(f['class'] == 'no-verdict' and f.get('outcome') == 'accepted' for f in ex):
            return 'ACCEPTED-NO-VERDICT'
        return 'OPEN-' + '+'.join(sorted(classes))
    if kind == 'false-rejection':
        accepted = [f for f in ex if f.get('outcome') == 'accepted']
        if classes <= {'ok'} and accepted:
            return 'FIXED'
        if classes <= {'ok', 'unsupported'} and not accepted:
            return 'STILL-REJECTED(pinned)'
        return 'OPEN-' + '+'.join(sorted(classes))
    if classes <= {'ok'}:
        return 'HOLDS'
    return 'OPEN-' + '+'.join(sorted(classes))


table = []
for row in census['rows']:
    if row['applicability']['state'] == 'non-census' or row['status'] != 'open':
        continue
    refs = [fact(x) for x in row['caseRefs']]
    twins = [fact(t['caseId']) for t in row['unsafeTwinRefs']]
    v = verdict(row, refs, twins)
    other = [g for g in row['openGaps'] if g not in EXEC_GAPS]
    table.append({'id': row['id'], 'kind': row['censusKind'], 'partition': row['partition'], 'owner': row['owner'],
                  'mechanism': row['mechanism']['verdict'], 'gaps': row['openGaps'], 'otherGaps': other,
                  'verdict': v, 'refs': refs, 'twins': twins})

json.dump(table, open(sys.argv[2], 'w', encoding='utf-8'), indent=1)
C = collections.Counter((t['kind'], t['partition'], t['verdict'], 'gaps' if t['otherGaps'] else 'exec') for t in table)
for k, n in sorted(C.items()):
    print(n, k)
mism = [(t['id'], f['case']) for t in table for f in t['refs'] + t['twins'] if f.get('inputMatch') is False]
print('INPUT MISMATCH', len(mism), mism[:10])
print('--- BLOCKER candidates')
for t in table:
    v = t['verdict']
    if v in ('WRONG-CODE', 'TWIN-DEFECT', 'ACCEPTED-NO-VERDICT') or v.startswith('INTERNAL-ON') or \
            (v == 'STILL-INTERNAL' and t['partition'] != 'unassigned') or \
            (t['kind'] == 'soundness' and v != 'FIXED'):
        print(v, t['partition'], t['id'], [(f['case'], f['class'], f.get('outcome'), f.get('exit'), f.get('ids'))
                                           for f in t['refs'] + t['twins'] if f['class'] != 'ok'])
