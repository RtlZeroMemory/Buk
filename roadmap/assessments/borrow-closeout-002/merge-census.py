"""BORROW-CLOSEOUT-002 (CO-INT): census dispositions of each member merge, by script.

Run from the integration worktree root after a member merge:

    python roadmap/assessments/borrow-closeout-002/merge-census.py <merge-id> [--apply]

Each MERGES entry applies one member's reported dispositions (its completion matrix under
`roadmap/assessments/borrow-closeout-002/members/`): it adds the member's committed cases to an existing row, closes
the repair gap the merge answers (leaving `integration-executed-observation` for the re-triage executor, which alone
writes `adjudicated`, BP-R90), or adds a new row the member found. New cases become census cases through the
borrow-matrix census projection (never by hand). Provisional accounting is recomputed. Dry run unless --apply.
Idempotent.
"""
import argparse
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EXEC_GAP = 'integration-executed-observation'

C11 = 'tests/corpus/%s/closeout-c11/%s.buk'
FT = 'tests/corpus/%s/%s/%s.buk'
C1F = 'tests/corpus/fail/borrow-closeout/%s.buk'
C1R = 'tests/corpus/run/borrow-closeout/%s.buk'

FIX1F = 'tests/corpus/fail/borrow-closeout-fix1/%s.buk'
FIX1_TWIN = ('BORROW-CLOSEOUT-002 FIX-1 (gate batch 1, CO-R23): the unsafe write while the call-result loan of the stored '
             'view lives, SEM202 at the write (accepted on base: native exit 7, oracle 221 for the reallocating case)')
FIX1_BATCH = ('Gate batch 1 (rev-gates-1, FIX-1 merge of 26c6cca46): the repair owner FIX-1 landed; its unsafe twins are '
              'named here; the safety argument and the twin review stay for rev-gates-1\'s recheck.')


def fix1_cases(kind, prefixes):
    root = 'tests/corpus/%s/borrow-closeout-fix1' % kind
    return sorted('%s/%s' % (root, name) for name in os.listdir(root)
                  if name.endswith('.buk') and name.startswith(prefixes))


C5F = 'tests/corpus/fail/borrow-closeout-c5/'
C5R = 'tests/corpus/run/borrow-closeout-c5/'
ENV_RETENTION = sorted(name[len('env-retention-'):-len('.buk')] for name in os.listdir('tests/corpus/fail/borrow-closeout-c5')
                       if name.startswith('env-retention-') and name.endswith('.buk'))
CLOSURE_TOKEN_FAIL = sorted(name[len('closure-token-store-'):-len('.buk')]
                            for name in os.listdir('tests/corpus/fail/borrow-closeout-c5')
                            if name.startswith('closure-token-store-') and name.endswith('.buk')
                            and not name.startswith('closure-token-store-aggregate-own-part'))


def c5_soundness_row(row_id, refs, history, contract, reason):
    return soundness_row(row_id, refs, 'roadmap/assessments/borrow-closeout-002/members/c5-matrix.md', history,
                         contract, reason, 'BORROW-CLOSEOUT-002 C5 (CO-R120, merge of 212faaeec)',
                         owner='BORROW-CLOSEOUT-002 C5')


def c5_residual_row(row_id, refs, history, reason):
    row = residual_row(row_id, refs, history, reason)
    row['sourceRecord']['sourcePath'] = 'roadmap/assessments/borrow-closeout-002/members/c5-matrix.md'
    row['mechanism']['trigger'] = 'BORROW-CLOSEOUT-002 C5 (merge of 212faaeec), carried under CO-R32/CO-R92'
    row['owner'] = 'BORROW phase 2 (carried NEW from BORROW-CLOSEOUT-002 C5)'
    return row


def c2_row(row_id, refs, history, contract, reason, kind='soundness', diag=None):
    row = soundness_row(row_id, refs, 'roadmap/assessments/borrow-closeout-002/members/c2-matrix.md', history,
                        contract, reason, 'BORROW-CLOSEOUT-002 C2 (CO-R132, merge of b7135d8af)',
                        owner='BORROW-CLOSEOUT-002 C2')
    if kind != 'soundness':
        row['censusKind'] = kind
        row['applicability']['candidateKind'] = kind
        row['contractArgument'] = None
    if diag:
        row['sourceRecord']['historicalDiagnosticIds'] = [diag]
    return row


def corpus_dir_cases(directory, exclude=()):
    return ['tests/corpus/%s/%s' % (directory, name)
            for name in sorted(os.listdir('tests/corpus/' + directory))
            if name.endswith('.buk') and name not in exclude]


C4_LIMIT_PINS = ['tests/corpus/fail/closeout-c4/token-overwrite-copy-after-overwrite-limit.buk',
                 'tests/corpus/fail/closeout-c4/token-overwrite-iterate-after-overwrite-limit.buk',
                 'tests/corpus/fail/closeout-c4/token-overwrite-derive-by-helper-after-overwrite-limit.buk']


def c4_residual_row(row_id, refs, history, reason):
    row = residual_row(row_id, refs, history, reason)
    row['sourceRecord']['sourcePath'] = 'roadmap/assessments/borrow-closeout-002/members/c4-matrix.md'
    row['mechanism']['trigger'] = 'BORROW-CLOSEOUT-002 C4 (merge of fc473f3eb), carried NEW (CO-R77, CO-R137)'
    row['owner'] = 'BORROW phase 2 (carried NEW from BORROW-CLOSEOUT-002 C4)'
    return row


def c4b_row(row_id, refs, history, contract, reason, kind='soundness'):
    row = soundness_row(row_id, refs, 'roadmap/assessments/borrow-closeout-002/members/c4b-matrix.md', history,
                        contract, reason, 'BORROW-CLOSEOUT-002 C4b (CO-R134, merge of fae683520)',
                        owner='BORROW-CLOSEOUT-002 C4b')
    if kind != 'soundness':
        row['censusKind'] = kind
        row['applicability']['candidateKind'] = kind
        row['contractArgument'] = None
    return row


def c2_residual_row(row_id, refs, history, reason):
    row = residual_row(row_id, refs, history, reason)
    row['sourceRecord']['sourcePath'] = 'roadmap/assessments/borrow-closeout-002/members/c2-matrix.md'
    row['mechanism']['trigger'] = 'BORROW-CLOSEOUT-002 C2 (merge of b7135d8af), carried NEW (CO-R40/CO-R77)'
    row['owner'] = 'BORROW phase 2 (carried NEW from BORROW-CLOSEOUT-002 C2)'
    return row


def c11_closed_row(row_id, kind, refs, history, reason, diag=None):
    row = soundness_row(row_id, refs, 'roadmap/assessments/borrow-closeout-002/members/c11-matrix.md', history,
                        'Every valid program of the family compiles and runs; every unsafe twin stays rejected.',
                        reason, 'BORROW-CLOSEOUT-002 C11 (CO-R145, merge of b70a48bd1)',
                        owner='BORROW-CLOSEOUT-002 C11')
    row['censusKind'] = kind
    row['applicability']['candidateKind'] = kind
    row['contractArgument'] = None
    if diag:
        row['sourceRecord']['historicalDiagnosticIds'] = [diag]
    return row


