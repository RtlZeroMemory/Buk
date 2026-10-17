"""RELATIONS census re-pin and adjudications (BORROW-PRECISION-001, ruling BP-R77).

Run from the worktree root: python roadmap/assessments/borrow-precision-001/members/relations-census.py ffe430cce

1. Re-pins every census sourceFiles hash this branch changed since <base>.
2. Re-pins every test-method case whose file changed, printing its method-body identity.
3. Moves the file cases whose corpus file moved (fail -> run), re-projects every file case this member
   cites through the matrix runner's census projection (tools/borrow-matrix.ps1 census).
4. Applies the adjudications of the rows RELATIONS closes.
No observation, compiler, assembly or driver identity is written. Idempotent.
"""
import hashlib
import json
import os
import re
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


def method_body(text, method):
    name = method.split('#', 1)[-1].split('/', 1)[0] if '#' in method else method.split('.', 3)[-1]
    start = text.find('member _.``' + name + '``')
    if start < 0:
        return None
    following = re.compile(r'\n    (member |\[<|// )').search(text, start + 1)
    return text[start:following.start() if following else len(text)]


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []

for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

for case in census['cases']:
    if case['kind'] != 'test-method' or case['path'] not in changed:
        continue
    current = sha(case['path'])
    if case['sourceSha256'] == current and case['inputSha256'] == current:
        continue
    method = case.get('method') or case['id']
    before = method_body(git('show', base + ':' + case['path']), method)
    after = method_body(open(case['path'], encoding='utf-8').read(), method)
    identity = 'body identical' if before is not None and before == after else (
        'new method' if before is None else 'body changed')
    case['sourceSha256'] = case['inputSha256'] = current
    report.append('method ' + case['id'] + ' (' + identity + ')')

RUN = 'tests/corpus/run/'
FAIL = 'tests/corpus/fail/'
MEMBER_PROBES = 'roadmap/assessments/borrow-precision-001/members/probes/'
MOVES = {FAIL + 'from-union-borrowed-case.buk': RUN + 'from-union-borrowed-case.buk',
         FAIL + 'borrow-precision/exchange-old-payload-backing.buk':
             RUN + 'borrow-precision/exchange-old-payload-backing.buk'}
# BP-R178: FN2 no longer covers allocation-backed payloads; TV-20's run cells become member probes.
for name in ['fn2-change-token-allocation-backed-exchange', 'fn2-look-token-allocation-backed-exchange',
             'fn2-look-token-two-token-bound-exchange']:
    MOVES[RUN + 'borrow-precision/' + name + '.buk'] = MEMBER_PROBES + 'tv20-' + name + '.buk'
BP = 'borrow-precision/'
RAS = 'relations/ras2-'

