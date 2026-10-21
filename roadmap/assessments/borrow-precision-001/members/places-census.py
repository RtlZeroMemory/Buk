"""PLACES member census update (BORROW-PRECISION-001; rulings BP-R77, BP-R110).

Run from the worktree root:
    python roadmap/assessments/borrow-precision-001/members/places-census.py ffe430cce

1. Re-pins every census sourceFiles hash whose file changed since the base (it must be in
   `git diff --name-only <base>`), and every file case whose input changed, through the borrow-matrix
   census projection (`tools/borrow-matrix.ps1 census`), never by hand. A case whose file moved
   (git rename) takes its new path; the rows' caseRefs and unsafeTwinRefs follow it.
2. Adds the PLACES corpus pins as cases, and as unsafe twins of the rows they guard.
3. Adjudicates the FIELD-STORE-LOAN-001 and survivor-1 rows (verdict REPAIR, repaired by PLACES) and
   records the survivor-2 and survivor-3 kills (rows stay programme-owned and open, BP-R110).
4. PLACES-W4 (BP-R243, BP-R248; run with base 7f9415bae): adjudicates the survivor-3 row (repaired; its case
   moved from fail/ to run/), adds its pins and twins, and adds the soundness row
   soundness/look-indexed-element-copy-dangling-stack.
5. PLACES-W5 (BP-R253): adds the store-sink soundness row soundness/look-indexed-element-store-sink with its
   four twins, and pins the closed BP-R248 siblings on the stack row.
6. Recomputes the accounting counters.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-precision-001/members/places.md'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


changed = set(git('diff', '--name-only', base).split())
renames = {}
for line in git('diff', '--name-status', '-M', base).splitlines():
    parts = line.split('\t')
    if parts[0].startswith('R'):
        renames[parts[1]] = parts[2]
        changed.add(parts[1])
        changed.add(parts[2])

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
cases = {case['id']: case for case in census['cases']}
report = []

# 1a. Source files.
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])

# 1b. Moved cases: the case keeps its record under its new path.
for old, new in renames.items():
    if old in cases and new not in cases:
        case = cases.pop(old)
        case['id'] = case['path'] = new
        cases[new] = case
        report.append('moved case ' + old + ' -> ' + new)
    for row in census['rows']:
        if old in row['caseRefs']:
            row['caseRefs'] = [new if ref == old else ref for ref in row['caseRefs']]
            report.append('  caseRef ' + row['id'])
        for twin in row['unsafeTwinRefs']:
            if twin['caseId'] == old:
                twin['caseId'] = new
                report.append('  twin ' + row['id'])
        for obs in row['observations']:
            assert obs['caseId'] != old, 'observation on a moved case ' + row['id']

# 1c. PLACES-W4: the S3 case moved from fail/ to run/ (a rewrite, not a git rename).
S3_OLD = 'tests/corpus/fail/borrow-precision/call-result-span-of-indexed-element-field.buk'
S3_NEW = 'tests/corpus/run/borrow-precision/call-result-span-of-indexed-element-field.buk'
if S3_OLD in cases and not os.path.exists(S3_OLD):
    cases.pop(S3_OLD)
    census['cases'] = [item for item in census['cases'] if item['id'] != S3_OLD]
    report.append('retired case ' + S3_OLD + ' (moved to ' + S3_NEW + ')')
for row in census['rows']:
    if S3_OLD in row['caseRefs']:
        row['caseRefs'] = [S3_NEW if ref == S3_OLD else ref for ref in row['caseRefs']]
        report.append('  caseRef ' + row['id'])



# 2. New pins.
FAIL = 'tests/corpus/fail/borrow-precision/'
RUN = 'tests/corpus/run/borrow-precision/'
FIELD_TWINS = [
    (FAIL + 'field-store-holder-returned.buk', 'the holder is returned (SEM351)'),
    (FAIL + 'field-store-holder-into-change.buk', 'the holder is stored into a Change parameter (SEM351)'),
    (FAIL + 'field-store-holder-field-into-change.buk', "the holder is stored into a Change parameter's field (SEM351)"),
    (FAIL + 'field-store-nested-field-returned.buk', 'a nested field store, the holder returned (SEM351)'),
    (FAIL + 'field-store-holder-captured.buk', 'the holder is captured by a returned closure (SEM351)'),
    (FAIL + 'field-store-holder-failed.buk', 'the holder is the failure value (SEM351)'),
    (FAIL + 'field-store-holder-into-list-parameter.buk', 'the holder is added to a Change list parameter (SEM351)'),
    (FAIL + 'field-store-through-local-held-token-escape.buk',
     "a local view stored through a local aggregate's token into a Change parameter (SEM351)"),
    (FAIL + 'field-store-through-local-held-token-live.buk', 'the stored view is read after the source write (SEM202)'),
    (FAIL + 'field-store-branch-keeps-loan.buk', 'one branch keeps the view across the write (SEM202)'),
    (FAIL + 'field-store-whole-copy-live.buk', 'a whole copy of the holder is read after the write (SEM202)'),
    (FAIL + 'field-store-mutable-view-read.buk', 'a MutableSpan in the field is live while the source is read (SEM202)'),
    (FAIL + 'field-store-loop-read-after-write.buk', "the next iteration reads the field after the write (SEM202)"),
]
TOKEN_TWINS = [
    (FAIL + 'token-reach-write-after-downgrade.buk', 'a write through the downgraded definition (SEM202 there)'),
    (FAIL + 'token-reach-write-after-branch-join.buk', 'a write after a branch that may downgrade (SEM202)'),
    (FAIL + 'token-reach-write-loop-back-edge.buk', 'the back edge brings the downgraded definition (SEM202)'),
    (FAIL + 'token-reach-copy-of-old-definition.buk', "a copy of another local's downgraded definition (SEM202)"),
]
RUN_PINS = [RUN + name + '.buk' for name in [
    'field-store-overwrite-ends-loan', 'field-store-sibling-field-live', 'field-store-loop-read-before-write',
    'field-store-through-local-held-token', 'field-store-view-local-var', 'field-store-view-fresh',
    'token-reach-per-definition', 'token-reach-redirected-to-direct', 'token-reach-copy-definition-fresh']]
new_case_paths = [path for path, _ in FIELD_TWINS + TOKEN_TWINS] + RUN_PINS

projected_paths = sorted({case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (case['path'] in changed or any(
                              path.startswith(case['path'].rstrip('/') + '/') for path in changed))}
                         | set(new_case_paths))
os.makedirs('.buk/places', exist_ok=True)
with open('.buk/places/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
subprocess.run(['pwsh', '-NoProfile', '-Command',
                'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                + ' -CensusPaths .buk/places/census-paths.json -Output .buk/places/census-projection.json'],
               check=True, capture_output=True)
with open('.buk/places/census-projection.json', encoding='utf-8-sig') as handle:
    projected = {case['id']: case for case in json.load(handle)['cases']}

for case in census['cases']:
    if case['id'] in projected and case['kind'] != 'test-method':
        fresh = projected[case['id']]
        if any(case[field] != fresh[field] for field in ['inputSha256', 'sourceSha256', 'header']):
            old_input = case['inputSha256']
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[field]
            report.append('case ' + case['id'])
            for row in census['rows']:
                moved = [obs for obs in row['observations']
                         if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = [obs for obs in row['observations'] if obs not in moved]
                    row.setdefault('historicalObservations', []).extend(moved)
                    report.append('  observations to history ' + row['id'] + ' (' + str(len(moved)) + ')')

for path in new_case_paths:
    if path in cases:
        continue
    fresh = projected[path]
    case = {'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                   + os.path.basename(path)[:-4][:30] + '"',
            'route': 'source', 'execution': None}
    census['cases'].append(case)
    cases[path] = case
    report.append('new case ' + path)


def add_twins(row, twins, mechanism):
    for path, distinction in twins:
        if not any(twin['caseId'] == path for twin in row['unsafeTwinRefs']):
            row['unsafeTwinRefs'].append({'caseId': path, 'mechanism': mechanism, 'distinction': distinction,
                                          'reviewed': False})
            report.append('twin ' + row['id'] + ' ' + path)


def adjudicate(key, reason, twins, mechanism, pins=()):
    row = rows[key]
    for pin in pins:
        if pin not in row['caseRefs']:
            row['caseRefs'].append(pin)
            report.append('pin ' + row['id'] + ' ' + pin)
    add_twins(row, twins, mechanism)
    # A row the integration re-adjudicated after this member's run (BP-R133 re-owned the BP-R53 loop
    # pair to PLACES with gap owning-repair-PLACES) keeps the integration's mechanism.
    if 'BORROW-PRECISION-001 PLACES' in row['mechanism']['reason'] or 're-owned to PLACES' in row['mechanism']['reason']:
        return
    earlier = row['mechanism']['reason'].split(' Earlier reason: ')[-1]
    row['mechanism'] = {
        'verdict': 'REPAIR',
        'reason': 'Repaired by ' + mechanism + ' (BORROW-PRECISION-001 PLACES): ' + reason + ' Earlier reason: ' + earlier,
        'trigger': 'BORROW-PRECISION-001 (Sprint 4, member PLACES; record ' + RECORD + ')',
        'stdImpact': 'none'}
    kept = [gap for gap in row['openGaps'] if gap.startswith('missing-pin:') or gap == 'historical-body-not-retained']
    row['openGaps'] = kept + ['current-execution-in-ledger']
    report.append('adjudicated ' + key)


FIELD = 'FIELD-STORE-LOAN-001'
TOKEN = 'BORROW-PRECISION-SURVIVORS-001'
FIELD_REASON = ("a field store into a local holder is no longer an escape (BorrowForwarding.rejectEscapingStores); "
                "its loans live on the holder's field place (BorrowIssue.collectLoans), so ")
RUN42 = 'it runs 42 natively and under the oracle.'
P = 'precision/tests/corpus/fail/borrow-precision/'
for name, effect in [
        ('g4b2b4-field-store-product-valid', RUN42),
        ('g4b2b4-field-store-token-valid', RUN42),
        ('carrier-change-rearranges-field', RUN42),
        ('box-take-assign-field-valid', RUN42),
        ('field-carrier-source-still-live', 'the later write is SEM202 at `a[0] = 7`.'),
        ('carrier-change-rearranges-field-live', 'the later write is SEM202 at `a[0] = 7`.')]:
    adjudicate(P + name + '.buk', FIELD_REASON + effect, FIELD_TWINS, FIELD)
R = 'precision/roadmap/assessments/borrow-re-review-2026-09-probes/'
adjudicate(R + 'rr19a-view-field-store-local-var.buk', FIELD_REASON + RUN42, FIELD_TWINS, FIELD,
           [RUN + 'field-store-view-local-var.buk'])
adjudicate(R + 'rr19b-view-field-store-fresh.buk', FIELD_REASON + RUN42, FIELD_TWINS, FIELD,
           [RUN + 'field-store-view-fresh.buk'])
M = 'live-matrix-mark/tests/borrow-matrix/'
for name in ['box-take/assign-field-valid', 'g4b2b4/field-store-product-valid', 'g4b2b4/field-store-token-valid']:
    adjudicate(M + name + '.buk', FIELD_REASON + 'the matrix case accepts 42 and its known-failure mark is removed.',
               FIELD_TWINS, FIELD)
rows['qualification-residual/tests/borrow-matrix/evidence/direct-local-field-store.buk']['owner'] = FIELD
adjudicate('qualification-residual/tests/borrow-matrix/evidence/direct-local-field-store.buk',
           FIELD_REASON + 'the matrix case runs 42 natively and in an oracle build; its expectation moves from unsupported to accept 42.',
           FIELD_TWINS, FIELD)
adjudicate(R + 'rr21-token-reach-flow-insensitive.buk',
           'a write through a reassigned local reads the exact whole definitions that reach it (TokenReach.reachAt '
           'over BorrowRecovery.storesReaching); an unknown definition keeps the flow-insensitive fact, and HIR defers '
           'reassigned locals to MIR. rr21 runs 7 natively and under the oracle (7 is its value: W writes b[0] = 7, '
           'the read returns a[0] = 42, Main returns 42 - 42 + b[0]).', TOKEN_TWINS, TOKEN,
           [RUN + 'token-reach-per-definition.buk'])

# BP-R115: the BP-R53 loop pair belongs to FIELD-STORE-LOAN-001 (the SEM351 came from the field-store rule).
X = 'roadmap/assessments/borrow-baseline-integration-001/probes/'
LEDGER = "tests/Buk.Tests/BorrowBaselineLedgerTests.fs#BP-R22 census probes retain today's internal error and false rejections"
rows['integration-observation/BP-R55/x-field-wrong-diagnostic']['owner'] = FIELD + ' (BORROW-PRECISION-001 PLACES, BP-R115)'
adjudicate('integration-observation/BP-R53/x-field-loop-view-SEM351',
           FIELD_REASON + 'the read-first loop runs 89 (5 + 42 + 42) natively and under the oracle; pinned by ' + LEDGER + '.',
           [(X + 'bp-r53-x-field.buk', 'the view is read after the reallocating Add (SEM202 at the Add)')], FIELD)
adjudicate('integration-observation/BP-R55/x-field-wrong-diagnostic',
           FIELD_REASON + 'the unsafe twin is SEM202 at the reallocating `list.Add(7)` (20:9), the located conflict; '
           'pinned by ' + LEDGER + '.', [], FIELD)

KILLED = ' Killed for Sprint 4 (ruling BP-R110); the row stays programme-owned and open. Record: ' + RECORD + '.'
S3_NOTE = (' PLACES (BP-R110): REPAIR in the lowering of Look arguments, not in the relation owner. MIR lowers '
           '`Items(arr[i].L)` into an immutable copy local (a MirField of the checked index result) and lends that '
           'copy by address, so a relation- or export-only acceptance would return a span into the copy (the FR25 '
           'wrong-code trap) and is forbidden. The repair lends the element place (a View-typed checked index read '
           'through ViewRead), as the in-place form does.' + KILLED)
S2_NOTE = (' PLACES (BP-R110): NEW-scale: the type-mention narrowing of the application contract at P3c breaks P7 '
           'for a template that forwards to a coarse callee (a callable parameter whose EL1 reading backs the whole '
           'result), so the reading needs symbolic-template inference with type parameters as relation carriers. The '
           'generic Take identity collapse (JOINS gate O4, fail/borrow-joins/generic-transfer-mixed) is '
           'single-parameter and is not helped by the type-mention reading.' + KILLED)
killed = [(P + 'call-result-span-of-indexed-element-field.buk', S3_NOTE)] + [
    ('precision/tests/corpus/fail/relation-completion/' + name + '.buk', S2_NOTE)
    for name in ['parametric-tuple-swap-part-coarse', 'parametric-tuple-swap-fresh-part-coarse',
                 'parametric-method-part-coarse']]
for key, note in killed:
    row = rows[key]
    if 'BP-R110' not in row['mechanism']['reason']:
        row['mechanism']['reason'] += note
        report.append('killed ' + key)

# 5. PLACES-W4 (BP-R243, BP-R248): S3 repaired, and the Look-indexed-element soundness row.
S3_OLD = FAIL + 'call-result-span-of-indexed-element-field.buk'
S3_NEW = RUN + 'call-result-span-of-indexed-element-field.buk'
S3_KEY = P + 'call-result-span-of-indexed-element-field.buk'
S3_RUN = [RUN + name + '.buk' for name in [
    'call-result-span-of-indexed-element-field', 'call-result-span-of-indexed-element-method',
    'call-result-span-of-constant-indexed-element-field', 'call-result-span-of-nested-indexed-element-field',
    'look-indexed-element-then-change-array', 'look-field-then-change-owner',
    'look-indexed-element-inferred-generic']]
S3_TWINS = [
    (FAIL + 'call-result-span-of-indexed-element-write-live.buk',
     'a write to `arr[0]` while the span borrows the array (SEM202)'),
    (FAIL + 'call-result-span-of-indexed-element-local-array.buk',
     "the span of a local array's element is returned (SEM351)")]
SOUND_KEY = 'soundness/look-indexed-element-copy-dangling-stack'
SOUND_RUN = [RUN + name + '.buk' for name in [
    'look-indexed-element-stack-witness', 'look-indexed-element-receiver-stack-witness',
    'look-indexed-element-generic-stack-witness', 'look-indexed-element-copy-local-use']]
SOUND_TWINS = [
    (FAIL + 'look-indexed-element-copy-local-escape.buk',
     'a span of a Copy copy local `let b = arr[i]` is returned (SEM351)'),
    (FAIL + 'look-indexed-element-match-binding-escape.buk',
     'a span of a match binding of `arr[i]` is returned (SEM351)'),
    (FAIL + 'change-indexed-element-result-span.buk',
     'a Change pass of `arr[i]` returning its span (SEM351, unchanged)')]
s3_paths = S3_RUN + SOUND_RUN + [path for path, _ in S3_TWINS + SOUND_TWINS]

missing = [path for path in s3_paths if path not in cases]
if missing:
    with open('.buk/places/census-paths-s3.json', 'w', encoding='utf-8') as handle:
        json.dump(missing, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + missing[0]
                    + ' -CensusPaths .buk/places/census-paths-s3.json -Output .buk/places/census-projection-s3.json'],
                   check=True, capture_output=True)
    with open('.buk/places/census-projection-s3.json', encoding='utf-8-sig') as handle:
        fresh_s3 = {case['id']: case for case in json.load(handle)['cases']}
    for path in missing:
        fresh = fresh_s3[path]
        case = {'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
                'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                       + os.path.basename(path)[:-4][:30] + '"',
                'route': 'source', 'execution': None}
        census['cases'].append(case)
        cases[path] = case
        report.append('new case ' + path)

S3_MECHANISM = 'BORROW-PRECISION-SURVIVORS-001 S3 (PLACES-W4)'
S3_REPAIR = (
    'a Look operand over a Copy element of an indexed array is bound as the element place '
    '(PlaceBinding.lookElementPlace, the form bindPlace gives the in-place `arr[i].L.A.AsSpan()`); lowering lends '
    'that element view instead of spilling a copy (MirLowering.lowerOperands addressable), and the call-result '
    'boundary (BorrowCalls.valueBoundaryAt) and relation inference (MirRelationInference.callBoundaryOrigins) map '
    'it onto the array (BP-R243). `Items(arr[i].L)` and the method form `arr[i].L.Items()` run 42 natively and in '
    'an oracle build; the write-while-live twin is SEM202 and the local-array twin SEM351.')
rows[S3_KEY]['mechanism']['reason'] = rows[S3_KEY]['mechanism']['reason'].replace(KILLED, '')
adjudicate(S3_KEY, S3_REPAIR, S3_TWINS, S3_MECHANISM, S3_RUN)

if SOUND_KEY not in rows:
    sound = {
        'id': SOUND_KEY, 'sourceKey': SOUND_KEY,
        'sourceRecord': {
            'sourceKey': SOUND_KEY, 'sourcePath': RECORD,
            'historicalDescription': (
                'BP-R248 (PLACES-W4): `ItemsB(arr[i])`, `arr[i].ItemsM()` and `ItemsT[B](arr[i])` of a Copy element, '
                'and `let b = arr[i]; return ItemsB(b);`, were accepted on main 6560eba58 while the returned span '
                'pointed into a copy in the callee frame; a stack clobber after the call reads 31 or 7, not 42 (the '
                'heap oracle cannot see it).'),
            'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': 'soundness', 'rowKind': 'production',
        'caseRefs': list(SOUND_RUN), 'historicalPins': [],
        'contractArgument': {
            'path': 'language/ownership.md', 'section': 'Ownership modes (lent arguments)',
            'text': ("A view the callee derives from a lent argument borrows the caller's place, for a Copy value as "
                     'well: its Look is then a loan, not a copy, so no hidden copy of the borrowed owner backs a '
                     'returned borrow.')},
        'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': 'BORROW-PRECISION-001 PLACES (S3, BP-R248)',
        'mechanism': {
            'verdict': 'REPAIR',
            'reason': (
                'MirFacts.elementAddressLocals read any immutable local initialized from a checked fixed-array index '
                'as an element address, including a spilled or bound Copy copy, so placeLoan and the export scan '
                'mapped a view of the copy onto the array. Repair: only an element view (a View or MutView index '
                'result) is an element address, and a Look pass of an indexed element lends the element place (the '
                'S3 rule), so the receiver, generic and whole-element forms lend the array and run 42, and a span of '
                'a copy local is SEM351.'),
            'trigger': 'BORROW-PRECISION-001 PLACES-W4 (BP-R248)', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['integration-executed-observation'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': '7f9415bae', 'sourceChanges': True, 'baseTree': None},
        'applicability': {'state': 'pending', 'candidateKind': 'soundness', 'censusRefs': [SOUND_KEY],
                          'reason': 'Member record row (BP-R248), open until the integration observes it.',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(sound)
    rows[SOUND_KEY] = sound
    report.append('new row ' + SOUND_KEY)
add_twins(rows[SOUND_KEY], SOUND_TWINS, rows[SOUND_KEY]['owner'])
# A twin's mechanism is its row's owner (BorrowBaselineLedgerTests).
for key, twins in [(S3_KEY, S3_TWINS), (SOUND_KEY, SOUND_TWINS)]:
    for twin in rows[key]['unsafeTwinRefs']:
        if twin['caseId'] in [path for path, _ in twins] and twin['mechanism'] != rows[key]['owner']:
            twin['mechanism'] = rows[key]['owner']
            report.append('twin mechanism ' + key + ' ' + twin['caseId'])

# 6. PLACES-W5 (BP-R253): the store-sink soundness row, and the closed BP-R248 siblings pinned (F2).
SINK_KEY = 'soundness/look-indexed-element-store-sink'
SINK_RUN = [RUN + name + '.buk' for name in [
    'look-indexed-element-stack-witness', 'look-indexed-element-change-array-aliasing',
    'look-field-change-owner-aliasing']]
SINK_TWINS = [
    (FAIL + 'look-indexed-element-store-change-field.buk',
     "a span of a Look parameter's indexed element is stored into a Change parameter's field (SEM351)"),
    (FAIL + 'look-indexed-element-store-change-field-local-array.buk',
     "a span of a local array's indexed element is stored into a Change parameter's field (SEM351)"),
    (FAIL + 'look-indexed-element-store-change-span.buk',
     'a span of an indexed element is stored into a `change out: Span[i32]` parameter (SEM351)'),
    (FAIL + 'look-indexed-element-store-receiver.buk',
     'the receiver form `h.S = arr[i].ItemsM()` is stored into a Change parameter (SEM351)')]
SOUND_W5_RUN = [RUN + name + '.buk' for name in [
    'look-indexed-element-field-array-stack-witness', 'look-indexed-element-generic-array-stack-witness',
    'look-indexed-element-generic-array-method-stack-witness']]
SOUND_W5_TWINS = [
    (FAIL + 'look-indexed-array-row-copy-escape.buk',
     'a span of a copied array row `let row = arr[i]` is returned (SEM351)'),
    (FAIL + 'look-span-element-call-result-span.buk',
     "`ItemsB(s[i])` over a span element returns a span of the callee's copy (SEM354)")]
w5_paths = SINK_RUN + SOUND_W5_RUN + [path for path, _ in SINK_TWINS + SOUND_W5_TWINS]
missing = [path for path in w5_paths if path not in cases]
if missing:
    with open('.buk/places/census-paths-w5.json', 'w', encoding='utf-8') as handle:
        json.dump(missing, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + missing[0]
                    + ' -CensusPaths .buk/places/census-paths-w5.json -Output .buk/places/census-projection-w5.json'],
                   check=True, capture_output=True)
    with open('.buk/places/census-projection-w5.json', encoding='utf-8-sig') as handle:
        fresh_w5 = {case['id']: case for case in json.load(handle)['cases']}
    for path in missing:
        fresh = fresh_w5[path]
        case = {'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
                'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                       + os.path.basename(path)[:-4][:30] + '"',
                'route': 'source', 'execution': None}
        census['cases'].append(case)
        cases[path] = case
        report.append('new case ' + path)

for pin in SOUND_W5_RUN:
    if pin not in rows[SOUND_KEY]['caseRefs']:
        rows[SOUND_KEY]['caseRefs'].append(pin)
        report.append('pin ' + SOUND_KEY + ' ' + pin)
add_twins(rows[SOUND_KEY], SOUND_W5_TWINS, rows[SOUND_KEY]['owner'])

if SINK_KEY not in rows:
    sink = {
        'id': SINK_KEY, 'sourceKey': SINK_KEY,
        'sourceRecord': {
            'sourceKey': SINK_KEY, 'sourcePath': RECORD,
            'historicalDescription': (
                'BP-R253 (PLACES-W5; review rev-places-s3 r1 F1): after BP-R248 lent the element view, '
                '`h.S = ItemsB(arr[i])` and its siblings (a local array, `arr[i].ItemsM()`, `Items(arr[i].L)`, '
                '`arr[i].L.Items()`, a constant index, a copied local array, `change out: Span[i32]`) were accepted '
                "at 429b6980c while the stored span pointed into the callee's frame: a stack clobber after the call "
                'reads 7, not 42 (the heap oracle cannot see it). Main 6560eba58 rejects them (SEM351).'),
            'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': 'soundness', 'rowKind': 'production',
        'caseRefs': list(SINK_RUN), 'historicalPins': [],
        'contractArgument': {
            'path': 'language/ownership.md', 'section': 'Ownership modes (lent arguments)',
            'text': ("A view the callee derives from a lent argument borrows the caller's place; a store of it "
                     'into storage that outlives the call keeps that borrow, so a view of a Look parameter or a '
                     'local stored into a Change parameter escapes (SEM351).')},
        'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': 'BORROW-PRECISION-001 PLACES (BP-R253)',
        'mechanism': {
            'verdict': 'REPAIR',
            'reason': (
                "BorrowForwarding's store retention read a stored or retained argument's place with `place`, "
                'which names no place for a lent element view, so neither storesIncomingBorrow nor '
                'storesDirectBorrow fired. Repair: one MirFacts owner, lentArgumentStorage, names the array place '
                "of a lent element view for every consumer (BorrowCalls' call boundary, MirRelationInference's "
                "call origins, BorrowForwarding's storedPlace in store retention and input reads); the "
                'hand-written copies are deleted.'),
            'trigger': 'BORROW-PRECISION-001 PLACES-W5 (BP-R253)', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['integration-executed-observation'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': '7f9415bae', 'sourceChanges': True, 'baseTree': None},
        'applicability': {'state': 'pending', 'candidateKind': 'soundness', 'censusRefs': [SINK_KEY],
                          'reason': 'Member record row (BP-R253), open until the integration observes it.',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(sink)
    rows[SINK_KEY] = sink
    report.append('new row ' + SINK_KEY)
add_twins(rows[SINK_KEY], SINK_TWINS, rows[SINK_KEY]['owner'])

# 4. Accounting.
accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
accounting['canonicalCases'] = len(census['cases'])
open_rows = [row for row in census['rows'] if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for row in open_rows for link in row['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for row in census['rows'] if row['applicability']['state'] == 'non-census')
kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0) for kind in accounting['candidateSourceRowsByKind']}
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