MERGES = {
    # C6 phase 2 (B2 TakeRetention + projection-22 + CO-R76/87/93/125; rev-c6-3 r1 CLEAR with five P3,
    # merge of 90ff6da3c on its own abb4c2a57; CO-R159): members/c6-matrix.md rows B2/E6/E7. The merged
    # projection-22 carries C11's stated/inferred bit (CO-R96) and C6's retention rows together (the
    # sprint's one format step, CO-R98). SEM164/SEM120/SEM095 precision rows were censused at 'c6';
    # Keep3 stays carried NEW (CO-R30), untouched here.
    'c6-8': {
        'update': {
            'false-rejection/BB1/fallible-take-sound-false-rejections': {
                'refs': ['tests/corpus/run/control/fallible-take-retained-parameter-twins.buk',
                         'tests/corpus/run/control/fallible-take-use-handed-back-owner.buk',
                         'tests/corpus/run/control/fallible-take-use-hand-back-param-change.buk',
                         'tests/corpus/run/control/fallible-take-use-hand-back-param-change-store.buk',
                         'tests/corpus/run/control/fallible-take-use-hand-back-local-change.buk']
                        + ['tests/corpus/run/fallible-take-routes/%s.buk' % name for name in (
                            'take-retention-payload-callee', 'take-retention-local-view-over-parameter',
                            'take-retention-view-provenance', 'take-retention-summaries',
                            'take-retention-top-copy-result', 'b11-carrier-divert-into-change-param',
                            'bb1-u1-receiver-change-keep', 'bb1-u2-change-param-keep',
                            'bb1-u3-change-receiver-param-keep', 'bb1-u6-write-token-keep',
                            'bb1-u7-change-param-divert', 'bb1-u8-receiver-param-divert')],
                'twins': [('tests/corpus/fail/fallible-take-routes/%s.buk' % name, why) for name, why in (
                    ('take-retention-view-provenance-twins', 'a view whose derivation the tables cannot follow stays caller-local (SEM174)'),
                    ('take-retention-result-discard', 'a handed-back owner discarded before a failure edge (SEM174)'),
                    ('take-retention-mixed-callee', 'a callee handing back and retaining (SEM174)'),
                    ('bb1-u1-store', 'the owner stored through a caller-local place (SEM174)'),
                    ('bb1-u1-store-closure', 'the owner stored through a closure (SEM174)'),
                    ('bb1-u6-store', 'the owner kept behind a write token into caller-local storage (SEM174)'),
                    ('bb1-u6-store-helper', 'the same through a helper (SEM174)'))],
                'twin_to_ref': {FT % ('fail', 'fallible-take-routes', name): FT % ('run', 'fallible-take-routes', name)
                                for name in ('bb1-u1-receiver-change-keep', 'bb1-u6-write-token-keep')},
                'close': [],
                'note': ('B2 completes the row but ClosureInvoke (BORROW-CLOSEOUT-002 C6 phase 2, merge of 90ff6da3c, '
                         'decision CLOSEOUT-C6-RETENTION1, rev-c6-3 r1 CLEAR): the TakeRetention summary '
                         '{ HandsBack; RetainedIn } (Binding/TakeRetention.fs, one fixpoint; MIR057 coverage at '
                         'SemanticGeneric, BKI253 for capsules; projection-22 rows) re-admits bb1-u1/u2/u3 '
                         '(Discharged), bb1-u6/u7/u8 and b11 (Committed) and the hand-back controls with true facts; '
                         'CO-R125 reads a retaining argument by its referent root. The storing twins stay SEM174. '
                         'ClosureInvoke stays carried NEW as residual/BB1/closure-invoke-capture-disposition, so '
                         'this row keeps its safety gaps for the final review (C6 matrix B1/B2; integration focused '
                         'selection shadow-assert on 52532d753: take-retention + fallible-take corpus, '
                         'TakeRetentionTests and MustDropUseTests green).')},
            'residual/BB1/take-consumption-summary': {
                'refs': ['tests/corpus/run/control/fallible-take-retained-parameter-twins.buk']
                        + ['tests/corpus/run/fallible-take-routes/%s.buk' % name for name in (
                            'take-retention-payload-callee', 'take-retention-local-view-over-parameter',
                            'take-retention-view-provenance', 'take-retention-summaries',
                            'take-retention-top-copy-result')]
                        + ['tests/corpus/fail/fallible-take-routes/%s.buk' % name for name in (
                            'take-retention-view-provenance-twins', 'take-retention-result-discard',
                            'take-retention-mixed-callee', 'bb1-u1-store', 'bb1-u6-store')],
                'close': ['carried-phase-2'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C6 phase 2 (merge of 90ff6da3c, decision '
                         'CLOSEOUT-C6-RETENTION1, CO-R64/CO-R98/CO-R118/CO-R119; rev-c6-3 r1 CLEAR): the summary this '
                         'row asked for exists as TakeRetention { HandsBack; RetainedIn } per non-Copy Take parameter, '
                         'computed once in Binding/TakeRetention.fs, projected in projection-22 function and '
                         'generic-definition rows (missing or malformed rows refused, BKI154/IndexVerify), re-derived '
                         'and coverage-checked by MIR (MIR057; a capsule row as BKI253). CO-R125 (the referent-root '
                         'REPAIR of CO-R64(b)) is closed in the same delta: viewProvenanced/parameterViewLocals '
                         'fixpoints with one operator derivation table per IR, cross-IR agreement asserted in '
                         'OwnershipAgreementTests; the verbatim shape runs 42 native and oracle '
                         '(take-retention-local-view-over-parameter). ChangeLocalConsume and ThunkIntoResultCallee '
                         'are decided by the summary at the call site (the retained-parameter twins run 42); a '
                         'well-formed source-free non-capsule summary stays trusted like BackedBy (named limit). '
                         'Std-rewrite impact of the old row is discharged.'),
                'retarget': {FT % ('fail', 'control', 'fallible-take-use-handed-back-owner'):
                             FT % ('run', 'control', 'fallible-take-use-handed-back-owner'),
                             FT % ('fail', 'control', 'fallible-take-use-hand-back-param-change'):
                             FT % ('run', 'control', 'fallible-take-use-hand-back-param-change'),
                             FT % ('fail', 'control', 'fallible-take-use-hand-back-param-change-store'):
                             FT % ('run', 'control', 'fallible-take-use-hand-back-param-change-store'),
                             **{FT % ('fail', 'fallible-take-routes', name): FT % ('run', 'fallible-take-routes', name)
                                for name in ('bb1-u2-change-param-keep', 'bb1-u3-change-receiver-param-keep',
                                             'bb1-u7-change-param-divert', 'bb1-u8-receiver-param-divert')}}},
            # CO-INT-9: rows whose pins C6 B2 moved fail -> run (git renames; CO-R105, CO-R106, CO-R173).
            'false-rejection/BB1/fallible-take-use-handed-back-owner': {
                'refs': [],
                'retarget': {FT % ('fail', 'control', 'fallible-take-use-handed-back-owner'):
                             FT % ('run', 'control', 'fallible-take-use-handed-back-owner')},
                'twin_to_ref': {FT % ('fail', 'control', 'fallible-take-use-hand-back-local-change'):
                                FT % ('run', 'control', 'fallible-take-use-hand-back-local-change'),
                                FT % ('fail', 'borrow-closeout-gates', 'gates-bb1-u1-receiver-change-keep'):
                                FT % ('run', 'fallible-take-routes', 'bb1-u1-receiver-change-keep'),
                                FT % ('fail', 'borrow-closeout-gates', 'gates-bb1-u6-write-token-keep'):
                                FT % ('run', 'fallible-take-routes', 'bb1-u6-write-token-keep')},
                'twins': [(FT % ('fail', 'fallible-take-routes', name), why) for name, why in (
                    ('bb1-u1-store', 'the owner stored through a caller-local place (SEM174)'),
                    ('bb1-u6-store', 'the owner kept behind a write token into caller-local storage (SEM174)'))],
                'close': [],
                'note': ('BORROW-CLOSEOUT-002 C6 phase 2 (merge of 90ff6da3c, CLOSEOUT-C6-RETENTION1, CO-R106): the '
                         'TakeRetention summary re-admits handed-back-owner (Discharged, RetainedIn = []) and the former '
                         'reviewed twins hand-back-local-change, bb1-u1-receiver-change-keep and bb1-u6-write-token-keep '
                         '(the callee retains the owner nowhere, so the caller-local change argument cannot hold it); '
                         'their pins moved fail -> run (42 native and oracle, C6 matrix B2) and the storing twins '
                         'bb1-u1-store and bb1-u6-store replace them. The two CO-INT gate fail pins of the u1/u6 shapes '
                         '(code byte-identical to the run pins) left the tree (CO-R173).')},
            'soundness/hands-back-carrier-false-discharged': {
                'refs': [],
                'retarget': {FT % ('fail', 'fallible-take-routes', name): FT % ('run', 'fallible-take-routes', name)
                             for name in ('b11-carrier-divert-into-change-param', 'bb1-u7-change-param-divert',
                                          'bb1-u8-receiver-param-divert')},
                'twins': [(FT % ('fail', 'fallible-take-routes', 'take-retention-mixed-callee'),
                           'a callee handing back and retaining stays SEM174')],
                'close': [],
                'note': ('BORROW-CLOSEOUT-002 C6 phase 2 (merge of 90ff6da3c, CLOSEOUT-C6-RETENTION1): the false '
                         'Discharged fact stays repaired; b11, bb1-u7 and bb1-u8 are re-admitted with their true fact '
                         '(Committed: the TakeRetention summary names where the diverting callee keeps the owner) and run '
                         '42 native and oracle (C6 matrix B2), so their pins moved fail -> run; a callee that hands back '
                         'and retains stays SEM174 (take-retention-mixed-callee).')}},
        'add': {
            'internal-error/take-retention-element-of-take-result-MIR057': {
                'refs': ['tests/corpus/run/borrow-closeout-gates/gates-c1-i01-small-list-intoiter-direct-return-valid.buk'],
                'row': lambda refs: (lambda row: dict(row, caseRefs=list(refs)))(member_open_row(
                    'internal-error/take-retention-element-of-take-result-MIR057', 'internal-error',
                    'roadmap/assessments/borrow-closeout-002/README.md',
                    'Found by CO-INT-9 at the C6 merge (52532d753): the valid integration pin gates-c1-i01 '
                    '(`FirstSmall(take s: SmallList[Box[i32], 2]): Option[Box[i32]] { var it = s.IntoIter(); return '
                    'it.Next(); }`, 42 before the merge) is CompilerInvariantFailure MIR057 in Production and '
                    'shadow-assert: published handsBack=False retainedIn=[], derived handsBack=True retainedIn=[] at '
                    'position 0. The binder TakeRetention and the MIR re-derivation disagree on an element moved out '
                    'of a Take parameter (C1/C11 element backing, absent from the C6 branch).',
                    'REPAIR (owner C6, CO-R173): MIR\'s derivation is the reference (an element moved out of a taken '
                    'container keeps that container\'s backing, C1 element facts); the binder TakeRetention must reach '
                    'the same answer for element-of-take results. Never carried.',
                    'BORROW-CLOSEOUT-002 CO-INT-9 at the C6 merge (CO-R173)', 'BORROW-CLOSEOUT-002 C6'))}}},
    # C2 second fix round (CO-R143 + NextOf MIR062; rev-c2-3 r3 CLEAR, merge of 84f90d71b on MERGE-BASE
    # e24d98547; CO-R157): members/c2-matrix.md (fix round rows). The CONFREF1-U decision row arrives in
    # development/decision-log.md with the merge.
    'c2-6': {
        'update': {
            'false-rejection/undescribed-conformance-change-source-result-SEM356': {
                'refs': ['tests/corpus/run/relations/confref-%s.buk' % name for name in (
                    'slot-unstated-backing', 'default-unstated-backing', 'change-retain-unstated',
                    'take-receiver-unstated', 'retention-only-slot', 'independent-whole-forwarded')]
                        + ['tests/corpus/run/borrow-closeout/conformance-caller-default-%s-valid.buk' % name
                           for name in ('callable-direct', 'callable-generic', 'change-param', 'receiver')]
                        + ['tests/corpus/fail/relations/confref-independent-whole-backing.buk']
                        + ['tests/corpus/fail/borrow-closeout/conformance-caller-default-%s-escape.buk' % name
                           for name in ('callable', 'change-param', 'receiver')]
                        + ['tests/borrow-matrix/closeout-b/sf-conformance-caller-default-%s-%s' % (who, kind)
                           for who in ('callable', 'receiver') for kind in ('valid', 'escape')],
                'close': ['repair-owner-BORROW-CLOSEOUT-002-C2'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C2 second fix round (merge of 84f90d71b, CO-R143/CONFREF1-U, '
                         'rev-c2-3 r3 CLEAR): a slot stating no result fact refines by its caller-default reading '
                         '(RelationDescriptor.describesResult at MirSummaryScheduler.slotUnstated, MirContracts '
                         'BKI202 and ProjectionConformanceVerify), unified as one rule with C11\'s E3 allocator arm '
                         'at BorrowExports.callerDefaultBacks and BorrowRecovery.undescribedBacking. The confref '
                         'and conformance-caller-default valid pins run 42; a stated relation (stated-empty and '
                         '.Independent included) stays exact (fail confref-independent-whole-backing SEM356) and '
                         'the escape twins stay rejected at the escape (C2 matrix; integration focused selection '
                         'shadow-assert on b570051ea).')},
            'internal-error/generic-next-application-empty-contract-MIR062': {
                'refs': ['tests/corpus/run/closeout-c11/list-intoiter-next-return-change-helper-generic.buk',
                         'tests/corpus/fail/closeout-c11/list-intoiter-next-generic-box-scratch-escape.buk']
                        + ['tests/borrow-matrix/closeout-c11/sf-generic-next-box-%s' % name
                           for name in ('accept', 'two-live', 'scratch-escape')],
                'close': ['repair-owner-BORROW-CLOSEOUT-002-C2'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C2 second fix round (merge of 84f90d71b, commit 882d53403, '
                         'rev-c2-3 r3 CLEAR): MirRelationInference inferFrom exit facts read a view-free owner at a '
                         'result path reached through a Look/Change source as BackingOrigin (BP-R202 at the exit), '
                         'so NextOf[Box[i32]] no longer completes to the empty contract. The valid pin runs 42, the '
                         'sf pair 42 in both library modes, the scratch escape stays SEM329 (C2 matrix; Pass at '
                         'integration on b570051ea; the row was CO-INT\'s bisect find at 6386e36c9, row 23).')}}},
    # C10b (harness/evidence part 2, merge of d613e1c51; no member review, final-review surface 3):
    # members/c10b-matrix.md. No census.json on the branch; the test-method pins of the two edited test
    # files are re-pinned by integration-census-repin.py, and package-directory cases take closure keys
    # at this projection (observations stay admitted through wholeInputSha256).
    'c10b': {
        'update': {
            'residual/bki253-extension-non-result-facts': {
                'refs': [],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'add_gaps': ['carried-phase-2'],
                'note': ('Partly repaired by BORROW-CLOSEOUT-002 C10b (merge of d613e1c51): '
                         'MirSummaryScheduler.capsuleFactArms (the one extension point, CO-R64) now cross-checks '
                         'retention and FR1 failure facts beside result facts; the re-signed cells move SEM351/'
                         'SEM358 -> BKI253 with the genuine twins still 42 native and oracle '
                         '(CapsuleContractTrustTests 4/4 shadow-assert, members/c10b-matrix.md). A forged '
                         'Disjoint is not re-derivable exactly (inference never produces one), so it stays '
                         'carried with the named reason: MIR061 at the consumer\'s verification '
                         '(BorrowExports.authenticateReturn; compiler/trusted-base.md).')}}},
    # C3 (template part flow, PLACES S2; rev-c3-2 r2 CLEAR, merge of fe15085aa): members/c3-matrix.md.
    # The three precision rows' cases move fail -> run (same file names); verdict NEW, implemented.
    # The Replace-exchange MIR062 the C3 writer found (PutG returning the replaced element) is C11's
    # (CO-R146), unpinned; defect #16 is C1's. The four C3 golden rows ride the single re-capture.
    'c3': {
        'update': {
            'precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk': {
                'retarget': {
                    'tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk':
                        'tests/corpus/run/relation-completion/parametric-tuple-swap-part-coarse.buk'},
                'refs': ['tests/corpus/run/borrow-closeout/c3-v-%s-valid.buk' % name for name in (
                    'swap-part', 'via-local', 'array3-inline', 'array3-vialocal', 'array2-vialocal',
                    'nested-part', 'same-type', 'via-id')]
                        + ['tests/borrow-matrix/closeout-c3/sf-swap-part-valid',
                           'tests/borrow-matrix/closeout-c3/sf-array3-valid',
                           'tests/borrow-matrix/closeout-c3/sf-nested-valid',
                           'tests/borrow-matrix/closeout-c3/sf-same-type-valid',
                           'tests/borrow-matrix/closeout-c3/sf-via-id-valid'],
                'twins': [('tests/corpus/fail/borrow-closeout/c3-x-%s.buk' % name,
                           'BORROW-CLOSEOUT-002 C3: the dying-part form stays SEM202 (Production, shadow-assert '
                           'and oracle builds; valid twins run 42)')
                          for name in ('swap-dying-part', 'swap-read-a', 'array-part-dying',
                                       'nested-part-dying', 'same-type-dying', 'via-id-dying')]
                        + [('tests/corpus/fail/relation-completion/parametric-tuple-swap-part-outlived.buk',
                            'BORROW-CLOSEOUT-002 C3: the outlived twin of the row stays SEM202'),
                           ('tests/borrow-matrix/closeout-c3/sf-swap-read-a',
                            'BORROW-CLOSEOUT-002 C3: the source-free dying form stays SEM202 in both library modes'),
                           ('tests/borrow-matrix/closeout-c3/sf-array-part-dying',
                            'BORROW-CLOSEOUT-002 C3: the source-free dying form stays SEM202 in both library modes'),
                           ('tests/borrow-matrix/closeout-c3/sf-nested-part-dying',
                            'BORROW-CLOSEOUT-002 C3: the source-free dying form stays SEM202 in both library modes')],
                'close': ['carried-BORROW-CLOSEOUT-002', 'unsafe-twin', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Implemented (NEW) by BORROW-CLOSEOUT-002 C3 (merge of fe15085aa; rev-c3-2 r2 CLEAR): '
                         'MirTemplateResultFlow.partFlows/narrow splits an application\'s EL1 completion per '
                         'top-level product part (BodylessReading.partBound widens within each part, rev-c3-2 F1); '
                         'the row, the c3-v valid pins (incl. the F1 array3/nested shapes, MIR062 on c92327055) '
                         'and the sf valid pairs run 42 in Production, shadow-assert and oracle builds, both '
                         'library modes; the dying twins stay SEM202. The named precision limits stay rejected '
                         'by design (c3-x-callable-forward, c3-x-outer-coarse, c3-x-sum-unsplit; C3 matrix).')},
            'precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk': {
                'retarget': {
                    'tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk':
                        'tests/corpus/run/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk'},
                'refs': ['tests/corpus/run/borrow-closeout/c3-v-swap-fresh-valid.buk',
                         'tests/borrow-matrix/closeout-c3/sf-swap-fresh-valid'],
                'twins': [('tests/corpus/fail/borrow-closeout/c3-x-swap-dying-part.buk',
                           'BORROW-CLOSEOUT-002 C3: the dying-part form of the swap stays SEM202 (the fresh-part '
                           'twin runs 42)')],
                'close': ['carried-BORROW-CLOSEOUT-002', 'unsafe-twin', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Implemented (NEW) by BORROW-CLOSEOUT-002 C3 (merge of fe15085aa), the same per-part '
                         'split: the row and its c3-v/sf twins run 42 in Production, shadow-assert and oracle '
                         'builds, both library modes (C3 matrix).')},
            'precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk': {
                'retarget': {
                    'tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk':
                        'tests/corpus/run/relation-completion/parametric-method-part-coarse.buk'},
                'refs': ['tests/corpus/run/borrow-closeout/c3-v-method-part-valid.buk',
                         'tests/borrow-matrix/closeout-c3/sf-method-part-valid'],
                'twins': [('tests/corpus/fail/borrow-closeout/c3-x-method-dying.buk',
                           'BORROW-CLOSEOUT-002 C3: the method form with a dying part stays SEM202 (valid twin '
                           'runs 42)'),
                          ('tests/corpus/fail/relation-completion/parametric-method-part-outlived.buk',
                           'BORROW-CLOSEOUT-002 C3: the outlived twin of the row stays SEM202'),
                          ('tests/borrow-matrix/closeout-c3/sf-method-dying',
                           'BORROW-CLOSEOUT-002 C3: the source-free dying form stays SEM202 in both library modes')],
                'close': ['carried-BORROW-CLOSEOUT-002', 'unsafe-twin', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Implemented (NEW) by BORROW-CLOSEOUT-002 C3 (merge of fe15085aa), the same per-part '
                         'split through a method receiver: the row and its c3-v/sf twins run 42 in Production, '
                         'shadow-assert and oracle builds, both library modes; the dying twins stay SEM202 '
                         '(C3 matrix).')}}},
    # FIX-1 round 4 (CO-R126 + defect #15, CO-R133/CO-R150, merge of c27482912; rev-fix-1-3 r1 CLEAR):
    # members/fix-1-matrix.md Census. The five rev-fix-1-3 P3 pins (p01, p02, p03, p23, p24) were added by
    # CO-INT at this merge (SEM351, native and poison-quarantine oracle builds on 98fcaeb24).
    'fix1-r4': {
        'add': {
            'soundness/view-struct-inline-storage-view-escapes-through-helper-return': {
                'refs': ['tests/corpus/fail/borrow-closeout-fix1/return-owner-storage-view-viewstruct-%s.buk' % name
                         for name in ('through-call', 'span-array', 'direct', 'fail', 'method', 'two-calls',
                                      'generic', 'take-parameter', 'nested')]
                        + ['tests/corpus/run/borrow-closeout-fix1/return-viewstruct-%s-valid.buk' % name
                           for name in ('span-field-through-call', 'parameter-inline-array', 'nested-span-field')]
                        + ['tests/borrow-matrix/places/sf-return-viewstruct-%s' % name
                           for name in ('storage-escape', 'span-valid')]
                        + ['tests/corpus/fail/borrow-closeout-fix1/store-storage-view-into-caller-list.buk'],
                'row': lambda refs: soundness_row(
                    'soundness/view-struct-inline-storage-view-escapes-through-helper-return', refs,
                    'roadmap/assessments/borrow-closeout-002/members/fix-1-matrix.md',
                    'rev-fix-1-2 r3 F1 (CO-R126): a view of a view struct\'s inline storage (Arr(v) of a frame-local '
                    'view struct\'s inline [i32; 4]) returned through a helper or method escaped; accepted on '
                    'd3de10ae8 (native and oracle garbage). The #14 return arm (fix1-r3) tested the owner type, not '
                    'the type at the lending source\'s path, so a view-struct parameter\'s inline array read as a '
                    'descriptor.',
                    'A view of a view struct\'s inline storage returned or failed out of a function is backed by that '
                    'view struct; a frame-local one, a Take parameter or a temporary cannot back the result. Only '
                    'descriptor fields are excluded from the owner-storage test.',
                    'Fixed rejection-only by BORROW-CLOSEOUT-002 FIX-1 (merge of c27482912): '
                    'BorrowExports.ownerStorageBacking applies the owner-storage test to `typeAtPlace argumentType '
                    'sourcePath`, return and fail exits. The nine return-owner-storage-view-viewstruct-* fail pins '
                    'are SEM351; the three return-viewstruct-*-valid twins run 42; the sf-return-viewstruct-* library '
                    'pair is SEM351/42 in both library modes. The store witness (store-storage-view-into-caller-list, '
                    'd09) is rejected by the integrated C5 store arm (defect #8), accepted 44 before it.',
                    'BORROW-CLOSEOUT-002 FIX-1 (CO-R126, merge of c27482912)', owner='BORROW-CLOSEOUT-002 FIX-1')},
            'soundness/forwarded-call-result-drops-parameter-storage-origin': {
                'refs': ['tests/corpus/fail/borrow-closeout-fix1/return-forwarded-storage-%s.buk' % name
                         for name in ('nested-field-two-calls', 'array-index-field', 'generic-two-calls',
                                      'change-parameter', 'take-parameter', 'fail-two-calls', 'three-calls',
                                      'plain-two-calls', 'cond-one-call', 'cond-two-calls', 'field-arg-forward',
                                      'mutable-two-calls', 'join-arg')]
                        + ['tests/corpus/run/borrow-closeout-fix1/return-forwarded-%s-valid.buk' % name
                           for name in ('take-descriptor', 'change-descriptor', 'parameter-storage',
                                        'span-two-calls', 'plain-span-two-calls')]
                        + ['tests/borrow-matrix/places/sf-return-forwarded-%s' % name
                           for name in ('storage-escape', 'span-valid')]
                        + ['tests/corpus/fail/borrow-closeout-fix1/store-forwarded-storage-into-caller-list.buk'],
                'row': lambda refs: soundness_row(
                    'soundness/forwarded-call-result-drops-parameter-storage-origin', refs,
                    'roadmap/assessments/borrow-closeout-002/members/fix-1-matrix.md',
                    'Main soundness defect #15 (CO-R133; pre-existing on origin/main 3cf422e1c, m5/o7 exit 44 native '
                    'and oracle there): exit inference dropped a parameter-storage origin reached through a '
                    'projection when a returned call result was forwarded (`Arr2(v) { return Arr(v); }` stated '
                    'Owned), so a view of a parameter\'s inline storage escaped its caller\'s frame local.',
                    'A returned call result forwarded from a parameter keeps the parameter-storage origin at the '
                    'lending source\'s path; the stated result relation names it.',
                    'Fixed at the producer by BORROW-CLOSEOUT-002 FIX-1 (merge of c27482912; guard a229ff094, '
                    'producer 1ced94342): MirRelationInference.callBoundaryOrigins + entryStorageOrigins (when the '
                    'recovery read projects to nothing at a lending source\'s path, the origin is the argument\'s '
                    'entry place extended by that path; Take entries excluded, BA1). The thirteen '
                    'return-forwarded-storage-* fail pins are SEM351 (the last five are the rev-fix-1-3 r1 P3 pins '
                    'p01/p02/p03/p23/p24: conditional one/two-call, field-argument, ExclusiveBorrow mutable and '
                    'match-join forms, SEM351 native and oracle on the merged head); the five '
                    'return-forwarded-*-valid twins run 42 (the parameter-storage twin miscompiled exit 7 on main); '
                    'the sf-return-forwarded-* library pair is SEM351/42 in both library modes. The store witness '
                    '(store-forwarded-storage-into-caller-list, d08) is rejected by the integrated C5 store arm '
                    '(defect #8), accepted 44 before it (fix-1-evidence/r4-co-r133-defect15.txt).',
                    'BORROW-CLOSEOUT-002 FIX-1 (CO-R133, merge of c27482912)', owner='BORROW-CLOSEOUT-002 FIX-1')}}},
    # CO-INT finding at the C11 merge (CO-R145): a C2 regression the C11 focused run exposed (bisect in the
    # co-int-witness scratch worktree, .buk/gates/c11-bisect-*.log).
    'c11-merge-find': {
        'add': {
            'internal-error/generic-next-application-empty-contract-MIR062': {
                'refs': [C11 % ('run', 'list-intoiter-next-return-change-helper-generic'),
                         'tests/borrow-matrix/closeout-c11/sf-generic-next-box-accept',
                         'tests/borrow-matrix/closeout-c11/sf-generic-next-box-two-live'],
                'row': lambda refs: (lambda row: dict(row, caseRefs=list(refs)))(member_open_row(
                    'internal-error/generic-next-application-empty-contract-MIR062', 'internal-error',
                    'roadmap/assessments/borrow-closeout-002/README.md',
                    'Found by CO-INT at the C11 merge (cf79a4265): the valid generic NextOf pins run 42 at ffe5db65f '
                    'and at C11 b70a48bd1, but since the C2 merge (b7135d8af; bisect at 6386e36c9 and 7f1f2ebbd) the '
                    'NextOf[Box[i32]] application\'s completed contract is empty (declared=[]) while its body infers '
                    'ExclusiveBorrow+BackedBy(result.Some, [p0]): MIR062 invalid inferred relation summary '
                    '(function#284) before this merge, a located SEM358 at NextOf\'s return after it (C11 E2 '
                    'interim). The closeout-c11 pins were in no focused filter of the C2/C4b/C4 smokes, so the move '
                    'sat undetected on the integration.',
                    'REPAIR (owner C2, rides with C2-5 under CO-R143): the application completion of a generic Next '
                    'helper must state the result reading its body infers (the caller-default / completed-contract '
                    'reading C2 reworked); fail closed meanwhile (SEM358, no wrong code).',
                    'BORROW-CLOSEOUT-002 CO-INT bisect at the C11 merge (CO-R145)', 'BORROW-CLOSEOUT-002 C2'))}}},
    # C11 delta (CO-R145, merge of b70a48bd1; rev-c11-4 r1 no P1): members/c11-matrix.md Fix rounds C11-5 and C11-7
    # (SEM358 Take-token Replace, SEM173 REPAIR, E2 interim+precise, element-copy MIR062, CO-R124, E3).
    'c11-7': {
        'update': {
            'false-rejection/let-bound-change-call-result-return': {
                'refs': [C11 % ('run', name) for name in (
                    'change-call-letbound-callable-forward', 'change-call-letbound-callable-forward-generic',
                    'let-bound-change-call-result-return', 'let-chain-change-call-result-return',
                    'change-call-result-live-across-second-call', 'change-call-result-outlives-moved-source',
                    'change-call-result-readd-to-same-list', 'defer-return-change-helper',
                    'list-next-return-storage-local')]
                        + [C11 % ('fail', 'change-call-letbound-callable-grow-uaf')],
                'close': ['repair-owner-BORROW-CLOSEOUT-002-C11'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C11 (merge of b70a48bd1): the u1 view-free access reading '
                         '(BorrowIssue.accessIssueKind, inferred contracts only since CO-R96) and CO-R124 '
                         '(BorrowRecovery.derivedWriteSites: a holder-held token reaches only storage the holder '
                         'could name, localExposed). The two callable-forward pins run 42 (SEM351/SEM358 before); '
                         'the grow twin is SEM202 at the grow (C11 matrix, Fix rounds C11-4 and C11-7).')},
            'false-rejection/source-free-generic-opaque-replace-SEM358': {
                'refs': ['tests/borrow-matrix/closeout-c11/' + name for name in (
                    'sf-generic-replace-take-token-valid', 'sf-generic-replace-take-token-kept-valid',
                    'sf-generic-replace-take-token-escape')],
                'close': ['repair-owner-BORROW-CLOSEOUT-002-C11'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C11 (merge of b70a48bd1): a taken Replace token\'s sources '
                         'read as BackingOrigin only, stated on the read\'s own target (MirRelationInference '
                         'factsAt Replace branch, BP-R158). The two valid source-free pairs run 42 in both library '
                         'modes (SEM358 on base); the escape twin stays SEM329 (C11 matrix, Fix round C11-5).')},
            'internal-error/element-copied-out-of-local-array-return-MIR062': {
                'refs': [C11 % ('run', 'fixed-array-element-copy-return'),
                         C11 % ('run', 'fixed-array-element-copy-overwrite-return'),
                         C11 % ('fail', 'fixed-array-element-copy-local-escape'),
                         C11 % ('fail', 'fixed-array-element-copy-write-while-live')],
                'close': ['repair-owner-BORROW-CLOSEOUT-002-C11'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C11 (merge of b70a48bd1, CO-R117): a fixed-array element '
                         'copy carries the copied element\'s facts in both composite fact readers '
                         '(MirRelationInference factsComposite/sourceFactsComposite), so the relation contract is '
                         'produced. The valid pins run 42 (MIR062 before, native and oracle); the escape twin is '
                         'SEM351 and the write-while-live twin SEM202 (C11 matrix, Fix round C11-7).')}},
        'add': {
            'precision/template-from-slot-box-payload-SEM351': {
                'refs': [C11 % ('run', 'generic-from-slot-box-application'),
                         C11 % ('fail', 'generic-from-slot-box-application-grow-uaf'),
                         C11 % ('fail', 'generic-from-slot-box-application-scratch-escape')],
                'row': lambda refs: c11_closed_row(
                    'precision/template-from-slot-box-payload-SEM351', 'false-rejection', refs,
                    'BORROW-CLOSEOUT-002 C11-5 record E3 (rev-c11-3 h07, on base too): '
                    '`Box[T].Create(T.From(take l.AsSpan()), in: storage)` in a template was SEM351 ("outlives '
                    '\'storage\'") one frame early; C11-7 found the valid program itself rejected (the valid-direct '
                    'control SEM351 too).',
                    'Fixed by BORROW-CLOSEOUT-002 C11 E3 (merge of b70a48bd1): backing by an allocator '
                    'parameter/argument is the caller default beside stated access facts, on its three readers '
                    '(BorrowExports.callerDefaultBacks and comparedInferred, BorrowRecovery.undescribedBacking); an '
                    'Explicit stated contract stays exact (BP-R111) and callerDefaultCovers keeps its '
                    'no-result-fact gate. At the CO-R145 merge the allocator rule was kept beside C2\'s one '
                    'caller-default source predicate (MirRelationCatalog.callerDefaultSourceOf, CO-R78); C2-5 '
                    'unifies them into one rule under CO-R143. The run pin is 42; the grow twin SEM202 at the grow '
                    'and the scratch twin SEM329 (C11 matrix, Fix round C11-7).', diag='SEM351')},
            'false-rejection/take-token-replace-result-owning-transfer-SEM173': {
                'refs': [C11 % ('run', 'take-write-token-before-exiting-argument'),
                         C11 % ('fail', 'take-owned-list-before-exiting-argument'),
                         'tests/borrow-matrix/closeout-c11/sf-generic-replace-take-token-match-slot-accept'],
                'row': lambda refs: c11_closed_row(
                    'false-rejection/take-token-replace-result-owning-transfer-SEM173', 'false-rejection', refs,
                    'BORROW-CLOSEOUT-002 C11-5 side record (CO-R98, on base too): `SwapG[Resource](take slot, ...)` '
                    'with `slot` bound by a match arm and fed to an owning call was SEM173 ("owning call transfer '
                    'must follow every argument that can exit") even without any escape.',
                    'Fixed by BORROW-CLOSEOUT-002 C11 SEM173 REPAIR (merge of b70a48bd1, CO-R110): a retiring take '
                    'counts for the transfer-before-exit order only with an owned disposition (binder BoundFlow '
                    'RequiresOwnedStorage, HirTypes containsTransfer, MirCleanupVerification ownsDisposition over '
                    'MirFacts.ownedDispositionShape). The match-slot token runs 42 in both library modes and the '
                    'token take 42 native and oracle; the owned List twin stays SEM173 (C11 matrix, Fix round '
                    'C11-5).', diag='SEM173')},
            'internal-error/generic-callable-application-result-MIR062': {
                'refs': [C11 % ('run', 'generic-callable-result-application-contract'),
                         C11 % ('fail', 'generic-callable-result-application-grow-uaf')],
                'row': lambda refs: c11_closed_row(
                    'internal-error/generic-callable-application-result-MIR062', 'internal-error', refs,
                    'BORROW-CLOSEOUT-002 C11-5 record E2 (rev-c11-3 h03, on base too): a template application with '
                    'a callable parameter completed no result reading (the EL1 reading is undetermined for callable '
                    'inputs) while its body inferred SharedBorrow/BackedBy, and verifyResultContract had no rule '
                    'for an application\'s uncovered body: MIR062.',
                    'Fixed by BORROW-CLOSEOUT-002 C11 E2 (merge of b70a48bd1, CO-R110): interim, an application '
                    'body outside its completed contract is a located SEM358 at the template\'s return; precise, '
                    'an application whose body bound refuses the mixed-authority pair keeps the plain EL1 reading '
                    'of its substituted signature (MirSummaryScheduler; at the CO-R145 merge in C2\'s '
                    'whole-reading form, the same one-call bound fallback). The valid pin runs 42; the grow twin '
                    'is SEM202 (C11 matrix, Fix round C11-5).', diag='MIR062')}}},
    # C4 (CO-R140, merge of fc473f3eb; rev-c4-2 r3 CLEAR): members/c4-matrix.md. Includes the collect-into-list
    # owner reconciliation the coordinator assigned to CO-INT with this merge.
    'c4': {
        'update': {
            'plan-disposition/Precision queue: overwritten-carrier/reassignment survivors (rr23/PP-04)': {
                'refs': (corpus_dir_cases('run/closeout-c4')
                         + corpus_dir_cases('fail/closeout-c4', exclude=[p.rsplit('/', 1)[1] for p in C4_LIMIT_PINS])
                         + ['tests/borrow-matrix/closeout-c4/' + name for name in (
                             's02-lib-view-helper-overwrite-write-a', 's02v-lib-view-helper-overwrite-valid',
                             's04-lib-change-helper-overwrite-write-a', 's04v-lib-change-helper-overwrite-valid',
                             's05-lib-look-front-overwrite-write-a', 's05v-lib-look-front-overwrite-valid')]),
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Closed by BORROW-CLOSEOUT-002 C4 (BA16b, merge of fc473f3eb): BorrowAccesses.'
                         'tokenOverwriteKills (with copiedAfter, CO-R114 fail closed) and overwrittenTokenUses; '
                         'MirFacts.viewHoldingTypes. rr23 and the valid neighbours run 42 natively and in oracle '
                         'builds; every unsafe twin still rejects; closeout-c4 corpus 60/60 under shadow-assert '
                         'and the six source-free pairs in both library modes (C4 matrix). The copy/derivation '
                         'limit is the separate NEW row precision/token-overwrite-derivation-after-overwrite.')},
            'qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr23-token-var-reassigned-old-reborrow.buk': {
                'refs': [],
                'close': ['historical-applicability', 'current-applicability'],
                'verdict': 'NEW',
                'note': ('Closed by BORROW-CLOSEOUT-002 C4 (BA16b, merge of fc473f3eb): the original oracle '
                         '(accept 42) now holds for the probe and its reconciled successor natively and in an '
                         'oracle build; CO-INT re-pinned the reconciled case to accept 42 with this merge '
                         '(CO-R6). The mechanism was NEW (BA16b) and is implemented.')},
            'precision/collect-into-list-template-iterator-backing': {
                'refs': [], 'close': [], 'owner': 'BORROW-CLOSEOUT-002 C2',
                'note': ('Owner reconciled by CO-INT with the C4 merge (coordinator instruction): C2 closed this '
                         'row by executed no-reproduction evidence (CO-R63, CO-R78 F3) while its census owner '
                         'named C1, which never worked the row. The owner now names the member whose evidence '
                         'closed it; the only remaining gap is the executed observation, owed by the re-triage '
                         'executor, not by either member.')}},
        'add': {
            'precision/token-overwrite-derivation-after-overwrite': {
                'refs': C4_LIMIT_PINS,
                'row': lambda refs: c4_residual_row(
                    'precision/token-overwrite-derivation-after-overwrite', refs,
                    'BORROW-CLOSEOUT-002 C4 (rev-c4-1 F1, rev-c4-2 R2-2): a copy of a reborrow made after the '
                    'overwrite, and derivations of it (an iteration, a helper Front(r)), block the BA16b '
                    'retirement, so valid programs reject SEM202 at the overwrite; each unsafe twin rejects '
                    '(fail closed, the base verdict).',
                    'NEW (CO-R77, CO-R137): copied and derived loans must record their derivation (BorrowIssue '
                    'copied descriptors) so the retirement can tell a copy that re-resolves the overwritten '
                    'local from one that still names the old referent; stub '
                    'roadmap/slices/BORROW-TOKEN-DERIVATION-001.md.')}}},
    # C2 (CO-R132, merge of b7135d8af; rev-c2-2 r2: no P1, P2 R2-F1 open on the C2 branch): members/c2-matrix.md.
    'c2': {
        'rename_cases': {
            'test/tests/Buk.Tests/FfiTests.fs#generic Replace frees one old owner in-package and is SEM358 across packages':
                'test/tests/Buk.Tests/FfiTests.fs#generic Replace frees one old owner in-package and across packages'},
        'update': {
            'false-rejection/source-free-undescribed-template-own-backing': {
                'retarget': {
                    'test/tests/Buk.Tests/FfiTests.fs#generic Replace frees one old owner in-package and is SEM358 across packages':
                        'test/tests/Buk.Tests/FfiTests.fs#generic Replace frees one old owner in-package and across packages'},
                'refs': ['tests/borrow-matrix/closeout-b/sf-generic-replace-slot-valid'],
                'twins': [('tests/borrow-matrix/closeout-b/sf-generic-replace-slot-scratch-escape',
                           'BORROW-CLOSEOUT-002 C2: the generic Replace slot filled from scratch escapes SEM351, both '
                           'library modes (valid twin runs 42)')],
                'close': ['carried-BORROW-CLOSEOUT-002', 'current-execution-in-ledger', 'unsafe-twin'],
                'verdict': 'NEW',
                'note': ('Closed by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af): the pair executes 42 in both library '
                         'modes and the SwapSlot cell (SEM358 cross-package on base) is repaired (CO-R31a); FfiTests '
                         'BP-R263b cell 42 cross-package; focused 2985/2985 (C2 matrix).')},
            'false-rejection/slot-box-option-open-item-sem351': {
                'refs': ['tests/corpus/run/borrow-closeout/open-element-slot-box-option-storage.buk'],
                'twins': [('tests/corpus/fail/borrow-closeout/open-element-slot-box-option-scratch-escape.buk',
                           'BORROW-CLOSEOUT-002 C2: the slot Box Option open item filled from scratch escapes SEM351 '
                           '(storage twin runs 42)')],
                'close': ['owning-repair'],
                'note': ('Closed on base (FIX-5) and pinned by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af): the '
                         'storage probe runs 42 in both library modes.')},
            'precision/collect-into-list-template-iterator-backing': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Closed by BORROW-CLOSEOUT-002 C2 with no reproduction (CO-R63, CO-R78 F3; merge of '
                         'b7135d8af): rev-c2-1 col3 (user CollectIntoList over a frame-local view iterator) and col4 '
                         '(Std Collect) run 42 natively and in the oracle build on base and candidate; the scratch '
                         'route is unreachable (Collect suspends, SEM330).')},
            'false-rejection/concrete-look-source-stated-retention-read-as-access': {
                'refs': ['tests/corpus/run/memory-safety/concrete-look-source-retention-storage-valid.buk'],
                'twins': [('tests/corpus/fail/memory-safety/concrete-look-source-retention-scratch-escape.buk',
                           'BORROW-CLOSEOUT-002 C2: the concrete Look-source retention read from scratch escapes '
                           'SEM351 at 41:9 (storage twin runs 42)')],
                'close': ['carried-BORROW-CLOSEOUT-002', 'unsafe-twin', 'retriage-6b12fb819-still-reproduces'],
                'verdict': 'NEW',
                'note': ('Fixed by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af): retainedAs reads a Look-source '
                         'retention as backing (was SEM351).')},
            'residual/stated-retention-look-source-read-as-access': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002', 'unsafe-twin'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af), the same retainedAs change: the '
                         'template probe reads BackedBy(result,[value; storage]); the generic-interface-retention '
                         'fail twins are unchanged.')},
            'residual/export-check-skips-non-explicit-backing': {
                'refs': ['tests/corpus/run/memory-safety/generic-interface-retention-%s.buk' % name for name in (
                    'associated-item-storage-valid', 'opaque-shared-storage-valid',
                    'open-input-depth3-storage-valid', 'open-input-forward-storage-valid',
                    'open-input-nested-helper-storage-valid', 'open-input-storage-valid',
                    'receiver-only-storage-valid')],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af): the export check compares '
                         'in-package applications too; the seven generic-interface-retention valid cases run '
                         '(MIR062 with the check alone); Std explain 0 moves.')},
            'residual/trusted-stub-trap-body-plain-reading': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002', 'unsafe-twin'],
                'note': ('Closed by BORROW-CLOSEOUT-002 C2 as sound by argument (BP-R269, CO-R37 Q2; merge of '
                         'b7135d8af), no change: the body bound would re-reject the accepted sound probes '
                         'fi12-spawn s1/s2; the Spawn contract revisit stays a Std-rewrite note.')},
            'precision/opaque-holder-mutview-take-slot-SEM351': {
                'refs': [], 'close': [],
                'note': ('BORROW-CLOSEOUT-002 C2 (merge of b7135d8af): carried NEW (CO-R40): Put\'s retention '
                         'target is cut at the opaque, so the store check finds no retention at the token path; '
                         'naming a target through an opaque representation is a contract-shape change (phase 2). '
                         'Fail closed (located SEM351; never accepted on main).')}},
        'add': {
            'soundness/described-exit-beside-callable-result-unbacked': {
                'refs': ['tests/corpus/run/borrow-closeout/callable-exit-beside-template-capture-valid.buk',
                         'tests/corpus/run/borrow-closeout/described-exit-beside-callable-result-valid.buk',
                         'tests/corpus/run/borrow-closeout/described-exit-beside-callable-result-generic-valid.buk',
                         'tests/corpus/run/borrow-closeout/container-element-views-generic-callers.buk',
                         'tests/corpus/fail/borrow-closeout/callable-exit-beside-template-capture-escape.buk',
                         'tests/corpus/fail/borrow-closeout/callable-exit-beside-direct-capture-escape.buk',
                         'tests/corpus/fail/borrow-closeout/described-exit-beside-callable-result-escape.buk',
                         'tests/corpus/fail/borrow-closeout/described-exit-beside-callable-result-generic-escape.buk',
                         'tests/corpus/fail/borrow-closeout/described-exit-beside-stored-callable-escape.buk',
                         'tests/borrow-matrix/closeout-b/sf-callable-mixed-exit-template-valid',
                         'tests/borrow-matrix/closeout-b/sf-callable-mixed-exit-template-escape',
                         'tests/borrow-matrix/closeout-b/sf-callable-mixed-exit-direct-valid',
                         'tests/borrow-matrix/closeout-b/sf-callable-mixed-exit-direct-escape',
                         'tests/borrow-matrix/closeout-b/sf-container-pull-callable-valid',
                         'tests/borrow-matrix/closeout-b/sf-container-pull-callable-escape',
                         'tests/borrow-matrix/closeout-b/sf-container-element-views-valid',
                         'tests/borrow-matrix/closeout-b/sf-deferred-body-valid',
                         'tests/borrow-matrix/closeout-b/sf-deferred-body-scratch-escape'],
                'row': lambda refs: c2_row(
                    'soundness/described-exit-beside-callable-result-unbacked', refs,
                    'Main soundness defect #12 (CO-R72; rev-c2-1 r1 F1 c5/c7): a described exit beside an invoked '
                    'callable\'s result was accepted unbacked on base 3cf422e1c (c5/c7 native 42, oracle -572662266; '
                    'v1/v3/do-pull-escape oracle 125, both modes).',
                    'An undescribed call result reads as the one G10B caller default at inference, recovery and '
                    'the export check; a callable naming no result source names no origin (BP-R236 part 2).',
                    'Fixed by BORROW-CLOSEOUT-002 C2 (CO-R78, merge of b7135d8af): ONE caller-default source '
                    'predicate MirRelationCatalog.callerDefaultSource read by inference, recovery and the export '
                    'check (an invoked callable is argument zero of its call); borrowsOnlyInputPlaces holds only '
                    'when every open exit part lies under a borrowed target; resultDeferred covers an imported '
                    'open application stating no result fact. Fail pins SEM329/SEM351, valid twins 42, source-free '
                    'pairs in both library modes (C2 matrix FIX1 evidence).')},
            'soundness/template-application-exit-beside-described-exit': {
                'refs': ['tests/corpus/run/borrow-closeout/mixed-exits-function-storage.buk',
                         'tests/corpus/run/borrow-closeout/mixed-exits-initializer-helper-storage.buk',
                         'tests/corpus/run/borrow-closeout/mixed-exits-initializer-local-storage.buk',
                         'tests/corpus/fail/borrow-closeout/mixed-exits-function-scratch-escape.buk',
                         'tests/corpus/fail/borrow-closeout/mixed-exits-initializer-helper-scratch-escape.buk',
                         'tests/corpus/fail/borrow-closeout/mixed-exits-initializer-local-scratch-escape.buk',
                         'tests/borrow-matrix/closeout-b/sf-mixed-exits-valid',
                         'tests/borrow-matrix/closeout-b/sf-mixed-exits-scratch-escape'],
                'row': lambda refs: c2_row(
                    'soundness/template-application-exit-beside-described-exit', refs,
                    'CO-R33 (rev-c1-1 r2 N-2): a template-application exit beside a described exit was accepted '
                    'wrong code on base (native 42, oracle -572662266, both modes).',
                    'An undescribed allocation-backed no-view call result reads as the G10B caller default beside '
                    'a described exit.',
                    'Fixed by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af): MirRelationInference.undescribedCallDefault '
                    'reads the shared caller-default predicate (corrected by CO-R78); fail pins SEM329, storage '
                    'twins 42, source-free pair in both modes; Std explain-borrow 0 moves / 20 packages.')},
            'internal-error/user-map-view-transform-MIR062': {
                'refs': ['tests/corpus/run/borrow-closeout/user-map-view-transform-dead-item.buk',
                         'tests/corpus/run/borrow-closeout/invoke-callable-view-application.buk',
                         'tests/corpus/fail/borrow-closeout/user-map-view-transform-live-item-write.buk',
                         'tests/corpus/fail/borrow-closeout/invoke-callable-view-application-write.buk',
                         'tests/borrow-matrix/closeout-b/sf-user-map-view-transform-valid',
                         'tests/borrow-matrix/closeout-b/sf-user-map-view-transform-live-write'],
                'row': lambda refs: c2_row(
                    'internal-error/user-map-view-transform-MIR062', refs,
                    'BORROW-CLOSEOUT-002 C2: a valid user Map view-transform program was MIR062 (inference failed) '
                    'on base; the source-free form was SEM358.',
                    'Every valid program of the family compiles and runs (no internal error).',
                    'Fixed by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af): MirSummaryScheduler.applicationRelations '
                    'takes the plain EL1 reading when the body bound refuses the mixed-authority pair, not the '
                    'template\'s empty relations. Valid pins 42 (source-free both modes); live-write twins SEM202.',
                    kind='internal-error', diag='MIR062')},
            'false-rejection/std-map-view-transform-SEM358': {
                'refs': ['tests/corpus/run/borrow-closeout/std-map-view-transform-dead-item.buk',
                         'tests/corpus/fail/borrow-closeout/std-map-view-transform-live-item-write.buk'],
                'row': lambda refs: c2_row(
                    'false-rejection/std-map-view-transform-SEM358', refs,
                    'BORROW-CLOSEOUT-002 C2: Std.Kernel.InvokeMapTransform over a dead view item was SEM358 on base '
                    '(a compiler cause, not Std source).',
                    'The valid Std map view-transform program is accepted.',
                    'Fixed by BORROW-CLOSEOUT-002 C2 (merge of b7135d8af), the same applicationRelations change; '
                    'dead-item pin 42, live-write twin SEM202.', kind='false-rejection')},
            'false-rejection/open-application-take-input-view-field': {
                'refs': [],
                'row': lambda refs: c2_residual_row(
                    'false-rejection/open-application-take-input-view-field', refs,
                    'BORROW-CLOSEOUT-002 C2 triage (rev-c2-1 r1 og2v/og3v): a valid open application is SEM351 '
                    '("x outlives x"); the located form was MIR062 on base.',
                    'NEW (CO-R77): the EL1 completion reads a Take x: T as a source of a Span field; admission '
                    'needs a per-part template result flow (stub BORROW-TEMPLATE-PART-FLOW-001). Fail closed.')},
            'false-rejection/slot-referent-in-list-old-borrows': {
                'refs': [],
                'row': lambda refs: c2_residual_row(
                    'false-rejection/slot-referent-in-list-old-borrows', refs,
                    'BORROW-CLOSEOUT-002 C2 triage (rev-c2-1 r1 s3v): a valid program is SEM202 ("items moved while '
                    'old borrows").',
                    'NEW (CO-R77): BP-R175 slot backing through a referent held in a List (stub '
                    'BORROW-TOKEN-REFERENT-RETENTION-001). Fail closed.')},
            'false-rejection/look-self-view-stated-retention': {
                'refs': [],
                'row': lambda refs: c2_residual_row(
                    'false-rejection/look-self-view-stated-retention', refs,
                    'BORROW-CLOSEOUT-002 C2 triage (rev-c2-1 r1 lr1/lr2): a slot body refuses a stated '
                    'backed_by(out, self) when the Look self carries a view.',
                    'NEW (CO-R77): a retention target/backing shape question, taken up by the phase-2 design note '
                    'with BP-R257e. Fail closed.')},
            'false-rejection/per-path-retention-union-not-inferred': {
                'refs': ['tests/corpus/run/borrow-closeout/retention-two-fields-view-valid.buk',
                         'tests/corpus/fail/borrow-closeout/retention-two-fields-view-source-write.buk'],
                'row': lambda refs: c2_residual_row(
                    'false-rejection/per-path-retention-union-not-inferred', refs,
                    'BORROW-CLOSEOUT-002 C2 (BP-R257e): writing values2, viewed only by h.B, is SEM202 (probe f2b); '
                    'the two-fields view pins pass.',
                    'NEW (CO-R40): inferRetentions names whole-parameter retention targets, so a per-path union '
                    'at the exit has nothing to match. Fail closed.')},
            'false-rejection/undescribed-conformance-change-source-result-SEM356': {
                'refs': [],
                'row': lambda refs: member_open_row(
                    'false-rejection/undescribed-conformance-change-source-result-SEM356', 'false-rejection',
                    'roadmap/assessments/borrow-closeout-002/members/c2-matrix.md',
                    'rev-c2-2 r2 R2-F1 (P2): an undescribed interface conformance whose result is backed by a '
                    'Change receiver/parameter is falsely rejected SEM356; valid on the review base 8c73d9d08 '
                    '(BoundaryRelations.fs:901). Introduced by the merged C2 (inference states caller-default '
                    'backing on conformance members); rejection-only, no wrong code.',
                    'C2 fixes R2-F1 on its branch; it merges again in a later wave (CO-R132).',
                    'BORROW-CLOSEOUT-002 C2 member review rev-c2-2 r2 (CO-R132)', 'BORROW-CLOSEOUT-002 C2')}}},
    # C4b (CO-R134, merge of fae683520; rev-c4b-2 r1 CLEAR, 5 P3 for a later round): members/c4b-matrix.md.
    'c4b': {
        'update': {
            'soundness/fr04-element-read-after-in-body-write': {
                'refs': [], 'close': [],
                'note': ('Re-pinned by BORROW-CLOSEOUT-002 C4b (merge of fae683520): the stored value now reaches '
                         'the contract (the element-write join, item 1), so the five carried-loan pins\' rejection '
                         'moves to the caller (SEM202, or SEM202+SEM329 for the scratch pin); kept rejected.')},
            'internal-error/replace-return-explicit-contract-MIR062': {
                'retarget': {'tests/corpus/fail/borrow-precision/r5-replace-spare-used-before.buk':
                             'tests/corpus/run/borrow-precision/r5-replace-spare-used-before.buk'},
                'refs': [], 'close': [],
                'note': ('BORROW-CLOSEOUT-002 C4b (merge of fae683520): r5-replace-spare-used-before is admitted '
                         '(42; was SEM358 at 59:5) by the Replace own-write exemption (item 2) and moves to run/; '
                         'the BP-R231 stored-before twins stay SEM358.')},
            'precision/replace-result-upper-bound-includes-replacing-value': {
                'refs': ['tests/corpus/run/borrow-precision/r5-replace-spare-used-before.buk'],
                'twins': [('tests/corpus/fail/borrow-closeout/replace-span-payload-stored-before.buk',
                           'BORROW-CLOSEOUT-002 C4b: the spare stored before the Replace stays SEM358 (BP-R231); '
                           'the no-store-before form r5 runs 42'),
                          ('tests/corpus/fail/borrow-closeout/replace-span-payload-token-write-before.buk',
                           'BORROW-CLOSEOUT-002 C4b: a token write of the spare before the Replace stays SEM358'),
                          ('tests/corpus/fail/borrow-closeout/replace-span-payload-explicit-contract.buk',
                           'BORROW-CLOSEOUT-002 C4b: the explicit-contract form stays SEM358')],
                'close': ['retriage-6b12fb819-still-reproduces', 'unsafe-twin'],
                'note': ('Partly repaired by BORROW-CLOSEOUT-002 C4b (merge of fae683520, item 2): the Replace '
                         'own-write exemption (recoverValue Replace arm and recoverCallSources prior-payload '
                         'calls, dropped on a flow cycle) admits r5 (42); BP-R231 twins kept rejected. Open '
                         '(owning-mechanism-adjudication, rev-c4b-2 P3-1): an inferred Replace-result contract '
                         'still names the spare (MirRelationInference inputs); the precision reaches stated '
                         'contracts and in-body reads only.')},
            'residual/budget-ceiling-mixed-change-look-drops-contract': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Closed by BORROW-CLOSEOUT-002 C4b (merge of fae683520, item 3): MirSummaryScheduler.ceiling '
                         'is one rule (no-return bodies and exhaustion) keeping the plain reading plus the '
                         'conservative retention as Explicit, never Unavailable (CRS1); pinned by '
                         'ContractScheduleTests "an exhausted mixed Change and Look signature keeps the plain '
                         'ceiling". No unsafe twin: no budget knob reaches a native or corpus build.')},
            'precision/fail-exit-moved-take-input-landing-order': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002', 'unsafe-twin'],
                'note': ('Closed by BORROW-CLOSEOUT-002 C4b (merge of fae683520, item 4): DerivedWrites keyed '
                         '(local, fallback) in recoverDerivedWrites/joinDerivedWrites, one derived-write join per '
                         'entry; the two pins run 42 before and after and no order-dependent reproduction was '
                         'found (each key met once).')},
            'false-rejection/template-fixed-array-T-retention-not-inferred': {
                'refs': [], 'close': [], 'owner': 'BORROW-CLOSEOUT-002 C1',
                'note': ('BORROW-CLOSEOUT-002 C4b (merge of fae683520): not C4b (role-card item 5); the row is '
                         'C1\'s REPAIR set and is re-owned to C1 here. Its pins already landed with C1 (the flipped '
                         'gates s7/s2v twins and c1-f1a/c1-f6); only the executed observation is owed.')}},
        'add': {
            'soundness/param-mutator-store-element-copied-retention': {
                'refs': ['tests/corpus/fail/borrow-closeout/c4b-param-mutator-store-param.buk',
                         'tests/corpus/fail/borrow-closeout/c4b-param-mutator-store-scratch.buk',
                         'tests/corpus/fail/borrow-closeout/c4b-param-mutator-store-generic.buk',
                         'tests/corpus/run/borrow-closeout/c4b-param-mutator-store-valid.buk',
                         'tests/corpus/run/borrow-closeout/c4b-param-mutator-store-read-first-valid.buk',
                         'tests/corpus/run/borrow-closeout/c4b-param-mutator-store-generic-valid.buk',
                         'tests/borrow-matrix/c4b/sf-mutator-store',
                         'tests/borrow-matrix/c4b/sf-mutator-store-valid'],
                'row': lambda refs: c4b_row(
                    'soundness/param-mutator-store-element-copied-retention', refs,
                    'Main soundness defect #13 (CO-R85): a parameter filled through a mutator call, then '
                    'element-copied, lost the stored value\'s retention; main accepted all three unsafe forms '
                    '(param native+oracle exit 1, scratch 221, generic CopyG[T] 1; source-free published-artifact 1).',
                    'A parameter\'s value carries every value the body stores into it on any path (token write, '
                    'Change pass, or a retaining call on the parameter itself); recovery and inference read the '
                    'same stored set.',
                    'Fixed by BORROW-CLOSEOUT-002 C4b (CO-R86, merge of fae683520): BorrowRecovery.derivedWriteSites '
                    'gains RetainedValue sites from BorrowCalls.retainingCalls (the one scanner), read by '
                    'parameterElementWrites/recoverPayloadRead; MirRelationInference.flowInsensitiveRetentionInputs '
                    'carries derived[param]. Fail pins SEM202 (SEM202+SEM329 scratch) at the caller; valid twins '
                    '42; source-free pair in both library modes (oracle builds, C4b matrix).')},
            'false-rejection/parameter-element-write-read-not-joined': {
                'refs': ['tests/corpus/run/borrow-closeout/c4b-param-element-write-then-read-valid.buk',
                         'tests/corpus/run/borrow-closeout/c4b-param-element-read-before-write-valid.buk',
                         'tests/corpus/run/borrow-closeout/c4b-param-element-loop-back-edge-valid.buk',
                         'tests/corpus/fail/borrow-closeout/c4b-param-element-closure-write.buk',
                         'tests/corpus/fail/borrow-closeout/c4b-param-element-closure-write-read-first.buk',
                         'tests/corpus/fail/borrow-closeout/c4b-param-element-loop-back-edge-write.buk',
                         'tests/corpus/fail/borrow-closeout/c4b-param-element-frame-local-stored.buk'],
                'row': lambda refs: c4b_row(
                    'false-rejection/parameter-element-write-read-not-joined', refs,
                    'BP-R252 precision (rev-residuals r7 P3-1; n6c-valid): an element read of a parameter storage '
                    'after an in-body element write was SEM351 in Copy',
                    'An element read joins what the body stored into the parameter storage on the reaching paths.',
                    'Fixed by BORROW-CLOSEOUT-002 C4b (merge of fae683520, item 1): the element-write join for '
                    'parameter storages (parameterElementWrites/recoverPayloadRead); n6c-valid runs 42 native and '
                    'oracle; closure and back-edge writes stay rejected (q6/q8 pins).', kind='false-rejection')}}},
    # C1-4 FIXED-SOUNDNESS for rev-c1-3 F2 and 0b29533cc's CO-R69 round (CO-R122, merge of f928aa9ce): members/c1-matrix.md.
    'c1-4': {
        'update': {
            'soundness/take-helper-moved-out-element-loses-element-backing': {
                'refs': sorted('tests/corpus/%s/borrow-closeout/%s' % (kind, name) for kind in ('fail', 'run')
                               for name in os.listdir('tests/corpus/%s/borrow-closeout' % kind)
                               if name.startswith('c1-r3f2-') and name.endswith('.buk')),
                'close': ['repair-owner-BORROW-CLOSEOUT-002-C1'],
                'note': ('Fixed rejection-only by BORROW-CLOSEOUT-002 C1-4 (merge of f928aa9ce, CO-R101/CO-R122): '
                         'BorrowForwarding.storesRetainedValue reads the retentions into a stored local through its moves '
                         '(BorrowRecovery.storesReachingWithEntriesThroughMoves), so a value derived from a Take pass of '
                         'the local is checked against what was retained into it before the pass. Fail pins c1-r3f2-* '
                         'SEM351 (uR13, uR13s, uS13 and the Change-helper, loop, token-Replace and change-closure fill '
                         'routes; uR13 was exit 47, uS13 oracle 261); run twins c1-r3f2-*-valid 42; source-free matrix '
                         'pins c1/r3f2-sf-u-first-take and c1/r3f2-sf-v-first-take-valid. The helper-returned cell uR13h '
                         'stays with row soundness/element-moved-out-view-escapes-into-change-input (F1).')}},
        'add': {
            'soundness/element-moved-out-view-escapes-into-change-input': {
                'refs': sorted('tests/corpus/%s/borrow-closeout/%s' % (kind, name) for kind in ('fail', 'run')
                               for name in os.listdir('tests/corpus/%s/borrow-closeout' % kind)
                               if name.startswith('c1-r2f1-') and name.endswith('.buk')),
                'row': lambda refs: c1_open_row(
                    'soundness/element-moved-out-view-escapes-into-change-input', refs,
                    'Main defect #10 (rev-c1-2 F1): a view moved out as an element of a body-local collection escaped '
                    'into a Change input (uC12/uC12n/uC12o/uC13/uC16b native and oracle 47, a view of a dead frame; uC15 '
                    'oracle 261, poison and use after free), accepted on base 3cf422e1c and af07b7157.',
                    'Partly fixed by BORROW-CLOSEOUT-002 C1 (CO-R69 round d9681db12/bf16b8bf8/316d723f1, merge of '
                    'f928aa9ce): BorrowForwarding.storesFilledElements (STORE-ESCAPE1 through the element route) rejects '
                    'the c1-r2f1-* fail pins (SEM351), the c1-r2f1-*-valid twins run 42. Open (CO-R122): the F1 cells '
                    '(fixed-array literal, repeat, index store and copy, token Replace, struct-held fixed array, '
                    'helper-returned List incl. uR13h, OwnedArray, [T;1], Option[List]); C1-4 continues.')}}},
    # C5 fix branch (CO-R120, merge of 212faaeec; rev-c5-1 r3 CLEAR): members/c5-matrix.md.
    'c5-fix': {
        'update': {
            'backlog/FR-05': {
                'refs': [], 'close': [], 'carried': True,
                'note': ('BORROW-CLOSEOUT-002 C5 (merge of 212faaeec): still open; item (b) of C5 (`backed_by(self, x)` on '
                         '`func change`), implemented in this sprint after the weekly reset (CO-R56; WIP parked on '
                         'slice/borrow-closeout-002-c5-001).')},
            'backlog/FR-06': {
                'refs': [], 'close': [], 'carried': True,
                'note': ('BORROW-CLOSEOUT-002 C5 (merge of 212faaeec): still open; item (c) of C5 (`backed_by(result|failure, '
                         'self)` on `func take`), in this sprint after the weekly reset (CO-R56).')},
            'backlog/IE-40': {
                'refs': [], 'close': [], 'carried': True,
                'note': ('BORROW-CLOSEOUT-002 C5 (merge of 212faaeec): still open; item (d) of C5 (FR1 failure facts on '
                         'callable types), in this sprint after the weekly reset (CO-R56).')}},
        'add': {
            'soundness/callable-stated-environment-retention-not-carried': {
                'refs': [C5F + 'env-retention-%s.buk' % name for name in ENV_RETENTION],
                'row': lambda refs: c5_soundness_row(
                    'soundness/callable-stated-environment-retention-not-carried', refs,
                    'CO-R41: a stated retention of a callable\'s environment was not carried at the caller (oracle exit 7 '
                    'on the integration at 395fa68b9).',
                    'A callable type\'s stated environment retention is refused until its caller-side carriage exists.',
                    'Closed fail-closed by BORROW-CLOSEOUT-002 C5 (interim of f0049194f, merge of 212faaeec): SignatureBinding '
                    'refuses the retention (SEM311 at the type), Projection.relationSignatureMismatch refuses it at import '
                    '(BKI223; no forged-bundle test yet); the four env-retention pins are SEM311. Admission is item (b) '
                    '(backlog/FR-05).')},
            'soundness/look-owner-storage-view-escape-through-call': {
                'refs': [C5F + 'look-owner-storage-view-%s.buk' % name for name in (
                    'direct', 'generic', 'struct', 'helper', 'heap-owner-call')]
                        + [C5R + 'look-owner-storage-view-same-frame.buk'],
                'row': lambda refs: c5_soundness_row(
                    'soundness/look-owner-storage-view-escape-through-call', refs,
                    'Main defect #8 (rev-c5-1 F4): a view of a borrow-capable owner passed by Look, returned by a call and '
                    'stored, escaped its owner (a02 accepted on main 8e75e18f4, native and oracle 0xC0000005).',
                    'A by-reference access to an owner\'s storage borrows that storage at every exit; only a relation lending '
                    'from a borrow leaf inside the owner does not (BorrowCalls.lendsFromBorrowLeaf).',
                    'Closed for the store exit by BORROW-CLOSEOUT-002 C5 (merge of 212faaeec): '
                    'BorrowForwarding.storesBorrowedResult storage arm; five fail pins SEM351, the same-frame run twin 42 '
                    'native and oracle. The return exit is defect #14 (row soundness/borrow-capable-owner-storage-view-'
                    'escapes-through-return, FIX-1); both share lendsFromBorrowLeaf (one definition on the integration, '
                    'CO-R102).')},
            'soundness/closure-capture-store-not-applied-at-invocation': {
                'refs': [C5F + 'closure-token-store-%s.buk' % name for name in CLOSURE_TOKEN_FAIL]
                        + [C5R + 'closure-token-store-%s.buk' % name for name in (
                            'span-capture', 'held-token-aggregate-outliving', 'copied-span', 'copied-owner-read-only')],
                'row': lambda refs: c5_soundness_row(
                    'soundness/closure-capture-store-not-applied-at-invocation', refs,
                    'Main defect #11 (CO-R70, CO-R92): a closure invoked or handed to a call stored through its captured '
                    'tokens without the store applying at the caller (q01, q10, q13 native and oracle 3, expected 42, on '
                    'main and 7f9e7123f).',
                    'A closure invoked, or handed to a call that may invoke it, stores through its captured tokens (and the '
                    'tokens a captured aggregate holds) at the caller; the token\'s referent keeps each by-reference '
                    'capture\'s storage under the capture\'s authority.',
                    'Closed by BORROW-CLOSEOUT-002 C5 (step 3 + CO-R92, merge of 212faaeec): BorrowIssue.writeTokenRetentions '
                    '(heldInput, storageModes/InputStorage), BorrowForwarding.unretained (creatorStorage; decision CENV2 '
                    'admits a copied borrow leaf). Fail pins SEM351; run twins 42 native and oracle.')},
            'false-rejection/c5-element-getter-contract-limit-CENV2': {
                'refs': [C5F + 'result-element-getter-limit.buk'],
                'row': lambda refs: c5_residual_row(
                    'false-rejection/c5-element-getter-contract-limit-CENV2', refs,
                    'rev-c5-1 r2 F3 r03 (decision CENV2, gate-4 exception): `FirstOf(x)` returning `x[0]` has the contract '
                    'of `View2(x)` (contracts carry no element path), so it is SEM351 on the integration (main runs 42).',
                    'NEW: an element path in relation contracts (relation encoding); the soundness reproduction View2(arr) '
                    'keeps the limit fail closed. r01/r02 field getters run 42 (C5 matrix F3).')},
            'false-rejection/c5-closure-token-store-over-rejections': {
                'refs': [C5F + 'closure-token-store-aggregate-own-part.buk',
                         C5F + 'closure-token-store-aggregate-own-part-main-block.buk'],
                'row': lambda refs: c5_residual_row(
                    'false-rejection/c5-closure-token-store-over-rejections', refs,
                    'CO-R92 carried over-rejections (fail closed, no wrong code): q15 (a span parameter stored through a '
                    'captured token in a helper: SEM351 here and on base 8e75e18f4), q28, and v04 (a closure storing a view '
                    'of its captured aggregate\'s own array part through the token that aggregate holds: SEM351). The fail '
                    'pins are the unsound forms s01/s03.',
                    'NEW: the body would have to tell a view of a capture stored into that same capture\'s token apart from '
                    'the unsound s01/s03 forms (C5 matrix, CO-R92).')}}},
    # FIX-1 FIXED-SOUNDNESS for main defect #14 (CO-R92, CO-R117, merge of d3de10ae8): members/fix-1-matrix.md.
    'fix1-r3': {
        'add': {
            'soundness/borrow-capable-owner-storage-view-escapes-through-return': {
                'refs': ['tests/corpus/fail/borrow-closeout-fix1/return-owner-%s.buk' % name for name in (
                    'storage-view-direct', 'storage-view-fail-payload', 'storage-view-generic', 'storage-view-list-owner',
                    'storage-view-struct-owner', 'storage-view-take-parameter', 'storage-view-through-call',
                    'element-through-call-limit')]
                        + ['tests/corpus/run/borrow-closeout-fix1/return-parameter-%s-valid.buk' % name for name in (
                            'list-view-through-call', 'owner-view-direct', 'owner-view-through-call')],
                'row': lambda refs: soundness_row(
                    'soundness/borrow-capable-owner-storage-view-escapes-through-return', refs,
                    'roadmap/assessments/borrow-closeout-002/members/fix-1-matrix.md',
                    'Main soundness defect #14 (rev-c5-1 r2 F2/F4, CO-R92): the return and failure exits treated a '
                    'borrow-capable owner as a view, so a returned view of its own storage escaped (`return '
                    'arr.AsSpan()` of a frame-local `[Span[i32]; 2]`, a struct holding one, a List; View2/ViewL routes): '
                    'accepted on main, native exit 0xC0000005; r22 diverged Production vs shadow-assert.',
                    'A view of an owner\'s own storage returned or failed out of a function is backed by that owner; a '
                    'frame-local owner, a Take parameter or a temporary cannot back the result.',
                    'Fixed rejection-only by BORROW-CLOSEOUT-002 FIX-1 (merge of d3de10ae8): BorrowExports.scanLocalBacking '
                    '(ownerStorageBacking) with the shared predicate BorrowCalls.lendsFromBorrowLeaf (one definition when '
                    'C5 merges, CO-R102). The eight return-owner-* fail pins are SEM351 (r11, r17, r18, r19, r22 of the '
                    'rev-c5-1 r-set, the CENV2 limit and the Take-parameter case formerly MIR062); the three '
                    'return-parameter-*-valid twins run 42. No Production vs shadow-assert difference over the r-set '
                    '(fix-1-evidence/r3-c5-rset-native.txt).',
                    'BORROW-CLOSEOUT-002 FIX-1 (CO-R92, CO-R117, merge of d3de10ae8)', owner='BORROW-CLOSEOUT-002 FIX-1')},
            'internal-error/element-copied-out-of-local-array-return-MIR062': {
                'refs': [],
                'row': lambda refs: member_open_row(
                    'internal-error/element-copied-out-of-local-array-return-MIR062', 'internal-error',
                    'roadmap/assessments/borrow-closeout-002/members/fix-1-matrix.md',
                    'Found by FIX-1 (CO-R92): a span element copied out of a frame-local array and returned (`let arr = '
                    '[s; 2]; return arr[0];`) reports MIR062 "relation contract ... was not produced" on main and on the '
                    'integration, both modes: an over-rejection with an internal-style diagnostic (probe '
                    '.buk/c5rev/own/v4b-element-copied-out-minimal.buk of the FIX-1 worktree; C11 commits a pin).',
                    'The copied-out element carries the array\'s element backing and the function\'s relation contract is '
                    'produced for it (or a located user diagnostic names the escape).',
                    'BORROW-CLOSEOUT-002 FIX-1 (CO-R117)', 'BORROW-CLOSEOUT-002 C11')}}},
    # C78 FIXED-SOUNDNESS for main defect #9 (CO-R99, CO-R111, merge of 062eb653c): members/c78-matrix.md row S1.
    'c78': {
        'add': {
            'soundness/nested-token-store-lands-at-outer-referent': {
                'refs': ['tests/corpus/fail/memory-safety/nested-token-store-%s.buk' % name for name in (
                    'set', 'replace', 'helper', 'direct-box', 'generic', 'two-level', 'let-copy-set', 'let-copy-helper',
                    'body-plain', 'frame-view')],
                'row': lambda refs: soundness_row(
                    'soundness/nested-token-store-lands-at-outer-referent', refs,
                    'roadmap/assessments/borrow-closeout-002/members/c78-matrix.md',
                    'Main soundness defect #9 (C78 S1): accepted wrong code on base 3cf422e1c and main: a store through '
                    '`mv.B` (a write token held in the referent of a local token) landed only at `mv`\'s referent, so '
                    'the stored loan outlived its source (oracle build exit 0xDDDDDDDE; frame-view form native exit 7).',
                    'A store through a write token reached by a path lands at that token\'s referent, following every '
                    'token step to its referent; a step whose referent the body cannot resolve rejects the store (fail '
                    'closed).',
                    'Fixed rejection-only by BORROW-CLOSEOUT-002 C78 (c4f8f3d06, merge of 062eb653c): '
                    'BorrowIssue.heldTokenPlace (the view-step hook of BorrowPlaces.placeWith), viewedStepsOf '
                    'referentSteps and nestedLanding. The ten fail pins are SEM329 (nine) and SEM202 (frame-view), each '
                    'accepted on 83af5feab and main 3cf422e1c. The valid twins are staged (CO-R99) and land as run pins '
                    'after the CodegenReady divergence fix (row internal-error/nested-token-store-codegenready-'
                    'divergence); an unresolved landing still reports MIR061 (C78 follow-up, CO-R111).',
                    'BORROW-CLOSEOUT-002 C78 (CO-R99, CO-R111, merge of 062eb653c)', owner='BORROW-CLOSEOUT-002 C78')},
            'internal-error/nested-token-store-codegenready-divergence': {
                'refs': [],
                'row': lambda refs: member_open_row(
                    'internal-error/nested-token-store-codegenready-divergence', 'internal-error',
                    'roadmap/assessments/borrow-closeout-002/members/c78-matrix.md',
                    'Pre-existing on main (C78, CO-R99): a valid store through a token held in a local token\'s '
                    'referent (`mv.B.Set(..)`) is accepted at SemanticGeneric and rejected at CodegenReady (SEM202 at '
                    'the span\'s GetMutChecked), a VC1 later-only rejection: CompilerInvariantFailure under '
                    'shadow-assert; Production runs 42 native + oracle.',
                    'Both verification stages give one verdict for a store through a held write token. C78\'s next item '
                    '(never carried, CO-R99); the staged valid twins land as run pins with it.',
                    'BORROW-CLOSEOUT-002 C78 (CO-R99)', 'BORROW-CLOSEOUT-002 C78')}}},
    # C9 (diagnostics only, CO-R107, merge of 8e12c54bb): every row's pins and moves are in members/c9-matrix.md.
    'c9': {
        'update': {
            'backlog/DQ-14': {
                'refs': ['tests/corpus/fail/diagnostics/dq14-%s.buk' % name for name in (
                    'take-then-look', 'take-then-take', 'look-then-take', 'take-then-use-after-call')]
                        + ['tests/borrow-matrix/diagnostics/take-then-look-current.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb, decision CLOSEOUT-C9-ARGRETIRE1, the '
                         'one allowed code move): a binding taken by an earlier argument of the same call is SEM125 '
                         '(the call\'s conflicting authority, related span at the taking argument) in every argument '
                         'order; a use after the call stays SEM117 (BodyState.retiredUse). Attributed same-call moves '
                         'SEM117 -> SEM125: corpus fail/borrow-diagnostics/take-then-look-current, '
                         'fail/borrow-diagnostics/rr30b-current-control, fail/borrow-fix-g6c/match-binding-taken-again; '
                         'matrix diagnostics/take-then-look-current, diagnostics/rr30b-current-control, '
                         'g6c/match-binding-taken-again (verdicts unchanged; C9 matrix DQ-14).')},
            'diagnostic/bp-r232-reborrow-escape-wording': {
                'refs': ['tests/corpus/fail/borrow-core/bp-r232-var-holder-box-get-is.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): SEM351 names the lost backing '
                         '(BorrowEscapeDestination.BackingNotKept), pinned by BorrowDiagnosticTests "a reborrow that loses '
                         'its backing names the backing, not an escape".')},
            'diagnostic/sem351-heap-local-names-allocator-as-source': {
                'refs': ['tests/corpus/fail/borrow-core/bp-r271-closure-heap-span-escape.buk',
                         'tests/corpus/fail/memory-safety/carried-loan-look-list-element-stored-callee-local.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): an allocator is no escape source '
                         '(MirSourceDiagnostics.ruleDiagnosticsWith), pinned by BorrowDiagnosticTests "a heap-owned '
                         'local\'s escape does not name its allocator as the source".')},
            'diagnostic/j-renderer-pins-removed': {
                'refs': ['tests/corpus/fail/diagnostics/j1-stated-exclusive-pair-conflict.buk',
                         'tests/corpus/fail/borrow-joins/callable-owned-for-borrowing-reading.buk',
                         'tests/corpus/fail/diagnostics/j6-internal-producer-named.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): the J-1/J-5/J-6 renderer texts are '
                         'pinned on live cases by the restored CorpusDiagnosticTextTests.')},
            'diagnostic/bp-r144-per-arm-forged-input-pins': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): each unlocated suspension arm of '
                         'BorrowSolve.solveBoundaryLoans is pinned with a forged demand by BorrowRelationTests "an '
                         'unlocated suspension demand is reported by its own arm".')},
            'diagnostic/g4b2b3-fail-change-param-aggregate-unlocated': {
                'refs': ['tests/corpus/fail/memory-safety/g4b2b3-fail-change-param-aggregate.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): a non-block match arm value is its '
                         'own source point (MirLowering); SEM202 moves to 14:122 (`W(e.Span)`). Attributed position moves '
                         'of the same repair: shared-downgrade-match-binding-write, g10-stable-owner-union-payload-take, '
                         'g4b-y6-option-match-take-drop-read (verdicts unchanged; C9 matrix).')},
            'diagnostic/defer-reset-primary-span': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): a scope end that runs a defer is a '
                         'source point at that defer (MirLowering deferOrigins); ExplainBorrowGoldenTests defer.json/.txt '
                         're-captured by C9 for this row only.')},
            'diagnostic/thread-scope-spawn-loan-origin-unnamed': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): the reservation names the start '
                         'call (MirSourceDiagnostics.conflictDiagnosticsWith), pinned by ThreadScope(Capture)NativeTests, '
                         'ThreadBoundaryTests and WitnessDiagnosticTests.')},
            'diagnostic/bp-r255-replace-span-payload-escape-wording': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): a loan left on a non-parameter '
                         'view is BorrowEscapeDestination.ReturnFromUntracedView with its own text, pinned by '
                         'CorpusDiagnosticTextTests.')},
            'diagnostic/sf-default-body-application-unlocated': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): BorrowDiagnostics.invokingSite '
                         'locates a source-free default body application at the consumer call, pinned by '
                         'CapsuleDispatchTests "a source-free default body application that breaks its stated relation '
                         'is located at the consumer call".')},
            'diagnostic/d3-6-prj032-attribution-shape-2': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb): an ungranted package keeps a '
                         'genuine binding error beside the grant command (CompilationDriver.bound counterfactual rebind), '
                         'pinned by CompilerCliTests; attributed pin move: "trusted declarations require authority while '
                         'builtin protocol spellings do not" is PRJ032 + SEM230.')},
            'diagnostic/bp-r211-retention-token-and-call-unnamed': {
                'refs': [], 'close': [],
                'note': ('BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb; CO-R107/R108): open, not carried: C9-2 implements it as follow-up commits on its branch, merged in a later wave (the scratch loan reaches the return through the derived-write join, BorrowRecovery.recoverDerivedWrites).')},
            'diagnostic/io-1-inline-call-origins': {
                'refs': [], 'close': [],
                'note': ('BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb; CO-R107/R108): open, not carried: C9-2 implements the design designs/c9-io1-operand-origins.md (GO, CO-R82) as follow-up commits on its branch, merged in a later wave (CO-R97).')},
            'residual/explain-e13-pricing': {
                'refs': [], 'close': [],
                'note': ("BORROW-CLOSEOUT-002 C9 (merge of 8e12c54bb; CO-R107/R108): open, owner CO-INT at the freeze: measured once in the freeze quiet window with C9's committed command members/c9-e13.ps1 -Rounds 7 -Out <json> (CO-R61); C9's indicative pass is in members/c9-matrix.md.")}}},
    # C9-4 (diagnostics only, CO-R161, merge of 02ac335fa; no member review, final surface 2): members/c9-matrix.md
    # rows bp-r211, io-1 and the C1 wording row (the last has no census row).
    'c9-4': {
        'update': {
            'diagnostic/bp-r211-retention-token-and-call-unnamed': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'],
                'note': ('Implemented by BORROW-CLOSEOUT-002 C9-4 (merge of 02ac335fa, CO-R107/CO-R108 REPAIR): a '
                         'diagnostics-only side table (DerivedWriteJoins.OriginSites, BorrowCollectedLoans.'
                         'ScratchRetentionSites) names the write token and the call that retain a scratch value; no step, '
                         'work charge or origin reads it. Pins: BorrowDiagnosticTests "a scratch escape retained through a '
                         'write token names the token and the call" and the readers pin MirVerifierTests "scratch '
                         'retention sites are read only to name the escape".')},
            'diagnostic/io-1-inline-call-origins': {
                'refs': ['tests/corpus/fail/diagnostics/io1-nested-call-origins.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002'],
                'add_gaps': ['repair-owner-BORROW-CLOSEOUT-002-C9'],
                'note': ('Implemented for calls by BORROW-CLOSEOUT-002 C9-4 (merge of 02ac335fa, design '
                         'designs/c9-io1-operand-origins.md, CO-R82/CO-R108): MirOperandOrigins locates a conflict at the '
                         'deepest inline call holding every load of the place; codes, counts and verdicts unchanged (38 '
                         'corpus headers re-pinned position-only by members/c9-io1-repin.py, 9 explain goldens '
                         're-captured location-only). Pins: BorrowDiagnosticTests "inline calls locate the borrow and the '
                         'later use at the calls", MirVerifierTests "operand origins change no verdict input, declaration '
                         'digest or backend input", MirWorkTests "operand origins leave the lowering work trace and '
                         'declaration digest exact". Open REPAIR (same mechanism, owner C9): panic-free index operations '
                         '(BA13) and rule-violation points (SEM351/SEM358) as operand nodes.')}}},
    # C6 P3 round (rev-c6-3 r1 R1-1..R1-5, merge of 34ba561d0; rev-c6-4 r2 CLEAR): members/c6-matrix.md residual record
    # residual/element-read-view-provenance (R1-5, carried NEW, stub ELEMENT-READ-VIEW-PROVENANCE-001).
    'c6-p3': {
        'add': {
            'residual/element-read-view-provenance': {
                'refs': ['tests/corpus/fail/fallible-take-routes/take-retention-element-read.buk'],
                'row': lambda refs: (lambda row: dict(row, mechanism=dict(
                    row['mechanism'], trigger='BORROW-CLOSEOUT-002 C6 P3 round (merge of 34ba561d0, rev-c6-3 r1 R1-5, '
                                              'CO-R159), carried NEW')))(residual_row(
                    'residual/element-read-view-provenance', refs,
                    'rev-c6-3 r1 R1-5: a retaining call beside a write token read out of a parameter span (or fixed array '
                    'or list) of views, `let w = match vs.AsSpan().GetChecked(0) {...}; Keep(w, take l);`, is SEM174 even '
                    'when every caller fills `vs` with views of its own parameter storage (fail-closed false rejection, '
                    'no accepted wrong code).',
                    'NEW (not a REPAIR): CO-R125 provenance is read by the argument\'s referent root, and write authority '
                    'carried by a token element reaches that token\'s own referent, not the receiver\'s storage; admitting '
                    'the shape needs a stored-value provenance fact for places in all three readers, summary-projected for '
                    'imported bodies (stub roadmap/slices/ELEMENT-READ-VIEW-PROVENANCE-001.md). Admitted spelling meanwhile: '
                    'derive the view from the parameter directly. Std-rewrite impact: pass the view (or the span) instead '
                    'of a table of tokens.'))}}},
    # The observations the pin-only stale predicate of 8c73d9d08 moved to history wrongly (base: its parent).
    'restore-observations': {'restore': '395fa68b9'},
    'c11-hir023': {
        'update': {
            'internal-error/closure-env-associated-constraint-HIR023': {
                'refs': [C11 % ('fail', 'closure-env-associated-lend-store'),
                         C11 % ('run', 'closure-env-associated-item-capture'),
                         C11 % ('run', 'closure-env-constraint-chain')],
                'close': ['repair-owner-CLOSURE-ENV-CONSTRAINTS-001'],
                'note': ('Repaired by BORROW-CLOSEOUT-002 C11 (merge of 4f5e3af08): '
                         'DeclarationCompletion.allocateClosureEnvironment closes the closure environment template '
                         'under the enclosing constraints and carries them substituted, so the environment\'s '
                         'associated projection (I.Item) has its proving constraint. The probe is the located SEM351 '
                         'at the store (Production and shadow-assert); the two run twins run 42 natively and in an '
                         'oracle build (C11 matrix, members/c11-matrix.md).')}}},
    'c1-f1': {
        'add': {
            'soundness/owned-array-initializer-element-backing': {
                'refs': [C1F % 'c1-owned-array-initializer-temp-element-escape',
                         C1F % 'c1-f1-owned-array-initializer-temp-move',
                         C1R % 'c1-owned-array-initializer-storage-element-valid',
                         C1R % 'c1-f1-owned-array-initializer-storage-move-valid'],
                'row': lambda refs: soundness_row(
                    'soundness/owned-array-initializer-element-backing', refs,
                    'roadmap/assessments/borrow-closeout-002/members/c1-matrix.md',
                    'BORROW-CLOSEOUT-002 C1 (CO-R12): accepted wrong code on main 3cf422e1c. An OwnedArray created in '
                    'storage whose initializer allocates its elements in a scratch region (temp): an element '
                    'Replace-moved out of the array, or the array moved out, and read after the region ran native 42 '
                    'and in the oracle build -572662266 (0xDDDDDDDD + 41: the moved-out temp Box payload read after '
                    'the scratch release; no VIOLATION line). Probe '
                    'roadmap/assessments/borrow-closeout-002/members/c1-probes/u-oa-storage-init-temp.buk.',
                    'An initialized collection is backed by its storage destination and by its initializer callable, '
                    'whose results are its elements, so a value moved out of it carries the backing of the initializer.',
                    'BorrowCalls.ownerBackingCall states an initialized collection backed by its StorageDestination and '
                    'its initializer callable (the elements are the results of the initializer); BorrowRecovery.resultCall '
                    'reads an initialized creation, which has no call reading, through that contract '
                    '(BorrowCalls.terminatorOwnerBacking). Rejection-only: the pins are SEM329 located at 10:5 '
                    '(native and oracle builds); the storage twins run 42 natively and in oracle builds (C1 matrix).',
                    'BORROW-CLOSEOUT-002 C1 F1 (CO-R12, merge of ae5bf5fe5)')}}},
    'c11-wrong-code': {
        'add': {
            'wrong-code/concrete-list-intoiter-next-return-reclaim': {
                'refs': [C11 % ('run', 'list-intoiter-next-return-concrete'),
                         C11 % ('run', 'list-intoiter-next-return-generic'),
                         C11 % ('run', 'list-intoiter-next-return-some-wrap'),
                         C11 % ('run', 'list-intoiter-next-return-struct-literal'),
                         C11 % ('run', 'list-intoiter-next-return-tuple'),
                         C11 % ('run', 'list-intoiter-next-twice-return'),
                         C11 % ('fail', 'list-intoiter-return-span-of-local'),
                         'tests/borrow-matrix/closeout-c11/sf-first-g-valid'],
                'row': lambda refs: soundness_row(
                    'wrong-code/concrete-list-intoiter-next-return-reclaim', refs,
                    'roadmap/assessments/borrow-closeout-002/members/c11-matrix.md',
                    'BORROW-CLOSEOUT-002 C1 (CO-R18, wrong code on main 3cf422e1c): a VALID program crashed: '
                    '`var it = l.IntoIter(); return it.Next();` over a List[Box[i32]] in storage exited 0xC0000374 '
                    '(heap corruption) natively and 0xC0000005 in the oracle build; the exit reclaimed the iterator '
                    'before the return value read it (a use after free, then a double free of the returned Box). '
                    'Probe F:/Buk-worktrees/borrow-closeout-002-c1-001/.buk/c1/m6/v-concrete-first-option.buk.',
                    'An exit terminator never reads storage its own reclaims freed.',
                    'MirTransforms.addReclaims (after the borrow solve, so no verdict moves): an exit whose returned or '
                    'failed value reads in place a local the exit reclaims evaluates the value into a fresh local '
                    'before the reclaims. The concrete, generic, next-twice, `.Some(it.Next())`, struct-literal and '
                    'tuple returns exited 0xC0000374 before (C11 experiment build) and run 42 in Production, '
                    'shadow-assert and oracle builds after; the twin (a view of the owned iterator returned) stays '
                    'SEM351; the source-free FirstG pair is ok in both library modes (C11 matrix).',
                    'BORROW-CLOSEOUT-002 C11 (CO-R18, merge of 83c91d018)',
                    owner='BORROW-CLOSEOUT-002 C11')}}},
    'c1-wave3': {
        'add': {
            'soundness/element-move-out-drops-allocation-backing': {
                'refs': [C1F % name for name in ['c1-f1-owned-array-initializer-temp-iter', 'c1-f2-list-add-iter-next-temp', 'c1-f2-generic-make-iter-next-temp', 'c1-f2-owned-array-from-list-iter-next-temp', 'c1-f2-list-for-take-temp', 'c1-f2-owned-array-for-take-temp', 'c1-f2-small-list-for-take-temp', 'c1-f2-small-list-iter-next-temp', 'c1-f2-list-struct-element-field-temp', 'c1-f1b-drain-helper-slot-temp', 'c1-f1b-small-list-drain-slot-temp', 'c1-f1c-owned-array-init-helper-generic-callee-struct-temp', 'c1-f1c-owned-array-init-helper-generic-temp', 'c1-f1c-owned-array-init-helper-template-callee-temp']] + [C1R % name for name in ['c1-f1-owned-array-initializer-storage-iter-valid', 'c1-f2-list-add-iter-next-storage-valid', 'c1-f2-generic-make-iter-next-storage-valid', 'c1-f2-owned-array-from-list-iter-next-storage-valid', 'c1-f2-list-for-take-storage-valid', 'c1-f2-owned-array-for-take-storage-valid', 'c1-f2-small-list-for-take-storage-valid', 'c1-f2-small-list-iter-next-storage-valid', 'c1-f2-list-struct-element-field-storage-valid', 'c1-f2-plain-i32-list-temp-iterated-out-valid', 'c1-f2-list-storage-box-iterated-after-region-valid', 'c1-f1b-drain-helper-slot-storage-valid', 'c1-f1b-drain-plain-i32-valid', 'c1-f1b-small-list-drain-slot-storage-valid', 'c1-f1c-owned-array-init-helper-generic-callee-struct-storage-valid', 'c1-f1c-owned-array-init-helper-generic-storage-valid', 'c1-f1c-owned-array-init-helper-template-callee-storage-valid']]
                        + ['tests/borrow-matrix/c1/sf-oainit-g', 'tests/borrow-matrix/c1/sf-oainit-g-valid'],
                'row': lambda refs: soundness_row(
                    'soundness/element-move-out-drops-allocation-backing', refs,
                    'roadmap/assessments/borrow-closeout-002/members/c1-matrix.md',
                    'BORROW-CLOSEOUT-002 C1 (CO-R12, CO-R16 F2): accepted wrong code on main 3cf422e1c. An element '
                    'moved out of a List, OwnedArray or SmallList (IntoIter/Next, consuming for, the SmallList step, a '
                    'field moved out of a struct element, a SmallList.Drain callback payload, an OwnedArray '
                    "initializer callback's undescribed result) dropped the container's element backing: a temp-"
                    'backed element read after the scratch region ran native 42 and in the oracle build 0xDDDDDDDD+41 '
                    '(no VIOLATION line).',
                    "An element moved out of a container keeps the container's element backing.",
                    'BorrowRecovery.recoverAggregate reads MirListIntoIter/MirSmallListIntoIter as their collection and a '
                    'step (MirListNext, MirSmallListRemove) as an element of the iterator, in both recoveries (F2); '
                    'element flow is stated once (MirOperation.elements) and fixed-array consuming iteration keeps the '
                    "element backing (F-3, F-1a); a SmallList.Drain callback's Take payload is an element of the "
                    "receiver (F-1b); an initializer callback's undescribed result keeps its captures' backing at the "
                    'boundary (F-1c, F-5). Rejection-only: the pins are SEM329 at the scratch statement (native and '
                    'oracle builds); the storage twins and PLAIN-RETENTION1 twins run 42 natively and in oracle builds '
                    '(C1 matrix).',
                    'BORROW-CLOSEOUT-002 C1 F2, F-3/F-1a, F-1b, F-1c/F-5 (merge of c7ca06273)')},
            'internal-error/smalllist-intoiter-direct-return-MIR062': {
                'refs': ['tests/corpus/run/borrow-closeout-gates/gates-c1-i01-small-list-intoiter-direct-return-valid.buk',
                         C1R % 'c1-mir062-small-list-intoiter-next-let-return-valid',
                         C1R % 'c1-mir062-small-list-remove-return-valid',
                         C1R % 'c1-mir062-fixed-array-for-take-return-valid'],
                'row': lambda refs: mir062_row(refs)}}},
    'c11-wave4': {
        'update': {
            'internal-error/binder-parallel-replay-duplicate-type': {
                'refs': [C11 % ('run', 'binder-parallel-replay-span-open-item'),
                         C11 % ('run', 'binder-parallel-nested-shape-adoption')],
                'close': ['repair-owner-BINDER-PARALLEL-REPLAY-001'],
                'note': ('Repaired by BORROW-CLOSEOUT-002 C11 (merge of dfdc08292, commit 173b0f65a): '
                         'LayerScope.append/Within (LayerTable.fs) give a Within consequence to the entry it is a '
                         'consequence of, even while an enclosing entry is being created. The probe runs 42 at every '
                         'job count; BinderNodeTests scenario nestedadopt (C11 matrix, members/c11-matrix.md).')},
            'internal-error/opaque-mutview-take-store-MIR056': {
                'refs': [C11 % ('run', 'opaque-mutview-%s-valid' % name)
                         for name in ('f2-opaque-direct', 'f5-generic-opaque-direct', 'f6-inline-opaque',
                                      'f7-inline-generic-opaque')]
                        + [C11 % ('fail', 'opaque-mutview-%s' % name)
                           for name in ('f2-opaque-direct', 'f5-generic-opaque-direct', 'f6-inline-opaque',
                                        'f7-inline-generic-opaque', 'interface-scratch', 'take-store-scratch-box')],
                'close': ['repair-owner-OPAQUE-VIEW-TAKE-STORE-001', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Repaired by BORROW-CLOSEOUT-002 C11 (merge of dfdc08292, commit 784499226): '
                         'MirFacts.lendsHeldWriteToken reads a write token read in place out of an opaque holder as '
                         'lent, as out of a struct. All 11 probe paths reach a verdict: 4 valid run 42, 5 unsafe twins '
                         'located SEM329/SEM351; 2 valid probes are now a located SEM351 (a fail-closed precision '
                         'residual recorded in the C11 matrix, not an internal error).')},
            'internal-error/gi02-match-move-out-of-look-MIR032': {
                'refs': [C11 % ('fail', 'match-move-out-of-look-%s' % name)
                         for name in ('generic', 'concrete', 'block-arm', 'take-argument')]
                        + [C11 % ('fail', 'match-move-out-of-owned-used-after'),
                           C11 % ('run', 'match-look-copy-field'), C11 % ('run', 'match-look-borrowed-binding'),
                           C11 % ('run', 'match-take-scrutinee-move-out'),
                           C11 % ('run', 'match-take-scrutinee-move-out-generic')],
                'close': ['repair-owner-MATCH-BORROWED-MOVE-OUT-001', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Repaired by BORROW-CLOSEOUT-002 C11 (merge of dfdc08292, commits 49eb46653, 477a708ac): '
                         'BodyBinding borrowedJoinValue: a match moving a lent payload out of a Look scrutinee is a '
                         'located SEM207 at the join, in the binder (lentPatternLocals beside '
                         'PatternBinding.borrowBindings); the valid twins run 42 (C11 matrix).')}}},
    'c1-n1': {
        'update': {
            'soundness/element-move-out-drops-allocation-backing': {
                'refs': [C1F % name for name in (
                    'c1-n1-oa-fromlist-set-out-storage-collection-temp', 'c1-n1-oa-fromlist-set-out-temp-collection-temp',
                    'c1-n1-oa-init-set-out-storage-collection-temp', 'c1-n1-oa-init-set-out-temp-collection-temp',
                    'c1-n1-small-set-out-storage-collection-temp', 'c1-n1-small-set-out-temp-collection-temp')]
                        + [C1R % 'c1-n1-small-set-in-for-take-storage-valid', C1R % 'c1-n1-small-set-out-storage-valid'],
                'close': [],
                'note': ('Set-out routes (BORROW-CLOSEOUT-002 C1 N-1, merge of c05d42b1f): a SmallList or OwnedArray '
                         'Set returns the replaced element with its element backing; six SEM329 pins (SmallList, '
                         'OwnedArray from FromList and from an initializer, collection in storage or temp) and two '
                         'storage twins that run 42 (C1 matrix).')}}},
    'c6': {
        'update': {
            'false-rejection/BB2/partial-move-reclaim': {
                'retarget': {'tests/corpus/fail/recursive-storage/is-take-field-storage-sibling.buk':
                             'tests/corpus/run/recursive-storage/is-take-field-storage-sibling.buk'},
                'refs': ['tests/corpus/run/partial-move/%s.buk' % name for name in (
                    'field-take-both-spellings', 'field-take-nested', 'field-take-exits', 'field-take-failure-edge',
                    'field-take-panic-edge', 'field-take-sibling-scope-owner', 'field-take-false-edge-whole',
                    'field-take-tuple', 'field-take-var-owner', 'ba10-two-owner-fields-is-take', 'ba10-tuple-field-take',
                    'callable-field-sibling')],
                'twins': [('tests/corpus/fail/partial-move/%s.buk' % name, 'CLOSEOUT-C6-SPLIT1 boundary: ' + why)
                          for name, why in (
                              ('whole-take-after-split', 'the whole owner taken after a field left it (SEM422)'),
                              ('whole-read-after-split', 'the whole owner read after a field left it (SEM422)'),
                              ('whole-return-after-split', 'the whole owner returned after a split (SEM422)'),
                              ('whole-change-after-split', 'the whole owner changed after a split (SEM422)'),
                              ('moved-field-use', 'the moved field used again (SEM422)'),
                              ('second-split', 'a second split of the same field (SEM422)'),
                              ('join-whole-use', 'a join reads the whole owner split on one path (SEM422)'),
                              ('loop-outer-owner', 'a split in a loop of an outer owner (SEM123 + SEM422)'),
                              ('defer-reads-owner', 'a defer reads the split owner (SEM155)'),
                              ('cleanup-owner', 'a split of a @cleanup owner (SEM207)'),
                              ('change-parameter-owner', 'a split of a Change parameter (SEM207)'),
                              ('look-parameter-owner', 'a split of a Look parameter (SEM207)'),
                              ('use-armed-owner', 'a split of a use-armed owner (SEM124)'),
                              ('closure-captures-split-owner', 'a closure captures the split owner (SEM117)'))],
                'close': ['carried-BORROW-CLOSEOUT-002', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Admitted by BORROW-CLOSEOUT-002 C6 (merge of 94781bf5e, decision CLOSEOUT-C6-SPLIT1): a '
                         'non-Copy field may leave a plain owner by itself; the remaining fields keep their own owner '
                         'and cleanup. The former fail pin is-take-field-storage-sibling and the BA10/callable pins '
                         'moved to run cases (42 natively and in oracle builds); 14 boundary twins stay rejected '
                         '(C6 matrix item A).')},
            'false-rejection/BB1/fallible-take-sound-false-rejections': {
                'refs': ['tests/corpus/run/fallible-take-routes/%s.buk' % name for name in (
                    'hands-back-carrier', 'aggregate-use-and-parameter-store', 'named-carrier', 'bb1-u4-generic-keep')],
                'twins': [('tests/corpus/fail/fallible-take-routes/%s.buk' % name, why) for name, why in (
                    ('hands-back-carrier-twins', 'carrier stored, kept, nested or stored locally (SEM174)'),
                    ('named-carrier-twins', 'named carrier live across, one branch, var, nested try, changed, '
                                            'overwritten, loop-only, failing initializer'),
                    ('bb1-u1-receiver-change-keep', 'change receiver on a caller-local (SEM174)'),
                    ('bb1-u5-change-closure-capture-keep', 'a closure capturing the owner (SEM174)'),
                    ('bb1-u6-write-token-keep', 'a write token over a caller-local (SEM174)'))],
                'close': ['carried-BORROW-CLOSEOUT-002', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Partly admitted by BORROW-CLOSEOUT-002 C6 (merge of 94781bf5e, decision CLOSEOUT-C6-CARRIER1): '
                         '7 of 10 shapes (FailWrap, WrapThenCommit, UseCleanup, ChangeParam, ThenCommit, FailViaLocal, '
                         'StoreThenReturn) and rev-gates-3 bb1-u4 run 42 natively and in oracle builds; the pin '
                         'fail/control/fallible-take-sound-false-rejections keeps the 3 open shapes, carried NEW as rows '
                         'residual/BB1/take-consumption-summary (ChangeLocalConsume, ThunkIntoResultCallee) and '
                         'residual/BB1/closure-invoke-capture-disposition (ClosureInvoke).')},
            'false-rejection/keep3-aggregate-token-retention-sem174': {
                'refs': [], 'close': ['carried-BORROW-CLOSEOUT-002'], 'add_gaps': ['carried-phase-2'],
                'verdict': 'NEW', 'carried': True,
                'note': ('Carried NEW by BORROW-CLOSEOUT-002 C6 (CO-R30, CO-R32): a sound false rejection; admitting it '
                         'needs a new disposition kind (reclaimed with a caller-local holder at the failure edge) with '
                         'its .bki encoding, import refusal, HIR049/MIR057 mirrors and a law change. Std-rewrite impact: '
                         'dispose of the owner first or pass parameter-reached storage (C6 matrix B3).')},
            'integration-observation/BP-R61/mutable-alias-retention': {
                'refs': ['tests/corpus/fail/control/fallible-take-mutable-alias-aggregate-token.buk',
                         'tests/corpus/fail/control/fallible-take-retention-mutview.buk'],
                'close': ['owning-repair-FALLIBLE-TAKE-RECLAIM-001',
                          'sibling-probes-mutviewtake-mutviewstruct-spanalias-unpinned'],
                'note': ('Closed by rejection (BORROW-CLOSEOUT-002 C6, merge of 94781bf5e): the retention gate '
                         '(retainsLocally/retainedLocally) keeps the call from being a disposition, so no false '
                         'Committed is published; both pins are SEM174 (C6 matrix B3). The Sprint-1 contract gaps stay '
                         'for the BP-R32 reviewed contract repair.')},
            'false-rejection/generic-use-policy-discharged-list-SEM164': {
                'refs': ['tests/corpus/fail/generic-policy-list/use-take-generic-list.buk',
                         'tests/corpus/fail/generic-policy-list/use-take-generic-bare-value.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002', 'retriage-6b12fb819-still-reproduces'],
                'add_gaps': ['carried-phase-2'], 'verdict': 'NEW', 'carried': True,
                'note': ('Re-verdict by BORROW-CLOSEOUT-002 C6 (merge of 94781bf5e): SEM164 is gone; the program is now '
                         'SEM165 exactly as `use` of a bare open T. Admission is NEW (instantiation-dependent cleanup '
                         'registration), carried as row residual/generic-use-open-obligation-cleanup-SEM165.')},
            'diagnostic/generic-return-take-list-without-visible-take-SEM120': {
                'refs': ['tests/corpus/fail/generic-policy-list/return-generic-list-without-take.buk',
                         'tests/corpus/fail/generic-policy-list/return-concrete-list-without-take.buk',
                         'tests/corpus/run/generic-policy-list/return-take-generic-list.buk',
                         'tests/corpus/fail/generic-policy-list/unconsumed-generic-take-list.buk'],
                'close': ['carried-BORROW-CLOSEOUT-002', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Closed by BORROW-CLOSEOUT-002 C6 (merge of 94781bf5e, decision CLOSEOUT-C6-LIST1): a generic '
                         'List returned without a visible take is SEM120 (+ SEM170) like its concrete twin; the visible '
                         'take runs 42.')},
            'false-rejection/free-function-generic-cleanup-lend-SEM095': {
                'refs': ['tests/corpus/run/generic-cleanup/free-function-cleanup-lend-field.buk'],
                'twins': [('tests/corpus/fail/generic-cleanup/free-function-cleanup-lend-%s.buk' % name, why)
                          for name, why in (('field-temp', 'the lent field kept past a temp (SEM351)'),
                                            ('nest', 'Cell[Cell[T]] needs Cell[T]: Lend (SEM095, correct rejection)'),
                                            ('nest-temp', 'nested form with a temp (SEM095)'))]
                         + [('tests/corpus/fail/generic-cleanup/free-function-cleanup-missing-bound.buk',
                             'the Lend bound missing (SEM095)')],
                'close': ['carried-BORROW-CLOSEOUT-002', 'retriage-6b12fb819-still-reproduces'],
                'note': ('Closed for the field form by BORROW-CLOSEOUT-002 C6 (merge of 94781bf5e): the field form '
                         'runs 42; the nested probe is a correct rejection (C6 matrix D).')}},
        'add': {
            'residual/BB1/take-consumption-summary': {
                'refs': ['tests/corpus/fail/control/fallible-take-sound-false-rejections.buk'],
                'row': lambda refs: residual_row(
                    'residual/BB1/take-consumption-summary', refs,
                    'BB1 shapes ChangeLocalConsume and ThunkIntoResultCallee stay SEM174 (sound false rejections).',
                    'NEW (CO-R17 Q3, C6 matrix B2): both need a callee fact the call site cannot show (Count never keeps '
                    '`l`; Run returns fresh storage, not the thunk): a per-parameter TakeConsumption summary '
                    '(Consumed/MayRetain), projected in .bki, refused when forged by HIR049/MIR057/import. No producer '
                    'computes it today. Std-rewrite impact: Std helpers taking a `change` accumulator beside a fallible '
                    'Take owner stay SEM174 until it lands.')},
            'residual/BB1/closure-invoke-capture-disposition': {
                'refs': ['tests/corpus/fail/control/fallible-take-sound-false-rejections.buk'],
                'row': lambda refs: residual_row(
                    'residual/BB1/closure-invoke-capture-disposition', refs,
                    'BB1 shape ClosureInvoke stays SEM174 (sound false rejection).',
                    'NEW (C6 matrix B1): an Invoked disposition names the callable type and the owner is captured into a '
                    'local callable environment, so the true fact is a capture-environment disposition (new kind, '
                    'encoding, HIR049/MIR057, law). Twins that stay rejected: a closure capturing the owner kept live '
                    'across a failure edge, a closure stored or returned. Std-rewrite impact: consume a fallible Take '
                    'owner through a direct consuming call, not a local closure.')},
            'residual/generic-use-open-obligation-cleanup-SEM165': {
                'refs': ['tests/corpus/fail/generic-policy-list/use-take-generic-list.buk',
                         'tests/corpus/fail/generic-policy-list/use-take-generic-bare-value.buk',
                         'tests/corpus/run/generic-policy-list/return-take-generic-list.buk'],
                'row': lambda refs: residual_row(
                    'residual/generic-use-open-obligation-cleanup-SEM165', refs,
                    '`use x = take a;` of a generic Take List[T] (T in MustDrop scope) or a bare open T is SEM165 while '
                    'the concrete twin runs 42 (successor of false-rejection/generic-use-policy-discharged-list-SEM164).',
                    'NEW (C6 matrix C1): `use` registers the type\'s exact @cleanup at the binding; an open-obligation '
                    'value has none until instantiation. Admitting it needs an instantiation-dependent cleanup '
                    'registration (a per-instance cleanup slot checked by HIR/MIR cleanup verification and projected in '
                    'capsules). Admitted meanwhile: visible transfers (return take a, a store, a Take call). Std-rewrite '
                    'impact: STD-REWRITE-OWNERS-001 designs generic resource scoping on transfer, not generic `use`.')}}},
    'wave6': {
        'update': {
            'false-rejection/template-fixed-array-T-retention-not-inferred': {
                'refs': [],
                'retarget': {
                    'tests/corpus/fail/borrow-closeout-gates/gates-template-fixed-array-t-retention-s7.buk':
                        'tests/corpus/run/borrow-closeout-gates/gates-template-fixed-array-t-retention-s7-valid.buk',
                    'tests/corpus/fail/borrow-closeout-gates/gates-template-fixed-array-t-retention-s2v.buk':
                        'tests/corpus/run/borrow-closeout-gates/gates-template-fixed-array-t-retention-s2v-valid.buk'},
                'close': [],
                'note': ('Wave 6 (CO-R91): the gate pins s7 and s2v flipped to run cases (42 native and oracle on '
                         '7b8e683bc), admitted by the C1-3 REPAIR.')}},
        'add': {
            'soundness/take-helper-moved-out-element-loses-element-backing': {
                'refs': [],
                'row': lambda refs: member_open_row(
                    'soundness/take-helper-moved-out-element-loses-element-backing', 'soundness',
                    'roadmap/assessments/borrow-closeout-002/members/c1-matrix.md',
                    'rev-c1-3 (CO-R100): accepted wrong code introduced by the merged C1 (af07b7157 and earlier) that main '
                    '3cf422e1c rejects (SEM351 in the callee): a concrete helper moving an element out of a Take '
                    'collection (`First(take vs)`) loses the element\'s backing at the caller (uR13 exit 47, uS13 oracle '
                    '261).',
                    'The caller keeps the element backing of a value a Take helper moves out of its collection. C1-4 fixes '
                    'it (rejection-only interim); the integration does not land before that merge.',
                    'BORROW-CLOSEOUT-002 C1 review rev-c1-3 (CO-R100)', 'BORROW-CLOSEOUT-002 C1')}}},
    'c6-fix2': {
        'add': {
            'soundness/partial-move-loop-restored-split-stale-routing': {
                'refs': ['tests/corpus/fail/partial-move/loop-restored-%s.buk' % name for name in (
                    'split-read', 'split-change', 'split-loop-break', 'is-split', 'split-closure')]
                        + ['tests/corpus/run/partial-move/loop-restored-split-read-after-reassign.buk'],
                'row': lambda refs: soundness_row(
                    'soundness/partial-move-loop-restored-split-stale-routing', refs,
                    'roadmap/assessments/borrow-closeout-002/members/c6-matrix.md',
                    'rev-c6-2 F1 (P1, CO-R71): on the integration after the C6-3 merge e0f500123, a split owner reassigned '
                    'inside a loop was read and changed through the old hidden local on every later iteration (p22: 302 '
                    'instead of 1102; wrong value, memory-safe); base 3cf422e1c rejected it (SEM124).',
                    'A split-routed field read or change never reads a hidden local an earlier whole reassignment of the '
                    'owner replaced, on any loop iteration.',
                    'Fixed by C6-4 (974597601, merge of abb4c2a57): BodyState SplitRoutes/SplitRestores record each '
                    'split-routed read and each whole reassignment; checkLoopSplits (both loop binders) rejects a routed '
                    'read of an owner split before the loop and reassigned in it (SEM123). Pins p22, p22b, p22c, p22d, '
                    'p08b are SEM123 (302/902 before); the valid twin runs 42 (C6 matrix F1-loop).',
                    'BORROW-CLOSEOUT-002 C6 review rev-c6-2 (CO-R71, merge of abb4c2a57)', owner='BORROW-CLOSEOUT-002 C6')},
            'visibility/cross-package-nonexported-field-read': {
                'refs': [],
                'row': lambda refs: c6_visibility_row()}}},
    'fix1': {
        'update': {
            'soundness/view-struct-field-store-call-result-loan': {
                'refs': fix1_cases('fail', ('view-field-store', 'view-change-')) + fix1_cases('run', ('view-field-store', 'view-change-'))
                        + ['tests/borrow-matrix/places/sf-view-field-store-helper-write',
                           'tests/borrow-matrix/places/sf-view-field-store-helper-valid'],
                'close': ['repair-owner-FIX-1'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 FIX-1 (merge of 26c6cca46; rev-gates-1 F1, CO-R23): REPAIR of the '
                         'Initializers fact, so a field store into a local view-struct holder keeps the call result\'s '
                         'loan; 12 fail pins SEM202 at the write (base: native exit 7, oracle 221 for the two reallocating '
                         'cases), valid neighbours 42 native and oracle, library pair both modes (FIX-1 matrix). Precision '
                         'limits recorded, no wrong code: k3v/k4w (a constant-index refresh does not clear the array '
                         'literal\'s per-element loan, SEM202; k4w identical on base), w9/w9v (a deferred store of a Look '
                         'capture\'s view into a Change capture is SEM351, identical on base).')},
            'live-matrix-mark/tests/borrow-matrix/box-take/assign-field-valid.buk': {
                'refs': [], 'twins': [(FIX1F % 'view-field-store-box-helper-copy', FIX1_TWIN),
                                      (FIX1F % 'view-field-store-box-list-realloc', FIX1_TWIN)],
                'close': ['repair-owner-FIX-1'], 'carried': True, 'note': FIX1_BATCH},
            'precision/roadmap/assessments/borrow-re-review-2026-09-probes/rr19b-view-field-store-fresh.buk': {
                'refs': [], 'twins': [(FIX1F % 'view-field-store-look-helper', FIX1_TWIN)],
                'close': ['repair-owner-FIX-1'], 'carried': True, 'note': FIX1_BATCH},
            'precision/tests/corpus/fail/borrow-precision/box-take-assign-field-valid.buk': {
                'refs': [], 'twins': [(FIX1F % 'view-field-store-box-helper-copy', FIX1_TWIN),
                                      (FIX1F % 'view-field-store-box-list-realloc', FIX1_TWIN)],
                'close': ['repair-owner-FIX-1'], 'carried': True, 'note': FIX1_BATCH},
            'precision/tests/corpus/fail/borrow-precision/carrier-change-rearranges-field.buk': {
                'refs': [], 'twins': [(FIX1F % 'view-field-store-carrier-helper', FIX1_TWIN)],
                'close': ['repair-owner-FIX-1'], 'carried': True, 'note': FIX1_BATCH}},
        'add': {
            'soundness/change-call-field-rearrangement-carrier': {
                'refs': fix1_cases('fail', ('change-field-rearrange',)) + fix1_cases('run', ('change-field-rearrange',))
                        + ['tests/borrow-matrix/places/sf-change-field-rearrange-write',
                           'tests/borrow-matrix/places/sf-change-field-rearrange-valid'],
                'row': lambda refs: soundness_row(
                    'soundness/change-call-field-rearrangement-carrier', refs,
                    'roadmap/assessments/borrow-closeout-002/members/fix-1-matrix.md',
                    'BORROW-CLOSEOUT-002 FIX-1 (CO-R27, w3 class; recheck rev-fix-1 r1): accepted wrong code on main '
                    '3cf422e1c: a Change call moves one part\'s view into another part of a local and the later read of '
                    'that part lost the loan (24 of 31 routes accepted on base, native exit 7); closure-literal bodies '
                    'making Change calls, change-self calls, token passes, opaque store-backs or deferred Changes on '
                    'their captures (t08, t08b, t08d, q08, q09, t08e, q01, q13, t03, t16) likewise.',
                    'A Change call (direct, through a method, a token, a closure literal body or a deferred Change) '
                    'that may rearrange a local\'s parts keeps every part\'s loans on the parts it may reach.',
                    'Caller-side WC-15 widening with the copied-descriptor re-run in BorrowForwarding; the closure '
                    'exemption narrowed by bodyChangesCaptures (any opaque root, deferred Changes via '
                    'BorrowAffine.deferredChangedRoots) and callbackReplaces. 47 fail pins SEM202, 36 valid neighbours '
                    '42 native and oracle, library pair both modes (FIX-1 matrix).',
                    'BORROW-CLOSEOUT-002 FIX-1 (CO-R27, merge of 26c6cca46)', owner='BORROW-CLOSEOUT-002 FIX-1')},
            'internal-error/change-call-const-index-field-store-MIR061': {
                'refs': fix1_cases('run', ('view-struct-array',)) + fix1_cases('fail', ('view-struct-array',)),
                'row': lambda refs: fix1_mir061_row(refs)},
            'precision/token-from-span-local-field-read-escape-SEM351': {
                'refs': [],
                'row': lambda refs: fix1_q14v_row()}}},
    'c1-repairs': {
        'update': {
            'soundness/element-move-out-drops-allocation-backing': {
                'refs': [C1F % name for name in ('c1-f1a-fixed-array-for-take-temp', 'c1-f1a-fixed-array-iter-next-temp')]
                        + [C1R % name for name in (
                            'c1-f1a-fixed-array-for-take-storage-valid', 'c1-f1a-fixed-array-iter-next-storage-valid',
                            'c1-f4-temp-list-storage-box-for-take-valid', 'c1-f4-temp-list-storage-box-iter-next-valid',
                            'c1-f4-temp-ownedarray-storage-init-for-take-valid',
                            'c1-f4-temp-ownedarray-storage-init-replace-valid',
                            'c1-f4-owned-array-init-captures-temp-returns-storage-box-valid',
                            'c1-n1-oa-fromlist-set-out-storage-valid', 'c1-n1-oa-init-set-out-storage-valid',
                            'c1-n1-oa-set-in-for-take-storage-valid')],
                'close': [],
                'note': ('REPAIRs of the soundness fixes (BORROW-CLOSEOUT-002 C1-3, merge of af07b7157 = ab0ace134 + '
                         'ecd3c9474 together; CO-R28, CO-R32, CO-R39, CO-R69): EB(C) change A (a creation is no origin of '
                         'its elements, BorrowRecovery.creationBufferAllocator) applied to the backing recovery only, so '
                         'tests/borrow-matrix/qualification/stringview-live-backing stays SEM202; a transferred Copy scalar '
                         'hands no backing (MirRelationInference.callBoundaryOrigins, FR1 S2). The v13a-d, vSts and v50 '
                         'storage forms run 42 natively and in oracle builds; F-1a fixed-array pins (C1 matrix, REPAIRs).')},
            'false-rejection/template-fixed-array-T-retention-not-inferred': {
                'refs': [C1R % name for name in ('c1-f1a-pour-fixed-generic-storage-valid',
                                                 'c1-f6-generic-fixed-array-field-outer-valid',
                                                 'c1-f6-template-fixed-array-addreserved-valid')],
                'twins': [(C1F % 'c1-f1a-pour-fixed-generic-temp',
                           'C1-3: the generic PourFixedG into temp storage escapes its element (SEM329)'),
                          (C1F % 'c1-f6-template-fixed-array-addreserved-write',
                           'C1-3: a write while the retained fixed-array element lives (SEM202)'),
                          ('tests/borrow-matrix/c1/sf-s9-keep-fixed-array-T',
                           'C1-3 source-free: the published fixed-array-over-T keep (both library modes)'),
                          ('tests/borrow-matrix/c1/sf-s9w-keep-fixed-array-T-write',
                           'C1-3 source-free: write while the retained element lives (both library modes)')],
                'close': ['repair-owner-C4b'],
                'verdict': 'REPAIR',
                'note': ('Repaired by BORROW-CLOSEOUT-002 C1-3 (merge of af07b7157, rev-gates-2 F6): MirFacts.typesHoldingWith '
                         '(and typesHoldingAny) treat a fixed array directly over a type-parameter root as a retention '
                         'holder; PourFixedG publishes BackedBy(p1, [p0]); v20, s7, s2v run 42 (C1 matrix, REPAIRs).')},
            'precision/element-backing-container-upper-bound': {
                'refs': [], 'close': [], 'carried': True,
                'note': ('BORROW-CLOSEOUT-002 C1-3 (merge of af07b7157): NEW record kept, fail-closed (C1 matrix row 14); '
                         'phase 2 (EB(C) carrier-loan separation) re-admits it.')},
            'precision/is-bound-payload-reborrow-backing': {
                'refs': [], 'close': [], 'carried': True,
                'note': ('BORROW-CLOSEOUT-002 C1-3 (merge of af07b7157): NEW record kept, located SEM351 (C1 matrix row 15).')},
            'precision/collect-into-list-template-iterator-backing': {
                'refs': [], 'close': [], 'carried': True,
                'note': ('BORROW-CLOSEOUT-002 C1-3 (merge of af07b7157): NEW record kept, coarse but sound (C1 matrix row 16).')},
            'residual/derived-write-scan-uncharged-capacity': {
                'refs': [], 'close': [], 'carried': True,
                'note': ('BORROW-CLOSEOUT-002 C1-3 (merge of af07b7157): NEW record kept, uncharged work (C1 matrix row 17).')}},
        'add': {
            'residual/temp-list-static-spans-iterated-out-SEM329': {
                'refs': [C1F % 'c1-f4-temp-list-static-spans-iterated-out'],
                'row': lambda refs: c1_residual_row(refs)}}},
    'c11-fix': {
        'update': {
            'wrong-code/concrete-list-intoiter-next-return-reclaim': {
                'refs': [C11 % ('run', name) for name in (
                    'list-intoiter-next-return-change-helper', 'list-intoiter-next-return-change-helper-generic',
                    'list-intoiter-next-return-in-loop', 'list-intoiter-next-return-two-owners',
                    'list-intoiter-next-return-after-await', 'list-next-fail-exit')],
                'twins': [(C11 % ('fail', 'exit-spill-twin-' + name),
                           'C11-3 (CO-R38): a helper result borrowing its change input through ' + why
                           + ' is returned from the exit spill; SEM351 at the return in Production, paranoid, '
                           'shadow-assert and oracle builds')
                          for name, why in (('arr-plain-direct', 'a local fixed array (direct return)'),
                                            ('list-plain-direct', 'a span of a local List (direct return)'),
                                            ('list-plain-let', 'a span of a local List (let then return)'),
                                            ('list-some-direct', 'an Option payload (direct return)'),
                                            ('list-some-let', 'an Option payload (let then return)'),
                                            ('list-struct-direct', 'a struct field (direct return)'),
                                            ('list-struct-let', 'a struct field (let then return)'))],
                'close': [],
                'note': ('C11-3 fix round (merge of 4e044ffeb, CO-R38/CO-R43): MirFunction.ExitSpills records the exit '
                         'spills addReclaims creates (MirReclaimPlan.spillExit); MirReclaimPlan.unspilled gives the borrow '
                         'solve the exit value itself, so Production, paranoid, shadow-assert and oracle builds agree '
                         '(wc-b5 was 42 / SEM351 / internal error / 42). Six F2 pins run 42 in all four modes; seven '
                         'exit-spill twins stay SEM351 (C11 matrix, Fix round C11-3).')}},
        'add': {
            'false-rejection/let-bound-change-call-result-return': {
                'refs': [],
                'row': lambda refs: member_open_row(
                    'false-rejection/let-bound-change-call-result-return', 'false-rejection',
                    'roadmap/assessments/borrow-closeout-002/members/c11-matrix.md',
                    'BORROW-CLOSEOUT-002 C11-3 (CO-R43, u1): `let r = NextOf(change it); return r;` is SEM351 in every '
                    'mode on base and candidate while the direct `return NextOf(change it)` runs 42 (probe '
                    'F:/Buk-worktrees/borrow-closeout-002-c11-002/.buk/c11-3/probes/u1-let-return.buk, not committed).',
                    'REPAIR: BorrowExports.authenticateReturn already follows a returned let to its call '
                    '(returnedCallPaths) but judges the change call\'s ExclusiveLoan carried into `r` against BackedBy, '
                    'which authorizes only backing loans, where the direct form is judged by backedByLocal; the let form '
                    'should be judged the same way. Fail closed meanwhile.',
                    'BORROW-CLOSEOUT-002 C11 (CO-R43, merge of 4e044ffeb)', 'BORROW-CLOSEOUT-002 C11')},
            'false-rejection/source-free-generic-opaque-replace-SEM358': {
                'refs': [],
                'row': lambda refs: member_open_row(
                    'false-rejection/source-free-generic-opaque-replace-SEM358', 'false-rejection',
                    'roadmap/assessments/borrow-closeout-002/members/c11-matrix.md',
                    'BORROW-CLOSEOUT-002 C11-3 (review rev-c11-1): the storage pair '
                    'F:/Buk-worktrees/borrow-closeout-002-c11-002/.buk/c11-3/bm2/sf-generic-opaque-replace-storage '
                    '(expected 42, not committed) is a located SEM358 at the consumer\'s `Put` call in both library '
                    'modes (source-path included); the same body in one package runs 42; with `G` exported the verdict '
                    'is the same.',
                    'REPAIR (likely): instantiating the library\'s `Put` for the consumer reads Replace\'s owned result '
                    'through the opaque holder as a borrow of `v`, where the same-package instantiation does not. Axis: '
                    'same-package versus library-consumer instantiation. Fail closed, no wrong code.',
                    'BORROW-CLOSEOUT-002 C11 (merge of 4e044ffeb)', 'BORROW-CLOSEOUT-002 C11')}}},
    'c6-fix': {
        'update': {
            'soundness/partial-move-stale-split-after-reassignment': {
                'refs': ['tests/corpus/run/partial-move/%s.buk' % name for name in (
                    'var-reassign-after-split-read', 'var-reassign-after-split-resplit', 'var-reassign-after-is-split')],
                'twins': [('tests/corpus/fail/partial-move/reassigned-split-owner-moved-whole.buk',
                           'rev-c6-1 F1 a03b: a reassigned split owner moved whole is SEM117'),
                          ('tests/corpus/fail/partial-move/reassigned-split-owner-field-take.buk',
                           'rev-c6-1 F1 a02 as written: SEM124, as the base for an unsplit owner')],
                'close': ['repair-owner-C6-3'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C6-3 (e827145ca, merge of 1c2679acf): BodyBinding splitTarget routes '
                         '`o.<field>` to the hidden local only while the owner local is retired; a whole reassignment '
                         'ends the split. a01/a02/a03c run 42 natively and in oracle builds (C6 matrix F1).')},
            'diagnostic/partial-move-split-bypasses-representation-privacy': {
                'refs': [],  # the two-module pins are named in the note (package dirs: no library closure)
                'close': ['repair-owner-C6-3'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C6-3 (0139a05b0, merge of 1c2679acf): splitPlan.splittable requires '
                         'the representation visible in this module (the SEM369 predicate); the two-module pins are '
                         'SEM369 (C6 matrix F2).')},
            'soundness/hands-back-carrier-false-discharged': {
                'refs': ['tests/corpus/fail/fallible-take-routes/b11-carrier-divert-into-change-param.buk',
                         'tests/corpus/fail/fallible-take-routes/bb1-u7-change-param-divert.buk',
                         'tests/corpus/fail/fallible-take-routes/bb1-u8-receiver-param-divert.buk'],
                'close': ['repair-owner-C6-3'],
                'note': ('Fixed by BORROW-CLOSEOUT-002 C6-3 (05b172a47, c7f882bec, merge of 1c2679acf; CO-R50, decision '
                         'CLOSEOUT-C6-HANDBACK1): one writeCapable predicate (binder FunctionSummaries, HIR '
                         'HirCallContracts, MIR MirCallContracts) makes a hands-back call beside an argument reaching '
                         'write authority, the owner\'s own included, no disposition; b11, bb1-u7 and bb1-u8 are SEM174. '
                         'F4 (MIR re-derivation at failure exits) is carried NEW as residual/mir-hands-back-carrier-'
                         'failure-exit (C6 matrix F3, F4).')},
            'residual/BB1/take-consumption-summary': {
                'refs': ['tests/corpus/fail/fallible-take-routes/%s.buk' % name for name in (
                    'bb1-u2-change-param-keep', 'bb1-u3-change-receiver-param-keep', 'bb1-u7-change-param-divert',
                    'bb1-u8-receiver-param-divert')]
                        + ['tests/corpus/fail/control/fallible-take-use-%s.buk' % name for name in (
                            'handed-back-owner', 'hand-back-param-change', 'hand-back-param-change-store')],
                'close': [], 'carried': True,
                'note': ('Precision this summary returns (CO-R42/CO-R50, C6 matrix B2): bb1-u2/u3/u7/u8 and '
                         'fail/control/fallible-take-use-{handed-back-owner, hand-back-param-change, '
                         'hand-back-param-change-store} were accepted on the base and are SEM174 since C6-3; only a '
                         'callee non-retention summary separates u2/u3 (keep nothing) from u7/u8/b11 (divert).')},
            'false-rejection/BB1/fallible-take-use-handed-back-owner': {
                'refs': [],
                'retarget': {'tests/corpus/run/control/fallible-take-use-handed-back-owner.buk':
                             'tests/corpus/fail/control/fallible-take-use-handed-back-owner.buk'},
                'close': [],
                'note': ('BORROW-CLOSEOUT-002 C6-3 (CO-R50, merge of 1c2679acf): the RwLock[Cell] form `use lock = '
                         'Keep(take incoming)` is SEM174 again (the owner carries its own write authority, so the '
                         'hands-back call is no disposition, CLOSEOUT-C6-HANDBACK1); its pin moved to fail/control. The '
                         'mutex and constructor-result forms still run. Re-admission needs the TakeConsumption summary '
                         '(residual/BB1/take-consumption-summary).')}},
        'add': {
            'residual/mir-hands-back-carrier-failure-exit': {
                'refs': [],
                'row': lambda refs: residual_row(
                    'residual/mir-hands-back-carrier-failure-exit', refs,
                    'rev-c6-1 F4 (P2): MIR at SemanticGeneric does not re-derive non-MustDrop hands-back carriers at '
                    'failure edges; binder and HIR (SEM174, HIR049) enforce carrier disposition there.',
                    'NEW (CO-R50, C6 matrix F4): it needs MIR\'s own disposition-site classification shared with '
                    'analyzeTakeDisposition (discard-reclaimed `_` locals, cleanup-registered carriers); the naive arm '
                    'over every carrier local at a failure exit (d067a154e, reverted) rejected valid run/control '
                    'discard and reclaim cases and five MustDropUseTests. Defence in depth: no unsound acceptance known. '
                    'Owner: lane C MIR verification follow-up.')}}},
    'rev-c6-1': {
        'add': {
            'soundness/partial-move-stale-split-after-reassignment': {
                'refs': [],
                'row': lambda refs: c6_defect_row(
                    'soundness/partial-move-stale-split-after-reassignment', 'soundness',
                    'rev-c6-1 r1 F1 (P1), accepted wrong code on the integration after the C6 merge f931e0828: a '
                    'reassigned split `var` owner still sends `o.<field>` to the old hidden local (probe a01 '
                    '`var o = NodeOf(1, 2); let next = o.Next; o = NodeOf(5, 6); ... Count(o.Data)` exits 2, expected '
                    '42, native and oracle; a03b reads a moved owner\'s old field, expected SEM117). Base 3cf422e1c '
                    'rejected it (SEM124). Reviewer probes F:/Buk-worktrees/rev-c6-1/.buk/rev/probes*/a01*, a02*, a03*.',
                    'BodyBinding split state (splitTarget): a field goes to its hidden local only while the owner local '
                    'is retired, or the split entry is cleared when the whole owner is restored by assignment. C6-3 '
                    'fixes it (CO-R42); its pins (failing before the fix) become this row\'s caseRefs.')},
            'soundness/hands-back-carrier-false-discharged': {
                'refs': [],
                'row': lambda refs: c6_defect_row(
                    'soundness/hands-back-carrier-false-discharged', 'soundness',
                    'rev-c6-1 r1 F3 (P1, with F4 P2): carriers widen the hands-back `use` rule to a false Discharged '
                    'fact: `use h = Keep(change p, Wrap(take l));` where Keep stores the owner into p is accepted (42 '
                    'native and oracle; base SEM174) and publishes parameter[2]=Discharged(Close) although Close never '
                    'sees l (probe F:/Buk-worktrees/rev-c6-1/.buk/rev/probes7/b11-carrier-divert-into-change-param.buk). '
                    'The pinned run/fallible-take-routes/bb1-u7, bb1-u8 publish the same false fact (already accepted '
                    'on base). F4: MIR flow does not see a non-MustDrop carrier live at a failure edge.',
                    'A hands-back call beside any write-capable argument, parameter-reached included, is no Discharged '
                    'disposition until a callee summary (TakeConsumption) proves non-retention; MIR flow checks carrier '
                    'locals at failure edges. C6-3 fixes it (CO-R42).')},
            'diagnostic/partial-move-split-bypasses-representation-privacy': {
                'refs': [],
                'row': lambda refs: c6_defect_row(
                    'diagnostic/partial-move-split-bypasses-representation-privacy', 'diagnostic-stage',
                    'rev-c6-1 r1 F2 (P1, a language-rule violation, not a memory-safety defect): the `let` split binds '
                    'BoundField directly and skips the representation check, so `let a = o.A;` then `Eat(take o.B)` of '
                    'a module-private struct from another module is accepted (42), where base and the `is` spelling '
                    'report SEM369 (reviewer probes a12b-a12e).',
                    'splittable requires the type representation to be visible in the current module (the SEM369 '
                    'predicate). C6-3 fixes it (CO-R42) with a two-module fail pin.')}}},
}