# Row id -> (verdict, reason, cited corpus cases).
ADJUDICATIONS = {
    'precision/tests/corpus/fail/from-union-borrowed-case.buk': (
        'REPAIR',
        'T4.1 (BA11): BorrowClassifier.instantiatedSlotReading reads a slot whose published descriptor describes no '
        'result path at its instantiated signature; a borrowed path whose EL1 reading is a transfer alone gains '
        'backed_by(result, input). Conformance admission (MirSummaryScheduler) and every caller through the slot '
        '(BorrowCalls) read that one function. From[Span[u8]] storing its input in AppError.Held refines it and runs '
        '42 natively and under poison-quarantine-v1 (was SEM356). Twins stay rejected: own-storage view SEM351, '
        'source write while held SEM202, noncarrying Take, transfer plus lending and two writable transfers keep no '
        'reading.',
        [RUN + 'from-union-borrowed-case.buk', FAIL + BP + 'ba11-from-own-storage.buk',
         FAIL + BP + 'ba11-generic-from-source-write.buk', FAIL + BP + 'ba11-noncarrying-take.buk',
         FAIL + BP + 'ba11-transfer-plus-lending.buk', FAIL + BP + 'ba11-two-writable-transfers.buk']),
    'precision/BA11-unnamed-neighbor/g10r-from-take-ownedarray-of-span': (
        'REPAIR',
        'T4.1: the slot now reads the Take OwnedArray[Span] input as a transfer, so the conformance refines and the '
        'caller write while the result lives is SEM202 (was SEM356), the BA11 neighbour flip the spec names.',
        [FAIL + 'memory-safety/g10r-from-take-ownedarray-of-span.buk']),
    'precision/BA11-unnamed-neighbor/g10r-default-impl-take-span-write': (
        'REPAIR',
        'T4.1: a default implementation over a Take Span slot reads as a transfer; its run twin is 42 and the caller '
        'write while held is SEM202.',
        [RUN + BP + 'ba11-default-impl-take-span.buk', FAIL + BP + 'ba11-default-impl-take-span-write.buk']),
    'precision/BA11-unnamed-neighbor/g10r-generic-from-take-t-span-write': (
        'REPAIR',
        'T4.1: a generic From[T] over a Take T instantiated at Span reads as a transfer at the instantiated slot; '
        'run twin 42, source write while held SEM202, Take-self leak stays rejected.',
        [RUN + BP + 'ba11-generic-from-transfer.buk', FAIL + BP + 'ba11-generic-from-source-write.buk',
         FAIL + BP + 'ba11-generic-from-take-self-leak.buk']),
    'plan-disposition/BA11 (decision, no slice)': (
        'REPAIR',
        'Implemented as BORROW-PRECISION-001 T4.1 (language/borrowing.md EL1 transfer source).',
        [RUN + 'from-union-borrowed-case.buk', RUN + BP + 'ba11-take-self-slot.buk',
         RUN + BP + 'ba11-lone-writable-transfer.buk', FAIL + BP + 'ba11-lone-writable-transfer-conflict.buk']),
    'precision/tests/corpus/fail/borrow-precision/exchange-old-payload-backing.buk': (
        'NEW',
        'FN2 (REPLACE-RESULT-BACKING-001): the new atom prior_backed_by(result, token) is inferred only for the '
        'moved-out payload of a Replace with proven entry lineage (MirRelationInference), applied by callers as the '
        'prior payload\'s loans only (BorrowCalls/BorrowRecovery), projected as a .bki atom kind (cohort relation-3) '
        'and verified against forgeries. The exchange runs 42 natively and under poison-quarantine-v1 (was SEM202); '
        'Get-after-Replace, rebind, double and loop Replace, call-mediated writes and old-payload writes stay '
        'rejected.',
        [RUN + BP + 'exchange-old-payload-backing.buk', RUN + BP + 'fn2-stated-prior-payload.buk',
         FAIL + BP + 'fn2-get-after-replace.buk', FAIL + BP + 'fn2-old-payload-write.buk',
         FAIL + BP + 'fn2-rebind-replace-stated.buk', FAIL + BP + 'fn2-double-replace-inferred.buk',
         FAIL + BP + 'fn2-loop-replace-inferred.buk', FAIL + BP + 'fn2-call-mediated-write.buk']),
    'precision/REPLACE-native-mutateOld-false': (
        'NEW',
        'FN2: BorrowRelationNativeTests mutateOld=false is accepted and runs 42; mutateOld=true stays SEM202; the '
        'source-free exchange cells agree.',
        [RUN + BP + 'exchange-old-payload-backing.buk']),
    'plan-disposition/FIELD-STORE-LOAN-001, BORROW-PRECISION-SURVIVORS-001, REPLACE-RESULT-BACKING-001': (
        'NEW',
        'REPLACE-RESULT-BACKING-001 is implemented by RELATIONS (FN2 atom, see the exchange row); the other two '
        'slices are PLACES rows.',
        [RUN + BP + 'exchange-old-payload-backing.buk']),
    'internal/RELATION-ANY-SOURCE-002': (
        'REPAIR',
        'IE-20/MIR006: the generic forward is a located SEM019 and a closure coerced in a generic body a located '
        'SEM359; MIR006 has one predicate (MirValueVerification.malformedFunction) gating the program and each body '
        'before any value is read (P3-a, P3-b). P3-2 and BP-R129: an inferred reading whose authority its source '
        'does not hold (a write token in a Look holder forwarded as an exclusive source) stays unavailable, so the '
        'body\'s SEM202 is reported, never MIR027.',
        [FAIL + RAS + 'generic-forward-shared-on-writable.buk', FAIL + RAS + 'generic-closure-shared-on-writable.buk',
         FAIL + RAS + 'holder-downgrade-return.buk', FAIL + RAS + 'look-holder-forward-h2-excl.buk',
         FAIL + RAS + 'look-holder-forward-h3-visible.buk']),
    'backlog/IE-20': (
        'REPAIR', 'Located: SEM019 (generic forward) and SEM359 (closure in a generic body).',
        [FAIL + RAS + 'generic-forward-shared-on-writable.buk', FAIL + RAS + 'generic-closure-shared-on-writable.buk']),
    'qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/ra02b-generic-shared-on-writable.buk': (
        'REPAIR', 'ra02b is SEM019 at the generic forward, never MIR006.',
        [FAIL + RAS + 'generic-forward-shared-on-writable.buk']),
    'backlog/FR-15': (
        'REPAIR',
        'Represented opaque results read as one borrowed path at the opaque root (borrow-fix-g2b3 cells); ra01 runs '
        '42 natively and under the oracle and its write-while-held twin is SEM202 on this branch.',
        ['tests/corpus/run/borrow-fix-g2b3/fr15-ra01-opaque-slot-result.buk',
         'tests/corpus/fail/borrow-fix-g2b3/fr15-ra01-opaque-slot-write-while-held.buk']),
    'precision/roadmap/assessments/borrow-backlog-2026-09-probes/ra01-opaque-slot-result.buk': (
        'REPAIR', 'As backlog/FR-15: 42 native and oracle; the conflict twin is SEM202.',
        ['tests/corpus/run/borrow-fix-g2b3/fr15-ra01-opaque-slot-result.buk',
         'tests/corpus/fail/borrow-fix-g2b3/fr15-ra01-opaque-slot-write-while-held.buk']),
    'backlog/FR-16': (
        'REPAIR',
        'A multi-field union payload through a callable type is accepted (ra03, 42 native and oracle); writing the '
        'source while the payload is held is SEM202.',
        ['tests/corpus/run/borrow-fix-g2b3/fr16-ra03-union-payload-callable.buk',
         'tests/corpus/fail/borrow-fix-g2b3/fr16-ra03-union-callable-write-while-held.buk']),
    'precision/roadmap/assessments/borrow-backlog-2026-09-probes/ra03-union-payload-callable.buk': (
        'REPAIR', 'As backlog/FR-16.',
        ['tests/corpus/run/borrow-fix-g2b3/fr16-ra03-union-payload-callable.buk',
         'tests/corpus/fail/borrow-fix-g2b3/fr16-ra03-union-callable-write-while-held.buk']),
    'backlog/CS-12': (
        'REPAIR',
        'One source-lending predicate, SignatureBinding.sourceLends, read by the function, interface-method and '
        'callable-type binders; its message fits every passing mode. It reads the builtin scalar table because user '
        'types are incomplete at header binding (the classifier is not yet available there).',
        ['tests/corpus/fail/relations/any-source-scalar-parameter.buk']),
    'qualification-debt/CS-12': (
        'REPAIR', 'As backlog/CS-12.', ['tests/corpus/fail/relations/any-source-scalar-parameter.buk']),
    'backlog/CS-13': (
        'REPAIR',
        'Confirmed by inspection: HirRelations holds no return walker; SEM358 and SEM359 come only from typed MIR '
        'rule violations of the failing body (ReturnOutsideStatedRelation, CallableRelationNotRefined).', []),
    'qualification-debt/CS-13': ('REPAIR', 'As backlog/CS-13.', []),
    'backlog/DQ-11': (
        'REPAIR',
        'The Look-captured write token closure (ra04) is rejected and located: SEM015 at the closure plus SEM357 at '
        'each call, never HIR079.',
        [FAIL + RAS + 'closure-look-token-split.buk']),
    'qualification-residual/roadmap/assessments/borrow-backlog-2026-09-probes/ra06-overlapping-sources.buk': (
        'REPAIR',
        'RelationDescriptor.create folds a source covered by another source of the same atom: '
        '.SharedFrom(other, other.Bytes) is .SharedFrom(other), one identity (BorrowRelationTests; the projection '
        'decode test refuses a non-canonical row). Runs 42; a write of the folded part while held is SEM202.',
        [RUN + RAS + 'overlapping-sources.buk', FAIL + RAS + 'overlapping-sources-write.buk']),
    'plan-disposition/RELATION-ANY-SOURCE-002': (
        'REPAIR',
        'Whole remainder closed by RELATIONS (rows FR-15, FR-16, IE-20, CS-12, CS-13, DQ-11, ra06, MIR006) plus the '
        'RE5 single validator (BodylessReading.sharedOnWritable for the slot rule), the any-source panic edge cells, '
        'the per-forgery refusal checks and review O2 (SEM358 names a missing backed_by).',
        [RUN + RAS + 'any-source-panic-edge.buk', FAIL + RAS + 'any-source-panic-edge-conflict.buk',
         FAIL + RAS + 'borrows-without-backing.buk', RUN + RAS + 'borrows-with-backing.buk']),
}

