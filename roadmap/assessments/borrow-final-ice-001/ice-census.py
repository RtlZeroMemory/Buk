"""BORROW-FINAL-ICE-001: the two BP-R257 (c) internal-error rows (unassigned), by script.

Run from the worktree root:

    python roadmap/assessments/borrow-final-ice-001/ice-census.py

Adds `internal-error/binder-parallel-replay-duplicate-type` (lane C, BINDER-PARALLEL-REPLAY-001) and
`internal-error/closure-env-associated-constraint-HIR023` (lane G, CLOSURE-ENV-CONSTRAINTS-001): both reproduce
identically on landed main 6560eba58 in an owner the programme never touched (rulings BP-R257 (c), BP-R257f),
fail closed, no wrong-code twin. Their probes are projected through `tools/borrow-matrix.ps1 census`.
Also adds the programme-owned false-rejection row `false-rejection/generic-use-policy-discharged-list-SEM164`
(BP-R257g triage; BORROW-CLOSEOUT-002 C6). Idempotent; recomputes the provisional accounting.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-ice-001/README.md'
WORK = '.buk/ice-census'
PROBES = 'roadmap/assessments/borrow-final-ice-001/probes/'

ROWS = [
    {
        'key': 'internal-error/binder-parallel-replay-duplicate-type',
        'case': PROBES + 'binder-parallel-replay-span-open-item.buk',
        'ids': ['CMP001'],
        'owner': 'lane C BINDER-PARALLEL-REPLAY-001 (parallel body binding: BinderNodes.mergeTask/replayCore)',
        'description': ('Reviewer rev-closeout-b-2 r4 P3-1 (fw-storage): a template FillView[I](change iterator: I, change '
                        'items: List[I.Item]): Span[I.Item] fails I.Error, fresh cache, both verification modes: CMP001 '
                        'System.ArgumentException "An item with the same key has already been added. Key: TypeId 231" at '
                        'LayerMap.Add <- BinderNodes.replayCore (applyEntry) <- mergeTask.'),
        'reason': ('Pre-existing outside the programme (BP-R257 (c)): identical CMP001 on landed main 6560eba58 and on '
                   'FINAL-INT d23d90e63, both modes (main reproduction: F:/Buk-worktrees/cb3-bisect at 6560eba58, the '
                   'probe built with bukc build --locked and a fresh BUK_CACHE_DIR); BinderNodes.fs and LayerTable.fs '
                   'have no commit in 6560eba58..d23d90e63. With BUK_JOBS=1 the program binds: main SEM351 @60:23 '
                   'both modes; FINAL-INT internal MIR062 before BP-R257e, native 42 and oracle build 42 after it. '
                   'So the fault is the parallel merge replaying a created entry its target already holds. '
                   'Fail-closed, no wrong-code twin. Follow-up: roadmap/slices/BINDER-PARALLEL-REPLAY-001.md. '
                   'Record: ' + RECORD + '.'),
        'gap': 'repair-owner-BINDER-PARALLEL-REPLAY-001',
    },
    {
        'key': 'internal-error/closure-env-associated-constraint-HIR023',
        'case': PROBES + 'closure-env-associated-constraint.buk',
        'ids': ['HIR023'],
        'owner': 'lane G CLOSURE-ENV-CONSTRAINTS-001 (closure environment templates, generic application metadata)',
        'description': ('Reviewer rev-closeout-b-2 r4 P3-2 (lendc-mutate): a scoped func take() closure capturing '
                        '`take item: I.Item` inside a generic body, both verification modes: HIR023 invalid generic '
                        'type application metadata: associated constraint #235 slot=#120 subject=#234 interface=#11.'),
        'reason': ('Pre-existing outside the programme (BP-R257 (c), BP-R257f): identical HIR023 on landed main '
                   '6560eba58 and on FINAL-INT d23d90e63, both modes (main reproduction: F:/Buk-worktrees/cb3-bisect). '
                   'Suspected site (a reading, not a reproduction): ClosureBinding.environmentHeader builds the '
                   "environment template with Constraints = [], so the environment parameter's .Item application "
                   "carries no Iterator constraint. The programme's seven ClosureBinding.fs commits (5a00448ef, "
                   '7bbaea4bc, 2d7a6650a, 655190eaa, c2de280ba, merges 9d90febe3 and 54b959aa9) change only the '
                   'capture-demand walker (CaptureDemand.NameOrigin, raiseDemand, the token-write capture mode) and '
                   'capture origin ranges; environmentHeader/environmentDefinition and the HirTypes associated '
                   'constraint check are byte-unchanged in the range. Fail-closed, no wrong-code twin. Follow-up: '
                   'roadmap/slices/CLOSURE-ENV-CONSTRAINTS-001.md. Record: ' + RECORD + '.'),
        'gap': 'repair-owner-CLOSURE-ENV-CONSTRAINTS-001',
    },
    {
        'key': 'false-rejection/generic-use-policy-discharged-list-SEM164',
        'case': PROBES + 'generic-use-policy-discharged-list.buk',
        'ids': ['SEM164'],
        'kind': 'false-rejection', 'rowKind': 'production', 'partition': 'programme-owned',
        'owner': 'BORROW-CLOSEOUT-002 C6 (BodyBinding.ownedDispositionQuery, the BF-G3 policy-discharged List root)',
        'description': ('BP-R257g triage (FINAL-ICE): `func Eat[T](take a: List[T]): i32 requires T: MustDrop { use x = '
                        'take a; return 42; }` is rejected SEM164 "use requires a MustDrop initializer" in both '
                        'verification modes, while the concrete twin `func Eat(take a: List[Resource])` with the same '
                        'body runs 42 (native and oracle build).'),
        'reason': ('Pre-existing false rejection (identical on main 6560eba58 and d23d90e63, both modes) of the '
                   'permission CLOSEOUT-A a64688df2 narrowed: ownedDispositionQuery reads a policy-discharged List of a '
                   'MustDrop-scope payload as needing no disposition, so `use` refuses it as an initializer. After '
                   'BP-R257g a generic body disposes of a Take List[T] only by transfer (return, forward with take, '
                   'store). Repair: admit `use` of a policy-discharged List root (MIR registers such a storage-owner '
                   'root). Not fixed now (coordinator, 22 October 2026). Record: ' + RECORD + '.'),
        'gap': 'false-rejection-BORROW-CLOSEOUT-002-C6',
        'trigger': 'BP-R257g (FINAL-ICE MIR055 triage, 22 October 2026)',
        'applicability': 'Pre-existing false rejection of a programme-changed permission; carried to BORROW-CLOSEOUT-002 C6.',
    },
    {
        'key': 'diagnostic/generic-return-take-list-without-visible-take-SEM120',
        'case': PROBES + 'generic-return-take-list-without-visible-take.buk',
        'ids': ['SEM120'],
        'kind': 'diagnostic-stage', 'rowKind': 'production', 'partition': 'programme-owned',
        'owner': 'BORROW-CLOSEOUT-002 C6 (BodyBinding visible-take checks asking isMustDrop with the BF-G3 root permission)',
        'description': ('BP-R257h review F3 (rev-places-s3): `func Pass[T](take a: List[T]): List[T] requires T: MustDrop '
                        '{ return a; }` is accepted (native 42) in both verification modes, while the concrete twin '
                        '`func Pass(take a: List[Resource]): List[Resource] { return a; }` is SEM170 + SEM120 (the visible '
                        '`take` rule).'),
        'reason': ('Pre-existing (main 6560eba58 accepts it too): the visible-take checks of BodyBinding read the value '
                   'type through isMustDrop, whose BF-G3 policy-discharged List root permission treats a generic '
                   'List[T] (T: MustDrop) as needing no visible transfer. The ownership is moved correctly (it runs 42); '
                   'what is missing is the language rule that the move is visible. Repair: the visible-take checks ask '
                   'the unexempted query (incomingRequiresDisposition) for a Take parameter. Not fixed now (BP-R257h). '
                   'Record: ' + RECORD + '.'),
        'gap': 'language-rule-BORROW-CLOSEOUT-002-C6',
        'trigger': 'BP-R257h (review rev-places-s3 F3, 22 October 2026)',
        'applicability': 'Pre-existing missing language-rule diagnostic of a programme-changed permission; carried to BORROW-CLOSEOUT-002 C6.',
    },
]


def git(*args):
    return subprocess.run(['git', *args], check=True, capture_output=True, text=True).stdout.strip()


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

for spec in ROWS:
    key = spec['key']
    if key in rows:
        continue
    census['rows'].append({
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': RECORD, 'historicalDescription': spec['description'],
                         'historicalTree': None, 'historicalDiagnosticIds': spec['ids']},
        'censusKind': spec.get('kind', 'internal-error'), 'rowKind': spec.get('rowKind', 'internal-error'),
        'caseRefs': [spec['case']], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
        'partition': spec.get('partition', 'unassigned'), 'owner': spec['owner'],
        'mechanism': {'verdict': 'REPAIR', 'reason': spec['reason'],
                      'trigger': spec.get('trigger', 'BP-R257 (c) (FINAL-ICE four-cell table, 21 October 2026)'),
                      'stdImpact': 'none'},
        'status': 'open', 'openGaps': [spec['gap']], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', 'HEAD'), 'sourceChanges': True,
                             'baseTree': git('rev-parse', 'HEAD^{tree}')},
        'applicability': {'state': 'pending', 'candidateKind': spec.get('kind', 'internal-error'), 'censusRefs': [key],
                          'reason': spec.get('applicability', 'Fail-closed internal error outside the programme '
                                             '(BP-R257 (c)); carried to its follow-up slice, not a closeout row.'),
                          'reviewEvidence': None},
        'historicalObservations': []})
    rows[key] = census['rows'][-1]
    report.append('added row ' + key)

known = {case['id'] for case in census['cases']}
wanted = sorted({ref for each in census['rows'] for ref in each['caseRefs']}
                | {item['caseId'] for each in census['rows'] for item in each['unsafeTwinRefs']})
new_paths = [path for path in wanted if path not in known and os.path.exists(path)]
missing = [path for path in wanted if path not in known and not os.path.exists(path)]
assert not missing, missing
if new_paths:
    os.makedirs(WORK, exist_ok=True)
    with open(WORK + '/new-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + new_paths[0]
                    + ' -CensusPaths ' + WORK + '/new-paths.json -Output ' + WORK + '/new-projection.json'],
                   check=True, capture_output=True)
    with open(WORK + '/new-projection.json', encoding='utf-8-sig') as handle:
        fresh_cases = {case['id']: case for case in json.load(handle)['cases']}
    for path in new_paths:
        fresh = fresh_cases[path]
        census['cases'].append({
            'id': path, 'kind': fresh['kind'], 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output ' + WORK
                                    + '/replay'),
            'route': 'source', 'execution': None})
        report.append('new case ' + path)

accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
accounting['canonicalCases'] = len(census['cases'])
open_rows = [each for each in census['rows'] if each['applicability']['state'] != 'non-census'
             and each['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(open_rows)
accounting['linkedOpenObligationIds'] = len({link for each in open_rows for link in each['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for each in census['rows'] if each['applicability']['state'] == 'non-census')
kinds = {}
for each in census['rows']:
    kinds[each['censusKind']] = kinds.get(each['censusKind'], 0) + 1
accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0) for kind in accounting['candidateSourceRowsByKind']}
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for each in census['rows'] if each['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report) or 'no change')