def soundness_row(row_id, refs, record, history, contract, reason, trigger,
                  owner='BORROW-CLOSEOUT-002 C1 (BORROW-ELEMENT-BACKING-001)'):
    base = '3cf422e1c'
    tree = subprocess.run(['git', 'rev-parse', base + '^{tree}'], capture_output=True, text=True,
                          check=True).stdout.strip()
    return {
        'id': row_id, 'sourceKey': row_id,
        'sourceRecord': {'sourceKey': row_id, 'sourcePath': record, 'historicalDescription': history,
                         'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': 'soundness', 'rowKind': 'production', 'caseRefs': list(refs), 'historicalPins': [],
        'contractArgument': {'path': 'language/borrowing.md', 'section': 'Boundary relations', 'text': contract},
        'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': owner,
        'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': trigger, 'stdImpact': 'none'},
        'status': 'open', 'openGaps': [EXEC_GAP], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': base,
                             'sourceChanges': True, 'baseTree': tree},
        'applicability': {'state': 'pending', 'candidateKind': 'soundness', 'censusRefs': [row_id],
                          'reason': 'Member record row (BORROW-CLOSEOUT-002), open until the integration observes it.',
                          'reviewEvidence': None},
        'historicalObservations': []}



def mir062_row(refs):
    """CO-R25: the SmallList IntoIter direct-return MIR062 family, with its two sibling variants."""
    row = soundness_row(
        'internal-error/smalllist-intoiter-direct-return-MIR062', refs,
        'roadmap/assessments/borrow-closeout-002/members/c11-matrix.md',
        'BORROW-CLOSEOUT-002 C11 matrix (CO-R25): a VALID program, a SmallList IntoIter with a direct `return '
        'it.Next();`, was an internal error on the integration (MIR062: the relation contract of the function was not '
        'produced); siblings: a SmallList Remove returned from a concrete helper (SmallRemoveC) and a fixed-array '
        'consuming for returning the element (FixedC).',
        'Every valid program of the family compiles and runs (no internal error); the relation contract of each '
        'function is produced.',
        'Fixed by the C1 move-out primitives (F2: MirSmallListIntoIter and the SmallList step read as their '
        'collection and an element of it), so the relation contract of the returning function is produced. Pins: '
        'the integration case gates-c1-i01 (direct return, C1 probe .buk/c1/mir062/i01-small-intoiter-return.buk), '
        'i01c (let then return), i02r (SmallRemoveC) and i03r (FixedC) run 42 natively and in oracle builds.',
        'BORROW-CLOSEOUT-002 C1 (CO-R25, merge of c7ca06273)')
    row['censusKind'] = 'internal-error'
    row['applicability']['candidateKind'] = 'internal-error'
    row['sourceRecord']['historicalDiagnosticIds'] = ['MIR062']
    row['contractArgument'] = None
    row['requiredVariants'] = [
        {'id': 'small-list-remove-c', 'caseRefs': [refs[2]], 'status': 'covered',
         'reason': 'SmallRemoveC: a SmallList Remove returned from a concrete helper (C1 pin i02r).'},
        {'id': 'fixed-array-for-take-c', 'caseRefs': [refs[3]], 'status': 'covered',
         'reason': 'FixedC: a fixed-array consuming for returning the element (C1 pin i03r).'}]
    return row


