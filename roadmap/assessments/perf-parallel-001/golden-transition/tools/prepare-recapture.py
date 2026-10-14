# INT-C2 Step 3.4: stage the ONE golden recapture (S5-R4, S5-R23/R46, S5-R118) from the executed
# captures, without touching tests/. Output: .buk/int-c2/recapture/{fixtures,evidence}.
# Run again after the INT-2/INT-3 merges with fresh captures, then apply with apply-recapture.
import json, glob, re, collections, hashlib, xml.etree.ElementTree as ET
from pathlib import Path

wt = Path('F:/Buk-worktrees/perf-parallel-001')
c2 = wt / '.buk/int-c2'
fx = wt / 'tests/fixtures/perf-parity'
out = c2 / 'recapture'
(out / 'fixtures').mkdir(parents=True, exist_ok=True)
(out / 'evidence').mkdir(parents=True, exist_ok=True)

DD = ("PERF-PARALLEL-001 (rulings S5-R4, S5-R23, S5-R46, S5-R118): re-captured once on the settled combined "
      "tree. {what} Every moved row moves only by the sprint's decided changes, attributed field by field in "
      "roadmap/assessments/perf-parallel-001/golden-transition/ (old/new table per row).")
MIR_WHAT = ("STABLE-FUNCTION-TRANSPORT1 and SOURCE-COORDINATE-TRANSPORT1 add exactly one UncheckedMir.StableFunctionKeys "
            "and one (empty) UncheckedMir.SourceCoordinates field to every sealed body, so the complete authority/body "
            "fingerprints change; with only those two fields removed every row's rank text equals the golden-era text "
            "(MirRenumberingParityTests' decided form drops them, S5-R118).")
NAT_WHAT = ("CS-NATIVE2 partition half (CS-NATIVE2-PARTITION1, buk.native.partition.v2): each package's single object "
            "becomes its ordered partition set (<name>.support.obj plus <name>.bucket-NNN.obj), so object keys, "
            "executables and the linked inspection LLVM texts change; every .bki payload, selection, closure and "
            "diagnostic row is unchanged.")

def read(name):
    return json.loads((fx / f'{name}.json').read_text(encoding='utf-8'))

def write(name, notes, rows, keep_order=False):
    data = dict(notes)
    keys = list(rows) if keep_order else sorted(rows, key=lambda k: k)
    for k in keys: data[k] = rows[k]
    (out / 'fixtures' / f'{name}.json').write_text(json.dumps(data, indent=2, ensure_ascii=False) + '\n', encoding='utf-8', newline='\n')

def notes(old, what):
    n = {k: v for k, v in old.items() if k.startswith('#')}
    hist = n.get('#history', '')
    n['#history'] = ('PERF-PARALLEL-001: ' + what.split(':')[0] + ' recapture; the previous #decided-delta '
                     '(PERF-IDENTITY-001) is in git history at 2d5e2a3bb.' + ('\n' + hist if hist else ''))
    if '#decided-delta' in n or not any(k for k in n if k not in ('#history',)):
        n['#decided-delta'] = DD.format(what=what)
    return n

table = []
# ---- MIR raw complete-hash goldens
mir = {r['Row']: r for r in json.loads((c2 / 'classify-mir.json').read_text())['Rows']}
assert all(r['AttributedOnlyToNamedFields'] for r in mir.values())
for fam in ['t1-4', 't1-5', 't1-6', 't3-2', 't3-3']:
    old = read(fam)
    rows = {}
    for k, v in old.items():
        if k.startswith('#'): continue
        r = mir[f'{fam}/{k}']
        assert r['OldCompleteHash'] == v, (fam, k)
        rows[k] = r['NewCompleteHash']
        table.append({'golden': fam, 'key': k, 'old': v, 'new': r['NewCompleteHash'],
                      'attribution': 'StableFunctionKeys+SourceCoordinates' if v != r['NewCompleteHash'] else 'unchanged'})
    write(fam, notes(old, MIR_WHAT), rows, keep_order=(fam == 't1-5'))

# ---- t3-fp1: SealedShape normalized fingerprints (same sealed bodies; from the TRX message)
trx = glob.glob(str(wt / '.buk/test-results/b0811613*/*.trx'))[0]
ns = '{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}'
fp1 = {}
for u in ET.parse(trx).getroot().iter(ns + 'UnitTestResult'):
    if 'SealedShapeParityTests.sealed MIR parity goldens' in u.get('testName'):
        msg = u.find(f'.//{ns}Message').text
        for row, new, old in re.findall(r'^(\S+): ([0-9a-f]{64}) differs from the sprint base ([0-9a-f]{64})', msg, re.M):
            fp1[row] = (old, new)
old = read('t3-fp1')
rows = {}
for k, v in old.items():
    if k.startswith('#'): continue
    o, n = fp1[k]
    assert o == v and mir[k]['AttributedOnlyToNamedFields']
    rows[k] = n
    table.append({'golden': 't3-fp1', 'key': k, 'old': v, 'new': n, 'attribution': 'StableFunctionKeys+SourceCoordinates (SealedShape form of the same body)'})
assert len(rows) == 410
write('t3-fp1', notes(old, MIR_WHAT), rows)

# ---- sealed-phase inline fingerprints (ApplicationLocalsTests)
sealed_new = (c2 / 'values/sealed-phase.txt').read_text().split('\n')
sealed_old = ['9e33287fa34ab72aedbf8398f49b55a164e3b67c51139ed9268f183bba440c80', 'e9832233a43c626bbb674c9d431650ca8f4503238d3c613375d36966b642b7a4',
              '052bc5af472ab2408d93733ad3c2bb3378071df4a27247f620a5a70aa9060a84', 'f9da164b65de47599cbc29a2726a5741a5fffed5ee9665263b121896f103d0dc',
              '6a17ab525a241a697186e4951b2409e6f0849b091da461acbb61ed4e9b25ac0f']
