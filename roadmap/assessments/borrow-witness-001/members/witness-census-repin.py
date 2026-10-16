# BORROW-WITNESS-001 WITNESS (BP-R77): re-pin the census hashes of census-pinned files this
# branch edits. Only tests/Buk.Tests/BorrowBaselineProductionTests.fs is pinned and edited: one
# `Fixes = []` line in "overlap control refuses unrelated phase and diagnostic neighbors"
# (BP-R99); the pinned method "baseline production experiments retain actual phase and solve
# facts" is byte-identical (asserted below). Idempotent; run from the worktree root.
import hashlib, subprocess, re
BASE = 'ffe430cce'
PATH = 'tests/Buk.Tests/BorrowBaselineProductionTests.fs'
CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
old_text = subprocess.check_output(['git', 'show', f'{BASE}:{PATH}'])
new_text = open(PATH, 'rb').read()
old, new = hashlib.sha256(old_text).hexdigest(), hashlib.sha256(new_text).hexdigest()

def method(text, name):
    s = text.decode()
    start = s.index(name)
    end = s.index('    member _.``', start + len(name))
    return s[start:end]

pinned = 'baseline production experiments retain actual phase and solve facts``'
assert method(old_text, pinned) == method(new_text, pinned), 'pinned method body changed'
census = open(CENSUS, 'rb').read().decode()
count = census.count(old)
census = census.replace(old, new)
open(CENSUS, 'wb').write(census.encode())
print(f'{PATH}: {old} -> {new} ({count} pins)')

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
