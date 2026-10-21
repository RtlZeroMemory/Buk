"""BORROW-FINAL-INTEGRATION-001: carried-residual census rows to the bar of final-review surface 3 F2/F6 (by script).

Run from the integration worktree root, then the BP-R77 re-pin
(`python roadmap/assessments/borrow-core-001/integration-census-repin.py 6383be76b --apply`):

    python roadmap/assessments/borrow-final-integration-001/final-s3-census.py

Every residual the landing carries to BORROW-CLOSEOUT-002 (owner instruction BP-R242) gets an open row in the
`residual` partition with a NEW verdict (the post-performance ledger refuses a REPAIR residual), a real reason that
names its ruling, case references where a tracked case shows the rejection, and the pinned unsafe twins that must stay
rejected. New cases are projected through `tools/borrow-matrix.ps1 census`. Also:
- `soundness/template-open-field-beside-allocation` is a repair (BP-R227/BP-R236 fixed it), not NEW;
- `integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201` is fixed (BP-R183) and stays open only for its S3
  observation anchor.
Idempotent; recomputes the provisional accounting.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
TRIGGER = 'BORROW-FINAL-INTEGRATION-001 final-review surface 3 F6 (BP-R221, BP-R242)'
SPRINT = 'BORROW-CLOSEOUT-002'
WORK = '.buk/final-s3-census'
EB_PROBES = 'roadmap/assessments/borrow-final-integration-001/probes/'

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []


def twin(case, distinction):
    return {'caseId': case, 'mechanism': None, 'distinction': distinction, 'reviewed': False}


def carry(key, member, reason, refs=(), twins=(), gaps=None):
    row = rows[key]
    owner = SPRINT + ' ' + member
    text = reason + ' Carried to ' + SPRINT + ' ' + member + ' (owner instruction BP-R242). Record: ' + RECORD + '.'
    if row['mechanism'].get('trigger') == TRIGGER and row['owner'] == owner:
        return
    earlier = row['mechanism'].get('reason', '')
    row['mechanism'] = {'verdict': 'NEW', 'reason': text + (' Earlier reason: ' + earlier if earlier else ''),
                        'trigger': TRIGGER, 'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    if row['mechanism']['stdImpact'] == 'not yet adjudicated':
        row['mechanism']['stdImpact'] = 'none'
    row['owner'] = owner
    row['partition'] = 'residual'
    for ref in refs:
        if ref not in row['caseRefs']:
            row['caseRefs'].append(ref)
    known = {item['caseId'] for item in row['unsafeTwinRefs']}
    for case, distinction in twins:
        if case not in known:
            row['unsafeTwinRefs'].append(twin(case, distinction))
    if gaps is not None:
        row['openGaps'] = gaps
    report.append('carried ' + key)


def add(key, kind, row_kind, member, reason, refs=(), twins=(), description=''):
    if key in rows:
        return
    row = {
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': RECORD, 'historicalDescription': description,
                         'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': kind, 'rowKind': row_kind,
        'caseRefs': list(refs), 'historicalPins': [], 'contractArgument': None,
        'unsafeTwinRefs': [twin(case, distinction) for case, distinction in twins],
        'partition': 'residual', 'owner': SPRINT + ' ' + member,
        'mechanism': {'verdict': 'NEW', 'reason': reason + ' Carried to ' + SPRINT + ' ' + member
                      + ' (owner instruction BP-R242). Record: ' + RECORD + '.',
                      'trigger': TRIGGER, 'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['carried-' + SPRINT], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': subprocess.run(['git', 'rev-parse', 'HEAD'], capture_output=True,
                                                          text=True, check=True).stdout.strip(),
                             'sourceChanges': True,
                             'baseTree': subprocess.run(['git', 'rev-parse', 'HEAD^{tree}'], capture_output=True,
                                                        text=True, check=True).stdout.strip()},
        'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [key],
                          'reason': 'Carried residual added by the final review (surface 3 F6).',
                          'reviewEvidence': None},
        'historicalObservations': []}
    census['rows'].append(row)
    rows[key] = row
    report.append('added row ' + key)


GAPS = ['carried-' + SPRINT]

carry('backlog/FR-05', 'C5 (BORROW-CALLABLE-RETENTION-001)',
      'BP-R221: a closure that stores its Take input into a list it captures by Change retains into its '
      'environment, and a callable type states no retention, so the call site cannot see it (SEM359). Callable '
      'retention facts are a new mechanism, not a repair inside today\'s contract.',
      refs=['tests/corpus/fail/memory-safety/carried-loan-closure-environment-retains.buk'],
      twins=[('tests/corpus/fail/relations/el1-callable-adopted-closure-conflict.buk',
              'an adopted closure keeps every exclusive-capable source loaned while its result lives (SEM202)')],
      gaps=GAPS)
carry('backlog/FR-06', 'C5 (BORROW-CALLABLE-RETENTION-001)',
      'BP-R221: a consumed `func take` environment is not read as a transfer source, because callers cannot follow '
      'a closure\'s captures into its result, so the result needs stated facts (SEM357). Callable transfer facts are '
      'a new mechanism.',
      refs=['tests/corpus/fail/memory-safety/take-transfer-callable-environment.buk'],
      twins=[('tests/corpus/fail/memory-safety/take-transfer-callable-parameter.buk',
              'a callable type\'s Take parameter is a transfer source: the result keeps the argument\'s loan (SEM202)')],
      gaps=GAPS)
for key in ('backlog/IE-40', 'qualification-residual/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk',
            'live-matrix-mark/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk'):
    carry(key, 'C5 (BORROW-CALLABLE-RETENTION-001)',
          'BP-R221: a closure failing with a borrow needs failure facts on callable types (decision FR1 covers '
          'functions and interface methods only); the borrowed failure value stays rejected.',
          twins=[('tests/borrow-matrix/g1c/ie40-scope-fail-span-escape.buk',
                  'the failure span escaping the Scope stays rejected')],
          gaps=GAPS)
carry('precision/element-backing-container-upper-bound', 'C1 (BORROW-ELEMENT-BACKING-001)',
      'BP-R230: element backing EB(C) is a new tracked body fact; T2.12c reads the container backing, an upper '
      'bound that rejects exchanged-out values valid outside the scratch region (pv r01..r21, a02-a04, c02).',
      refs=[EB_PROBES + 'eb-pv-r01-direct-store-valid.buk', EB_PROBES + 'eb-pv-r10-helper-return-replace-then-put-valid.buk'],
      twins=[('tests/corpus/fail/borrow-core/bp-r211-eb3-token-write-moved-out.buk',
              'a temp Box written through a derived token and moved out stays rejected (SEM329)'),
             ('tests/corpus/fail/borrow-core/bp-r211-eb4-helper-put-write-moved-out.buk',
              'a helper Put of a temp value moved out stays rejected'),
             ('tests/corpus/fail/borrow-core/bp-r179-q01-view-struct-let-bound.buk',
              'the BP-R179 q01 view-struct exchange stays rejected')],
      gaps=GAPS)
carry('precision/is-bound-payload-reborrow-backing', 'C1 (BORROW-ELEMENT-BACKING-001)',
      'BP-R232: acceptance of the `is`-bound payload reborrow needs element or payload backing (new fact); today a '
      'located SEM351 (was MIR061).',
      twins=[('tests/corpus/fail/borrow-closeout/var-holder-box-get-write-while-bound.buk',
              'replacing the holder while the `is` binding of its Box lives stays SEM202')],
      gaps=GAPS)
carry('false-rejection/BB2/partial-move-reclaim', 'C6 (PARTIAL-MOVE-RECLAIM-001)',
      'BP-R103/BP-R141: moving a field out of a taken owner whose other fields own storage needs path-sensitive '
      'carriers (PARTIAL-MOVE), a new mechanism; today SEM207.',
      twins=[('tests/corpus/fail/control/fallible-take-discard-field.buk',
              'a discard of a field is no discard of the owner (the whole-owner rule) and stays SEM174')],
      gaps=GAPS)
carry('false-rejection/keep3-aggregate-token-retention-sem174', 'C6 (PARTIAL-MOVE-RECLAIM-001, part B)',
      'BP-R200: a write token inside a taken aggregate is not visible to the callee, so Keep3\'s store is rejected '
      'fail-closed (SEM174); general disposition tracking is a new mechanism.',
      twins=[('tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-scratch.buk',
              'the scratch-allocated list carried through the held token stays SEM329'),
             ('tests/corpus/fail/control/fallible-take-retention-mutview.buk',
              'the BP-R61 mutable-alias retention stays SEM174')],
      gaps=GAPS)
carry('plan-disposition/Precision queue: overwritten-carrier/reassignment survivors (rr23/PP-04)',
      'C4 (BORROW-TOKEN-OVERWRITE-001)',
      'BA16b (BP-R167), BP-R221: overwriting a whole write-token local transfers its view restrictions to the '
      'carriers of its loans; a dependency transfer at the overwrite is a new solver fact. Today SEM202.',
      refs=['roadmap/assessments/borrow-re-review-2026-09-probes/rr23-token-var-reassigned-old-reborrow.buk'],
      twins=[('tests/corpus/fail/memory-safety/g4b-r6-nested-token-overwrite-inside.buk',
              'a token reborrowed out of a holder\'s case payload stays a reborrow of the held token (SEM202)')],
      gaps=GAPS)
for key in ('precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk',
            'precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk',
            'precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk'):
    carry(key, 'C3 (BORROW-TEMPLATE-PART-FLOW-001)',
          'BP-R222 (correction of BP-R221 for PLACES S2): a per-part value-flow pass over template bodies is a new '
          'mechanism; EL1\'s coarse reading of a template result that mentions its type parameters is today\'s '
          'contract, under which this SEM202 is by contract.',
          twins=[('tests/corpus/fail/relation-completion/parametric-tuple-swap-part-outlived.buk',
                  'the part that really outlives its source stays SEM202'),
                 ('tests/corpus/fail/relation-completion/parametric-method-part-outlived.buk',
                  'the method form whose part outlives its source stays SEM202')],
          gaps=GAPS)
carry('false-rejection/source-free-undescribed-template-own-backing', 'C2 (BORROW-TEMPLATE-DEFERRED-PATHS-001)',
      'BP-R235/BP-R236: a precompiled generic function whose result has its own facts and holds an open-typed '
      'element with no nameable source publishes no contract, so a valid source-free use is SEM358; a mixed '
      'contract form (own facts plus deferred paths) is a new mechanism and needs a format step.',
      refs=['roadmap/assessments/borrow-closeout-001/probes/sf-open-element-pair-valid'],
      twins=[('tests/borrow-matrix/closeout-b/sf-open-element-pair-escape',
              'the source-free Pair escape stays rejected in both library modes'),
             ('tests/corpus/fail/borrow-closeout/open-element-pair-field-scratch-escape.buk',
              'the single-package Pair escape stays SEM351')],
      gaps=GAPS)
add('residual/explain-e13-pricing', 'experiment', 'production-experiment', 'C9',
    'EXPLAIN E13 (BP-R141): the timed like-route N>=5 window (fresh versus build-then-explain) needs the quiet gate '
    'protocol; its counters are done (E8: equal work, zero accepted recomputes). A measurement, carried.',
    description='EXPLAIN member record row E13, carried as a NEW measurement.')
add('residual/joins-class-d-retention-into-token-referent', 'false-rejection', 'production', 'C7',
    'FN3 class D (BP-R114 left it open; JOINS design joins-d-b0.md): a callee storing through a write token held '
    'inside a Take or Look input needs a retention target at a token path, a new admitted boundary fact; the valid '
    'forms are SEM351.',
    twins=[('tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-scratch.buk',
            'the scratch-region value stored through the held token stays SEM329')],
    description='JOINS class D: retention into a token\'s referent.')

# The diagnostic register (final-review surface 2 F6): diagnostic quality only, no verdict changes, each its own row.
DIAG_REASON = ' Diagnostic quality only (the verdict is right); carried under BP-R221.'
carry('diagnostic/sf-default-body-application-unlocated', 'C9 (BORROW-DIAG-REPORT-SPANS-001)',
      'Re-adjudicated (final-review surface 2 F6a): the source-free application of an imported default body reports '
      'SEM358 without the generic-function anchor and names "a closure"; WITNESS did not locate it before the '
      'landing.' + DIAG_REASON, gaps=GAPS)
carry('backlog/DQ-14', 'C9 (BORROW-DIAG-REPORT-SPANS-001)',
      'DQ-14: SEM117 versus SEM125 for one aliasing shape (the code chosen depends on the stage that finds it).'
      + DIAG_REASON, gaps=GAPS)
carry('diagnostic/g4b2b3-fail-change-param-aggregate-unlocated', 'C9 (BORROW-DIAG-REPORT-SPANS-001)',
      'Re-described (final-review surface 2 F6e): the SEM202 is located at the `F(change h) catch` expression, not at '
      'the conflicting call `W(e.Span)` on that line; the corpus mirror pins the position.' + DIAG_REASON, gaps=GAPS)
add('diagnostic/bp-r211-retention-token-and-call-unnamed', 'diagnostic-stage', 'production',
    'C9 (BORROW-DIAG-REPORT-SPANS-001)',
    'BP-R211: since the derived-write join, the SEM351 report on scratch-claim-container-token-claim-call no longer '
    'names the write token and the Move call that carried the retention (BorrowDiagnosticTests pins the reduced '
    'report).' + DIAG_REASON,
    description='BorrowDiagnosticTests "scratch escape retained through a write token" re-pin (integration record).')
add('diagnostic/bp-r232-reborrow-escape-wording', 'diagnostic-stage', 'production', 'C9 (BORROW-DIAG-REPORT-SPANS-001)',
    'BP-R232: the located SEM351 at an unpreserved backing loan says the payload escapes into storage, a result or a '
    'failure, though nothing escapes (a11, fail/borrow-core/bp-r232-var-holder-box-get-is: `g` is an i32); the text '
    'must name the lost backing instead.' + DIAG_REASON,
    refs=['tests/corpus/fail/borrow-core/bp-r232-var-holder-box-get-is.buk'],
    description='Final-review surface 2 F6d.')
add('diagnostic/defer-reset-primary-span', 'diagnostic-stage', 'production', 'C9 (DIAG-INLINE-ORIGIN-001)',
    'Final-review surface 2 F3: an invalidation inside a bare block\'s `defer` puts the SEM202 primary span (and the '
    'borrow span) on `let borrowed = Borrow(cell);` instead of the reset: the bare block records no statement '
    '(MirLowering.blockStatements, IO-4), so the nearest-source-point fallback lands on the previous statement. The '
    'ExplainBorrowGoldenTests defer goldens pin the current output.' + DIAG_REASON,
    description='ExplainBorrowGoldenTests defer goldens (re-pinned at the integration).')
add('diagnostic/io-1-inline-call-origins', 'diagnostic-stage', 'production', 'C9 (DIAG-INLINE-ORIGIN-001)',
    'DIAG IO-1/IO-A: per-value origins of inline calls and BA13 panic-free operations need an origin record; the '
    'original columns of the BA13 relabelled fixtures are not restored.' + DIAG_REASON,
    description='BORROW-WITNESS-001 DIAG record rows IO-1, IO-A.')
add('diagnostic/d3-6-prj032-attribution-shape-2', 'diagnostic-stage', 'production', 'C9 (DIAG-INLINE-ORIGIN-001)',
    'DIAG D3-6 shape 2: a genuine located binder error is not kept beside PRJ032 for canonical Std packages.'
    + DIAG_REASON,
    description='BORROW-WITNESS-001 DIAG record row D3-6.')
add('diagnostic/j-renderer-pins-removed', 'diagnostic-stage', 'production', 'C9 (BORROW-DIAG-REPORT-SPANS-001)',
    'BP-R192 removed DIAG\'s joins-o1/o5/o6 fail copies and their three renderer Theory rows (J-1, J-5, J-6) when '
    'JOINS stage 2 admitted o5/o6; the renderer code those rows exercised has no pin of its own.' + DIAG_REASON,
    description='BP-R192 git rm of joins-o1/o5/o6.')

add('diagnostic/bp-r144-per-arm-forged-input-pins', 'diagnostic-stage', 'production', 'C9 (BORROW-DIAG-REPORT-SPANS-001)',
    'BP-R144: the unlocated suspension-conflict arms (ContextRequirement to UnprovenCrossingRequirement; NoSuspend, '
    'RetainedSharedBacking and ClosureEnvironment to UnwitnessedBorrowConflict) have no forged-input pin per arm '
    '(final-review surface 2 F8).' + DIAG_REASON,
    description='Final-review surface 2 F8.')

row = rows['soundness/template-open-field-beside-allocation']
if row['mechanism']['verdict'] != 'REPAIR':
    row['mechanism'] = {'verdict': 'REPAIR',
                        'reason': ('Fixed inside the programme by BP-R227 and BP-R236 (TEMPLATE-RESULT1): a generic '
                                   'result with its own facts that holds an open-typed element publishes a contract '
                                   'only when every such element has a nameable source; the Pair, tuple and enum '
                                   'escapes are located SEM351 and the storage twins run 42. Earlier reason: '
                                   + row['mechanism']['reason']),
                        'trigger': 'BORROW-FINAL-INTEGRATION-001 final-review surface 3 F6',
                        'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    row['openGaps'] = ['current-execution-in-ledger']
    report.append('relabelled soundness/template-open-field-beside-allocation')

row = rows['integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201']
if 'final-review surface 3 F2' not in row['mechanism']['reason']:
    row['mechanism']['reason'] += (' Fixed by BP-R183 (final-review surface 3 F2): CleanupExportTrustTests "an '
                                   'exported cleanup of a type MustDrop by its fields imports and runs" passes; no '
                                   'longer a named limit. Open only for its S3 observation anchor.')
    row['openGaps'] = ['current-execution-in-ledger']
    report.append('BKI201 fixed')

# Twins name their row's owner (the ledger's twin-mechanism rule).
for each in census['rows']:
    for item in each['unsafeTwinRefs']:
        if item['mechanism'] != each['owner']:
            item['mechanism'] = each['owner']

# New cases through the borrow-matrix census projection.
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
        if fresh['kind'] == 'file' and path.startswith('tests/corpus/'):
            command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                       + os.path.basename(path)[:-4][:30] + '"')
        else:
            command = 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output ' + WORK + '/replay'
        census['cases'].append({
            'id': path, 'kind': fresh['kind'], 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': command, 'route': 'source', 'execution': None})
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
print('\n'.join(report) if report else 'no change')