for phase, o, n in zip(['generic', 'instantiated', 'specialized', 'primitive', 'ready'], sealed_old, sealed_new):
    assert mir[f'sealed-phase/{phase}']['AttributedOnlyToNamedFields']
    table.append({'golden': 'ApplicationLocalsTests sealed-phase', 'key': phase, 'old': o, 'new': n, 'attribution': 'StableFunctionKeys+SourceCoordinates'})
(out / 'sealed-phase.json').write_text(json.dumps({'old': sealed_old, 'new': sealed_new}, indent=1))

# ---- native goldens
def cap(sub):
    d = {}
    for f in glob.glob(str(c2 / f'native-head/{sub}/*.json')): d.update(json.loads(Path(f).read_text()))
    return d
def kind(k):
    if '#payload' in k or k.endswith('.bki'): return 'bki'
    m = re.search(r'(\.bucket-\d+\.obj|\.support\.obj|\.obj|\.exe|raw\.ll|optimized\.ll|/[a-z]+)$', k)
    return re.sub(r'\d{3}', 'NNN', m.group(1)) if m else k
native_summary = {}
for sub, fam in [('native', 't1-11'), ('import', 't2-1'), ('interface2', 't1-7'), ('wire', 't3-13')]:
    old = read(fam); new = cap(sub)
    g = {k: v for k, v in old.items() if not k.startswith('#')}
    c = collections.Counter()
    for k, v in g.items():
        if k in new:
            st = 'unchanged' if new[k] == v else 'changed'
            if kind(k) in ('bki', '/diagnostics', '/selection', '/closure', '/failure'):
                assert st == 'unchanged', (fam, k)
            c[(st, kind(k))] += 1
            table.append({'golden': fam, 'key': k, 'old': v, 'new': new[k], 'attribution': 'unchanged' if st == 'unchanged' else
                          ('CS-NATIVE2: linked partition inspection text' if k.endswith('.ll') else 'CS-NATIVE2: executable linked from the partition object set')})
        else:
            assert k.endswith('.obj') and k[:-4] + '.support.obj' in new, (fam, k)
            c[('replaced', kind(k))] += 1
            table.append({'golden': fam, 'key': k, 'old': v, 'new': None, 'attribution': 'CS-NATIVE2: single object replaced by its partition set'})
    for k in new:
        if k not in g:
            assert re.search(r'\.(support|bucket-\d{3})\.obj$', k), (fam, k)
            c[('added', kind(k))] += 1
            table.append({'golden': fam, 'key': k, 'old': None, 'new': new[k], 'attribution': 'CS-NATIVE2: partition object'})
    native_summary[fam] = {f'{a} {b}': n for (a, b), n in sorted(c.items())}
    write(fam, notes(old, NAT_WHAT), new)

# ---- t4-6 decided LLVM form
old = read('t4-6')
vals = dict(line.split('\t') for line in (c2 / 'values/t4-6.txt').read_text().strip().split('\n'))
assert set(vals) == {k for k in old if not k.startswith('#')}
for k in vals:
    table.append({'golden': 't4-6', 'key': k, 'old': old[k], 'new': vals[k], 'attribution': 'CS-NATIVE2: linked partition inspection text (entity-level equal, llvm-entities)'})
n46 = {k: v for k, v in old.items() if k.startswith('#')}
n46['#t4-6'] = ('PERF-PARALLEL-001 (S5-R4, S5-R118): NativeOutputParity.decidedLlvm of both linked inspection LLVM texts of every '
                'inspected T1.11 case on the settled combined tree. Each text is the LLVM link of the ordered partition modules; '
                'against the parent 2d5e2a3bb every define/global/declaration is equal after the partition transforms only '
                '(module-private runtime helpers named __buk_helper_<64 hex> with external linkage, private functions made '
                'object-external, comdat spelling, linker type merging, unused declarations dropped, entity order). Previous '
                'note (PERF-IDENTITY-001): ' + old['#t4-6'])
write('t4-6', n46, vals)

# ---- evidence
llvm = json.loads((c2 / 'llvm-compare.json').read_text())
llvm_summary = {k: {'baseEntities': v['baseEntities'], 'headEntities': v['headEntities'], 'renamed': len(v['renames']),
                    'renames': v['renames'], 'injective': v['injective'], 'baseLinkageChanged': v['baseLinkageStripped'],
                    'unmatchedBase': len(v['baseOnly']), 'unmatchedHead': len(v['headOnly'])} for k, v in llvm.items()}
assert all(v['unmatchedBase'] == 0 == v['unmatchedHead'] and v['injective'] for v in llvm_summary.values())
objs = json.loads((c2 / 'obj-compare.json').read_text())
assert not objs['problems']
ev = out / 'evidence'
(ev / 'golden-table.json').write_text(json.dumps(table, indent=1))
(ev / 'mir-rows.json').write_text(json.dumps(list(mir.values()), indent=1))
(ev / 'llvm-entities.json').write_text(json.dumps(llvm_summary, indent=1))
(ev / 'objects.json').write_text(json.dumps(objs['rows'], indent=1))
(ev / 'native-summary.json').write_text(json.dumps(native_summary, indent=1))
cnt = collections.Counter((r['golden'], r['attribution']) for r in table)
print(json.dumps({f'{a} | {b}': n for (a, b), n in sorted(cnt.items())}, indent=1))
print(json.dumps(native_summary, indent=1))