def c6_visibility_row():
    """rev-c6-2 F2 side finding (CO-R87): a module-visibility defect outside borrow, routed to lane L1."""
    row = member_open_row(
        'visibility/cross-package-nonexported-field-read', 'unclassified',
        'roadmap/assessments/borrow-closeout-002/members/c6-matrix.md',
        'rev-c6-2 F2 side finding (reviewer probes sf3b, sf5b, not committed): a dependent package reads the fields of a '
        'non-exported type it receives from an exported function; accepted (42) on main 3cf422e1c and on the branch.',
        'Routed to lane L1 (MODULES-003, CO-R87): a module-visibility rule, not a borrow or ownership defect; C6-4 only '
        'stops such types from splitting (an imported struct never splits).',
        'BORROW-CLOSEOUT-002 C6 review rev-c6-2 (CO-R87)', 'MODULES-003 (lane L1)')
    row['partition'] = 'residual'
    row['mechanism']['verdict'] = 'NEW'
    row['openGaps'] = ['repair-owner-MODULES-003']
    return row


def fix1_mir061_row(refs):
    """FIX-1 CO-R52: MIR061 on valid constant-index field stores into an array of view structs (fixed)."""
    row = soundness_row(
        'internal-error/change-call-const-index-field-store-MIR061', refs,
        'roadmap/assessments/borrow-closeout-002/members/fix-1-matrix.md',
        'BORROW-CLOSEOUT-002 FIX-1 (CO-R52): VALID programs, a constant-index field store into an array of view structs '
        '(with or without an earlier Change call, token Set or swap), were internal errors MIR061 on base 3cf422e1c in '
        'both modes (the no-call minimum included).',
        'Every valid program of the family compiles and runs (no internal error).',
        'BorrowForwarding.borrowsSlot: an exclusive loan of a view-struct slot holding no write token borrows the slot. '
        'Seven valid pins run 42 (Production, shadow-assert, oracle); seven unsafe neighbours SEM202 at the write (FIX-1 matrix).',
        'BORROW-CLOSEOUT-002 FIX-1 (CO-R52, merge of 26c6cca46)', owner='BORROW-CLOSEOUT-002 FIX-1')
    row['censusKind'] = 'internal-error'
    row['applicability']['candidateKind'] = 'internal-error'
    row['sourceRecord']['historicalDiagnosticIds'] = ['MIR061']
    row['contractArgument'] = None
    return row


