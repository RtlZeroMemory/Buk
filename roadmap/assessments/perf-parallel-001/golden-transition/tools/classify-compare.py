# INT-C2 Step 3.4: field-level attribution of the 515 sealed-MIR rows on the combined tree
# against the golden-era capture e5cc0dda (MIR5 g2, whose CompleteHash equals the raw goldens).
# A row is attributed when its new rank text, with only the `StableFunctionKeys=` and
# `SourceCoordinates=` field spans removed, equals the baseline text exactly.
import json, glob, hashlib, sys
from pathlib import Path

base_dir = Path('F:/Buk-worktrees/perf-parallel-001-mir5/.buk/perf/mir5-g2-classification/e5cc0dda')
new_dir = Path('F:/Buk-worktrees/perf-parallel-001/.buk/int-c2/classify')
out = Path(sys.argv[1]) if len(sys.argv) > 1 else new_dir.parent / 'classify-mir.json'
FIELDS = ['StableFunctionKeys', 'SourceCoordinates']

def drop(name, text):
    token = name + '='
    kept, spans, index = [], [], 0
    while True:
        found = text.find(token, index)
        if found < 0:
            kept.append(text[index:]); break
        if found > 0 and text[found - 1] not in '(;':
            kept.append(text[index:found + 1]); index = found + 1; continue
        kept.append(text[index:found])
        cursor = found + len(token)
        if text[cursor] == '"':
            cursor = text.index('"', cursor + 1) + 1
        else:
            depth = 0
            while True:
                ch = text[cursor]
                if ch == '(':
                    depth += 1; cursor += 1
                elif ch == ')':
                    depth -= 1; cursor += 1
                    if depth == 0: break
                elif ch == ';' and depth == 0:
                    break
                else:
                    cursor += 1
        assert text[cursor] == ';', (name, found)
        spans.append(text[found:cursor + 1])
        index = cursor + 1
    return ''.join(kept), spans

def read(p):
    return Path(p.replace('\\', '/')).read_text(encoding='utf-8')

old = {r['Row']: r for r in json.loads((base_dir / 'rows.json').read_text(encoding='utf-8-sig'))}
new = {}
for f in sorted(glob.glob(str(new_dir / 'rows-*.json'))):
    for r in json.loads(Path(f).read_text(encoding='utf-8-sig')):
        assert r['Row'] not in new, r['Row']
        new[r['Row']] = r

rows, fams = [], {}
for name in sorted(old):
    if name not in new:
        continue
    o, n = old[name], new[name]
    ot = read(o['TextFile'].replace('F:/Buk-worktrees/perf-parallel-001-mir5/.buk/perf/mir5-g2-classification/e5cc0dda\\', str(base_dir) + '/'))
    nt = read(n['TextFile'])
    stripped, spans = nt, {}
    for fld in FIELDS:
        stripped, s = drop(fld, stripped)
        spans[fld] = s
    attributed = stripped == ot and all(f + '=' not in ot for f in FIELDS)
    row = {'Row': name, 'OldCompleteHash': o['CompleteHash'], 'NewCompleteHash': n['CompleteHash'],
           'CompleteChanged': o['CompleteHash'] != n['CompleteHash'],
           'TextEqual': ot == nt, 'AttributedOnlyToNamedFields': attributed,
           'StableFunctionKeysFields': len(spans['StableFunctionKeys']),
           'SourceCoordinatesFields': len(spans['SourceCoordinates']),
           'SourceCoordinatesValues': sorted(set(spans['SourceCoordinates'])),
           'OldUnscoped': o['Unscoped'], 'NewUnscoped': n['Unscoped'],
           'NewDecided': n['Decided']}
    rows.append(row)
    fam = name.split('/')[0]
    f = fams.setdefault(fam, {'Rows': 0, 'CompleteChanged': 0, 'Attributed': 0, 'TextEqual': 0})
    f['Rows'] += 1; f['CompleteChanged'] += row['CompleteChanged']; f['Attributed'] += attributed; f['TextEqual'] += row['TextEqual']

unattributed = [r['Row'] for r in rows if not r['AttributedOnlyToNamedFields']]
# A row whose complete hash changed with an equal rank text would be an unrendered field change.
hidden = [r['Row'] for r in rows if r['CompleteChanged'] and r['TextEqual']]
summary = {'Baseline': 'e5cc0dda (MIR5 g2 capture; CompleteHash equals raw goldens)',
           'BaselineRows': len(old), 'CandidateRows': len(new), 'Compared': len(rows),
           'Missing': sorted(set(old) - set(new)), 'Added': sorted(set(new) - set(old)),
           'CompleteChanged': sum(r['CompleteChanged'] for r in rows),
           'Unattributed': unattributed, 'ChangedWithEqualText': hidden,
           'UnscopedNew': sum(1 for r in rows if r['NewUnscoped']),
           'SourceCoordinatesValuesSeen': sorted({v for r in rows for v in r['SourceCoordinatesValues']})[:5],
           'Families': fams, 'RemovedFields': FIELDS}
out.write_text(json.dumps({'Summary': summary, 'Rows': rows}, indent=2))
print(json.dumps(summary, indent=2))
