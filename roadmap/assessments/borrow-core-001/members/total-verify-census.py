"""TOTAL-VERIFY census re-pin and adjudications (BP-R77).

Run from the worktree root: python roadmap/assessments/borrow-core-001/members/total-verify-census.py <base>
Re-pins the sha256 of every census sourceFiles entry and test-method case whose file this branch
changed since <base>, after proving each test-method's file diff is pure insertion (existing
methods byte-identical) or the case is one this member re-adjudicates. Never touches an
observation or a compiler, assembly or driver identity. Then applies the BP-R73/BP-R77
adjudications of the rows TOTAL-VERIFY's fixes close or move.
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


def pure_insertion(path):
    diff = subprocess.run(['git', 'diff', '-U0', base, '--', path], capture_output=True, text=True, check=True).stdout
    hunks = [line for line in diff.splitlines() if line.startswith('@@')]
    return all(hunk.split(' ')[1].endswith(',0') for hunk in hunks)


changed = set(subprocess.run(['git', 'diff', '--name-only', base], capture_output=True, text=True, check=True).stdout.split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

KNOWN_DEFECT = 'test/tests/Buk.Tests/GeneratedNameTests.fs#known defect: a raw view reconstructed inside a closure fails verification'
NAME_CASE = 'test/tests/Buk.Tests/GeneratedNameTests.fs#a raw view reconstructed inside a nested closure of an unsafe function is SEM397, not HIR083'
METHOD_CASE = 'test/tests/Buk.Tests/GeneratedNameTests.fs#a raw view reconstructed inside a closure of an unsafe method is SEM397, not HIR083'
FORGED_CASE = 'test/tests/Buk.Tests/GeneratedNameTests.fs#closure and defer reconstruction evidence names its thunk and forged owners stay HIR083'
LIBRARY_CASE = 'test/tests/Buk.Tests/GeneratedNameTests.fs#a raw view reconstructed inside a closure of a library generic is SEM397 in the library'

report = []
for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

# The known-defect method was replaced by TV-2 (BP-R62); its case moves to the replacement methods.
generated = 'tests/Buk.Tests/GeneratedNameTests.fs'
cases = [case for case in census['cases'] if case['id'] != KNOWN_DEFECT]
present = {case['id'] for case in cases}
for case_id in [NAME_CASE, METHOD_CASE, FORGED_CASE, LIBRARY_CASE]:
    if case_id in present:
        continue
    variant = case_id.split('#', 1)[1]
    with open(generated, encoding='utf-8') as handle:
        assert '``' + variant + '``' in handle.read(), variant
    cases.append({'id': case_id, 'kind': 'test-method', 'path': generated, 'variant': variant,
                  'inputSha256': sha(generated), 'sourceSha256': sha(generated), 'header': None,
                  'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~GeneratedNameTests"',
                  'route': 'source', 'execution': None})
census['cases'] = cases

# Test files another member changed and this branch only merged (TOTAL-MIR AGC 6fb26b46b, BP-R102): their
# cases belong to that member's census update and the integrated re-pin (BP-R77), never to this script.
FOREIGN = {'tests/Buk.Tests/ModeParityTests.fs'}
# That merged AGC commit deleted the ModeParity internal-error pin; TOTAL-MIR adjudicated its row in ddea82ea2. This
# branch takes TOTAL-MIR's row and corpus cases verbatim from that commit (identical bytes at integration), never its own.
AGC_ROW = 'internal/ASYNC-GENERIC-CLOSURE-FRAME-001'
AGC_PIN = 'test/tests/Buk.Tests/ModeParityTests.fs#a closure in a generic payload across an await is an internal compiler error in both policies'
total_mir = json.loads(subprocess.run(['git', 'show', 'ddea82ea2:' + CENSUS], capture_output=True, text=True, check=True,
                                      encoding='utf-8').stdout)
agc_row = next(row for row in total_mir['rows'] if row['id'] == AGC_ROW)
agc_cases = [case for case in total_mir['cases'] if case['id'] in agc_row['caseRefs']]
for case in agc_cases:
    assert case['sourceSha256'] == sha(case['path']), case['id']
census['rows'] = [agc_row if row['id'] == AGC_ROW else row for row in census['rows']]
known = {case['id'] for case in census['cases']}
census['cases'] = [case for case in census['cases'] if case['id'] != AGC_PIN] + [
    case for case in agc_cases if case['id'] not in known]
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['path'] not in FOREIGN             and case['sourceSha256'] != sha(case['path']):
        assert case['path'] == generated or pure_insertion(case['path']), case['id']
        case['sourceSha256'] = case['inputSha256'] = sha(case['path'])
        report.append('method ' + case['id'])

# Probe cases whose headers TOTAL-VERIFY re-adjudicated (review P3-3): their identity and header
# come from the matrix runner's census projection, never by hand.
projected = {}
for index, PROBES in enumerate(['roadmap/assessments/borrow-baseline-integration-001/probes',
                                'roadmap/assessments/borrow-soundness-integration-001/probes']):
    projection_path = f'.buk/tv/probe-census-{index}.json'
    subprocess.run(['pwsh', '-NoProfile', '-Command', f'pwsh ./tools/borrow-matrix.ps1 census -Path {PROBES} -Output {projection_path}'],
                   check=True, capture_output=True)
    with open(projection_path, encoding='utf-8-sig') as handle:
        projected.update({case['id']: case for case in json.load(handle)['cases']})
for case in census['cases']:
    if case['id'] in projected and case.get('path', '') in {path.rstrip('/') for path in changed} | {
            path.rsplit('/', 1)[0] for path in changed}:
        for field in ['inputSha256', 'sourceSha256', 'header']:
            case[field] = projected[case['id']][field]
        report.append('probe ' + case['id'])

rows = {row['id']: row for row in census['rows']}
C33 = 'SCRATCH-CLAIM-CONTAINER-ESCAPE-001'
SCRATCH = {'path': 'language/memory-allocation.md',
           'section': 'Buk Memory, Allocation, and Storage (scratch retention)',
           'text': 'Retention of arena/scratch-backed pointers participates in normal backing rules; scratch cannot escape and arena invalidation is blocked while retained.'}

for key, fix in [('integration-observation/BP-R28/consumer-generic-step-ABI002', 'TV-11 (9ddc93069)')]:
    row = rows[key]
    row['censusKind'] = 'soundness'
    row['rowKind'] = 'production'
    row['owner'] = C33
    row['contractArgument'] = SCRATCH
    row['mechanism'] = {
        'verdict': 'REPAIR',
        'reason': 'Confirmed soundness, C33 cohort, pending merge (BP-R73): ' + fix + ' removed the internal error, which '
                  'masked a scratch-backed Shared claim stored into a longer-lived owner; accepted on the TOTAL-VERIFY branch, '
                  'oracle violation pinned (RuntimeOracleTests BP-R32 theory); SEM351 on the C33 + TOTAL-VERIFY trial merge.',
        'trigger': C33 + ' in the soundness bundle (BP-R73/BP-R75).',
        'stdImpact': 'none'}
    row['openGaps'] = ['contract-unsound-in-sprint-1', 'owning-repair-' + C33]
    row['applicability']['candidateKind'] = 'soundness'
    row['applicability']['reason'] = 'Integration observation; confirmed soundness, C33 cohort, pending merge (BP-R73).'

for key, fix in [('integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201',
                  'TV-12 (b8110c29d): the index verifier admits a @cleanup owner that is MustDrop by closure (SEM162); '
                  'matrix total-verify/tv12-sf-cleanup-owner-holds-shared accept 42; forged non-MustDrop owner stays BKI201 (ProjectionHostileTests)'),
                 ('integration-observation/BP-R37/export-returned-committed-BKI201',
                  'TV-12b (b8110c29d): canonical take-failure order checked by the index and capsule verifiers; '
                  'matrix total-verify/tv12b-sf-returned-committed-take accept 41; reordered or duplicated rows stay refused'),
                 ('integration-observation/BP-R49/replace-struct-literal-HIR004',
                  'TV-13 (9ddc93069): a view exchange is a fresh use initializer (HIR verifier shape rule); the reduced probe '
                  'has no scratch and is sound; corpus run/view-replace-use/{literal,bound}-retain-argument 42; the C33 wt-look '
                  'program it was reduced from is a SEM351 cell pending the C33 merge')]:
    row = rows[key]
    row['mechanism'] = {'verdict': 'REPAIR', 'reason': 'Fixed by ' + fix + '; the probe is accepted and runs 42 (BP-R73).',
                        'trigger': 'BORROW-CORE-001 TOTAL-VERIFY', 'stdImpact': 'none'}
    row['openGaps'] = ['current-execution-in-ledger']

row = rows['internal/CLOSURE-RAW-VIEW-EVIDENCE-001']
row['caseRefs'] = [NAME_CASE]
row['mechanism'] = {'verdict': 'REPAIR',
                    'reason': 'Closed by TV-2 (6115e26a8, BP-R62): the reconstruction site names the closure or defer thunk with its '
                              '(empty) caller obligation, so the missing proof is the user SEM397, not HIR083; forged owners stay HIR083.',
                    'trigger': 'BORROW-CORE-001 TOTAL-VERIFY', 'stdImpact': 'none'}
for variant in row['requiredVariants']:
    if variant['id'] == 'existing-GeneratedName-method':
        variant['caseRefs'] = [METHOD_CASE, LIBRARY_CASE]
        variant['reason'] = 'TV-2c: method-owned closure and library-generic closure are SEM397, not HIR083.'
    if variant['id'] == 'forged-owner-sibling':
        variant['caseRefs'] = [FORGED_CASE]
        variant['reason'] = 'TV-2b: forged declaration or sibling-thunk names and proof classes stay HIR083.'
row['openGaps'] = ['current-execution-in-ledger']
for assertion in row['presentSourceAssertions']:
    if assertion['caseId'] == KNOWN_DEFECT:
        assertion['caseId'] = FORGED_CASE

UNLOCATED = 'diagnostic/sf-default-body-application-unlocated'
if UNLOCATED not in rows:
    census['rows'].append({
        'id': UNLOCATED, 'sourceKey': UNLOCATED,
        'sourceRecord': {'sourceKey': UNLOCATED,
                         'sourcePath': 'roadmap/assessments/borrow-core-001/members/total-verify.md',
                         'historicalDescription': 'TOTAL-VERIFY member review r1 P3-1: a source-free application of an imported '
                                                  'default body reports SEM358 without a location and names "a closure".',
                         'historicalTree': None, 'historicalDiagnosticIds': ['SEM358']},
        'censusKind': 'diagnostic-stage', 'rowKind': 'production',
        'caseRefs': [], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
        'partition': 'programme-owned', 'owner': 'BORROW-WITNESS-001',
        'mechanism': {'verdict': 'REPAIR',
                      'reason': 'The consumer application of an imported default body needs the generic-function anchor '
                                '("this call or conformance instantiates the generic body") and the default body name; the '
                                'verdict (SEM358) is right in both library modes (matrix total-verify/tv4-sf-default-stated-violated).',
                      'trigger': 'BORROW-WITNESS-001 diagnostics (Sprint 3)', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['located-diagnostic'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': 'f542889c50698bcf42873b74bb2dd5ba39918eeb', 'sourceChanges': True,
                             'baseTree': 'c01502c169d941a9742deec307f39015dfa36c8f'},
        'applicability': {'state': 'pending', 'candidateKind': 'diagnostic-stage', 'censusRefs': [UNLOCATED],
                          'reason': 'Member review observation (TOTAL-VERIFY r1 P3-1); open until Sprint 3 locates it.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    accounting = census['provisionalAccounting']
    for counter in ['sourceRows', 'applicableOpenSourceRows', 'linkedOpenObligationIds']:
        accounting[counter] += 1
    accounting['partitionCounts']['programme-owned'] += 1

HIR079 = 'internal/closure-await-nonsuspends-HIR079'
if HIR079 not in rows:
    census['rows'].append({
        'id': HIR079, 'sourceKey': HIR079,
        'sourceRecord': {'sourceKey': HIR079,
                         'sourcePath': 'roadmap/assessments/borrow-core-001/members/tv14-closure-await-nonsuspends.buk',
                         'historicalDescription': 'BP-R83: a closure containing await passed as a non-suspends func fails '
                                                  'ConsumerVerification "HIR079 invalid callable closure" (pre-existing, also on main).',
                         'historicalTree': None, 'historicalDiagnosticIds': ['HIR079']},
        'censusKind': 'internal-error', 'rowKind': 'internal-error',
        'caseRefs': [], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
        'partition': 'programme-owned', 'owner': 'BORROW-CORE-001 TOTAL-VERIFY (TV-14)',
        'mechanism': {'verdict': 'REPAIR',
                      'reason': 'Expected outcome: a located user diagnostic (callable contract mismatch: the closure suspends, '
                                'the parameter type does not), never acceptance. Repro: '
                                'roadmap/assessments/borrow-core-001/members/tv14-closure-await-nonsuspends.buk.',
                      'trigger': 'TOTAL-VERIFY successor, before the Sprint 2 integration (BP-R83)', 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['owning-mechanism-adjudication', 'executable-pin', 'variant:located-diagnostic'], 'observations': [],
        'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': 'f542889c50698bcf42873b74bb2dd5ba39918eeb', 'sourceChanges': True,
                             'baseTree': 'c01502c169d941a9742deec307f39015dfa36c8f'},
        'applicability': {'state': 'pending', 'candidateKind': 'internal-error', 'censusRefs': [HIR079],
                          'reason': 'Member observation (TOTAL-VERIFY, BP-R83); open until TV-14 lands.',
                          'reviewEvidence': None},
        'requiredVariants': [{'id': 'located-diagnostic', 'caseRefs': [], 'status': 'open',
                              'reason': 'TV-14 adds the located diagnostic and its regression.'}],
        'presentSourceAssertions': [],
        'historicalObservations': []})
    accounting = census['provisionalAccounting']
    for counter in ['sourceRows', 'applicableOpenSourceRows', 'linkedOpenObligationIds']:
        accounting[counter] += 1
    accounting['partitionCounts']['programme-owned'] += 1

# TOTAL-VERIFY-4 (base ffe430cce, BP-R102/R113/R117/R134): rows closed on the tree that holds C33 and
# this branch, and the new rows this member found. "Closed" keeps status open with the single gap
# current-execution-in-ledger, as above.
def close(key, reason):
    row = rows[key]
    row['mechanism'] = {'verdict': 'REPAIR', 'reason': reason, 'trigger': 'BORROW-CORE-001 TOTAL-VERIFY', 'stdImpact': 'none'}
    row['openGaps'] = ['current-execution-in-ledger']


close('integration-observation/BP-R28/consumer-generic-step-ABI002',
      'TV-11 (9ddc93069) removed the ABI002 that masked a scratch-backed Shared claim stored into a longer-lived owner; on '
      'this tree, which holds C33 (soundness bundle ffe430cce), the n1 consumer is SEM351 in both verification modes '
      '(RuntimeOracleTests BP-R32 theory) and n1b is SEM351 (matrix total-verify/tv11-n1b-sf-generic-step-export; BP-R102). '
      'The valid twins are the RESIDUALS row residual/token-inside-aggregate-callee-store (BP-R117).')
close('integration-observation/BP-R22/holder-from-scratch-MIR062',
      'v6 and v6b are SEM351 on the tree holding C33 (corpus fail/memory-safety/tv10-v6b-holder-from-scratch-binding, probe '
      'header reject SEM351; BP-R66/BP-R102); the run cells v6c and v6b-valid run 42.')
close('integration-observation/H/two-token-fn-HIR054',
      'TV-1 (6a2e6038b) removed the HIR054 that masked the escape; on the tree holding C33 the probe is SEM351 (probe header '
      'and BorrowBaselineLedgerTests pin; BP-R75/BP-R102), never an acceptance.')
close('integration-observation/BP-R49/replace-struct-literal-HIR004',
      'TV-13 (9ddc93069): a view exchange is a fresh use initializer (HIR verifier shape rule); corpus '
      'run/view-replace-use/{literal,bound}-retain-argument 42; the C33 wt-look program is SEM351 (corpus '
      'fail/memory-safety/c33-wt-look-replace-scratch-claim).')
close('integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201',
      'TV-12 (b8110c29d): the index verifier admits a @cleanup owner that is MustDrop by closure (SEM162); matrix '
      'total-verify/tv12-sf-cleanup-owner-holds-shared accept 42; a forged non-MustDrop owner stays BKI201.')
close('integration-observation/BP-R37/export-returned-committed-BKI201',
      'TV-12b (b8110c29d): canonical take-failure order checked by the index and capsule verifiers; matrix '
      'total-verify/tv12b-sf-returned-committed-take accept 41; reordered or duplicated rows stay refused.')
close('internal-error/c06-review-h27-loop-pattern-binding-HIR027',
      'TV-17 (9cbd7f19b): BodyBinding.matchedOwners retires a local subject for any non-Copy binding, so a write-token payload '
      'moved out of a local by is/match retires it as HIR and MIR already did; the probe is SEM123 (ledger pin); corpus '
      'fail/memory-safety/tv17-{loop-pattern,pattern,match}-write-token-reuse, run/memory-safety/tv17-pattern-write-token-once 42.')
if HIR079 in rows:
    close(HIR079, 'TV-14 (9eb3fc85c): Execution.satisfiesCallable gives SEM229 in both directions; corpus fail/callable-execution/*.')
    rows[HIR079]['requiredVariants'][0]['status'] = 'covered'
    rows[HIR079]['requiredVariants'][0]['reason'] = 'TV-14: corpus fail/callable-execution/suspending-closure-direct-slot (SEM229).'
    # The corpus case is not yet a census case, so the variant gap stays (registered by the integrated re-pin, BP-R77).
    rows[HIR079]['openGaps'] = ['current-execution-in-ledger', 'variant:located-diagnostic']


def new_row(key, kind, owner, description, reason, status_gaps, source_path, diagnostic, variant):
    if key in rows:
        return
    census['rows'].append({
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': source_path, 'historicalDescription': description,
                         'historicalTree': None, 'historicalDiagnosticIds': [diagnostic]},
        'censusKind': kind, 'rowKind': 'internal-error', 'caseRefs': [], 'historicalPins': [], 'contractArgument': None,
        'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': owner,
        'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': owner, 'stdImpact': 'none'},
        'status': 'open', 'openGaps': status_gaps, 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': 'ffe430cce',
                             'sourceChanges': True, 'baseTree': 'a320b5da2407798f4da5297887837e041e3af476'},
        'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [key],
                          'reason': 'Member observation (TOTAL-VERIFY).', 'reviewEvidence': None},
        # An internal/ row keeps its required variants (BorrowBaselineLedgerTests requiredVariants);
        # a variant without a census case keeps its variant gap open.
        'requiredVariants': [variant], 'presentSourceAssertions': [],
        'historicalObservations': []})
    accounting = census['provisionalAccounting']
    for counter in ['sourceRows', 'applicableOpenSourceRows', 'linkedOpenObligationIds']:
        accounting[counter] += 1
    accounting['partitionCounts']['programme-owned'] += 1


MEMBERS = 'roadmap/assessments/borrow-core-001/members/total-verify.md'
new_row('internal/opaque-call-result-field-return-MIR056', 'internal-error', 'BORROW-CORE-001 TOTAL-VERIFY',
        'BP-R113 O8 (joins-w1 bl1): MIR056 in Main hid the producer SEM410 on an opaque call result field return.',
        'Fixed by b5d8efefe: MirLowering.materializeFreshTokenProjection reads in place a level the pattern owner cannot '
        'decompose; corpus fail/borrow-core/opaque-call-result-field-return SEM410, run/borrow-core/view-struct-call-result-token-field 42.',
        ['current-execution-in-ledger', 'variant:located-diagnostic'], MEMBERS, 'MIR056',
        {'id': 'located-diagnostic', 'caseRefs': [], 'status': 'covered',
         'reason': 'corpus fail/borrow-core/opaque-call-result-field-return (SEM410 12:45); a census case for it is registered '
                   'by the integrated re-pin (BP-R77).'})
new_row('internal/view-replace-allocation-backed-holder-MIR062', 'internal-error', 'BORROW-PRECISION-001 RELATIONS (FN2)',
        'BP-R117 (a), BP-R134: `return a.Replace(take e)` with an allocation-backed payload (MutView[Holder], Holder holds a '
        'Box), and the two-token nested and bound exchanges, fail MIR062 "relation contract ... was not produced".',
        'Relation inference cannot state the backing of the referent content moved out of an input token (pointRead '
        'EntryOrigin through a view); FN2 PriorBackedBy with MirViewReplace entry-lineage inference is the repair. Probes '
        'roadmap/assessments/borrow-core-001/members/tv20-*-MIR062.buk (valid and scratch twins); fail closed today.',
        ['owning-repair-RELATIONS', 'variant:acceptance-runs'], MEMBERS, 'MIR062',
        {'id': 'acceptance-runs', 'caseRefs': [], 'status': 'open',
         'reason': 'The valid probes (members/tv20-*-MIR062.buk without -scratch) are accepted and run; the scratch twins stay rejected (BP-R134).'})

new_row('internal/imported-generic-pattern-lent-view-CMP001', 'internal-error', 'BORROW-CORE-001 TOTAL-VERIFY (carried, BP-R141)',
        'TV-19b: a consumer instantiation of an imported generic method with an unused `is` binding through `change self` '
        'fails CMP001 "pattern projection below a view has no lent view application" (was MIR022 on ffe430cce).',
        'TV-19 demands the lent view from ExecutionBodyDependencies.PatternProjections; the imported template HIR '
        '(HirFacts) names the subject by its value type, so the walk sees no view level and requests no MutView[payload]. '
        'Repair: HirFacts states the lent level of a subject reached through a view (or the projection records it), so the '
        'imported and source routes demand the same application. Fail closed today, never wrong code. Probe '
        'roadmap/assessments/borrow-core-001/members/tv19b-imported-generic-change-receiver-unused-binding-CMP001.',
        ['owning-repair-TOTAL-VERIFY', 'variant:both-library-modes'], MEMBERS, 'CMP001',
        {'id': 'both-library-modes', 'caseRefs': [], 'status': 'open',
         'reason': 'The probe is accepted and runs 42 in source-path and published-artifact library modes.'})

kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
census['provisionalAccounting']['candidateSourceRowsByKind'] = dict(sorted(kinds.items()))
census['provisionalAccounting']['canonicalCases'] = len(census['cases'])

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
print('\n'.join(report))