for case in census['cases']:
    if case['kind'] == 'file' and case['path'] in MOVES:
        old = case['path']
        case['id'] = case['path'] = MOVES[old]
        case['reproductionCommand'] = (
            'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + MOVES[old] + ' -Output .buk/borrow-baseline-001/replay'
            if MOVES[old].startswith(MEMBER_PROBES) else
            'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~' + os.path.basename(MOVES[old])[:-4] + '"')
        report.append('moved ' + old)
for row in census['rows']:
    row['caseRefs'] = [MOVES.get(ref, ref) for ref in row['caseRefs']]

wanted = sorted({path for _, _, paths in ADJUDICATIONS.values() for path in paths}
                | {path for path in changed if path.startswith(('tests/corpus/', 'tests/borrow-matrix/', MEMBER_PROBES))
                   and path.endswith('.buk') and os.path.exists(path)})
os.makedirs('.buk/census', exist_ok=True)
paths_file = '.buk/census/relations-paths.json'
with open(paths_file, 'w', encoding='utf-8') as handle:
    json.dump(wanted, handle)
projection_file = '.buk/census/relations-projection.json'
subprocess.run(['pwsh', '-NoProfile', '-Command',
                f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths {paths_file} '
                f'-Output {projection_file}'], check=True, capture_output=True)