def fix1_q14v_row():
    """FIX-1 CO-R52 q14v: a sound over-rejection recorded NEW (not FIX-1's mechanism)."""
    row = residual_row('precision/token-from-span-local-field-read-escape-SEM351', [],
                       'BORROW-CLOSEOUT-002 FIX-1 (CO-R52, q14v): a value read through a token derived from a MutableSpan '
                       'local (`sp.GetMutChecked(0)` then `slot.Right`) and stored back into the root is SEM351 (probe '
                       'F:/Buk-worktrees/borrow-closeout-002-fix-001/.buk/fix1/own2/q14v and the function form q14f, both '
                       'SEM351 on base too; not committed).',
                       'NEW (FIX-1 matrix): the callee/closure escape check attributes the token-derived read to the span '
                       'local; separating them needs token-provenance in the escape check, outside FIX-1\'s mechanism. '
                       'Fail closed, no wrong code.')
    row['owner'] = 'BORROW phase 2 (carried NEW from BORROW-CLOSEOUT-002 FIX-1)'
    row['sourceRecord']['sourcePath'] = 'roadmap/assessments/borrow-closeout-002/members/fix-1-matrix.md'
    row['mechanism']['trigger'] = 'BORROW-CLOSEOUT-002 FIX-1 (merge of 26c6cca46), recorded NEW'
    return row


