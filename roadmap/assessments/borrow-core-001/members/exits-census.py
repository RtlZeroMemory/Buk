"""EXITS census re-pin and adjudication (BORROW-CORE-001 T2.8-T2.11; rulings BP-R77, BP-R94).

Run from the worktree root: python roadmap/assessments/borrow-core-001/members/exits-census.py ffe430cce
1. Re-pins the sha256 of every census sourceFiles entry, and the inputSha256/sourceSha256 of every
   test-method case, whose file this branch changed since <base>. A test-method case is re-pinned only
   when its own method body is byte-identical to <base> (printed as the method-body identity).
   No observation and no compiler, assembly or driver identity is written.
2. Records the T2.10 cannot-target proof on claim/C20/place-cleanup-summary: the reason, the
   contract argument and the pins; the affirmative-pipeline-facts gap is closed by the executed MIR
   pin. The row stays open for the integration's executed observation (current-execution).
3. Adds the soundness rows soundness/callable-refinement-drops-backing (BP-R105, BP-R111) and
   soundness/slot-described-result-undescribed-take-path (BP-R132), both T2.12b, with their pins, and keeps
   the provisional accounting counters in step. They stay open for the integration's executed observation
   (the ledger admits `adjudicated` only with one); their contractRepair is added once the review clears.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


def pure_insertion(path):
    hunks = [line for line in git('diff', '-U0', base, '--', path).splitlines() if line.startswith('@@')]
    return all(hunk.split(' ')[1].endswith(',0') for hunk in hunks)


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

report = []
for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

def method_body(text, method):
    # The test member named ``method``, from its attribute block to the next member.
    name = '``' + method.split('.')[-1] + '``'
    lines = text.splitlines()
    start = next((i for i, line in enumerate(lines) if name in line and 'member' in line), None)
    if start is None:
        # A census method name that no longer exists in the file (renamed before the base): no body.
        return None
    while start > 0 and lines[start - 1].lstrip().startswith(('[<', 'InlineData', 'Trait', '//')):
        start -= 1
    end = start + 1
    while end < len(lines) and not (lines[end].startswith('    [<') or lines[end].startswith('    member ')):
        end += 1
    return '\n'.join(lines[start:end])


for case in census['cases']:
    path = case.get('path')
    if case.get('kind') != 'test-method' or path not in changed:
        continue
    digest = sha(path)
    if case['inputSha256'] != digest or case['sourceSha256'] != digest:
        method = case.get('method') or case['id'].split('#', 1)[1]
        before = method_body(git('show', base + ':' + path), method)
        with open(path, encoding='utf-8') as handle:
            after = method_body(handle.read(), method)
        identity = 'identical' if before == after else 'CHANGED'
        assert identity == 'identical' or pure_insertion(path), 'method body changed: ' + case['id']
        case['inputSha256'] = digest
        case['sourceSha256'] = digest
        report.append('case %s (method body %s, %s)' % (case['id'], identity, path))

PROOF = (
    'Cannot-target proof (BORROW-CORE-001 T2.10, EXITS). Place cleanups have one producer, the canonical '
    'rollback origins of a suspending invoke (MirTransforms): the place a retiring Take pass of that invoke '
    'moves, which is a MoveAccess in the body and an AccessTake in the summary, so every loan of it conflicts '
    'at the invoke; effects through views the moved value carries are authorized by the loans it carries. A '
    'Look parameter place cannot be moved (SEM207) and a Change parameter moved out at a suspension is '
    'rejected (GC4, SEM207), so no place cleanup is rooted in a Look or Change parameter. A structured child '
    'cannot be live at a cancel edge: Std.Thread Scope bodies are non-suspending callables (lib/Std.Thread '
    'Scope signature). Pinned by BorrowBaselineProductionTests "cancellation place cleanups target only places '
    'their invoke moves" and tests/corpus/*/borrow-core-exits/c20-*. No witness exists, so no planned '
    'cancellation points are grafted. Earlier reason: Pre-rejected CE5 does not settle non-thunk place-cleanup '
    'summary production reach.')

for row in census['rows']:
    if row['id'] != 'claim/C20/place-cleanup-summary':
        continue
    # A later executed adjudication (the closeout's census triage) supersedes the member proof.
    if row['mechanism']['reason'] != PROOF and not row['mechanism']['trigger'].startswith('BORROW-CLOSEOUT'):
        row['mechanism']['reason'] = PROOF
        row['mechanism']['trigger'] = 'BORROW-CORE-001 T2.10'
        row['mechanism']['stdImpact'] = 'none'
        row['contractArgument'] = {
            'path': 'compiler/borrow-solver.md',
            'section': 'Cancellation place cleanups (C20)',
            'text': 'Place cleanups target only places their own invoke moves with a retiring Take pass; no '
                    'Look or Change parameter place, and no place a live structured child holds.'}
        row['openGaps'] = [gap for gap in row['openGaps']
                           if gap != 'solver-promoted-pin-and-affirmative-pipeline-facts']
        report.append('adjudicated reason ' + row['id'])

T212B_CONTRACT = {
    'path': 'language/borrowing.md',
    'section': 'Boundary relations',
    'text': 'Every caller of a callable type or an interface slot assumes allocation backing: an allocation-backed '
            'result of a call through such a contract is backed by every argument that can hold allocation '
            'backing, whether the contract describes the result or not. A stated declaration contract is read '
            'as exact, so it must state every Take transfer and backing of an allocation-backed result (SEM358).'}

T212B_ROWS = [
    ('soundness/callable-refinement-drops-backing',
     'JOINS gate F1 (BP-R105) and RESIDUALS forged-transfer-stated-backing (BP-R111): when the required contract '
     'describes the result, callable or slot refinement drops allocation backing and view-free Take transfers, '
     'and a stated declaration contract omitting a Take transfer hid it from direct callers; a04, a10, a12 and '
     'a13 built and ran corrupted on ffe430cce (native 7 / oracle DDDDDDDD; a13 native 0, oracle 0x7D). Repair '
     '(T2.12b): the caller default (BorrowRecovery.undescribedBacking, BorrowCalls.contractBacking) applies to '
     'every call through a callable type or slot, described result or not; BorrowExports compares a stated '
     'contract of an allocation-backed result (SEM358). Pinned SEM351/SEM358 in Production and shadow-assert '
     'and source-free (NativeCallableTests "source-free callable and slot contracts keep the allocation backing '
     'their implementations drop"); valid twins run 42 natively and under the oracle.',
     ['tests/corpus/fail/borrow-core-exits/t212b-closure-described-scratch-backing.buk',
      'tests/corpus/fail/borrow-core-exits/t212b-callable-described-take-transfer.buk',
      'tests/corpus/fail/borrow-core-exits/t212b-slot-described-take-transfer.buk',
      'tests/corpus/fail/borrow-core-exits/t212b-a13-stated-contract-omits-transfer.buk',
      'tests/corpus/fail/borrow-core-exits/t212b-a13-stated-transfer-scratch-escape.buk',
      'tests/corpus/fail/borrow-core-exits/t212b-closure-described-list-only.buk',
      'tests/corpus/run/borrow-core-exits/t212b-closure-described-outer-backing.buk',
      'tests/corpus/run/borrow-core-exits/t212b-closure-described-scratch-local.buk',
      'tests/corpus/run/borrow-core-exits/t212b-callable-described-outer-transfer.buk',
      'tests/corpus/run/borrow-core-exits/t212b-slot-described-scratch-local.buk',
      'tests/corpus/run/borrow-core-exits/t212b-a13-stated-transfer-outer-storage.buk']),
    ('soundness/slot-described-result-undescribed-take-path',
     'RELATIONS g6/g7/g8 (BP-R131, BP-R132): a slot stating `.SharedFrom(a)` describes the result, so at '
     'SemanticGeneric its Pair.L path holding the moved `take l` read without BackedBy and a scratch List '
     'escaped through the slot in a generic (g8 native 8 / oracle 8 instead of 42 on 6383be76b; g6, g7 accepted '
     'in Production, caught only by the Instantiated shadow). The same T2.12b rule covers it: the caller '
     'default applies to every result path, described or not. Pinned SEM351 at SemanticGeneric in Production '
     'and shadow-assert and source-free (a14, g6).',
     ['tests/corpus/fail/borrow-core-exits/t212b-a14-slot-described-undescribed-take-path.buk',
      'tests/corpus/fail/borrow-core-exits/t212b-g6-slot-generic-forward-undescribed-path.buk',
      'tests/corpus/fail/borrow-core-exits/t212b-g7-slot-generic-direct-undescribed-path.buk',
      'tests/corpus/run/borrow-core-exits/t212b-slot-described-scratch-local.buk']),
]

existing = {row['id'] for row in census['rows']}
for row_id, reason, refs in T212B_ROWS:
    if row_id in existing:
        continue
    census['rows'].append({
        'id': row_id,
        'sourceKey': row_id,
        'sourceRecord': {
            'sourceKey': row_id,
            'sourcePath': 'roadmap/assessments/borrow-core-001/members/exits.md',
            'historicalDescription': 'BORROW-CORE-001 EXITS T2.12b accepted wrong code (BP-R105, BP-R111, BP-R132).',
            'historicalTree': None,
            'historicalDiagnosticIds': []},
        'censusKind': 'soundness',
        'rowKind': 'production',
        'caseRefs': refs,
        'historicalPins': [],
        'contractArgument': T212B_CONTRACT,
        'unsafeTwinRefs': [],
        'partition': 'programme-owned',
        'owner': 'BORROW-CORE-001 EXITS',
        'mechanism': {
            'verdict': 'REPAIR',
            'reason': reason,
            'trigger': 'BORROW-CORE-001 EXITS T2.12b (Sprint 2)',
            'stdImpact': 'none'},
        'status': 'open',
        'openGaps': ['integration-executed-observation'],
        'observations': [],
        'shrinkage': None,
        'sourceInspection': {
            'tree': None,
            'kind': 'source-inspection',
            'actualExecution': None,
            'baseCommit': base,
            'sourceChanges': True,
            'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {
            'state': 'pending',
            'candidateKind': 'soundness',
            'censusRefs': [row_id],
            'reason': 'Member record row for the census join, added by EXITS T2.12b.',
            'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + row_id)

# BP-R152: the T2.12c returned-result twin fails closed with MIR062 under T2.12b's stated-contract
# comparison (inference gives None for a Replace return). A REPAIR inside today's contract, carried
# to REPAIRS; the probe is tracked, never a corpus pin (an internal error is never a pin).
MIR062_ROW = 'internal-error/replace-return-explicit-contract-MIR062'
MIR062_PROBE = 'roadmap/assessments/borrow-core-001/probes/replace-return-explicit-contract-mir062.buk'
if MIR062_ROW not in existing:
    census['rows'].append({
        'id': MIR062_ROW,
        'sourceKey': MIR062_ROW,
        'sourceRecord': {
            'sourceKey': MIR062_ROW,
            'sourcePath': 'roadmap/assessments/borrow-core-001/members/exits.md',
            'historicalDescription': 'BORROW-CORE-001 EXITS T2.12c returned-result twin (BP-R146, BP-R152); '
                                     'observed with TM-34 in a temporary tree, with and without the T2.12c arms.',
            'historicalTree': None,
            'historicalDiagnosticIds': ['MIR062']},
        'censusKind': 'internal-error',
        'rowKind': 'internal-error',
        'caseRefs': [MIR062_PROBE],
        'historicalPins': [],
        'contractArgument': None,
        'unsafeTwinRefs': [],
        'partition': 'programme-owned',
        'owner': 'BORROW-CORE-001 REPAIRS',
        'mechanism': {
            'verdict': 'REPAIR',
            'reason': 'internal: MIR062 invalid inferred relation summary (inference failed). '
                      'BorrowExports.verifyResultContract compares a stated contract of an allocation-backed '
                      'result (T2.12b, BP-R111); MirRelationInference resolves no facts for a returned '
                      '`.Some(slot.Replace(take spare))`, so the comparison has no inference. Fails closed.',
            'trigger': 'BORROW-CORE-001 EXITS T2.12c (BP-R152)',
            'stdImpact': 'none'},
        'status': 'open',
        'openGaps': ['current-execution-in-ledger', 'owning-mechanism-repair'],
        'observations': [],
        'shrinkage': None,
        'sourceInspection': {
            'tree': None,
            'kind': 'source-inspection',
            'actualExecution': None,
            'baseCommit': base,
            'sourceChanges': True,
            'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {
            'state': 'pending',
            'candidateKind': 'internal-error',
            'censusRefs': [MIR062_ROW],
            'reason': 'Member record row (BP-R152), carried open to REPAIRS.',
            'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + MIR062_ROW)

# BP-R158, BP-R159: a generic template returning `slot.Replace(take r)` projects an empty result contract,
# so main read its Replace result as unbacked (accepted wrong code: the escape ran oracle 125 on
# ffe430cce). T2.12b's application comparison fails closed (SEM358), which also rejects the valid twin
# until the template projects backed_by(result, slot).
GENERIC_REPLACE_ROW = 'residual/generic-replace-template-empty-contract'
GENERIC_REPLACE_CASES = ['tests/borrow-matrix/g10b/sf-generic-replace-result-escape',
                         'tests/borrow-matrix/g10b/sf-scratch-claim-token-put-valid']
if GENERIC_REPLACE_ROW not in existing:
    census['rows'].append({
        'id': GENERIC_REPLACE_ROW,
        'sourceKey': GENERIC_REPLACE_ROW,
        'sourceRecord': {
            'sourceKey': GENERIC_REPLACE_ROW,
            'sourcePath': 'roadmap/assessments/borrow-core-001/members/exits.md',
            'historicalDescription': 'BORROW-CORE-001 EXITS BP-R158: the T2.12b x TOTAL-VERIFY interaction on '
                                     'sf-scratch-claim-token-put-valid exposed an empty generic Replace template '
                                     'contract; the escape twin is accepted wrong code on ffe430cce.',
            'historicalTree': None,
            'historicalDiagnosticIds': ['SEM358', 'MIR062']},
        'censusKind': 'soundness',
        'rowKind': 'production',
        'caseRefs': GENERIC_REPLACE_CASES,
        'historicalPins': [],
        'contractArgument': {
            'path': 'language/borrowing.md',
            'section': 'Boundary relations',
            'text': "A MutView.Replace result is the owner moved out of the token's referent, so it keeps that "
                    "referent's allocation backing; a generic template returning it must state or infer "
                    "backed_by(result, token), never an empty result relation (BP-R158, BP-R159)."},
        'unsafeTwinRefs': [],
        'partition': 'programme-owned',
        'owner': 'BORROW-CORE-001 EXITS',
        'mechanism': {
            'verdict': 'REPAIR',
            'reason': 'Template inference reads a generic Replace result (`slot.Replace(take r)` with T unknown) '
                      'as carrying nothing, so SwapG projects an empty result contract. Main accepted the '
                      'escape (native 42, oracle 125) and the valid twin through it. BorrowExports compares an '
                      'application of an Explicit allocation-backed result (T2.12b) and fails closed with SEM358 '
                      'on both. Repair: template inference reads a generic Replace result as '
                      'BackedBy(result, token), and the application drops the replacing value.',
            'trigger': 'BORROW-CORE-001 EXITS (BP-R158, BP-R159)',
            'stdImpact': 'none'},
        'status': 'open',
        'openGaps': ['owning-mechanism-adjudication', 'integration-executed-observation'],
        'observations': [],
        'shrinkage': None,
        'sourceInspection': {
            'tree': None,
            'kind': 'source-inspection',
            'actualExecution': None,
            'baseCommit': base,
            'sourceChanges': True,
            'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {
            'state': 'pending',
            'candidateKind': 'soundness',
            'censusRefs': [GENERIC_REPLACE_ROW],
            'reason': 'Member record row (BP-R159), open until the template repair lands.',
            'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + GENERIC_REPLACE_ROW)

# BP-R160 soundness rows (review rev-total-mir r1 P1-2): accepted wrong code fixed by EXITS, each with its
# fail pin and valid twin. Open until the integration's executed observation, like the T2.12b rows.
BP_R160_ROWS = [
    ('soundness/replace-result-retained-referent-backing',
     ['tests/corpus/fail/borrow-core/view-replace-result-inline-local-store.buk',
      'tests/corpus/run/borrow-core/view-replace-result-inline-local-close.buk'],
     'BP-R160 (a): an inline `use r = slot.Replace(...)` stored into a list that outlives a scratch region '
     'was accepted on the integrated tree (native 42, oracle build 125 VIOLATION).',
     "A MutView.Replace result is the owner moved out of the token's referent, so it keeps the allocation "
     "backing the referent holds, including what a call retained into the referent's container (BP-R160).",
     'The allocation-backing recovery reached the Replace referent (the list `inner`) but did not follow the '
     'own-body retention (`inner.AddReserved(...)`) that put the scratch-backed claim there; that retention '
     'was visible only as a carrier loan on `inner`. Repair (BorrowRecovery.recoverLoadedLocal / '
     'recoverCallRetentions): the backing recovery follows own-body retentions into a loaded local, and an '
     'element retention keeps the retained value whole.'),
    ('soundness/closure-take-capture-scratch-backing',
     ['tests/corpus/fail/borrow-core/closure-take-capture-replace-result-escape.buk',
      'tests/corpus/fail/borrow-core/closure-take-capture-scratch-box-escape.buk',
      'tests/corpus/run/borrow-core/closure-take-capture-storage-valid.buk',
      'tests/corpus/run/borrow-core/closure-take-capture-scratch-local-valid.buk'],
     'BP-R160 (b): a scratch-backed value captured by `take` into a closure that stores it into an outer '
     'Change capture was accepted on main ffe430cce (oracle build 127), Replace result or direct Box alike.',
     'A value a closure stores into one of its Change captures keeps its allocation backing in that '
     'destination, as a call retention does (C33, BP-R160).',
     'Forwarding read the stored capture at the invocation, where a `take` capture no longer holds its loans '
     '(they moved into the closure), and no backing loan was issued for the destination. Repair '
     '(BorrowIssue.callRetentions): a closure invoked at a point that stores a captured value into a Change '
     'capture is an AllocationBacking retention of that value into the destination, so the scratch backing is '
     'recovered from the capture and issued there.'),
    ('soundness/replace-result-token-lineage-backing',
     [
      'tests/corpus/fail/borrow-core/bp-r179-q01-view-struct-let-bound.buk',
      'tests/corpus/run/borrow-core/bp-r179-q01-view-struct-let-bound-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-q02-view-struct-field-copy-out.buk',
      'tests/corpus/run/borrow-core/bp-r179-q02-view-struct-field-copy-out-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-q03-tuple-holding-span.buk',
      'tests/corpus/run/borrow-core/bp-r179-q03-tuple-holding-span-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-a04-view-struct-temp-replace-inline.buk',
      'tests/corpus/run/borrow-core/bp-r179-a04-view-struct-temp-replace-inline-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-w04-tuple-destructure-inline.buk',
      'tests/corpus/run/borrow-core/bp-r179-w04-tuple-destructure-inline-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-c02-closure-replace-captured-token.buk',
      'tests/corpus/run/borrow-core/bp-r179-c02-closure-replace-captured-token-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-q06-closure-token-replace-let.buk',
      'tests/corpus/run/borrow-core/bp-r179-q06-closure-token-replace-let-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-q09-callable-param-token.buk',
      'tests/corpus/run/borrow-core/bp-r179-q09-callable-param-token-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r179-q10-closure-token-param.buk',
      'tests/corpus/run/borrow-core/bp-r179-q10-closure-token-param-storage-valid.buk'],
     'BP-R179 (core-soundness final review P1-1, P2-1): a Replace result through a token reached by a '
     'view-struct field, a tuple, a closure capture or a callable argument was accepted with a temp-backed old '
     'element stored past the region (oracle 127); q02, q03, a04 and w04 were MIR032 on main 6383be76b.',
     "A MutView.Replace result keeps the allocation backing of the token's referent however the token "
     "travelled; when the referent's storage cannot be named, every backing reachable from the token's "
     "lineage is an upper bound (BP-R179).",
     'elementStorage resolved only direct span/list tokens; a token loaded from an aggregate field, a capture '
     'or an argument reached no storage, and the backing recovery stopped at the compiler-known view. Repair '
     '(BorrowRecovery.recoverValue): for a root that holds no view, the allocation-backing recovery follows a '
     'compiler-known view into its operand, so the viewed storage and its elements back the owner.'),
    ('soundness/terminator-operand-call-retention',
     ['tests/corpus/fail/borrow-core/bp-r199-v3-scalar-beside-put-direct-view.buk', 'tests/corpus/fail/borrow-core/bp-r199-v4-const-beside-put-call.buk', 'tests/corpus/fail/borrow-core/bp-r199-v6-put-call-beside-scalar.buk', 'tests/corpus/fail/borrow-core/bp-r199-v10-heap-uaf-plus-put.buk', 'tests/corpus/fail/borrow-core/bp-r199-x1-less-put.buk', 'tests/corpus/fail/borrow-core/bp-r199-x2-if-eq-put.buk', 'tests/corpus/fail/borrow-core/bp-r199-x3-and-put.buk', 'tests/corpus/fail/borrow-core/bp-r199-x4-nested-arith.buk', 'tests/corpus/run/borrow-core/bp-r199-v10v-storage-valid.buk', 'tests/corpus/run/borrow-core/bp-r199-v3-scalar-beside-put-direct-view-twin.buk', 'tests/corpus/run/borrow-core/bp-r199-v4-const-beside-put-call-twin.buk', 'tests/corpus/run/borrow-core/bp-r199-x1-less-put-twin.buk', 'tests/corpus/run/borrow-core/bp-r199-x2-if-eq-put-twin.buk', 'tests/corpus/run/borrow-core/bp-r199-x3-and-put-twin.buk', 'tests/corpus/run/borrow-core/bp-r199-x4-nested-arith-twin.buk'],
     'BP-R199 (rev-repairs-1): `1 + Put(change h, l.AsSpan())` was accepted on main 6383be76b and read freed memory '
     '(v10 oracle 127); v3, v4, x2 (`if 0 == Put(...)`) and x4 (nested checked arithmetic) were accepted too.',
     'A call retains its arguments into its Change arguments as its contract states, wherever its result is consumed '
     '(CARRIED-LOAN-CONTAINERS-001, BP-R199).',
     'BorrowCalls.retainingCalls read only the own call of a terminator for a terminator point; a direct call sequenced '
     'inside a terminator operand (a checked binary, a comparison, a branch condition) issued no retention. Repair: a '
     'terminator point also yields the direct calls of its operand roots, as an instruction point does.'),
    ('soundness/view-parameter-replace-result-backing',
     ['tests/corpus/fail/borrow-core/bp-r202-n05-nongeneric-replace-leak.buk',
      'tests/corpus/fail/borrow-core/bp-r202-n05b-let-bound-replace-leak.buk',
      'tests/corpus/fail/borrow-core/bp-r202-n05x-no-noalloc-replace-leak.buk',
      'tests/corpus/fail/borrow-core/bp-r202-n05y-let-call-result-leak.buk',
      'tests/corpus/fail/borrow-core/bp-r202-n05t-tuple-replace-leak.buk',
      'tests/corpus/run/borrow-core/bp-r202-n05-nongeneric-replace-storage-valid.buk',
      'tests/corpus/run/borrow-core/bp-r202-n05b-let-bound-replace-storage-valid.buk',
      'tests/borrow-matrix/g10b/sf-nongeneric-replace-leak-escape',
      'tests/borrow-matrix/g10b/sf-nongeneric-replace-leak-valid'],
     'BP-R202 (core-soundness r2 P2-1): a non-generic function returning `a.Replace(take e)` through a MutView '
     'parameter, called as `keep.AddReserved(Leak(a, take e))` with `a` from a temp list, was accepted on main '
     '6383be76b and ffe430cce in both modes and both library modes (oracle reads 0xDDDDDDDA); n05t (a returned '
     'tuple) was MIR061 internal on main.',
     "A Replace result through a view parameter is backed by that view's referent backing (T2.12c): the "
     "inferred contract states backed_by(result, view parameter), and the caller follows the view argument "
     "into its referent's allocation backing (BP-R179, BP-R202).",
     'MirRelationInference read a Replace result held in a local through the canonical point recovery, which '
     "follows the token into its parameter entry; the entry was read with the token's access, so the contract "
     'stated ExclusiveBorrow(result, a), which the caller backing recovery does not follow for a view-free '
     'owner. Repair (MirRelationInference.factsAt, stored-place reading): the recovery of a view-free owner '
     'reads every access it reaches as backing, as the direct Replace reading (replacedBacking) does, so the '
      'contract states backed_by(result, a).'),
    ('soundness/derived-token-write-backing',
     ['tests/corpus/fail/borrow-core/bp-r211-eb3-token-write-moved-out.buk',
      'tests/corpus/fail/borrow-core/bp-r211-eb4-helper-put-write-moved-out.buk',
      'tests/corpus/run/borrow-core/bp-r211-eb3-token-write-moved-out-storage-valid.buk',
      'tests/corpus/run/borrow-core/bp-r211-eb4-helper-put-write-moved-out-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-g2-field-store-through-token.buk',
      'tests/corpus/run/borrow-core/bp-r211-g2-field-store-through-token-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s1-nested-field-store-through-token.buk',
      'tests/corpus/run/borrow-core/bp-r211-s1-nested-field-store-through-token-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s2-tuple-element-store-through-token.buk',
      'tests/corpus/run/borrow-core/bp-r211-s2-tuple-element-store-through-token-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s3-inline-array-element-store-through-token.buk',
      'tests/corpus/run/borrow-core/bp-r211-s3-inline-array-element-store-through-token-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s5-split-span-replace.buk',
      'tests/corpus/run/borrow-core/bp-r211-s5-split-span-replace-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s6-helper-look-field-store.buk',
      'tests/corpus/run/borrow-core/bp-r211-s6-helper-look-field-store-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s6b-helper-change-field-store.buk',
      'tests/corpus/run/borrow-core/bp-r211-s6b-helper-change-field-store-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s6c-helper-nested-field-store.buk',
      'tests/corpus/run/borrow-core/bp-r211-s6c-helper-nested-field-store-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s6d-helper-span-field-store.buk',
      'tests/corpus/run/borrow-core/bp-r211-s6d-helper-span-field-store-storage-valid.buk',
      'tests/corpus/fail/borrow-core/bp-r211-s7-closure-field-store.buk',
      'tests/corpus/run/borrow-core/bp-r211-s7-closure-field-store-storage-valid.buk',
      'tests/borrow-matrix/g10b/sf-token-write-moved-out-escape',
      'tests/borrow-matrix/g10b/sf-token-write-moved-out-valid',
      'tests/borrow-matrix/g10b/sf-token-field-store-escape',
      'tests/borrow-matrix/g10b/sf-token-field-store-valid'],
     'BP-R211 (EXITS-W6, BP-R185 design) and BP-R217 (EXITS-W7): a temp value written into a storage list element through a '
     'token derived from it (an own-body Replace, a field, nested-field, tuple-element or inline-array-element store, a helper '
     'given the MutView by Look or Change or the MutableSpan, a closure capturing the token) and moved out by a later Replace '
     'into a list that outlives the scratch region was accepted on main ffe430cce (native 42, oracle build 127; the split-span '
     'form was internal MIR061 there).',
     "The element backing of a container joins every value written into it, through the container or through any "
     "token or span derived from it, and every other input of a call or closure that receives such a token; an "
     "unresolvable token joins (BP-R185 rule 2, BP-R211, BP-R217).",
     'The allocation-backing recovery of a moved-out element followed the container load into its reaching '
     'definitions and call retentions only; a write through a derived token is no store of the container local. '
     'Repair (BorrowRecovery.recoverDerivedWrites, from recoverLoadedLocal): the backing recovery of a local joins, once '
     'per local and query on the whole carrier (BP-R225: keyed by local, so no growing prefix restarts it; BP-R238: one '
     'join per query shared by its nested walks, an outermost pass fixed point that only grows, its body scan once per '
     'body and local in it, the query work count ending in the located capacity refusal), the incoming value of each payload write and of '
     'each store of any field path through a local that may hold a token, and the other inputs of each call (read by its '
     'form, resolved or not) or closure given a token; only a direct token whose element storage resolves to another '
     'place is excluded.'),
    ('soundness/nested-call-argument-retention-escape',
     ['tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-local.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-local-array-index.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-look-param-index.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-non-indexed.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-look-param.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-callable.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-method-result.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-double-nested.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-generic.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-generic-explicit.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-try.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-callable-array.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-aggregate.buk',
      'tests/corpus/fail/borrow-core/bp-r256-nested-call-arg-escape-change-param-element.buk',
      'tests/corpus/run/borrow-core/bp-r256-nested-call-arg-caller-span-valid.buk',
      'tests/corpus/run/borrow-core/bp-r256-nested-call-arg-own-frame-valid.buk',
      'tests/corpus/run/borrow-core/bp-r256-nested-call-arg-generic-put-caller-span-valid.buk'],
     'BP-R256 (rev-places-s3 r2, "Defect outside this surface"): a borrowing call result passed directly as the '
     "argument of a Change receiver's retaining method (`l.AddReserved(Id(b.AsSpan()))`, `l.AddReserved(ItemsB(b))`, "
     "`ItemsB(loc[i])`, `ItemsB(arr[i])`, a Look struct parameter, a closure result) escaped the callee's frame: accepted "
     'on main 6560eba58 in Production and shadow-assert, native and oracle build exit 7 after a stack Clobber; the `let` '
     'form and the in-place `.AsSpan()` argument were SEM351. Review rev-exits-bpr256-r1 F1: the fix also closed a '
     "method-call result `w.Sp()`, `Id(Id(a.AsSpan()))`, generic `IdT(...)` and `IdT[Span[i32]](Id(...))`, `try IdF(...)`, "
     "a closure over a local array and an aggregate `Make(a.AsSpan())` into `List[Holder]` (base 33ebfce4d: accepted, "
     "native and oracle 7 after Clobber), and `ItemsB(arr[0])` with `change arr` (base accepted; its caller twin writing "
     "`arr[0]` while the list is live read 7).",
     'A value a call retains into a Change input keeps what it borrows past the call; a borrowing call result keeps '
     'what the call borrows, whether it is held in a local first or passed on directly (G2c3, BP-R256).',
     'BorrowForwarding.storesBorrowedResult resolved the stored value as a call (BorrowCalls.resolvedCall), but a '
     "retention's value is the retained argument under its passing form (`MirPass(Take, ItemsB(b))`), which resolves "
     "to no call, so the result's borrowed sources were never checked; a local-held result is caught by its carried "
     'loan instead. Repair: storesBorrowedResult reads the stored value through its passing form, so the direct form '
     'takes the same check as every other stored call result.'),
]
for row_id, refs, history, contract, reason in BP_R160_ROWS:
    if row_id in existing:
        # The BP-R211 row, refined after it was added (BP-R217: more pins, a wider repair), and the BP-R256
        # row (review rev-exits-bpr256-r1 F1: the closed base miscompiles pinned) keep their records in step
        # with this table.
        for row in census['rows']:
            if row['id'] == row_id and row_id in ('soundness/derived-token-write-backing', 'soundness/nested-call-argument-retention-escape') and (row['caseRefs'], row['mechanism']['reason']) != (refs, reason):
                row['caseRefs'] = refs
                row['sourceRecord']['historicalDescription'] = history
                row['contractArgument']['text'] = contract
                row['mechanism']['reason'] = reason
                report.append('refreshed row ' + row_id)
        continue
    census['rows'].append({
        'id': row_id,
        'sourceKey': row_id,
        'sourceRecord': {
            'sourceKey': row_id,
            'sourcePath': 'roadmap/assessments/borrow-core-001/members/exits.md',
            'historicalDescription': history,
            'historicalTree': None,
            'historicalDiagnosticIds': []},
        'censusKind': 'soundness',
        'rowKind': 'production',
        'caseRefs': refs,
        'historicalPins': [],
        'contractArgument': {'path': 'language/borrowing.md', 'section': 'Boundary relations', 'text': contract},
        'unsafeTwinRefs': [],
        'partition': 'programme-owned',
        'owner': 'BORROW-CORE-001 EXITS',
        'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': 'BORROW-CORE-001 EXITS (BP-R160)',
                      'stdImpact': 'none'},
        'status': 'open',
        'openGaps': ['integration-executed-observation'],
        'observations': [],
        'shrinkage': None,
        'sourceInspection': {
            'tree': None,
            'kind': 'source-inspection',
            'actualExecution': None,
            'baseCommit': base,
            'sourceChanges': True,
            'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {
            'state': 'pending',
            'candidateKind': 'soundness',
            'censusRefs': [row_id],
            'reason': 'Member record row (BP-R160), open until the integration observes it.',
            'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + row_id)


# BP-R230 / BP-R232 (EXITS-W7): the internal-error row is repaired as a located rejection; the
# element-backing false rejections are open under the NEW mechanism BORROW-ELEMENT-BACKING-001.
BP_R232_PIN = 'tests/corpus/fail/borrow-core/bp-r232-var-holder-box-get-is.buk'
BP_R232_REASON = (
    'Repaired (BP-R232, EXITS-W7): no program of this row is an internal error any more. a1 '
    '(bp-r117b-rev-a1-scratch-old-into-outer) and fn2-a1-change-token are located SEM329; the list-span reborrow, '
    'exchange-bound and a1c probes run 42 natively and in oracle builds; reserve is SEM202 and scratch-escape SEM329. '
    'The var-holder `is` form failed BorrowRecovery.forwardedSources\' weaken check: the Get receiver\'s SharedLoan on the '
    '`is`-bound payload has only a Shared sibling while its carrier holds Exclusive and Backing loans on b.Item.Some.0, so '
    'no sibling keeps the upstream BackingLoan. That reborrow is now reported as a located SEM351 (BorrowedResultEscape '
    'at the reborrow, BorrowForwarding) instead of MIR061; the problem stays set, so nothing is admitted. Its acceptance '
    'is the false-rejection row precision/is-bound-payload-reborrow-backing (BORROW-ELEMENT-BACKING-001).')
EB_REASON = 'BP-R230: element backing EB is a new body fact; T2.12c reads the container backing'
NEW_ROWS = [
    ('precision/element-backing-container-upper-bound', [],
     'BP-R230 (EXITS-W7): the core-soundness reviewer\'s s1 valid twins pv r01..r21, a02, a03, a04, c02 and nv n01..n06 '
     '(probe sets of rev-core-s1-soundness, copied to the EXITS worktree .buk/rv/s1) are rejected (SEM329, SEM351, SEM152, '
     'SEM356, SEM359): a Replace result or exchanged payload is read as backed by the whole container backing.',
     EB_REASON + '. The fact and its fail-closed rules: roadmap/slices/BORROW-ELEMENT-BACKING-001.md.'),
    ('precision/is-bound-payload-reborrow-backing', [BP_R232_PIN],
     'BP-R232 (EXITS-W7): `if b.Item is .Some(x) { x.Get() }` on a var holder Bag { Item: Option[Box[i32]] } is a sound '
     'program (42 under the reverted BP-R117 (b) relaxation) rejected with a located SEM351, formerly MIR061.',
     EB_REASON + '; the is-bound payload\'s reborrow must keep the payload\'s backing as a sibling loan, which needs the '
     'element/payload backing fact (both earlier relaxations were unsound or did not close it, REV-TOTAL-MIR P1-1).'),
]
existing = {row['id'] for row in census['rows']}
for row in census['rows']:
    if row['id'] == 'internal/list-span-box-token-call-MIR061' and row['mechanism']['reason'] != BP_R232_REASON:
        row['mechanism']['reason'] = BP_R232_REASON
        row['mechanism']['trigger'] = 'BORROW-CORE-001 EXITS (BP-R232)'
        row['caseRefs'] = [BP_R232_PIN]
        report.append('repaired row internal/list-span-box-token-call-MIR061')
for row_id, refs, history, reason in NEW_ROWS:
    if row_id in existing:
        continue
    census['rows'].append({
        'id': row_id, 'sourceKey': row_id,
        'sourceRecord': {'sourceKey': row_id, 'sourcePath': 'roadmap/assessments/borrow-core-001/members/exits.md',
                         'historicalDescription': history, 'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': 'false-rejection', 'rowKind': 'production', 'caseRefs': refs, 'historicalPins': [],
        'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'programme-owned',
        'owner': 'BORROW-ELEMENT-BACKING-001',
        'mechanism': {'verdict': 'NEW', 'reason': reason, 'trigger': 'BORROW-CORE-001 EXITS (BP-R230)', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['owning-mechanism-adjudication'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': base,
                             'sourceChanges': True, 'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': 'false-rejection', 'censusRefs': [row_id],
                          'reason': 'Deferred NEW mechanism (BP-R230), open until BORROW-ELEMENT-BACKING-001.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + row_id)

# The rows' corpus cases, through the borrow-matrix census projection (never by hand), as the
# soundness integration's census script does.
known_cases = {case['id'] for case in census['cases']}
new_case_paths = sorted(({ref for _, _, refs in T212B_ROWS for ref in refs} | {MIR062_PROBE} | set(GENERIC_REPLACE_CASES)
                         | {ref for _, refs, _, _, _ in BP_R160_ROWS for ref in refs} | {BP_R232_PIN}) - known_cases)
# Existing file cases this branch edited (BP-R211: re-located headers) are re-projected too.
edited_case_paths = sorted(case['path'] for case in census['cases']
                           if case.get('kind') == 'file' and case.get('path') in changed)
if new_case_paths or edited_case_paths:
    import os
    os.makedirs('.buk/exits-census', exist_ok=True)
    with open('.buk/exits-census/census-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_case_paths + edited_case_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + (new_case_paths + edited_case_paths)[0]
                    + ' -CensusPaths .buk/exits-census/census-paths.json'
                    + ' -Output .buk/exits-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/exits-census/census-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for case in census['cases']:
        fresh = projected.get(case['id']) if case.get('path') in edited_case_paths else None
        if fresh and (case['inputSha256'], case['sourceSha256'], case['header']) != (fresh['inputSha256'], fresh['sourceSha256'], fresh['header']):
            case['inputSha256'], case['sourceSha256'], case['header'] = fresh['inputSha256'], fresh['sourceSha256'], fresh['header']
            report.append('re-pinned case ' + case['id'])
    for path in new_case_paths:
        fresh = projected[path]
        census['cases'].append({
            'id': path, 'kind': 'source-path' if os.path.isdir(path) else 'file', 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 run -Path ' + path) if os.path.isdir(path)
                                   else ('bukc build of the probe as a Std.Kernel package on a tree with TM-34 (ddfaf4acd): ' + path) if path == MIR062_PROBE
                                   else 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                   + os.path.basename(path)[:-4][:30] + '"',
            'route': 'source', 'execution': None})
        report.append('new case ' + path)

# Accounting, recomputed as the soundness integration's census script does.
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

print('\n'.join(report) if report else 'no change')
