"""BORROW-FINAL-INTEGRATION-001: apply the one BP-R150 re-capture (rulings BP-R258, BP-R259, BP-R260).

Usage (integration worktree root, after `.buk/fi9-recap.ps1` and the BUK_PARITY_CAPTURE dump of the same tree):

    python roadmap/assessments/borrow-final-integration-001/apply-recapture.py \
        --classification roadmap/assessments/borrow-final-integration-001/bp-r150/classification.json \
        --rows .buk/recap/rows --cap .buk/pr/cap [--apply]

Inputs: the classifier's moved rows with their class (`movedRows`), the values the complete-hash parity
assertions compute (`BUK_PARITY_RECAPTURE`, ParityRender.recapture) and the BUK_PARITY_CAPTURE captures of
the native, interface, parse, import and wire classes. For every fixture it checks:
  - the new key set equals the old one (T4.2: plus the classifier's added trees);
  - every rewritten row is in the classifier's moved set, with its class;
  - no row outside that set changes;
  - the number of rewritten rows equals the classifier's moved count (exceptions named per fixture).
Without --apply it only reports; with --apply it rewrites the fixtures (keeping every `#` note and adding
one `#history` line) and the two inline sealed-phase lists. Exits 1 on any failed check, writing nothing.
"""
import argparse
import collections
import glob
import json
import os
import re
import sys

FX = 'tests/fixtures/perf-parity'
CLASSIFICATION_COMMIT = 'ba55add49'
NOTE = ('BORROW-FINAL-INTEGRATION-001 BP-R150 (rulings BP-R258, BP-R259, BP-R260): the one re-capture on the final '
        'tree; every moved row is classified field by field (A identity, B semantic, each attributed) in '
        '{path} ({commit}); {n} rows moved here ({classes}).')
# The post-merge pre-check round (FINAL-INT-12, BP-R269): a second, smaller re-capture after the last code merge.
NOTE_ROUND2 = ('BORROW-FINAL-INTEGRATION-001 BP-R150 post-merge round (FINAL-INT-12, rulings BP-R258, BP-R269): rows '
               'moved since the first re-capture, each attributed in {path} ({commit}); {n} rows moved here '
               '({classes}).')
# BP-R248: the pinned case moved from fail/ to run/ (classified pinned-file-moved, B).
REKEY = {'fail/borrow-precision/call-result-span-of-indexed-element-field.buk':
         'run/borrow-precision/call-result-span-of-indexed-element-field.buk'}
C5_ROW = 't1-6/run/memory-safety/carried-loan-channel-create.buk'


def rekey(k):
    for old, new in REKEY.items():
        if k.endswith(old):
            return k[:-len(old)] + new
    return k


def main_fixture(name):
    import subprocess
    out = subprocess.run(['git', 'show', f'6560eba58:{FX}/{name}.json'], capture_output=True, text=True,
                         encoding='utf-8').stdout
    return json.loads(out) if out else {}


def load_rows(d):
    out = {}
    for f in glob.glob(os.path.join(d, '*.json')):
        j = json.load(open(f, encoding='utf-8'))
        out[j['key']] = j['hash']
    return out