def c1_residual_row(refs):
    """C1's carried v70 (CO-R39, decision EB-SOUNDNESS-COST1): a sound false rejection phase 2 re-admits."""
    row = residual_row('residual/temp-list-static-spans-iterated-out-SEM329', refs,
                       'C1 v70: a temp List[Span[u8]] of static spans iterated out is SEM329 (sound false rejection).',
                       'NEW (CO-R39, decision EB-SOUNDNESS-COST1, C1 matrix REPAIRs): it needs carrier-loan selection that '
                       'keeps a buffer\'s backing loan off element paths (the EB(C) separation); the pin flips with EB(C). '
                       'Phase 2 re-admits it.')
    row['owner'] = 'BORROW phase 2 (carried NEW from BORROW-CLOSEOUT-002 C1)'
    row['sourceRecord']['sourcePath'] = 'roadmap/assessments/borrow-closeout-002/members/c1-matrix.md'
    row['mechanism']['trigger'] = 'BORROW-CLOSEOUT-002 C1 (merge of af07b7157), carried under CO-R39'
    return row


def member_open_row(row_id, kind, record, history, reason, trigger, owner):
    """An open row a member found and owns (no committed pin yet): REPAIR, fail closed until the owner fixes it."""
    row = soundness_row(row_id, [], record, history, 'Fail closed: the program stays rejected until the repair lands.',
                        reason, trigger, owner=owner)
    row['censusKind'] = kind
    row['applicability']['candidateKind'] = kind
    row['contractArgument'] = None
    row['openGaps'] = ['repair-owner-' + owner.replace(' ', '-')]
    return row


