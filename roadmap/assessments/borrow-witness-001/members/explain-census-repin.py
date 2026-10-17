# BORROW-WITNESS-001 EXPLAIN (BP-R77): re-pin the census hashes of the census-pinned files this
# member edits, after asserting that every pinned test method in them is byte-identical to the
# base (only call sites of the deleted text route and of borrowConflictsWithWork moved, in other
# methods). Idempotent; run from the worktree root. The base is the branch's merge base with WITNESS
# (census.json there already carries WITNESS's own re-pins).
import hashlib, json, subprocess
BASE = 'ffe430cce'
CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
FILES = ['tests/Buk.Tests/BorrowRelationTests.fs', 'tests/Buk.Tests/BorrowRelationNativeTests.fs',
         'tests/Buk.Tests/DenseParityTests.fs']

def method(text, name):
    start = text.index(name)
    nxt = text.find('    member _.``', start + len(name))
    return text[start:] if nxt < 0 else text[start:nxt]

census_text = open(CENSUS, 'rb').read().decode()
data = json.loads(census_text)
pins = []
def walk(node):
    if isinstance(node, dict):
        if node.get('kind') == 'test-method' and node.get('path') in FILES:
            pins.append(node)
        for value in node.values(): walk(value)
    elif isinstance(node, list):
        for value in node: walk(value)
walk(data)
for path in FILES:
    old_bytes = subprocess.check_output(['git', 'show', f'{BASE}:{path}'])
    new_bytes = open(path, 'rb').read()
    old, new = hashlib.sha256(old_bytes).hexdigest(), hashlib.sha256(new_bytes).hexdigest()
    for pin in (p for p in pins if p['path'] == path):
        name = pin['method'][len('Buk.Tests.'):].split('.', 1)[1] if 'method' in pin else pin['variant'].rsplit(' (', 1)[0]
        old_s, new_s = old_bytes.decode(), new_bytes.decode()
        if name + '``' not in old_s and name + '``' not in new_s:
            print(f'  {path}: pinned method absent at the base and on the branch: {name}')
            continue
        assert method(old_s, name + '``') == method(new_s, name + '``'), f'pinned method changed: {name}'
    # Idempotent: a pin already moved by an earlier run of this script holds the committed file's hash.
    head = hashlib.sha256(subprocess.check_output(['git', 'show', f'HEAD:{path}'])).hexdigest()
    count = 0
    for previous in {old, head} - {new}:
        count += census_text.count(previous)
        census_text = census_text.replace(previous, new)
    print(f'{path}: {old} -> {new} ({count} pins)')
open(CENSUS, 'wb').write(census_text.encode())