with open(projection_file, encoding='utf-8-sig') as handle:
    projected = {case['id']: case for case in json.load(handle)['cases']}
present = {case['id']: case for case in census['cases']}
for path in wanted:
    if not path.startswith(('tests/corpus/', 'tests/borrow-matrix/', MEMBER_PROBES)):
        continue
    if path.startswith('tests/borrow-matrix/') and path not in {case['id'] for case in census['cases']}:
        continue
    entry = projected[path]
    assert not entry['header']['problems'], (path, entry['header']['problems'])
    if path in present:
        for field in ['inputSha256', 'sourceSha256', 'header']:
            present[path][field] = entry[field]
        continue
    census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                            'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                            'header': entry['header'],
                            'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "DisplayName~'
                                                   + path.split('tests/corpus/', 1)[-1][:-4] + '"',
                            'route': 'source', 'execution': None})
    report.append('case ' + path)

# Rows another member's census adds (TOTAL-VERIFY BP-R134, JOINS BP-R129): closed here when present,
# so the integration's one re-pin applies them on the merged census.
OPTIONAL = {
    'internal/view-replace-allocation-backed-holder-MIR062': (
        'REPAIR',
        'TV-20 is not closed by FN2 (BP-R178). FN2 briefly covered it by admitting directly held Look write tokens '
        '(BP-R134), but an allocation-backed payload taken out of a container element (TOTAL-MIR a1) then ran with a '
        'poison read in an oracle build (42 / 127): the caller payload recovery does not follow the '
        'allocation backing. FN2 is now restricted to relation-carrying, not allocation-backed payloads, so on the '
        'member branch TV-20 is MIR062 again (fail-closed, tracked probes tv20-fn2-*), and on the integrated tree '
        'the replacedBacking upper bound of T2.12c (CORE-INT, BP-R158) reads it. Owner of any remaining rejection: '
        'CLOSEOUT-B (call-boundary backing). The scratch twins stay SEM329.',
        [MEMBER_PROBES + 'tv20-fn2-look-token-allocation-backed-exchange.buk',
         MEMBER_PROBES + 'tv20-fn2-look-token-two-token-bound-exchange.buk',
         MEMBER_PROBES + 'tv20-fn2-change-token-allocation-backed-exchange.buk',
         MEMBER_PROBES + 'fn2-bp-r117b-rev-a1-scratch-old-into-outer.buk',
         MEMBER_PROBES + 'fn2-a1-change-token.buk',
         FAIL + BP + 'fn2-look-token-allocation-backed-scratch.buk',
         FAIL + BP + 'fn2-look-token-two-token-bound-scratch.buk']),
    'live-matrix-mark/tests/borrow-matrix/g2b2/rr15b-generic-iterator-pull.buk': (
        'REPAIR',
        'BP-R157 move: the RR-15b false SEM202 is gone on this branch (T4.1 instantiated slot reading); the case runs '
        '42 natively and in an oracle build, its write-while-held twin rr15b-pull-item-kept-across-write stays '
        'SEM202, and the known-failure mark is removed.',
        ['tests/borrow-matrix/g2b2/rr15b-generic-iterator-pull.buk']),
    'live-matrix-mark/tests/borrow-matrix/g2b2/rr15d-generic-iterator-first-item.buk': (
        'REPAIR',
        'BP-R157 move: the RR-15d false SEM202 is gone on this branch (T4.1 instantiated slot reading); the item is '
        'read before the write, the case runs 42 natively and in an oracle build, and the known-failure mark is '
        'removed.',
        ['tests/borrow-matrix/g2b2/rr15d-generic-iterator-first-item.buk']),
    'internal/look-holder-write-token-forward-MIR027': (
        'REPAIR',
        'BP-R129 (P3-2 sibling): both programs are invalid (a write token in a Look holder is a shared downgrade); '
        'the inferred reading whose authority its source lacks stays unavailable, so the located SEM202 of the body is '
        'reported, never MIR027.',
        [FAIL + RAS + 'look-holder-forward-h2-excl.buk', FAIL + RAS + 'look-holder-forward-h3-visible.buk']),
}