def c6_defect_row(row_id, kind, history, reason):
    """A defect a review found in a merged member (CO-R42): open, owned by the fixing writer, no landing before it merges."""
    row = soundness_row(row_id, [], 'roadmap/assessments/borrow-closeout-002/gates/reviews/rev-c6-1-r1.md', history,
                        'The merged split and carrier rules must not accept a program the base rejected for a reason '
                        'that still holds.', reason, 'BORROW-CLOSEOUT-002 C6 member review rev-c6-1 r1 (CO-R42)',
                        owner='BORROW-CLOSEOUT-002 C6-3')
    row['censusKind'] = kind
    row['applicability']['candidateKind'] = kind
    row['contractArgument'] = None
    row['openGaps'] = ['repair-owner-C6-3']
    return row



def c1_open_row(row_id, refs, history, reason):
    row = member_open_row(row_id, 'soundness', 'roadmap/assessments/borrow-closeout-002/members/c1-matrix.md', history,
                          reason, 'BORROW-CLOSEOUT-002 C1 (CO-R69, CO-R122, merge of f928aa9ce)', 'BORROW-CLOSEOUT-002 C1')
    row['caseRefs'] = list(refs)
    return row


def residual_row(row_id, refs, history, reason):
    """A carried NEW residual (CO-R32): a sound false rejection whose admission needs a new mechanism."""
    row = soundness_row(row_id, refs, 'roadmap/assessments/borrow-closeout-002/members/c6-matrix.md', history,
                        'Fail closed: the program stays rejected until the new mechanism lands.', reason,
                        'BORROW-CLOSEOUT-002 C6 (merge of 94781bf5e), carried under CO-R32',
                        owner='BORROW phase 2 (carried NEW from BORROW-CLOSEOUT-002 C6)')
    row['censusKind'] = 'false-rejection'
    row['applicability']['candidateKind'] = 'false-rejection'
    row['partition'] = 'residual'
    row['contractArgument'] = None
    row['mechanism']['verdict'] = 'NEW'
    row['openGaps'] = ['carried-phase-2']
    return row