def load_caps(d, suffix_ok):
    out = {}
    for f in sorted(glob.glob(os.path.join(d, '*.json'))):
        if suffix_ok(f):
            out.update(json.load(open(f, encoding='utf-8')))
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--classification', required=True)
    ap.add_argument('--rows', required=True)
    ap.add_argument('--cap', required=True)
    ap.add_argument('--apply', action='store_true')
    ap.add_argument('--classification-commit', default=CLASSIFICATION_COMMIT)
    ap.add_argument('--round2', action='store_true',
                    help='post-merge round: write only the fixtures with rewritten rows, under NOTE_ROUND2')
    a = ap.parse_args()
    cls = json.load(open(a.classification, encoding='utf-8'))['classes']

    def moved(label, strip='', mapkey=lambda k: k):
        return {mapkey(rekey(k[len(strip):] if strip and k.startswith(strip) else k)): c
                for k, c in cls[label]['movedRows'].items() if not strip or k.startswith(strip)}

    t45 = cls['MirRenumbering t4-5 (all rows)']['movedRows']
    # Dense corpus rows render under t3-7 for both DenseParity and PathologyParity's corpus keys.
    dense = {rekey(k): c for label in ('Dense/Pathology t3-7', 'Dense/Pathology t4-11d')
             for k, c in cls[label]['movedRows'].items()}
    plans = []  # (fixture, new values, moved {key: class}, allowed count delta note)
    for g, label in (('t1-4', 'PrimitiveParity t1-4'), ('t3-2', 'DeferPlanParity t3-2'),
                     ('t3-3', 'ReclaimPlanParity t3-3'), ('t1-6', 'SpecializationResidual t1-6'),
                     ('t1-5', 'MaterializationParity t1-5')):
        plans.append((g, load_rows(os.path.join(a.rows, g)), moved(label, g + '/'), None))
    plans.append(('t3-fp1', load_rows(os.path.join(a.rows, 't3-fp1')),
                  {rekey(k): c for k, c in t45.items() if not k.startswith(('t3-7/', 'sealed-phase/'))}, None))
    r45 = load_rows(os.path.join(a.rows, 't4-5'))
    m45 = {rekey(k): c for k, c in t45.items() if not k.startswith('t3-7/')}
    # The t3-7 rows hash the dense (admission, conflicts) text: they move with the dense row (see-dense).
    m45.update({'t3-7/' + k: c for k, c in dense.items()})
    # C5: the row's decided hash must keep differing (its position-free form is pinned under c5/).
    m45['c5/' + C5_ROW] = m45.pop(C5_ROW)
    r45[C5_ROW] = json.load(open(os.path.join(FX, 't4-5.json'), encoding='utf-8'))[C5_ROW]
    plans.append(('t4-5', r45, m45, 'c5'))
    plans.append(('t3-7', load_rows(os.path.join(a.rows, 't3-7')), dense, None))
    plans.append(('t4-11d', load_rows(os.path.join(a.rows, 't4-11d')), dense, None))
    cap = a.cap
    plans.append(('t1-11', load_caps(os.path.join(cap, 'native'), lambda f: not f.endswith('.t4-6.json')),
                  moved('T1.11 rows'), None))
    llvm = cls['T1.11 llvm']['movedRows']
    plans.append(('t4-6', load_caps(os.path.join(cap, 'native'), lambda f: f.endswith('.t4-6.json')),
                  {k: llvm[f] for k in json.load(open(os.path.join(FX, 't4-6.json'), encoding='utf-8'))
                   if not k.startswith('#') for f in [k.rsplit('/', 1)[0].replace('/', '_') + '.' + k.rsplit('/', 1)[1]]
                   if f in llvm}, 'subset'))
    plans.append(('t1-7', load_caps(os.path.join(cap, 'iface'), lambda f: True),
                  {k.replace('_', '/', 1): c for k, c in cls['T1.7 files']['movedRows'].items()}, None))
    plans.append(('t2-1', load_caps(os.path.join(cap, 'import'), lambda f: True), moved('T2.1 rows'), None))
    plans.append(('t3-13', load_caps(os.path.join(cap, 'wire'), lambda f: True), moved('T3.13 rows'), None))
    plans.append(('t4-2', json.load(open(os.path.join(cap, 'parse', 't4-2.json'), encoding='utf-8')),
                  moved('T4.2 trees'), None))

    failures, outputs, log = [], {}, []
    for name, new, mv, exception in plans:
        path = os.path.join(FX, name + '.json')
        old = json.load(open(path, encoding='utf-8'))
        data = {k: v for k, v in old.items() if not k.startswith('#')}
        keys_old, keys_new = set(data), set(new)
        added = keys_new - keys_old
        if keys_old - keys_new:
            failures.append(f'{name}: rows without a new value: {sorted(keys_old - keys_new)[:5]}')
        if added and name != 't4-2':
            failures.append(f'{name}: new rows {sorted(added)[:5]}')
        changed = {k for k in keys_old & keys_new if data[k] != new[k]} | added
        mv = {k: c for k, c in mv.items() if k in keys_old | keys_new}
        # Rows the classifier moved against main whose new value this branch's fixture already holds
        # (a member re-captured them on the branch, recorded by its commit): not rewritten again.
        main = main_fixture(name)
        pre = sorted(k for k in mv if k not in changed and k in data and main.get(k) != data[k] and data[k] == new.get(k))
        if pre:
            log.append(f'  {name}: {len(pre)} moved rows already re-captured on the branch: {pre}')
        outside = sorted(k for k in changed if k not in mv)
        if outside:
            failures.append(f'{name}: {len(outside)} rewritten rows outside the moved set, e.g. {outside[:3]}')
        unmoved = sorted(k for k in mv if k not in changed)
        if exception != 'subset' and len(changed) + len(pre) != len(mv):
            failures.append(f'{name}: rewrote {len(changed)} rows, classifier moved {len(mv)}; '
                            f'moved but equal: {unmoved[:3]}')
        by_class = collections.Counter(mv[k] for k in changed if k in mv)
        log.append(f'{name}: rows {len(keys_old)}, rewritten {len(changed)} (added {len(added)}), classifier moved '
                   f'{len(mv)}, by class {dict(sorted(by_class.items()))}'
                   + (' [t4-6 decided LLVM: subset of the T1.11 llvm moves]' if exception == 'subset' else '')
                   + (' [c5 row kept, c5/ position-free row rewritten]' if exception == 'c5' else ''))
        if '?' in by_class:
            failures.append(f'{name}: unattributed rows')
        result = {}
        note = (NOTE_ROUND2 if a.round2 else NOTE).format(commit=a.classification_commit, path=a.classification,
                                                          n=len(changed),
                           classes=', '.join(f'{c} {n}' for c, n in sorted(by_class.items())))
        if name == 't4-2':
            result = dict((k, new.get(k, data.get(k))) for k in list(data) + sorted(added))
        else:
            if '#history' not in old:
                result['#history'] = note
            for k, v in old.items():
                if k == '#history':
                    result[k] = note + '\n' + v
                elif k.startswith('#'):
                    result[k] = v
                else:
                    result[k] = new[k] if k in changed else v
        if changed or not a.round2:
            outputs[path] = result
    # inline sealed-phase lists (SealedShape fingerprints, complete sealed roots)
    sealed = cls['SealedShape sealed-phase']['movedRows']
    for golden, src in (('sealed-phase-shape', 'tests/Buk.Tests/ApplicationLocalsTests.fs'),
                        ('sealed-phase-root', 'tests/Buk.Tests/StructuralFingerprintTests.fs')):
        rows = load_rows(os.path.join(a.rows, golden))
        new = [rows[str(i)] for i in range(5)]
        text = open(src, encoding='utf-8').read()
        anchor = 'ApplicationLocalsTests' if golden == 'sealed-phase-shape' else 'sealed-phase-goldens'
        m = list(re.finditer(r'\[ "([0-9a-f]{64})"\s+"([0-9a-f]{64})"\s+"([0-9a-f]{64})"\s+"([0-9a-f]{64})"\s+'
                             r'"([0-9a-f]{64})" \]', text))
        if len(m) != 1:
            failures.append(f'{src}: {len(m)} inline lists')
            continue
        old = list(m[0].groups())
        changed = [i for i in range(5) if old[i] != new[i]]
        # Rows moved against main whose captured value the list already holds (an earlier re-capture on this
        # branch): not rewritten again, as for the fixtures.
        import subprocess
        main_text = subprocess.run(['git', 'show', f'6560eba58:{src}'], capture_output=True, text=True,
                                   encoding='utf-8').stdout
        main_m = list(re.finditer(r'\[ "([0-9a-f]{64})"\s+"([0-9a-f]{64})"\s+"([0-9a-f]{64})"\s+"([0-9a-f]{64})"\s+'
                                  r'"([0-9a-f]{64})" \]', main_text))
        main_list = list(main_m[0].groups()) if len(main_m) == 1 else None
        pre = [i for i in range(5) if i not in changed and main_list is not None and main_list[i] != old[i]]
        log.append(f'{golden} ({src}): rewritten {len(changed)} of 5, {len(pre)} already re-captured, classifier '
                   f'moved {len(sealed)} sealed-phase rows')
        if len(changed) + len(pre) != len(sealed):
            failures.append(f'{golden}: rewrote {len(changed)} (+{len(pre)} already), classifier moved {len(sealed)}')
        for o, n in zip(old, new):
            text = text.replace(f'"{o}"', f'"{n}"', 1)
        if changed or not a.round2:
            outputs[src] = text
        del anchor
    print('\n'.join(log))
    if failures:
        print('FAILED:\n  ' + '\n  '.join(failures))
        sys.exit(1)
    if a.apply:
        for path, value in outputs.items():
            if isinstance(value, str):
                open(path, 'w', encoding='utf-8', newline='').write(value)
            elif path.endswith('t4-2.json'):
                open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(value, indent=2, ensure_ascii=False))
            else:
                open(path, 'w', encoding='utf-8', newline='\n').write(json.dumps(value, indent=2, ensure_ascii=False) + '\n')
        print('APPLIED', len(outputs), 'files')


if __name__ == '__main__':
    main()