# Rows RELATIONS adds (coordinator order, 2026-10-17): carried internal errors found by this member.
PROBE = 'roadmap/assessments/borrow-precision-001/members/probes/box-get-noncopy-payload-MIR061.buk'
NEW_ROWS = [
    ('internal-error/box-get-noncopy-payload-MIR061', 'internal-error',
     'Get() on a Box whose payload is not Copy (Box[List[Span[u8]]]) fails closed with the internal MIR061 '
     '"invalid compiler-known view source" instead of a located user diagnostic (Get exists only for a Copy T, '
     'language/borrowing.md). Pre-existing on ffe430cce (same MIR061 there); found by RELATIONS while probing the '
     'BP-R157 g10r2 moves. No wrong code. Carried: REPAIR inside the current contract (the binder or the MIR '
     'view-source check must report the non-Copy Get as a located error); the verifier is not weakened.',
     [PROBE]),
]
present_rows = {row['id'] for row in census['rows']}
case_ids = {case['id'] for case in census['cases']}
for row_id, kind, reason, refs in NEW_ROWS:
    for ref in refs:
        if ref in case_ids:
            continue
        with open('.buk/census/relations-new-paths.json', 'w', encoding='utf-8') as handle:
            json.dump([ref], handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {ref} -CensusPaths .buk/census/relations-new-paths.json '
                        '-Output .buk/census/relations-new-projection.json'], check=True, capture_output=True)
        with open('.buk/census/relations-new-projection.json', encoding='utf-8-sig') as handle:
            fresh = {case['id']: case for case in json.load(handle)['cases']}[ref]
        census['cases'].append({'id': ref, 'kind': 'file', 'path': ref, 'variant': 'retained',
                                'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'],
                                'header': fresh['header'],
                                'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + ref
                                                       + ' -Output .buk/borrow-baseline-001/replay',
                                'route': 'source', 'execution': None})
        case_ids.add(ref)
        report.append('case ' + ref)
    if row_id in present_rows:
        continue
    census['rows'].append({
        'id': row_id, 'sourceKey': row_id,
        'sourceRecord': {'sourceKey': row_id,
                         'sourcePath': 'roadmap/assessments/borrow-precision-001/members/relations.md',
                         'historicalDescription': 'BORROW-PRECISION-001 RELATIONS finding (internal error, carried).',
                         'historicalTree': None, 'historicalDiagnosticIds': ['MIR061']},
        'censusKind': kind, 'rowKind': 'production', 'caseRefs': refs, 'historicalPins': [],
        'contractArgument': {'path': 'language/borrowing.md', 'section': 'MutView and Box access',
                             'text': 'Get() exists only for a Copy T and returns a copy; a non-Copy payload has no Get.'},
        'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': 'BORROW-PRECISION-001 RELATIONS',
        'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': 'BORROW-PRECISION-001 RELATIONS (carried)',
                      'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['located-user-diagnostic', 'integration-executed-observation'],
        'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': base,
                             'sourceChanges': True, 'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [row_id],
                          'reason': 'Member record row for the census join, added by RELATIONS.', 'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added row ' + row_id)

rows = {row['id']: row for row in census['rows']}
ADJUDICATIONS.update({key: value for key, value in OPTIONAL.items() if key in rows})
for key, (verdict, reason, paths) in ADJUDICATIONS.items():
    row = rows[key]
    for path in paths:
        if path not in row['caseRefs']:
            row['caseRefs'].append(path)
    row['mechanism'] = {'verdict': verdict, 'reason': reason, 'trigger': 'BORROW-PRECISION-001 RELATIONS',
                        'stdImpact': 'none'}
    # A required variant without a case reference keeps its variant gap (the ledger's rule).
    row['openGaps'] = ['current-execution-in-ledger'] + [
        'variant:' + variant['id'] for variant in row.get('requiredVariants', []) if not variant['caseRefs']]
    report.append('adjudicated ' + key)

# The counters the ledger recomputes from the case and row lists (the MERGE-BASE merge kept the other side's).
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