def project(paths, tag):
    os.makedirs('.buk/census', exist_ok=True)
    listing = '.buk/census/merge-%s-paths.json' % tag
    output = '.buk/census/merge-%s-projection.json' % tag
    with open(listing, 'w', encoding='utf-8') as handle:
        json.dump(paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command', 'pwsh ./tools/borrow-matrix.ps1 census -Path ' + paths[0]
                    + ' -CensusPaths ' + listing + ' -Output ' + output], check=True, capture_output=True)
    with open(output, encoding='utf-8-sig') as handle:
        return {case['id']: case for case in json.load(handle)['cases']}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('merge', choices=sorted(MERGES))
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    plan = MERGES[args.merge]
    with open(CENSUS, encoding='utf-8') as handle:
        census = json.load(handle)
    rows = {row['id']: row for row in census['rows']}
    cases = {case['id']: case for case in census['cases']}
    report = []

    # rename_cases: a member renamed a pinned test method; the new case clones the old pin (its file hash is
    # re-derived by integration-census-repin.py) so a row update can retarget to it without a projection.
    for old, new in plan.get('rename_cases', {}).items():
        if old in cases and new not in cases:
            clone = dict(cases[old])
            clone['id'] = new
            clone['variant'] = new.split('#', 1)[1] if '#' in new else clone['variant']
            cases[new] = clone
            census['cases'].append(clone)
            report.append('case renamed ' + old + ' -> ' + new)

    wanted = sorted({ref for entry in list(plan.get('update', {}).values()) + list(plan.get('add', {}).values())
                     for ref in list(entry['refs']) + [twin for twin, _ in entry.get('twins', [])]
                     + list(entry.get('retarget', {}).values())
                     + list(entry.get('twin_to_ref', {}).values()) if ref not in cases})
    if wanted:
        projected = project(wanted, args.merge)
        for path in wanted:
            entry = projected[path]
            assert not (entry['header'] or {}).get('problems'), (path, entry['header'])
            matrix = os.path.isdir(path) or path.startswith('tests/borrow-matrix')
            cases[path] = {'id': path, 'kind': 'source-path' if os.path.isdir(path) else 'file', 'path': path,
                           'variant': 'retained',
                           'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                           'header': entry['header'],
                           'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                   + ' -Output .buk/census/replay') if matrix else
                                                  ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                                   + os.path.basename(path)[:-4][:50] + '"'),
                           'route': 'source', 'execution': None}
            census['cases'].append(cases[path])
            report.append('case ' + path)

    for row_id, entry in plan.get('update', {}).items():
        row = rows[row_id]
        # retarget: a member moved a pinned case (git rename); the row follows it, the old case leaves the census
        # and its observations become history.
        for old, new in entry.get('retarget', {}).items():
            if old in row['caseRefs']:
                row['caseRefs'] = [new if ref == old else ref for ref in row['caseRefs']]
                moved = [obs for obs in row.get('observations') or [] if obs['caseId'] == old]
                row['observations'] = [obs for obs in row.get('observations') or [] if obs['caseId'] != old]
                row.setdefault('historicalObservations', []).extend(moved)
                report.append('retarget ' + row_id + ' ' + old + ' -> ' + new)
            if old in cases and not any(old in r['caseRefs'] or any(t['caseId'] == old for t in r['unsafeTwinRefs'])
                                        for r in census['rows']):
                census['cases'] = [case for case in census['cases'] if case['id'] != old]
                del cases[old]
                report.append('case removed ' + old)
        # twin_to_ref: a member re-admitted a reviewed twin's shape (its pin moved fail -> run); the twin leaves the
        # row, the run pin becomes a ref, and the twin's observations become history.
        for old, new in entry.get('twin_to_ref', {}).items():
            if any(t['caseId'] == old for t in row['unsafeTwinRefs']):
                row['unsafeTwinRefs'] = [t for t in row['unsafeTwinRefs'] if t['caseId'] != old]
                moved = [obs for obs in row.get('observations') or [] if obs['caseId'] == old]
                row['observations'] = [obs for obs in row.get('observations') or [] if obs['caseId'] != old]
                row.setdefault('historicalObservations', []).extend(moved)
                report.append('twin to ref ' + row_id + ' ' + old + ' -> ' + new)
            if new not in row['caseRefs']:
                row['caseRefs'].append(new)
                report.append('ref ' + row_id + ' ' + new)
            if old in cases and not any(old in r['caseRefs'] or any(t['caseId'] == old for t in r['unsafeTwinRefs'])
                                        for r in census['rows']):
                census['cases'] = [case for case in census['cases'] if case['id'] != old]
                del cases[old]
                report.append('case removed ' + old)
        for ref in entry['refs']:
            if ref not in row['caseRefs']:
                row['caseRefs'].append(ref)
                report.append('ref ' + row_id + ' ' + ref)
        for twin, distinction in entry.get('twins', []):
            if twin not in row['caseRefs'] and not any(t['caseId'] == twin for t in row['unsafeTwinRefs']):
                row['unsafeTwinRefs'].append({'caseId': twin, 'mechanism': row['owner'], 'distinction': distinction,
                                              'reviewed': False})
                report.append('twin ' + row_id + ' ' + twin)
        for gap in entry.get('add_gaps', []):
            if gap not in row['openGaps']:
                row['openGaps'].append(gap)
                report.append('gap ' + row_id + ' ' + gap)
        if entry.get('verdict') and row['mechanism']['verdict'] != entry['verdict']:
            row['mechanism']['verdict'] = entry['verdict']
            report.append('verdict ' + row_id + ' ' + entry['verdict'])
        if entry.get('owner') and row['owner'] != entry['owner']:
            row['owner'] = entry['owner']
            report.append('owner ' + row_id + ' ' + entry['owner'])
        if entry.get('owner'):
            # A twin's mechanism names the row's owner (the ledger checks it); a re-owned row's twins follow.
            for twin in row['unsafeTwinRefs']:
                if twin.get('mechanism') != entry['owner']:
                    twin['mechanism'] = entry['owner']
                    report.append('twin mechanism ' + row_id + ' ' + twin['caseId'])
        closed = [gap for gap in entry['close'] if gap in row['openGaps']]
        if closed:
            row['openGaps'] = [gap for gap in row['openGaps'] if gap not in closed]
            if EXEC_GAP not in row['openGaps'] and not entry.get('carried'):
                row['openGaps'].append(EXEC_GAP)
            report.append('closed ' + row_id + ' ' + ', '.join(closed))
        if entry['note'] not in row['mechanism']['reason']:
            row['mechanism']['reason'] = row['mechanism']['reason'] + ' ' + entry['note']
            report.append('reason ' + row_id)

    # An observation of a case whose bytes a member changed is stale (ledger "observation input", the predicate of
    # BorrowBaselineLedgerTests.observedInput): its input equals neither the case pin's inputSha256 nor the live
    # projection's wholeInputSha256 (the whole input, dependencies included). Stale observations become history;
    # `restore-observations` moves back the ones the pin-only predicate of 8c73d9d08 sent there wrongly.
    def suspects(observations):
        return sorted({obs['caseId'] for obs in observations
                       if obs['caseId'] in cases and obs.get('inputSha256')
                       and obs['inputSha256'] != cases[obs['caseId']]['inputSha256']})

    def stale_in(observations, whole):
        return [obs for obs in observations
                if obs['caseId'] in cases and obs.get('inputSha256')
                and obs['inputSha256'] != cases[obs['caseId']]['inputSha256']
                and obs['inputSha256'] != whole.get(obs['caseId'])]

    pool = [obs for row in census['rows'] for obs in row.get('observations') or []]
    if plan.get('restore'):
        pool += [obs for row in census['rows'] for obs in row.get('historicalObservations') or []]
    ids = [case_id for case_id in suspects(pool) if os.path.exists(case_id)]
    whole = {case_id: entry['wholeInputSha256'] for case_id, entry in project(ids, 'stale').items()} if ids else {}
    if plan.get('restore'):
        base = json.loads(subprocess.run(['git', 'show', plan['restore'] + ':' + CENSUS], capture_output=True,
                                         text=True, encoding='utf-8', check=True).stdout)
        before = {row['id']: row.get('observations') or [] for row in base['rows']}
        for row in census['rows']:
            back = [obs for obs in row.get('historicalObservations') or []
                    if obs in before.get(row['id'], []) and obs not in stale_in([obs], whole)
                    and obs not in (row.get('observations') or [])]
            if back:
                row['historicalObservations'] = [obs for obs in row['historicalObservations'] if obs not in back]
                row['observations'] = (row.get('observations') or []) + back
                report.append('restored %d observations %s' % (len(back), row['id']))
    for row in census['rows']:
        stale = stale_in(row.get('observations') or [], whole)
        if stale:
            row['observations'] = [obs for obs in row['observations'] if obs not in stale]
            row.setdefault('historicalObservations', []).extend(stale)
            report.append('stale observations -> history ' + row['id'])

    for row_id, entry in plan.get('add', {}).items():
        if row_id in rows:
            continue
        census['rows'].append(entry['row'](entry['refs']))
        report.append('added row ' + row_id)

    accounting = census['provisionalAccounting']
    accounting['sourceRows'] = len(census['rows'])
    accounting['canonicalCases'] = len(census['cases'])
    open_rows = [row for row in census['rows']
                 if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
    accounting['applicableOpenSourceRows'] = len(open_rows)
    accounting['linkedOpenObligationIds'] = len({link for row in open_rows
                                                 for link in row['applicability']['censusRefs']})
    accounting['nonCensusSourceRows'] = sum(1 for row in census['rows']
                                            if row['applicability']['state'] == 'non-census')
    kinds = {}
    for row in census['rows']:
        kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
    accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0)
                                               for kind in accounting['candidateSourceRowsByKind']}
    for partition in accounting['partitionCounts']:
        accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)

    print('\n'.join(report) or 'no change')
    if args.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
