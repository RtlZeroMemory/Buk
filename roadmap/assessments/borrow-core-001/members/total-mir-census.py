"""TOTAL-MIR census re-pin and adjudications (BP-R77).

Run from the worktree root: python roadmap/assessments/borrow-core-001/members/total-mir-census.py <base>
Re-pins the sha256 of every census sourceFiles entry and test-method case whose file this branch
changed since <base> (a test-method file must differ by pure insertion unless its case is one this
member re-adjudicates), never touching an observation or a compiler, assembly or driver identity.
Then applies the adjudications of the rows TOTAL-MIR's fixes close.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]
# AGC-5 deleted the ModeParity internal-error pin; its census case is replaced by the corpus run case.
AGC_PIN = ('test/tests/Buk.Tests/ModeParityTests.fs#a closure in a generic payload across an await is an internal '
           'compiler error in both policies')
READJUDICATED = {AGC_PIN}


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def pure_insertion(path):
    diff = subprocess.run(['git', 'diff', '-U0', base, '--', path], capture_output=True, text=True, check=True).stdout
    return all(line.split(' ')[1].endswith(',0') for line in diff.splitlines() if line.startswith('@@'))


changed = set(subprocess.run(['git', 'diff', '--name-only', base], capture_output=True, text=True,
                             check=True).stdout.split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

report = []
for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

census['cases'] = [case for case in census['cases'] if case['id'] != AGC_PIN]
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['sourceSha256'] != sha(case['path']):
        assert case['id'] in READJUDICATED or pure_insertion(case['path']), case['id']
        case['sourceSha256'] = case['inputSha256'] = sha(case['path'])
        report.append('method ' + case['id'])

rows = {row['id']: row for row in census['rows']}

N9 = 'soundness/era1-n9-list-token-for-take'
row = rows[N9]
row['mechanism'] = {
    'verdict': 'REPAIR',
    'reason': 'Fixed by BORROW-CORE-001 TOTAL-MIR (N9-1): BorrowViewDefinitions.ofBody records each container element '
              'store (List.AddReserved, SmallList Add and Set) as a definition of the receiver place\'s element places, '
              'and the view walk (BorrowIssue.valueViews) continues from a List or SmallList IntoIter into its source, '
              'so the token moved out by `for x in take xs` views what the stored token views. n9 is SEM202 at the inner '
              'block (12:5) and never builds; the valid twin runs 42 natively and under poison-quarantine-v1. Corpus: '
              'fail/view-write-landing/{list-token-for-take,list-token-iterator-next,smalllist-token-add-for-take,'
              'smalllist-token-set-for-take}-set-outlived (each accepted with native exit 1 on ffe430cce) and the run '
              'valid twins. Pinned by tests/Buk.Tests/BorrowBaselineLedgerTests.fs#soundness integration census probes '
              'retain today\'s outcome (SEM202).',
    'trigger': 'BORROW-CORE-001 TOTAL-MIR',
    'stdImpact': 'none'}
row['openGaps'] = ['current-execution-in-ledger']
report.append('adjudicated ' + N9)

# Corpus cases the TOTAL-MIR rows cite: identity and header come from the matrix runner's census projection.
RUN = 'tests/corpus/run/borrow-core/'
FAIL = 'tests/corpus/fail/borrow-core/'
MS_RUN = 'tests/corpus/run/memory-safety/'
MS_FAIL = 'tests/corpus/fail/memory-safety/'
INTERNAL = 'roadmap/assessments/borrow-baseline-001/internal-probes/'
VARIANTS = {
    'internal/CLEANUP-JOIN-TAKE-001': {
        'opposite-order-both-flags': [RUN + 'cleanup-join-take-opposite-order-true.buk',
                                      RUN + 'cleanup-join-take-opposite-order-false.buk'],
        'same-order': [RUN + 'cleanup-join-take-same-order-true.buk', RUN + 'cleanup-join-take-same-order-false.buk'],
        'single-branch': [INTERNAL + 'cleanup-single-branch.buk', RUN + 'cleanup-join-take-branch-owner-true.buk',
                          RUN + 'cleanup-join-take-branch-owner-false.buk', FAIL + 'cleanup-join-take-one-branch.buk'],
        'fails-E': [RUN + 'cleanup-join-take-fails-true.buk', RUN + 'cleanup-join-take-fails-false.buk'],
        'three-owners': [RUN + 'cleanup-join-take-three-owners-true.buk',
                         RUN + 'cleanup-join-take-three-owners-false.buk'],
        'once-only-reverse-cleanup': [RUN + 'cleanup-join-take-opposite-order-true.buk',
                                      RUN + 'cleanup-join-take-three-owners-true.buk']},
    'internal/ASYNC-GENERIC-CLOSURE-FRAME-001': {
        's16-generic-payload': [RUN + 'async-closure-in-generic-box-across-await.buk'],
        'second-two-await-two-closure': [RUN + 'async-closure-created-between-awaits.buk']},
    'internal/MATCH-TAKE-TRANSFER-PLACEMENT-001': {
        'returned-match-take-binding': [INTERNAL + 'returned-match-take.buk', RUN + 'match-take-returned-list.buk',
                                        RUN + 'match-take-returned-mustdrop.buk'],
        'negative-neighbor': [FAIL + 'match-take-returned-reuse.buk']},
    'internal/MUSTDROP-INLINE-TAKE-ARG-001': {
        'inline-Make-Eat': [MS_RUN + 'g3b1-md01-mustdrop-inline-take.buk',
                            MS_RUN + 'g3b1-md01p-mustdrop-inline-take-panics.buk'],
        'Plain-field': [MS_FAIL + 'g3b1-md02-mustdrop-temp-field.buk'],
        'fallible-diverging-catch-field': [MS_FAIL + 'g3b1-md03-mustdrop-catch-temp-field.buk'],
        'match-temporary-field': [MS_FAIL + 'g3b1-md04-mustdrop-match-temp-field.buk'],
        'storage-Keep-MakeL': [MS_RUN + 'g3b1-ie37-keep-makel-binary.buk'],
        'IE37-aggregate-temporaries': [MS_RUN + 'g3b1-p01-look-temp.buk', MS_RUN + 'g3b1-p02-look-tuple.buk',
                                       MS_RUN + 'g3b1-s03-temp-field-read.buk',
                                       MS_RUN + 'g3b1-a02-async-aggregate-arg.buk',
                                       RUN + 'mustdrop-generic-take-discard.buk']}}
REASONS = {
    'internal/CLEANUP-JOIN-TAKE-001':
        'Fixed by BORROW-CORE-001 TOTAL-MIR CJT (63a1d7467): MirLowering lowers an HirIf join with the falling '
        'branches\' end defer stacks (equal by construction, else an invariant failure), so a take of use owners in '
        'different orders per branch no longer reaches MIR049; each Close runs once, in Consume, in reverse order '
        '(expect-stdout). A take on one branch only is SEM169 (language/ownership.md), as at ffe430cce.',
    'internal/ASYNC-GENERIC-CLOSURE-FRAME-001':
        'Fixed by BORROW-CORE-001 TOTAL-MIR AGC (6fb26b46b): MirAsync.primitive relocates FrameClosureSites to the '
        'laid-out positions (an unplaced site is the located invariant MIR051 before codegen, never CGN004). Both '
        'shapes run natively, under poison-quarantine-v1 and in Paranoid; the ModeParity internal-error pin is '
        'deleted and the corpus cases run under ModeParityTests.Cases.',
    'internal/MATCH-TAKE-TRANSFER-PLACEMENT-001':
        'Not reproducible at ffe430cce (BP-R15(3)): the spec\'s exact returned match (List payload), the MustDrop '
        'payload, a non-Main function and a value if are accepted and run 42 on ffe430cce and on this branch, '
        'natively and under poison-quarantine-v1; the reuse after take is a located user diagnostic. The cases pin '
        'the outcome.',
    'internal/MUSTDROP-INLINE-TAKE-ARG-001':
        'Not reproducible at ffe430cce (BP-R15(3)): MEMORY-SAFETY-001 (g3b1) already disposes the inline MustDrop '
        'temporary; md01 runs 42, its panicking variant 101, the field reads of MustDrop temporaries are the '
        'located SEM166, Keep(MakeL()) runs, the IE-37 aggregate temporaries run, and the generic discard '
        'Pass(take v) runs 42 (TOTAL-MIR probes md1-md7f on ffe430cce and on this branch).'}

# BP-R117 (b) was reverted fail-closed (REV-TOTAL-MIR P1-1): dropping the covered backing loan accepted a
# scratch use-after-free, and forwarding it did not close the escape. The shapes are MIR061 again; the
# probes live in roadmap/assessments/borrow-core-001/members/probes/ (the corpus cannot pin an internal error).
BP_R117B = 'internal/list-span-box-token-call-MIR061'
BP_R117B_REASON = (
    'Open (REPAIR). A List span MutView[Box] token passed to a call whose result reborrows it is MIR061 (fail '
    'closed, as on ffe430cce). Dropping the upstream backing loan when an overlapping lending loan is inherited '
    '(ddea82ea2) accepted a scratch use-after-free (REV-TOTAL-MIR P1-1: the old scratch Box returned through '
    'the helper into an outer List, native 42 / oracle 127), and forwarding the covered backing loan through '
    'the inherited sources did not close it, so the relaxation is reverted. A sound acceptance needs the call '
    'result to carry the backing of the token referent (the Replace-result backing rule of EXITS T2.12c at '
    'the call boundary). Probes: roadmap/assessments/borrow-core-001/members/probes/.')
BP_R117B_REMOVED = ['tests/corpus/run/borrow-core/list-span-token-call-result-reborrow.buk',
                    'tests/corpus/run/borrow-core/list-span-token-exchange-bound.buk',
                    'tests/corpus/fail/borrow-core/list-span-token-call-scratch-escape.buk',
                    'tests/corpus/fail/borrow-core/list-span-token-call-result-reserve.buk']

NEW_ROWS = [
    ('internal/splitatmut-list-cursor-forwarded-weaken', 'internal-error', ['MIR061'], 'BP-R104 (DIAG)',
     'TM-35 (6cd5e72ea): BorrowRecovery.forwardedSources grants no authority to a backing-only upstream, so the '
     'exclusive half of a List span weakens nothing. The cursor loop is accepted (3-element variant 42; the reported '
     'one-element program panics on the empty tail, 101); aliasing twins stay SEM202.',
     [RUN + 'list-span-split-cursor-loop.buk', RUN + 'list-span-split-cursor-loop-panics.buk',
      RUN + 'list-span-split-write-then-read.buk', FAIL + 'list-span-split-cursor-loop-add.buk',
      FAIL + 'list-span-split-half-alias-read.buk']),
    ('internal/list-span-box-token-call-MIR061', 'internal-error', ['MIR061'], 'BP-R117 (b) (TOTAL-VERIFY probes)',
     BP_R117B_REASON, []),
    ('internal/static-bytes-view-struct-MIR061', 'internal-error', ['MIR061'], 'BP-R106',
     'TM-36 (6cd5e72ea): BorrowIssue.issueCompilerKnownLoans issues no loan for a compiler-known static view '
     'operand (static data outlives every local).', [RUN + 'view-struct-static-bytes-field.buk']),
    ('internal/field-visible-call-result-return-MIR032', 'internal-error', ['MIR032'], 'BP-R113 (JOINS bl0)',
     'MirLowering.consumesWholeOwner and MirCleanupVerification.exactRetirementCover retire a view struct by exact '
     'cover like a struct, so `return Make(change s, a).B` moves one descriptor out (42); the aliasing twin stays '
     'SEM202 and escapes stay SEM351 as on ffe430cce.',
     [RUN + 'view-struct-call-result-field-return.buk', FAIL + 'view-struct-call-result-field-alias.buk']),
    ('internal/match-arm-move-or-close-MIR049', 'internal-error', ['MIR049'], 'BP-R115 (WITNESS x1)',
     'The BP-R107 sequence-end cleanup (63a1d7467) removed the defer stack mismatch: the scratch form runs 42 and '
     'the escaping form is SEM351 in Hand.',
     [RUN + 'match-arm-move-or-close-in-scratch.buk', FAIL + 'match-arm-move-or-close-escape.buk']),
    ('soundness/sequence-end-cleanup-after-outer-take', 'soundness', [], 'BP-R107 (accepted wrong code on ffe430cce)',
     'CLEANUP-JOIN-TAKE-001 owner (63a1d7467): MirLowering.lowerStatements ends a sequence running exactly the '
     'registrations not armed at its entry (membership), so a block-registered use owner closes at the block end '
     'even when outer owners were taken. The block-storage reader went from native 95 / oracle 127 to 42/42; break '
     'and continue out of the block are SEM123+SEM169.',
     [RUN + 'sequence-end-block-owner-after-outer-take.buk', RUN + 'sequence-end-cleanup-reads-block-storage.buk',
      RUN + 'sequence-end-else-if-after-outer-take.buk', RUN + 'sequence-end-match-arm-after-outer-take.buk',
      RUN + 'sequence-end-match-other-arm-after-outer-take.buk',
      RUN + 'sequence-end-nested-blocks-after-outer-take.buk', RUN + 'sequence-end-return-after-outer-take.buk',
      RUN + 'sequence-end-try-failure-after-outer-take.buk', RUN + 'sequence-end-try-success-after-outer-take.buk',
      FAIL + 'sequence-end-outer-take-break.buk', FAIL + 'sequence-end-outer-take-continue.buk'])]

wanted = sorted({path for variants in VARIANTS.values() for paths in variants.values() for path in paths}
                | {path for entry in NEW_ROWS for path in entry[5]})
paths_file = '.buk/tm/census-paths.json'
with open(paths_file, 'w', encoding='utf-8') as handle:
    json.dump(wanted, handle)
projection_file = '.buk/tm/census-projection.json'
subprocess.run(['pwsh', '-NoProfile', '-Command',
                f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths {paths_file} '
                f'-Output {projection_file}'], check=True, capture_output=True)
with open(projection_file, encoding='utf-8-sig') as handle:
    projected = {case['id']: case for case in json.load(handle)['cases']}
present = {case['id']: case for case in census['cases']}
for path in wanted:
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

for key, variants in VARIANTS.items():
    row = rows[key]
    row['caseRefs'] = [ref for ref in row['caseRefs'] if ref != AGC_PIN]
    for variant in row['requiredVariants']:
        variant['caseRefs'] = variants[variant['id']]
        variant['reason'] = 'Executed by the cited corpus cases (TOTAL-MIR); ledger execution pending integration.'
    for ref in [ref for paths in variants.values() for ref in paths]:
        if ref not in row['caseRefs']:
            row['caseRefs'].append(ref)
    row['mechanism'] = {'verdict': 'REPAIR', 'reason': REASONS[key], 'trigger': 'BORROW-CORE-001 TOTAL-MIR',
                        'stdImpact': 'none'}
    row['openGaps'] = ['current-execution-in-ledger']
    report.append('adjudicated ' + key)

TM34 = 'integration-observation/BP-R28/move-replace-slot-MIR032'
row = rows[TM34]
row['mechanism'] = {
    'verdict': 'REPAIR',
    'reason': 'TM-34 (BP-R123): the MutView.Replace arm in MirLowering.freshResultOwner removes MIR032 but unmasks '
              'the BP-R28 probes c2-replace-move-out-outer-spare and q1 (oracle 125: the scratch-backed Shared escapes '
              'through slot.Replace). The fix is parked on slice/borrow-core-tm34-001 (ddfaf4acd); it masks c2/q1 '
              '(BP-R73) and lands with the C33 Replace-result retention fix (EXITS T2.12c).',
    'trigger': 'BORROW-CORE-001 integration, after EXITS T2.12c', 'stdImpact': 'none'}
report.append('open ' + TM34)

SOURCE_INSPECTION = {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                     'baseCommit': 'f542889c50698bcf42873b74bb2dd5ba39918eeb', 'sourceChanges': True,
                     'baseTree': 'c01502c169d941a9742deec307f39015dfa36c8f'}
for key, kind, ids, source, reason, refs in NEW_ROWS:
    if key in rows:
        continue
    row = {'id': key, 'sourceKey': key,
           'sourceRecord': {'sourceKey': key, 'sourcePath': 'roadmap/assessments/borrow-core-001/members/total-mir.md',
                            'historicalDescription': source + ' observation routed to BORROW-CORE-001 TOTAL-MIR.',
                            'historicalTree': None, 'historicalDiagnosticIds': ids},
           'censusKind': kind, 'rowKind': 'production' if kind == 'soundness' else 'internal-error',
           'caseRefs': refs, 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
           'partition': 'programme-owned', 'owner': 'BORROW-CORE-001 TOTAL-MIR',
           'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': 'BORROW-CORE-001 TOTAL-MIR',
                         'stdImpact': 'none'},
           'status': 'open', 'openGaps': ['current-execution-in-ledger'], 'observations': [], 'shrinkage': None,
           'sourceInspection': dict(SOURCE_INSPECTION),
           'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [key],
                             'reason': 'Member observation (' + source + '); fixed on the TOTAL-MIR branch, execution '
                                       'recorded in the ledger by the Sprint 2 integration.',
                             'reviewEvidence': None},
           'historicalObservations': []}
    if key.startswith('internal/'):
        row['requiredVariants'] = [{'id': 'executed-regression', 'caseRefs': refs, 'status': 'open',
                                    'reason': 'Executed by the cited corpus cases (TOTAL-MIR).'}]
        row['presentSourceAssertions'] = []
    census['rows'].append(row)
    accounting = census['provisionalAccounting']
    for counter in ['sourceRows', 'applicableOpenSourceRows', 'linkedOpenObligationIds']:
        accounting[counter] += 1
    accounting['partitionCounts']['programme-owned'] += 1
    report.append('row ' + key)

if BP_R117B in rows:
    row = rows[BP_R117B]
    row['caseRefs'] = []
    row['mechanism']['reason'] = BP_R117B_REASON
    row['applicability']['reason'] = 'Member observation (BP-R117 (b)); the relaxation was reverted fail-closed.'
    row['requiredVariants'] = [{'id': 'executed-regression', 'caseRefs': [], 'status': 'open',
                                'reason': 'No sound acceptance yet; the shapes are MIR061 (probes in the member folder).'}]
    row['openGaps'] = ['current-execution-in-ledger', 'variant:executed-regression']
    report.append('reopened ' + BP_R117B)
before = len(census['cases'])
census['cases'] = [case for case in census['cases'] if case['id'] not in BP_R117B_REMOVED]
if len(census['cases']) != before:
    report.append('removed %d BP-R117 (b) cases' % (before - len(census['cases'])))

kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
census['provisionalAccounting']['candidateSourceRowsByKind'] = dict(sorted(kinds.items()))
census['provisionalAccounting']['canonicalCases'] = len(census['cases'])

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
