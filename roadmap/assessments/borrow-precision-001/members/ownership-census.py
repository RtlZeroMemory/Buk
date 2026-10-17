"""OWNERSHIP member census update (BORROW-PRECISION-001; rulings BP-R77, BP-R94, BP-R103, BP-R112).

Run from the worktree root:
    python roadmap/assessments/borrow-precision-001/members/ownership-census.py ffe430cce

1. Moves the case pins of the cells this member flips from fail/ to run/ (the case keeps its row
   links; observations made on the old input move to historicalObservations).
2. Re-pins every census sourceFiles hash and every case pin whose file changed since the base, via
   the borrow-matrix census projection (`tools/borrow-matrix.ps1 census`), never by hand. A drifted
   file must be in `git diff --name-only <base>`.
3. Adjudicates the rows this member's tasks own (mechanism verdict, reason, trigger, flipped pins).
   contractRepair (with the member review evidence) is added after the member review.
4. Adds the open row internal-error/generic-payload-projection-change-receiver-MIR022 (BP-R112, owner
   Sprint 2 TOTAL-VERIFY).
5. Recomputes the accounting counters.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-precision-001/members/ownership.md'
TRIGGER = 'BORROW-PRECISION-001 OWNERSHIP (Sprint 4)'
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
base_rows = {row['id']: row for row in json.loads(git('show', base + ':' + CENSUS))['rows']}
cases = {case['id']: case for case in census['cases']}
report = []

# 1. Moved pins.
MOVED = {
    'tests/corpus/fail/memory-safety/c10-evidence-limit-' + name + '.buk':
        'tests/corpus/run/memory-safety/c10-evidence-limit-' + name + '.buk'
    for name in ['complement', 'intervening-block', 'intervening-loop', 'match-guard']}
MOVED.update({
    'tests/corpus/fail/control/' + name + '.buk': 'tests/corpus/run/control/' + name + '.buk'
    for name in ['discard-take-parameter-before-failure', 'discard-take-parameter-mixed-paths',
                 'fallible-take-use-constructor-result-owner', 'fallible-take-use-handed-back-owner',
                 'fallible-take-use-handed-back-owner-mutex']})
# The BP-R61 open row moves from run/ to fail/ (SEM174 at each Save*).
MOVED['tests/corpus/run/control/fallible-take-mutable-alias-open-row.buk'] =     'tests/corpus/fail/control/fallible-take-mutable-alias-open-row.buk'


def rename(value):
    return MOVED.get(value, value)


for old, new in MOVED.items():
    case = cases.get(old)
    if case is None:
        continue
    case['id'] = case['path'] = new
    case['reproductionCommand'] = case['reproductionCommand'].replace(old, new)
    cases[new] = cases.pop(old)
    report.append('moved case ' + old + ' -> ' + new)
for row in census['rows']:
    row['caseRefs'] = [rename(ref) for ref in row['caseRefs']]
    for twin in row['unsafeTwinRefs']:
        twin['caseId'] = rename(twin['caseId'])
    for variant in row.get('requiredVariants', []):
        variant['caseRefs'] = [rename(ref) for ref in variant['caseRefs']]
    for observation in row['observations'] + row.get('historicalObservations', []):
        observation['caseId'] = rename(observation['caseId'])

# 2a. Source files.
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])

# 2b. Test-method cases keep their method identity; a changed file is re-pinned.
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed:
        current = sha(case['path'])
        if case['sourceSha256'] != current or case['inputSha256'] != current:
            case['sourceSha256'] = case['inputSha256'] = current
            report.append('method ' + case['id'])

# 2c. File and package cases through the borrow-matrix census projection.
renamed_new = set(MOVED.values())
PROBES = 'roadmap/assessments/borrow-precision-001/members/probes/'
PROBE_CASES = [PROBES + 'mir022-' + name + '.buk' for name in ['is-binding', 'match-binding', 'nested-branch']]
# The FR1 S3 limitation pin, the case of the carried PARTIAL-MOVE row (review F3).
PARTIAL_PIN = 'tests/corpus/fail/recursive-storage/is-take-field-storage-sibling.buk'
projected_paths = sorted({case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (case['path'] in changed or case['path'] in renamed_new
                                                                or any(path.startswith(case['path'].rstrip('/') + '/')
                                                                       for path in changed))} | set(PROBE_CASES) | {PARTIAL_PIN})
os.makedirs('.buk/ownership-census', exist_ok=True)
with open('.buk/ownership-census/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
if projected_paths:
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                    + ' -CensusPaths .buk/ownership-census/census-paths.json'
                    + ' -Output .buk/ownership-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/ownership-census/census-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
else:
    projected = {}
for case in census['cases']:
    if case['id'] in projected and case['kind'] != 'test-method':
        fresh = projected[case['id']]
        if any(case[field] != fresh[field] for field in ['inputSha256', 'sourceSha256', 'header']):
            old_input = case['inputSha256']
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[field]
            report.append('case ' + case['id'])
            for row in census['rows']:
                moved = [obs for obs in row['observations'] if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = [obs for obs in row['observations'] if obs not in moved]
                    row.setdefault('historicalObservations', []).extend(moved)
                    report.append('  observations to history ' + row['id'] + ' (' + str(len(moved)) + ')')


# 2d. The MIR022 probes are new retained file cases of the new row (BP-R112).
for probe in PROBE_CASES:
    if probe not in cases:
        fresh = projected[probe]
        case = {'id': probe, 'kind': 'file', 'path': probe, 'variant': 'retained',
                'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
                'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~BorrowBaselineLedgerTests"',
                'route': 'source', 'execution': None}
        census['cases'].append(case)
        cases[probe] = case
        report.append('new case ' + probe)


if PARTIAL_PIN not in cases:
    fresh = projected[PARTIAL_PIN]
    case = {'id': PARTIAL_PIN, 'kind': 'file', 'path': PARTIAL_PIN, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~is-take-field-storage-sibling"',
            'route': 'source', 'execution': None}
    census['cases'].append(case)
    cases[PARTIAL_PIN] = case
    report.append('new case ' + PARTIAL_PIN)


# 3. Adjudications.
def adjudicate(key, verdict, reason, flipped, gaps=None):
    row = rows[key]
    text = reason + ' Flipped pins: ' + (', '.join(flipped) if flipped else 'none') + '. Record: ' + RECORD + '.'
    earlier = row['mechanism']['reason'].split(' Earlier reason: ')[-1]
    row['mechanism'] = {'verdict': verdict, 'reason': text + ' Earlier reason: ' + earlier,
                        'trigger': TRIGGER, 'stdImpact': 'none'}
    if gaps is not None:
        # The base row's gaps stay (a gap closes only with its own evidence, at re-census); this
        # member adds its own.
        kept = base_rows[key]['openGaps'] if key in base_rows else row['openGaps']
        row['openGaps'] = kept + [gap for gap in gaps if gap not in kept]
    report.append('adjudicated ' + key)


EC = 'tests/corpus/run/memory-safety/c10-evidence-limit-'
for name, effect in [
        ('match-guard', 'a match guard refines its arm on its true edge (binder SEM203, HIR044 and MIR agree)'),
        ('intervening-loop', 'a loop keeps the facts every back edge keeps (a fixpoint) and joins every exit after it'),
        ('intervening-block', 'a block keeps its exit facts'),
        ('complement', 'the false edge of an irrefutable test of a two-case union proves the other case, in the '
                       'binder, HIR and the MIR case-test edge (BP-R103); the cell uses `.Some(_)` because an unused '
                       'generic payload binding through `change self` is the open MIR022 row (BP-R112)')]:
    adjudicate('precision/tests/corpus/fail/memory-safety/c10-evidence-limit-' + name + '.buk', 'REPAIR',
               'Repaired by EMPTY-CASE-EVIDENCE-001 (ERA1 R2-10): ' + effect + '; run 42 natively and under '
               'poison-quarantine-v1, with its unsafe twins SEM203.', [EC + name + '.buk'],
               ['contract-repair-review-pending'])

adjudicate('internal/FALLIBLE-TAKE-RECLAIM-001', 'REPAIR',
           'FALLIBLE-TAKE-RECLAIM-001 under BB1 (ratified BP-R94): Reclaimed of TypeId for the explicit `_ = owner;` '
           'discard, derived independently by the binder, HIR (HIR049) and MIR (MIR057), projected as `k:` (the cohort step '
           'is the one format step of the integration) and preserved source-free. Join rows: (a) and (b) stay SEM174 (FALLIBLE-JOIN-DISPOSITION-001); '
           '(c) r4 runs 42; (d) r6 was the internal error MIR057 and now re-derives Committed(Count) because MIR reads '
           'the operands of a checked operation; a forged HIR Reclaimed is HIR049 and a forged imported Reclaimed '
           '(another type, a MustDrop owner) is MIR057.',
           ['tests/corpus/run/control/discard-take-parameter-before-failure.buk',
            'tests/corpus/run/control/discard-take-parameter-mixed-paths.buk',
            'tests/corpus/run/control/fallible-take-join-c-discard-without-failure-edge.buk',
            'tests/corpus/run/control/fallible-take-join-d-commit-in-expression.buk'],
           ['contract-repair-review-pending'])
for key, pin in [('fallible-join/c/r4', 'tests/corpus/run/control/fallible-take-join-c-discard-without-failure-edge.buk'),
                 ('fallible-join/d/r6', 'tests/corpus/run/control/fallible-take-join-d-commit-in-expression.buk')]:
    adjudicate(key, 'REPAIR', 'FALLIBLE-TAKE-RECLAIM-001 join row: runs 42 natively and under poison-quarantine-v1.',
               [pin], ['contract-repair-review-pending'])
adjudicate('false-rejection/BB1/fallible-take-use-handed-back-owner', 'REPAIR',
           'BB1 priority shape (BP-R87, BP-R94): `use x = Keep(take owner)` and `use x = T.Create(take owner)` with an '
           'infallible hand-back callee publish Discharged(cleanup of the registered value), derived identically by '
           'the binder, HIR and MIR; a fallible callee, a caller-local `change` argument, a `let` binding and a '
           'registration after the failure point stay SEM174.',
           ['tests/corpus/run/control/fallible-take-use-handed-back-owner.buk',
            'tests/corpus/run/control/fallible-take-use-handed-back-owner-mutex.buk',
            'tests/corpus/run/control/fallible-take-use-constructor-result-owner.buk'],
           ['contract-repair-review-pending'])
SOUND = rows['false-rejection/BB1/fallible-take-sound-false-rejections']
NOTE = (' OWNERSHIP (Sprint 4): BB1 as ratified covers Reclaimed and the hand-back use; these ten shapes still need '
        'the general owner-location analysis (where the owner ends up through a local or aggregate) and stay SEM174; '
        'recommended verdict NEW with a new owner, for the coordinator.')
if NOTE not in SOUND['mechanism']['reason']:
    SOUND['mechanism']['reason'] += NOTE
    report.append('noted ' + SOUND['id'])
adjudicate('integration-observation/BP-R61/mutable-alias-retention', 'REPAIR',
           'BP-R61 retention (CENSUS-TRIAGE P1 on FINAL-INT): an argument of any mode that carries write authority '
           '(OwnershipObligations.carriesWriteAuthority: a MutView, MutableSpan, Out slot, mutable pointer, callable or '
           'an aggregate holding one), is not rooted at a parameter and does not carry the owner itself may keep the '
           'taken owner, so the call is not its disposition, in FunctionSummaries/HirCallContracts retainsLocally and '
           'MirCallContracts retainedLocally. The probe and its mutview, mutviewtake, mutviewstruct and spanalias '
           'siblings are SEM174; the parameter-view twin runs 42. On ffe430cce the failure path of the probe ran 42 '
           'natively and in an oracle build with no violation (a false fact, the owner reclaimed once with the local '
           'array).',
           ['tests/corpus/fail/control/fallible-take-retention-' + name + '.buk'
            for name in ['mutview', 'mutviewtake', 'mutviewstruct', 'spanalias']]
           + ['tests/corpus/fail/control/fallible-take-mutable-alias-open-row.buk',
              'tests/corpus/fail/control/fallible-take-mutable-alias-aggregate-token.buk']
           + ['tests/corpus/run/control/fallible-take-retention-parameter-view.buk'],
           ['contract-repair-review-pending'])

GP = 'tests/corpus/fail/generics/generic-panic-edge-'
adjudicate('internal/GENERIC-PANIC-EDGE-001', 'REPAIR',
           'GENERIC-PANIC-EDGE-001 under BB3 (ratified BP-R94): on ffe430cce and on this branch gp01 and gp02 are the '
           'signature-level SEM095 at the call (never MIR055), a permitted `requires T: MustDrop` root held across a '
           'Panic edge is SEM170 at the definition, the panic-free permitted transfer runs 42, the generic Set, span and '
           'place overwrites keep SEM203/SEM149, and a source-free consumer keeps SEM095 (MustDropUseTests).',
           [GP + 'unbounded-pass.buk', GP + 'unbounded-drop.buk', GP + 'permitted-panic.buk',
            'tests/corpus/run/generics/generic-panic-edge-permitted-transfer.buk'],
           ['contract-repair-review-pending'])


# 4. New row (an `internal/` key is reserved for member stubs with required variants).
if 'internal/generic-payload-projection-change-receiver-MIR022' in rows:
    census['rows'].remove(rows.pop('internal/generic-payload-projection-change-receiver-MIR022'))
def new_row(key, kind, partition, owner, verdict, reason, trigger, refs, gaps, description,
            applicability='Found by the OWNERSHIP member (BP-R112).'):
    if key in rows:
        return
    row = {
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': RECORD, 'historicalDescription': description,
                         'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': kind, 'rowKind': 'production', 'caseRefs': refs, 'historicalPins': [],
        'contractArgument': None, 'unsafeTwinRefs': [], 'partition': partition, 'owner': owner,
        'mechanism': {'verdict': verdict, 'reason': reason, 'trigger': trigger, 'stdImpact': 'none'},
        'status': 'open', 'openGaps': gaps, 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': base,
                             'sourceChanges': True, 'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [key],
                          'reason': applicability, 'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(row)
    rows[key] = row
    report.append('new row ' + key)


new_row('internal-error/generic-payload-projection-change-receiver-MIR022', 'internal-error', 'programme-owned',
        'BORROW-CORE-001 TOTAL-VERIFY (Sprint 2)', 'REPAIR',
        'An unused payload binding of a case pattern through a generic `change self` receiver (`if self.Item is '
        '.Some(x)` with Item: Option[T]) is the internal error MIR022 on ffe430cce and on the OWNERSHIP branch; a '
        'match arm and a nested branch are the same, a used binding (control) runs. MirLowering.patternBindings types '
        'the projection through projectedType, which falls back to the bare payload type when the (MutView, [payload]) '
        'application is absent from the HIR type applications (absent only for an unused binding), and '
        'MirValueVerification rightly refuses it. Owner: the binder application discovery for bindings through a '
        'borrowed receiver, with the lowering fallback made fail-closed (cross-phase, BP-R112). Pinned by '
        'tests/Buk.Tests/BorrowBaselineLedgerTests.fs#soundness integration census probes retain today' "'" 's outcome.',
        'BORROW-CORE-001 TOTAL-VERIFY (Sprint 2)',
        [PROBES + 'mir022-is-binding.buk', PROBES + 'mir022-match-binding.buk', PROBES + 'mir022-nested-branch.buk'],
        ['owning-repair-TOTAL-VERIFY'], 'OWNERSHIP member trace (BP-R112).')

new_row('false-rejection/BB2/partial-move-reclaim', 'false-rejection', 'programme-owned',
        'BORROW-PRECISION-001 (successor PARTIAL-MOVE-RECLAIM-001)', 'NEW',
        'PARTIAL-MOVE-RECLAIM-001 under BB2 (ratified BP-R94): moving one storage field out of a taken owner whose '
        'other fields own storage (`node.Next is .Some(take b)` beside an owning `Data`) is rejected today (the FR1 S3 '
        'limitation, SEM207 at the pin). Not wrong code. It needs a NEW mechanism: a path-sensitive partially-moved '
        'state in the binder and HIR, the per-field hidden-local split in lowering (BP-R103 design, accepted with '
        'conditions) and exact field-wise reclaim in MIR. Carried from the OWNERSHIP member under BP-R103/BP-R141; '
        'not started on its branch.',
        TRIGGER, [PARTIAL_PIN], ['owning-repair-PARTIAL-MOVE-RECLAIM-001'],
        'OWNERSHIP member carry (BP-R141, review F3).',
        'Carried OWNERSHIP task (BP-R103, BP-R141; member review F3): the row is applicable and open.')

# 5. Accounting.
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
