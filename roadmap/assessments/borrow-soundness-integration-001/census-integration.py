"""Soundness-bundle census integration (BORROW-SOUNDNESS-INTEGRATION-001; rulings BP-R77, BP-R85, BP-R86).

Run from the worktree root on the integrated tree:
    python roadmap/assessments/borrow-soundness-integration-001/census-integration.py 62e65c837

1. Re-pins, once, every census sourceFiles hash and every case pin whose file changed since the
   base (origin/main). A drifted file must be in `git diff --name-only <base>`; nothing is pinned
   by hand. Test-method cases print their method-body identity (base body vs head body). File,
   package and source-path cases take inputSha256, sourceSha256 and header from the borrow-matrix
   census projection (`tools/borrow-matrix.ps1 census`), never by hand. Observations made on an
   input that changed move to historicalObservations. No compiler, assembly or driver identity and
   no observation is written.
2. Closes the soundness rows the four members repair (contractRepair: slice, the copied member
   final-clear review and its SHA-256, and the flipped pins), adjudicates the BP-R22 MIR062 row
   (now the C33 SEM351) and notes the BP-R61 row.
3. Adds the rows the member records list for the census join (C33's table, JOIN's BB1 class) and
   residual/token-inside-aggregate-callee-store (BP-R85).
4. Recomputes the accounting counters.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import os
import re
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
REVIEWS = 'roadmap/assessments/borrow-soundness-integration-001/member-reviews/'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


changed = set(git('diff', '--name-only', base).split())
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


# 1b. Test-method cases, with method-body identity.
def method_body(text, method):
    name = method[len('Buk.Tests.'):].split('.', 1)[1] if method.startswith('Buk.Tests.') else method
    start = text.find('member _.``' + name + '``')
    if start < 0:
        return None
    nxt = re.compile(r'\n    (member |\[<|// )').search(text, start + 1)
    return text[start:nxt.start() if nxt else len(text)]


for case in census['cases']:
    if case['kind'] != 'test-method' or case['path'] not in changed:
        continue
    current = sha(case['path'])
    if case['sourceSha256'] == current and case['inputSha256'] == current:
        continue
    head = open(case['path'], encoding='utf-8').read()
    old = git('show', base + ':' + case['path'])
    method = case.get('method') or (case.get('header') or {}).get('method') or (
        'Buk.Tests.' + os.path.basename(case['path'])[:-3] + '.' + case['variant'].split(' (')[0])
    before, after = method_body(old, method), method_body(head, method)
    identity = 'body identical' if before is not None and before == after else (
        'new method' if before is None else 'body changed')
    case['sourceSha256'] = case['inputSha256'] = current
    report.append('method ' + case['id'] + ' (' + identity + ')')

# 1c. File, package and source-path cases through the borrow-matrix census projection.
# BP-R89, BP-R90, BP-R91: a write token held inside an aggregate parameter, with sound outer twins.
AGGREGATE = 'tests/corpus/fail/memory-safety/scratch-claim-container-token-'
AGGREGATE_PINS = {
    'aggregate-self-field': 'j1 (BP-R89): a sibling field of the same taken aggregate',
    'aggregate-two-tokens': "j2 (BP-R89): another token's referent in the same aggregate",
    'tuple-self-field': 'x11 (BP-R90): a destructured taken tuple',
    'tuple-self-field-forward': 'x8 (BP-R90): x11 forwarded to a direct-token callee',
    'aggregate-claim-sibling-token': 'n1 (BP-R91): a claim read through a sibling token of the aggregate',
    'aggregate-claim-token-input': 'n3 (BP-R91): a claim read through a separate top-level token input',
    'aggregate-claim-span-input': 'n4 (BP-R91): a claim read through a Span input',
    'held-token-claim-source': ('n5 (BP-R91, source side): a top-level destination token, the source token '
                                'held inside a taken aggregate'),
    'aggregate-nested-token': "z1 (BP-R92): a token inside the referent of a token the taken aggregate holds",
    'nested-token-referent': "z2 (BP-R92): a token inside a top-level token's referent, the value moved between its tokens",
    'nested-token-other-input': "z4 (BP-R92): another input stored through a token inside a top-level token's referent",
    'aggregate-token-allocator': 'z6 (BP-R92): a value allocated in the allocator parameter, stored through a held token',
}
new_case_paths = [
    'tests/corpus/fail/memory-safety/g10b-collect-shared-claim-change-helper.buk',
    'tests/corpus/fail/memory-safety/g10b-loop-shared-claim-change-helper.buk',
    'tests/corpus/fail/memory-safety/g3c-default-collect-claim-change-helper.buk',
    'tests/corpus/fail/relations/confref-collect-forwarded-item-field-change-helper.buk',
    'tests/corpus/fail/memory-safety/claim-change-to-change-store.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-allocator-unstored.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-look-unstored.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-referent-unstored.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-scratch-allocator.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-look-claim.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-two-token-swap.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-buffer-unstored.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-outer.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-scratch.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-token-direct-scratch.buk',
    'tests/corpus/fail/control/fallible-take-mutable-alias-aggregate-token.buk',
    'tests/corpus/fail/control/fallible-take-sound-false-rejections.buk',
    'tests/corpus/fail/control/fallible-take-use-handed-back-owner.buk',
    'roadmap/assessments/era1-integration-001/std-rewrite-regressions/n9-list-token-for-take.buk',
    'roadmap/assessments/borrow-soundness-integration-001/probes/c06-review-h27-loop-pattern-binding-hir027.buk',
    'tests/corpus/fail/control/fallible-take-use-handed-back-owner-mutex.buk',
    'tests/corpus/fail/control/fallible-take-use-constructor-result-owner.buk',
    'tests/corpus/fail/memory-safety/collect-claim-retaining-resources-discharge.buk',
    # BP-R90 F3: the CB1 rows' unsafe twins (C33 record table).
    'tests/corpus/fail/memory-safety/scratch-claim-container-collect.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-loop.buk',
    'tests/corpus/fail/memory-safety/scratch-claim-container-change-shared-helper.buk',
] + [AGGREGATE + name + suffix + '.buk' for name in AGGREGATE_PINS for suffix in ['', '-outer']]
projected_paths = sorted({case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (case['path'] in changed or any(
                              path.startswith(case['path'].rstrip('/') + '/') for path in changed))}
                         | set(new_case_paths))
os.makedirs('.buk/int-s1', exist_ok=True)
with open('.buk/int-s1/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
subprocess.run(['pwsh', '-NoProfile', '-Command',
                'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                + ' -CensusPaths .buk/int-s1/census-paths.json -Output .buk/int-s1/census-projection.json'],
               check=True, capture_output=True)
with open('.buk/int-s1/census-projection.json', encoding='utf-8-sig') as handle:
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
                kept = [obs for obs in row['observations'] if not (obs['caseId'] == case['id'] and obs['inputSha256'] == old_input)]
                moved = [obs for obs in row['observations'] if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = kept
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

# 2. Closures.
SLICES = {
    'C33': ('SCRATCH-CLAIM-CONTAINER-ESCAPE-001', REVIEWS + 'c33-sound-r4.md'),
    'C06': ('COINCIDENT-USE-LIVENESS-001', REVIEWS + 'c06-liveness-r2.md'),
    'JOIN': ('FALLIBLE-JOIN-DISPOSITION-001', REVIEWS + 'join-r4.md'),
    'LOOP': ('LOOP-CALL-RESULT-ORIGINS-001', REVIEWS + 'loop-r2.md'),
}
ORACLE = 'tests/Buk.Tests/RuntimeOracleTests.fs#'
BP32 = ORACLE + "BP-R32 confirmed soundness probes retain today's outcome/"
LEDGER = 'tests/Buk.Tests/BorrowBaselineLedgerTests.fs#'
BP28 = LEDGER + 'BP-R28 C33 cohort probes are rejected after the soundness bundle/'
RELATION = 'tests/Buk.Tests/BorrowRelationTests.fs#'
closures = {
    'claim/C33/c1': ('C33', [ORACLE + 'C33 original probes are rejected at compile time/c1'],
                     'c1 is SEM351 in both instrumentation modes'),
    'claim/C33/c3': ('C33', [ORACLE + 'C33 original probes are rejected at compile time/c3'],
                     'c3 is SEM351 in both instrumentation modes'),
    'claim/C33/read-through-control': ('C33', [ORACLE + 'C33 read through escaped scratch claim authentic paired control'],
                                       'the safe escape no longer builds; the control reaches the region only through the unsafe native observer'),
    'integration-observation/BP-R28/closure-capture-scratch-escape': (
        'C33', [BP28 + name for name in ['bp-r28-closure-both', 'bp-r28-closure-change-shared',
                                         'bp-r28-closure-drive-helper', 'bp-r28-closure-look-source']],
        'each closure probe is SEM351 (origin/main: accepted, oracle exit 125 with the marker)'),
    'integration-observation/BP-R28/stated-contract-look-input-escape': (
        'C33', [BP28 + 'bp-r28-stated-contract-look-input'], 'SEM351 (origin/main: accepted, oracle exit 125)'),
    'integration-observation/BP-R28/failure-payload-scratch-escape': (
        'C33', [BP28 + 'bp-r28-failure-payload-r1', BP28 + 'bp-r28-failure-payload-r3'],
        'both are SEM351 (origin/main: accepted, oracle exit 125)'),
    'integration-observation/BP-R49/closure-token-scratch-escape': (
        'C33', [BP32 + 'bp-r49-closure-token-scratch-escape'], 'SEM351 in both modes (origin/main: accepted, oracle exit 125)'),
    'integration-observation/BP-R32/c06-coincident-use-after-free': (
        'C06', [BP32 + name for name in ['bp-r32-c06-coincident-uaf', 'bp-r44-c06-f1', 'bp-r44-c06-f6', 'bp-r44-c06-f8']],
        'each is SEM202 in both modes (origin/main: accepted, the oracle run reads poison)'),
    'member-observation/SOLVER/raw/C06-coincident': (
        'C06', [RELATION + 'C06 raw use at its own kill point keeps the loan live there unlike a use after the kill',
                RELATION + 'a loan used at its own kill point is live from its issue through that use'],
        'the raw solver keeps the loan live from its issue up to its own kill point'),
    'integration-observation/BP-R45/loop-call-result-origins': (
        'LOOP', [BP32 + name for name in ['bp-r45-loop-call-result-f9', 'bp-r45-loop-call-result-f9b',
                                          'bp-r45-loop-call-result-f9c']],
        'each is SEM202 in both modes (origin/main: accepted, the oracle run reads poison)'),
}
for name in ['p-assign', 'p-letty', 'p-match', 'p-nested', 'p-struct', 'p-tuple', 'p-var']:
    closures['fallible-join/a/' + name] = (
        'JOIN', [BP32 + 'join-a-' + name],
        'Save is SEM174 in both modes and publishes no false Committed(Eat)')

for key, (member, pins, effect) in closures.items():
    slice_name, review = SLICES[member]
    row = rows[key]
    row['contractRepair'] = {'slice': slice_name, 'reviewEvidence': review, 'reviewEvidenceSha256': sha(review),
                             'flippedPins': pins,
                             'note': 'Repaired by ' + slice_name + ' in BORROW-SOUNDNESS-INTEGRATION-001: ' + effect + '.'}
    row['mechanism']['verdict'] = 'REPAIR'
    row['mechanism']['reason'] = ('Repaired by ' + slice_name + ' (soundness integration, BP-R86): ' + effect
                                  + '. Earlier reason: ' + row['mechanism']['reason'].split(' Earlier reason: ')[-1])
    row['mechanism']['trigger'] = 'BORROW-SOUNDNESS-INTEGRATION-001'
    row['mechanism']['stdImpact'] = 'none'


for row in [rows[key] for key in closures] + [rows['fallible-join/a/p-let']]:
    # Historical-pin gaps describe retained evidence, not the defect; they stay.
    kept = [gap for gap in row['openGaps'] if gap.startswith('missing-pin:') or gap == 'historical-body-not-retained']
    row['openGaps'] = kept + [gap for gap in ['current-execution-in-ledger'] if gap not in kept]

# BP-R90 F4: p-let is SEM149 then SEM174 on origin/main and on the bundle, so nothing flipped. Its closure
# argument is the Join(a) contract itself: FALLIBLE-JOIN-DISPOSITION-001 makes the rule total, so the
# shape stays rejected however the earlier SEM149 changes.
P_LET = rows['fallible-join/a/p-let']
slice_name, review = SLICES['JOIN']
P_LET['contractRepair'] = {
    'slice': slice_name, 'reviewEvidence': review, 'reviewEvidenceSha256': sha(review), 'flippedPins': [],
    'note': ('Rejected before and after, no flip: origin/main and BORROW-SOUNDNESS-INTEGRATION-001 both report SEM149 '
             'then SEM174, and the pin ' + BP32 + 'join-a-p-let keeps asserting it. The row closes on the Join(a) '
             'contract ' + slice_name + ' makes total (a Take parameter moved outside a recognised disposition site '
             'is an incomplete path, SEM174), not on a flip.')}
P_LET['mechanism']['verdict'] = 'REPAIR'
P_LET['mechanism']['reason'] = (
    'Rejected before and after (SEM149, then SEM174); the Join(a) rule of ' + slice_name + ' covers the shape '
    '(soundness integration, BP-R86, BP-R90). Earlier reason: ' + P_LET['mechanism']['reason'].split(' Earlier reason: ')[-1])
P_LET['mechanism']['trigger'] = 'BORROW-SOUNDNESS-INTEGRATION-001'
P_LET['mechanism']['stdImpact'] = 'none'

MIR062 = rows['integration-observation/BP-R22/holder-from-scratch-MIR062']
MIR062['mechanism'] = {
    'verdict': 'REPAIR',
    'reason': 'The language-correct located rejection: SCRATCH-CLAIM-CONTAINER-ESCAPE-001 reports SEM351 ("a value in '
              "'Run' keeps the allocation backing of scratch region 'temp' and leaves the region\") before relation "
              'inference, so the MIR062 internal error is no longer reached and the program is never accepted (BP-R66, '
              'BP-R73). Pinned by BorrowBaselineLedgerTests "BP-R22 census probes". C33 record row '
              'internal-error/v6-holder-mir062 is this row.',
    'trigger': 'BORROW-SOUNDNESS-INTEGRATION-001', 'stdImpact': 'none'}
MIR062['openGaps'] = ['current-execution-in-ledger']

R61 = rows['integration-observation/BP-R61/mutable-alias-retention']
note = ('Soundness integration (BP-R85): the Keep3 shape (a MutView inside a taken aggregate) is now rejected by '
        'SCRATCH-CLAIM-CONTAINER-ESCAPE-001 (SEM351, fail-closed) and pinned in '
        'fail/control/fallible-take-mutable-alias-aggregate-token with census row '
        'residual/token-inside-aggregate-callee-store; this row keeps the Keep, Keep2 and StashSp shapes.')
if note not in R61['mechanism']['reason']:
    R61['mechanism']['reason'] += ' ' + note


# 3. New rows.
def new_row(key, kind, partition, owner, verdict, reason, trigger, std, refs, twins, gaps, description, source, contract=None):
    if key in rows:
        return
    row = {
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': source, 'historicalDescription': description,
                         'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': kind, 'rowKind': 'production', 'caseRefs': refs, 'historicalPins': [],
        'contractArgument': contract,
        'unsafeTwinRefs': [{'caseId': twin, 'mechanism': owner, 'distinction': distinction, 'reviewed': False}
                           for twin, distinction in twins],
        'partition': partition, 'owner': owner,
        'mechanism': {'verdict': verdict, 'reason': reason, 'trigger': trigger, 'stdImpact': std},
        'status': 'open', 'openGaps': gaps, 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': base,
                             'sourceChanges': True, 'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [key],
                          'reason': 'Member record row for the census join, added by the soundness integration (BP-R86).',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(row)
    rows[key] = row
    report.append('new row ' + key)


C33_RECORD = 'roadmap/assessments/scratch-claim-container-escape-001/README.md'
JOIN_RECORD = 'roadmap/assessments/fallible-join-disposition-001/README.md'
INT_RECORD = 'roadmap/assessments/borrow-soundness-integration-001/integration-record.md'
CB1_OWNER = 'owner decision CB1, then BORROW-PRECISION-001 or the Std rewrite'
CB1_REASON = ('NEW mechanism: a Change input as a retention source for allocation backing (decision-log row CB1, '
              'pending explicit owner ratification). BA8 as ratified rejects the store; the program is sound.')
C33_COLLECT = ('tests/corpus/fail/memory-safety/scratch-claim-container-collect.buk',
               'C33 c1: the Collect over a claim-retaining iterator whose Shared lives in a scratch region (oracle 125 '
               'on origin/main)')
C33_LOOP = ('tests/corpus/fail/memory-safety/scratch-claim-container-loop.buk',
            "C33 c3: the same Step store in a loop, the Shared in a scratch region (native crash on origin/main)")
C33_HELPER = ('tests/corpus/fail/memory-safety/scratch-claim-container-change-shared-helper.buk',
              'C33 round-1 F4 (d): the Change Shared a helper moves into the Change List lives in a scratch region')
for name, path, std, twins in [
        ('g10b-collect-shared-claim-change-helper', 'tests/corpus/fail/memory-safety/g10b-collect-shared-claim-change-helper.buk',
         'Collect over claim-retaining iterators is rejected', [C33_COLLECT]),
        ('g10b-loop-shared-claim-change-helper', 'tests/corpus/fail/memory-safety/g10b-loop-shared-claim-change-helper.buk',
         'none (user helper)', [C33_LOOP]),
        ('g3c-default-collect-claim-change-helper', 'tests/corpus/fail/memory-safety/g3c-default-collect-claim-change-helper.buk',
         'Collect over claim-retaining iterators', [C33_COLLECT]),
        ('confref-collect-forwarded-item-field-change-helper',
         'tests/corpus/fail/relations/confref-collect-forwarded-item-field-change-helper.buk',
         'Collect over iterators whose ItemRelation forwards the receiver',
         [(C33_COLLECT[0], C33_COLLECT[1] + '; the same store through an inferred relation')]),
        ('claim-change-to-change-store', 'tests/corpus/fail/memory-safety/claim-change-to-change-store.buk',
         'none (user helper)', [C33_HELPER])]:
    new_row('residual/CB1/' + name, 'false-rejection', 'residual', CB1_OWNER, 'NEW', CB1_REASON,
            'owner ratification of CB1', std, [path], twins, ['owner-decision-CB1'],
            'C33 census table: sound program rejected by BA8 as ratified (SEM351/SEM356).', C33_RECORD)

new_row('precision/v11-call-result-backing-loan', 'false-rejection', 'programme-owned', 'BORROW-PRECISION-001', 'REPAIR',
        "The caller-side backing loan of a non-transfer BackedBy source loans the source place, not its allocation "
        "backing: `return source.One()` with a local `source` (claim in outer storage) is SEM351 \"outlives 'source'\"; "
        'a Change-parameter source is accepted.', 'BORROW-PRECISION-001 (CB1 narrowing)', 'none', [], [],
        ['executable-pin'], 'C33 census table, precision review v11.', C33_RECORD)
new_row('residual/token-allocator-or-look-claim-retained', 'false-rejection', 'residual',
        'OD2b follow-up, BORROW-PRECISION-001', 'NEW',
        'A token referent that can hold allocation backing retains a scratch allocator, a scratch-backed Look argument '
        "or another token's referent, read only, that the callee never stores (q4, q5, r4). Needs a callee store fact "
        'for token referents, which OD2b leaves unstatable.', 'OD2b follow-up', 'none (user helpers)',
        ['tests/corpus/fail/memory-safety/scratch-claim-container-token-allocator-unstored.buk',
         'tests/corpus/fail/memory-safety/scratch-claim-container-token-look-unstored.buk',
         'tests/corpus/fail/memory-safety/scratch-claim-container-token-referent-unstored.buk'],
        [('tests/corpus/fail/memory-safety/scratch-claim-container-token-scratch-allocator.buk',
          'u4b: the callee stores what it allocates in the scratch allocator (oracle 125 on 6d694f7a4)'),
         ('tests/corpus/fail/memory-safety/scratch-claim-container-token-look-claim.buk',
          'u5b: the callee stores a claim of the scratch-backed Look argument (oracle 125)'),
         ('tests/corpus/fail/memory-safety/scratch-claim-container-token-two-token-swap.buk',
          "u1: the callee moves the other token's referent contents (oracle 125)")],
        ['owner-decision-OD2b-follow-up'], 'C33 census table (BP-R74, BP-R79 P3-2).', C33_RECORD)
new_row('residual/token-referent-buffer-backing', 'false-rejection', 'residual', 'BORROW-PRECISION-001', 'NEW',
        "Another token's referent place retains its container's own buffer backing with its contents' (r3b): a backing "
        'loan names the scratch region, not the allocation, so the split needs a per-allocation "own buffer only" '
        "backing fact issued from the producer's stated contract (BP-R82; no special case for builtin constructors).",
        'BORROW-PRECISION-001 (Sprint 4)', 'none (user helpers)',
        ['tests/corpus/fail/memory-safety/scratch-claim-container-token-buffer-unstored.buk'],
        [('tests/corpus/fail/memory-safety/scratch-claim-container-token-two-token-swap.buk',
          "u1: the contents of the other token's referent are moved, not only counted")],
        ['new-mechanism-own-buffer-backing'], 'C33 census table (BP-R82).', C33_RECORD)
new_row('diagnostic/scope-end-first-carrier-name', 'diagnostic-stage', 'programme-owned', 'BORROW-WITNESS-001', 'REPAIR',
        "A scope-end conflict names the loan's first carrier (BorrowSolve.addConflict, Seq.tryHead), not the holder "
        'live at the witness use: u1 names the inner list xs where the outer ys holds the owner; pre-existing.',
        'BORROW-WITNESS-001 diagnostics (Sprint 3)', 'none',
        ['tests/corpus/fail/memory-safety/scratch-claim-container-token-two-token-swap.buk'], [],
        ['located-diagnostic'], 'C33 census table.', C33_RECORD)
new_row('residual/token-inside-aggregate-callee-store', 'false-rejection', 'residual', 'BORROW-PRECISION-001', 'NEW',
        'No retention reaches the referent of a write token held inside an aggregate parameter (a Take struct or '
        "tuple): the caller's write-token retention sees only top-level tokens. The callee therefore fails closed "
        "(BorrowForwarding.incomingDependencies): a store through such a token admits only a value read out of that "
        "token's own referent; any other input's value, a sibling field of the same aggregate, another token's "
        'referent, or a value read through any input is SEM351 (BP-R85 i1/i3, BP-R89 j1/j2, BP-R90 x11/x8, BP-R91 '
        'n1/n3/n4). The source-side variant (BP-R91 n5): a value read through a token held inside an aggregate '
        'parameter and stored through a top-level token is SEM351 too, because the caller keeps only a top-level '
        "token's referent backing. BP-R92 widens the class to nested tokens (a token whose referent holds write "
        'tokens: z1, z2, z4, and the source-free z2 mirror g10b/sf-scratch-claim-nested-token in both library modes) '
        "and to a parameter allocator's backing stored through a held token (z6): own referent means the longest "
        'token-typed prefix of the written place, through no nested token on either path. '
        "Each sound outer-allocated twin is a false rejection (origin/main: native 42, "
        'oracle 42); each unsafe twin was accepted on origin/main with a poison read (0xDDDDDDDE) or oracle exit 125. '
        'Re-admitting the twins needs caller-side retention through aggregate token fields (a NEW mechanism).',
        'BORROW-PRECISION-001 (Sprint 4)', 'none (user helpers)',
        ['tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-outer.buk',
         'tests/corpus/fail/control/fallible-take-mutable-alias-aggregate-token.buk']
        + [AGGREGATE + name + '-outer.buk' for name in AGGREGATE_PINS],
        [('tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-scratch.buk',
          'i1: the stored list is allocated in the scratch region the array outlives')]
        + [(AGGREGATE + name + '.buk', shape + ', allocated in the scratch region') for name, shape in AGGREGATE_PINS.items()],
        ['new-mechanism-aggregate-token-retention'],
        'Soundness integration: C33 x JOIN (BP-R85) and the aggregate-token class (BP-R89, BP-R90, BP-R91).', INT_RECORD)
BB1_OWNER = 'FALLIBLE-TAKE-RECLAIM-001 / BB1'
JOIN_A_TWIN = ('roadmap/assessments/borrow-baseline-001/fallible-probes/join-a-p-assign.buk',
               'Join(a) p-assign: the Take parameter is moved into a local outside a disposition site and the caller '
               'was told Committed(Eat) (origin/main accepted it, exit 42); the sound shapes hand the owner on or back')
new_row('false-rejection/BB1/fallible-take-sound-false-rejections', 'false-rejection', 'programme-owned', BB1_OWNER, 'NEW',
        'FALLIBLE-JOIN-DISPOSITION-001 makes the Join(a) rule total: any move of the Take parameter outside a '
        'recognised disposition site is an incomplete path (SEM174). Ten sound shapes are rejected with it '
        '(ThenCommit, FailViaLocal, ChangeParam, UseCleanup, StoreThenReturn, ClosureInvoke, FailWrap, WrapThenCommit, '
        'ChangeLocalConsume, ThunkIntoResultCallee); re-admitting them needs the general "where does the owner end up" '
        'analysis and a call-result identity fact (BP-R43, BP-R51, BP-R58).',
        'BB1 (Sprint 4)', 'none', ['tests/corpus/fail/control/fallible-take-sound-false-rejections.buk'], [JOIN_A_TWIN],
        ['owner-decision-BB1'], 'JOIN flip list: sound rows pinned as SEM174.', JOIN_RECORD)
new_row('false-rejection/BB1/fallible-take-use-handed-back-owner', 'false-rejection', 'programme-owned', BB1_OWNER, 'NEW',
        '`use lock = Keep(take incoming)`, where Keep hands its Take parameter back, is sound but SEM174: recognising a '
        'handed-back owner needs a call-result identity fact (BP-R51).',
        'BB1 (Sprint 4)', 'none', ['tests/corpus/fail/control/fallible-take-use-handed-back-owner.buk'], [JOIN_A_TWIN],
        ['owner-decision-BB1'], 'JOIN flip list (BP-R51).', JOIN_RECORD)
# BP-R87: the full pre-check found two more forms of this class in NativeConcurrencyTests (Mutex hand-back,
# constructor result); their original shapes are pinned in the same row.
HANDED = rows['false-rejection/BB1/fallible-take-use-handed-back-owner']
for pin in ['tests/corpus/fail/control/fallible-take-use-handed-back-owner-mutex.buk',
            'tests/corpus/fail/control/fallible-take-use-constructor-result-owner.buk']:
    if pin not in HANDED['caseRefs']:
        HANDED['caseRefs'].append(pin)
        report.append('pin ' + pin)
EXTRA = (' Soundness integration (BP-R87): the constructor-result form `use x = T.Create(take owner)` inside a fallible '
         'Take function is the same class and a common async/Std idiom; BB1 must treat it as a priority shape.')
if EXTRA not in HANDED['mechanism']['reason']:
    HANDED['mechanism']['reason'] += EXTRA

N9 = 'roadmap/assessments/era1-integration-001/std-rewrite-regressions/n9-list-token-for-take.buk'
H27 = 'roadmap/assessments/borrow-soundness-integration-001/probes/c06-review-h27-loop-pattern-binding-hir027.buk'
LEDGER_PINS = "tests/Buk.Tests/BorrowBaselineLedgerTests.fs#soundness integration census probes retain today's outcome"
new_row('soundness/era1-n9-list-token-for-take', 'soundness', 'programme-owned', 'BORROW-CORE-001 TOTAL-MIR', 'REPAIR',
        'era1 n9 (BP-R67): a MutView token stored with List.AddReserved and consumed by `for x in take xs` writes a span '
        'of `a`, which dies first; accepted on origin/main and on the soundness-integrated tree, native exit 1 instead of '
        '42, poison-quarantine oracle exit 1 (a dangling read of a dead stack array; the heap oracle does not track stack '
        'storage). Expected: SEM202. Repair: AddReserved as a definition of element places, plus the for-take yield. '
        "Pinned at today's outcome by " + LEDGER_PINS + '.',
        'BORROW-CORE-001 TOTAL-MIR (Sprint 2)', 'none', [N9], [], ['owning-repair-BORROW-CORE-001-TOTAL-MIR'],
        'era1 Std-rewrite regression n9, triaged on the soundness-integrated tree (BP-R67).',
        'roadmap/assessments/era1-integration-001/std-rewrite-regressions/README.md',
        contract=dict(rows['integration-observation/BP-R45/loop-call-result-origins']['contractArgument']))
new_row('internal-error/c06-review-h27-loop-pattern-binding-HIR027', 'internal-error', 'programme-owned',
        'BORROW-CORE-001 TOTAL-VERIFY', 'REPAIR',
        'ConsumerVerification "HIR027 loop body retires outer local" for `var kk = k` on a pattern binding inside a loop '
        '(C06 review r2 probe h27); the same on origin/main. Fail-closed. Expected: a located user outcome. Pinned by '
        + LEDGER_PINS + '.', 'BORROW-CORE-001 TOTAL-VERIFY (Sprint 2)', 'none', [H27], [],
        ['owning-mechanism-adjudication'], 'C06 review r2, pre-existing internal error.', INT_RECORD)

# BP-R88: the NativeConcurrencyTests Collect program is the CB1 Collect class; its pin joins the CB1 row.
CB1_COLLECT = rows['residual/CB1/g10b-collect-shared-claim-change-helper']
COLLECT_PIN = 'tests/corpus/fail/memory-safety/collect-claim-retaining-resources-discharge.buk'
if COLLECT_PIN not in CB1_COLLECT['caseRefs']:
    CB1_COLLECT['caseRefs'].append(COLLECT_PIN)
    CB1_COLLECT['mechanism']['reason'] += (
        ' Soundness integration (BP-R88): NativeConcurrencyTests "Iterator Collect discharges each materialized resource" '
        "(origin/main: accepted, 42) is this class; it now asserts today's SEM351 and is pinned as " + COLLECT_PIN
        + '. Restore the native Collect discharge test when CB1 lands.')
    report.append('pin ' + COLLECT_PIN)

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
print('\n'.join(report))
