# BORROW-WITNESS-001 WITNESS (BP-R77): re-pin the census hashes of census-pinned files this
# branch edits: tests/Buk.Tests/BorrowBaselineProductionTests.fs (one `Fixes = []` line in
# "overlap control refuses unrelated phase and diagnostic neighbors", BP-R99) and
# tests/Buk.Tests/BorrowRelationNativeTests.fs (two note-set re-pins). Each file's pinned method
# is byte-identical (asserted below). Idempotent; run from the worktree root.
import hashlib, subprocess, re
BASE = 'ffe430cce'
PATH = 'tests/Buk.Tests/BorrowBaselineProductionTests.fs'
CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'

def method(text, name):
    s = text.decode()
    start = s.index(name)
    end = s.find('    member _.``', start + len(name))
    return s[start:] if end < 0 else s[start:end]

def repin(path, pinned):
    old_text = subprocess.check_output(['git', 'show', f'{BASE}:{path}'])
    new_text = open(path, 'rb').read()
    old, new = hashlib.sha256(old_text).hexdigest(), hashlib.sha256(new_text).hexdigest()
    assert method(old_text, pinned) == method(new_text, pinned), f'{path}: pinned method body changed'
    census = open(CENSUS, 'rb').read().decode()
    count = census.count(old)
    census = census.replace(old, new)
    open(CENSUS, 'wb').write(census.encode())
    print(f'{path}: {old} -> {new} ({count} pins)')

repin(PATH, 'baseline production experiments retain actual phase and solve facts``')
# FIX (coordinator, EXPLAIN's merge of b9e0b5958): two tests re-pinned to the T3.2/T3.3 note
# set; the pinned method "concrete view exchange returns old backing separately from incoming
# retention" is byte-identical (asserted).
repin('tests/Buk.Tests/BorrowRelationNativeTests.fs',
      'concrete view exchange returns old backing separately from incoming retention``')

# Adjudications of the rows this member's fixes close (BP-R77); status stays open until the
# integrated ledger records current execution.
import json
data = json.loads(open(CENSUS, 'rb').read().decode())
for row in data['rows']:
    if row['id'] == 'diagnostic/scope-end-first-carrier-name':
        row['mechanism'] = {
            'verdict': 'REPAIR',
            'reason': 'Repaired in BORROW-WITNESS-001 WITNESS (T3.1): BorrowSolve names the carrier access '
                      'generation records at the witness use (GeneratedAccesses.UseCarriers), so u1 names the '
                      "outer list 'ys'; pinned by WitnessDiagnosticTests \"a scope-end conflict names the holder "
                      'live at the witness use\" (SEM329 at 34:5 unchanged).',
            'trigger': 'BORROW-WITNESS-001 diagnostics (Sprint 3)', 'stdImpact': 'none'}
        row['openGaps'] = ['current-execution-in-ledger']
open(CENSUS, 'wb').write(json.dumps(data, indent=2, ensure_ascii=False).encode())
print('adjudicated diagnostic/scope-end-first-carrier-name')
