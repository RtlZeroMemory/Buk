"""BORROW-CORE-001 integration: census adjudications that only the integrated tree can record.

Run from the integration worktree root, after the merges and before the integrated re-pin:

    python roadmap/assessments/borrow-core-001/integration-census-adjudicate.py

1. integration-observation/BP-R28/move-replace-slot-MIR032 (owner TOTAL-MIR): with TM-34 and
   EXITS's T2.12c both on this tree (BP-R123, BP-R146), the reduced probe is SEM351 in Production
   and shadow-assert (BorrowBaselineLedgerTests); c2, q1 and into-list are pinned SEM351 corpus cases,
   and returned-scratch-escape is the caller-side SEM351 @ 86:9 once Swap states its Replace-result
   upper bound (core-integration review P3-1, P3-2).
3. Integration re-owning and rows (core-integration review P2-2, P3-2, P3-4; BP-R187, BP-R188): the
   template row is TEMPLATE's repair; the other open REPAIR rows go to members named in BORROW-PRECISION-001's spec; the closure-capture row names
   capturedStoreRetentions and its unsafe twins; BP-R176 and the Replace-result two-atom imprecision
   get rows.
2. SOLVER's member-record adjudications (members/solver.md, "Census adjudications"): claim/C05/T2b,
   the C09 raw rows and plan-disposition/RELATION-BUDGET-CAPACITY-001.

Rows stay `open` with the one gap `current-execution-in-ledger` (the TOTAL-MIR pattern): the
ledger execution of the cited cases is recorded at S3. New corpus case entries take their identity
and header from the ledger test's own projection owner (`tools/borrow-matrix.ps1 census`).
Idempotent.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
FAIL = 'tests/corpus/fail/borrow-core/'
REPLACE_CASES = [FAIL + 'view-replace-result-scratch-escape-c2.buk',
                 FAIL + 'view-replace-result-scratch-escape-q1.buk',
                 FAIL + 'view-replace-result-into-list.buk',
                 FAIL + 'view-replace-result-returned-scratch-escape.buk']
GAPS = ['current-execution-in-ledger']

ADJUDICATIONS = {
    'integration-observation/BP-R28/move-replace-slot-MIR032': {
        'owner': 'BORROW-CORE-001 TOTAL-MIR',
        'reason': 'Fixed on the BORROW-CORE-001 integration (BP-R123, BP-R146): TM-34 (MirLowering.freshResultOwner, '
                  'MutView.Replace is a fresh result owner, side branch ddfaf4acd) removes MIR032, and EXITS T2.12c '
                  '(BorrowRecovery: the Replace result keeps its referent\'s allocation backing, 8a024e01a) rejects what '
                  'MIR032 masked. The reduced probe is the located SEM351 (a Change-to-Change backing store, the CRS1 '
                  'residual) in Production and shadow-assert (BorrowBaselineLedgerTests BP-R28 census probes); the '
                  'BP-R28 probes c2 and q1 and the twins into-list (SEM351 @ 62:26, CRS1 residual beside '
                  'fail/memory-safety/claim-change-to-change-store, owned by RESIDUALS) are SEM351 corpus pins. '
                  'returned-scratch-escape was SEM358 @ 58:5 inside Swap after EXITS BP-R159 step 1; with Swap '
                  'stating its Replace-result upper bound (backed_by(result, from, spare)) it is the caller-side '
                  'T2.12c SEM351 @ 86:9 again (core-integration review P3-2).',
        'trigger': 'BORROW-CORE-001 integration (TM-34 with T2.12c)',
        'caseRefs': REPLACE_CASES},
    'claim/C05/T2b': {
        'owner': 'BORROW-CORE-001 SOLVER',
        'reason': 'Repaired by BORROW-CORE-001 SOLVER T2.2 (members/solver.md): the authority conjunct of the write-through '
                  'rule (T2.2a/b) rejects the dead-alias and reserved-but-not-active probes, while the kill-at-write twin '
                  'and the live-self control stay accepted (the C05 raw rows of BorrowRelationTests). Corpus and matrix '
                  'verdict parity (T2.5f) show no production verdict moved.',
        'trigger': 'BORROW-CORE-001 SOLVER T2.2'},
    'member-observation/SOLVER/raw/C09-product': {
        'owner': 'BORROW-CORE-001 SOLVER',
        'reason': 'Linked to BORROW-CORE-001 SOLVER T2.6c/T2.7b: at the cap the input is admitted as before; one over is the '
                  'typed relation-retained-facts refusal (RelationCapacity), and the C09 pin asserts the metered charge '
                  'tracks word operations.',
        'trigger': 'BORROW-CORE-001 SOLVER T2.6/T2.7'},
    'member-observation/SOLVER/raw/C09-ceiling': {
        'owner': 'BORROW-CORE-001 SOLVER',
        'reason': 'Linked to BORROW-CORE-001 SOLVER T2.6c/T2.7b: at the cap the input is admitted as before; one over is the '
                  'typed relation-retained-facts refusal (RelationCapacity), and the C09 pin asserts the metered charge '
                  'tracks word operations.',
        'trigger': 'BORROW-CORE-001 SOLVER T2.6/T2.7'},
    'plan-disposition/RELATION-BUDGET-CAPACITY-001': {
        'owner': 'BORROW-CORE-001 SOLVER',
        'reason': 'Absorbed by BORROW-CORE-001 SOLVER T2.6: relation admission limits are a typed RelationCapacity refusal '
                  'mapped to a located capacity failure; the stub is marked implemented by T2.6e and lands with the sprint.',
        'trigger': 'BORROW-CORE-001 SOLVER T2.6'},
}

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

os.makedirs('.buk/int2', exist_ok=True)
paths_file = '.buk/int2/adjudicate-paths.json'
projection_file = '.buk/int2/adjudicate-projection.json'
with open(paths_file, 'w', encoding='utf-8') as handle:
    json.dump(REPLACE_CASES, handle)
subprocess.run(['pwsh', '-NoProfile', '-File', 'tools/borrow-matrix.ps1', 'census', '-Path', REPLACE_CASES[0],
                '-CensusPaths', paths_file, '-Output', projection_file], check=True, capture_output=True)
with open(projection_file, encoding='utf-8-sig') as handle:
    projected = {case['id']: case for case in json.load(handle)['cases']}

present = {case['id']: case for case in census['cases']}
for path in REPLACE_CASES:
    entry = projected[path]
    assert not entry['header']['problems'], (path, entry['header']['problems'])
    if path in present:
        for name in ['inputSha256', 'sourceSha256', 'header']:
            present[path][name] = entry[name]
        continue
    census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                            'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                            'header': entry['header'],
                            'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "DisplayName~'
                                                   + path.split('tests/corpus/', 1)[-1][:-4] + '"',
                            'route': 'source', 'execution': None})
    print('case ' + path)

rows = {row['id']: row for row in census['rows']}
for key, adjudication in ADJUDICATIONS.items():
    row = rows[key]
    row['owner'] = adjudication['owner']
    row['mechanism'] = {'verdict': 'REPAIR', 'reason': adjudication['reason'], 'trigger': adjudication['trigger'],
                        'stdImpact': 'none'}
    row['openGaps'] = list(GAPS)
    for ref in adjudication.get('caseRefs', []):
        if ref not in row['caseRefs']:
            row['caseRefs'].append(ref)
    print('adjudicated ' + key)

# New rows found by the integration gate (coordinator, Sprint 2 INT gate).
P17 = 'roadmap/assessments/borrow-core-001/probes/p17-map-collect-captured-claim.buk'
MIR070 = 'roadmap/assessments/borrow-core-001/probes/var-holder-field-box-get-view-MIR070.buk'
NEW_ROWS = [
    ('internal/p17-map-collect-captured-claim-shadow-instantiated', 'BORROW-PRECISION-001 REPAIRS', ['SEM351'],
     'c33-precision p17 (OWNERSHIP w3 probes): Production accepts the map-collect captured claim and it runs 42 natively '
     'and in an oracle build; BUK_VERIFY=shadow-assert fails closed at the Instantiated phase (rule:BorrowedResultEscape, '
     'SEM351), the same on ffe430cce and on the BORROW-CORE-001 integration tree, in source-path and published-artifact '
     'modes. A Production/Instantiated disagreement, fail-closed; REPAIR inside the current contract (the BP-R137 family).',
     [P17], 'BORROW-PRECISION-001 REPAIRS'),
    ('internal/var-holder-field-box-get-view-MIR070', 'BORROW-CORE-001 TOTAL-VERIFY follow-up', ['MIR070'],
     'rev-total-verify P3-5 (h1): `var b = Bag { Item: .Some(take bx) }; match b.Item { .Some(x) => x.Get() ... }` '
     'fails closed with the internal error MIR070 "invalid Copy read through View" in Production and shadow-assert, '
     'pre-existing on origin/main (the generic Bag[T] form a2-tv19-box-unused too). The program is valid; a REPAIR '
     'of the MIR read of a matched payload through the holder field, carried open as a follow-up of TOTAL-VERIFY.',
     [MIR070], 'BORROW-CORE-001 TOTAL-VERIFY follow-up')]
paths_file2 = '.buk/int2/adjudicate-new-paths.json'
projection_file2 = '.buk/int2/adjudicate-new-projection.json'
with open(paths_file2, 'w', encoding='utf-8') as handle:
    json.dump([refs[0] for _, _, _, _, refs, _ in NEW_ROWS], handle)
subprocess.run(['pwsh', '-NoProfile', '-File', 'tools/borrow-matrix.ps1', 'census', '-Path', P17,
                '-CensusPaths', paths_file2, '-Output', projection_file2], check=True, capture_output=True)
with open(projection_file2, encoding='utf-8-sig') as handle:
    projected2 = {case['id']: case for case in json.load(handle)['cases']}
present = {case['id']: case for case in census['cases']}
for key, owner, ids, reason, refs, trigger in NEW_ROWS:
    for path in refs:
        entry = projected2[path]
        assert not entry['header']['problems'], (path, entry['header']['problems'])
        if path not in present:
            census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'], 'reproductionCommand':
                                        'BUK_VERIFY=shadow-assert pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path,
                                    'route': 'source', 'execution': None})
            print('case ' + path)
    if key in rows:
        continue
    rows[key] = row = {
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': 'roadmap/assessments/borrow-core-001/integration-record.md',
                         'historicalDescription': 'Sprint 2 integration gate observation routed to ' + owner + '.',
                         'historicalTree': None, 'historicalDiagnosticIds': ids},
        'censusKind': 'internal-error', 'rowKind': 'internal-error', 'caseRefs': refs, 'historicalPins': [],
        'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': owner,
        'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': trigger,
                      'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['owning-mechanism-adjudication'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': 'f542889c50698bcf42873b74bb2dd5ba39918eeb', 'sourceChanges': True,
                             'baseTree': 'c01502c169d941a9742deec307f39015dfa36c8f'},
        'applicability': {'state': 'pending', 'candidateKind': 'internal-error', 'censusRefs': [key],
                          'reason': 'Integration gate observation; open until its owner repairs it.',
                          'reviewEvidence': None},
        'historicalObservations': [],
        'requiredVariants': [{'id': 'executed-regression', 'caseRefs': refs, 'status': 'open',
                              'reason': 'The probe is the regression once the owner repairs it.'}],
        'presentSourceAssertions': []}
    census['rows'].append(row)
    accounting = census['provisionalAccounting']
    for counter in ['sourceRows', 'applicableOpenSourceRows', 'linkedOpenObligationIds']:
        accounting[counter] += 1
    accounting['partitionCounts']['programme-owned'] += 1
    accounting['candidateSourceRowsByKind']['internal-error'] += 1
    print('row ' + key)

# Integration re-owning (core-integration review P2-2): open REPAIR rows go to members named in
# roadmap/slices/BORROW-PRECISION-001.md, which land with the Sprints 3-5 integration.
REOWN = {
    'internal/var-holder-field-box-get-view-MIR070': ('BORROW-PRECISION-001 CLOSEOUT-A', 'already repaired there'),
    'internal/p17-map-collect-captured-claim-shadow-instantiated': ('BORROW-PRECISION-001 CLOSEOUT-A', 'BP-R177'),
    'internal-error/replace-return-explicit-contract-MIR062': ('BORROW-PRECISION-001 CLOSEOUT-A',
                                                               'MIR internal errors'),
}
for key, (owner, basis) in REOWN.items():
    row = rows[key]
    row['owner'] = owner
    row['mechanism']['trigger'] = owner + ' (' + basis + '; re-owned by the BORROW-CORE-001 integration)'
    print('re-owned ' + key)


# BP-R187: TEMPLATE (the CLOSEOUT-B writer, slice/borrow-core-template-001, merged into Sprint 2)
# repaired the template rule, so the row is this sprint's, observed at S3 by the ledger.
TEMPLATE_ROW = rows['residual/generic-replace-template-empty-contract']
TEMPLATE_ROW['owner'] = 'BORROW-CORE-001 TEMPLATE'
TEMPLATE_ROW['mechanism'] = {
    'verdict': 'REPAIR',
    'reason': 'Template inference read a generic Replace result (`slot.Replace(take r)` with T unknown) as carrying '
              'nothing, so SwapG projected an empty result contract: main accepted the escape (native 42, oracle '
              '125), and after T2.12b the application comparison failed closed with SEM358 on the escape and on '
              'valid programs (FfiTests SwapSlot[T], sf-scratch-claim-token-put-valid, tv11-sf-iterator-generic-step). '
              'Repair (TEMPLATE 8412dc3ce, BP-R175, BP-R187, BP-R191): MirFacts.openTemplateType (a type parameter, '
              'or an application with no layout such as I.Item) lets a Replace-returning template infer '
              'ExclusiveBorrow plus BackedBy(result, token). SwapSlot, put-valid and tv11-step run 42; '
              'sf-generic-replace-result-escape is SEM351 at the caller.',
    'trigger': 'BORROW-CORE-001 TEMPLATE (BP-R175, BP-R187, BP-R191)',
    'stdImpact': 'none'}
TEMPLATE_ROW['openGaps'] = ['integration-executed-observation']


def ensure_cases(paths, reproduction):
    """Adds missing file case entries from the ledger test's own projection owner."""
    paths_file3 = '.buk/int2/adjudicate-rows-paths.json'
    projection_file3 = '.buk/int2/adjudicate-rows-projection.json'
    with open(paths_file3, 'w', encoding='utf-8') as handle:
        json.dump(paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-File', 'tools/borrow-matrix.ps1', 'census', '-Path', paths[0],
                    '-CensusPaths', paths_file3, '-Output', projection_file3], check=True, capture_output=True)
    with open(projection_file3, encoding='utf-8-sig') as handle:
        projected3 = {case['id']: case for case in json.load(handle)['cases']}
    known = {case['id']: case for case in census['cases']}
    for path in paths:
        entry = projected3[path]
        assert not entry['header']['problems'], (path, entry['header']['problems'])
        if path in known:
            for name in ['inputSha256', 'sourceSha256', 'header']:
                known[path][name] = entry[name]
            continue
        census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'],
                                'reproductionCommand': reproduction(path), 'route': 'source', 'execution': None})
        print('case ' + path)


def corpus_command(path):
    # Corpus display names are truncated to about 50 characters, so the filter takes a prefix.
    return 'pwsh ./tools/buk.ps1 test -Filter "DisplayName~' + path.split('tests/corpus/', 1)[-1][:45] + '"'


def twins(owner, paths, distinction):
    return [{'caseId': path, 'mechanism': owner, 'distinction': distinction, 'reviewed': False} for path in paths]


# P3-4: the closure-capture rule lives in BorrowIssue.capturedStoreRetentions (EXITS f8f43f2e2); the
# valid twins are the row's pins and the escapes its unsafe twins.
CLOSURE = 'soundness/closure-take-capture-scratch-backing'
closure_valid = ['tests/corpus/run/borrow-core/closure-take-capture-storage-valid.buk',
                 'tests/corpus/run/borrow-core/closure-take-capture-scratch-local-valid.buk']
closure_unsafe = ['tests/corpus/fail/borrow-core/closure-take-capture-replace-result-escape.buk',
                  'tests/corpus/fail/borrow-core/closure-take-capture-scratch-box-escape.buk']
row = rows[CLOSURE]
row['mechanism']['reason'] = row['mechanism']['reason'].replace('BorrowIssue.callRetentions',
                                                                'BorrowIssue.capturedStoreRetentions')
row['caseRefs'] = list(closure_valid)
row['unsafeTwinRefs'] = twins(row['owner'], closure_unsafe,
                              'the captured value is scratch-backed and the closure stores it into an outer '
                              'Change capture that outlives the scratch region (SEM329)')

PAIR_VALID = 'tests/corpus/run/memory-safety/scratch-claim-container-token-pair-literal-sibling-outer-valid.buk'
PAIR_UNSAFE = ['tests/corpus/fail/memory-safety/scratch-claim-container-token-pair-literal-sibling.buk',
               'tests/corpus/fail/memory-safety/scratch-claim-container-token-pair-local-sibling.buk']
RETURNED = 'tests/corpus/fail/borrow-core/view-replace-result-returned-scratch-escape.buk'
ensure_cases([PAIR_VALID] + PAIR_UNSAFE, corpus_command)
P17U = 'roadmap/assessments/borrow-core-001/probes/p17u-scratch-shared-retain-collect.buk'
P17W = 'roadmap/assessments/borrow-core-001/probes/p17w-scratch-shared-retain-collect-count.buk'
ensure_cases([P17U, P17W],
             lambda path: 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' (and with BUK_VERIFY=shadow-assert)')
NEW_PRODUCTION_ROWS = [
    {'id': 'soundness/token-aggregate-sibling-allocation-backing', 'kind': 'soundness',
     'owner': 'BORROW-CORE-001 CLOSEOUT-C cherry-pick (BP-R188)',
     'description': 'BP-R176: a literal aggregate Pair { T: token, L: scratch list } passed by take beside a write '
                    'token to a callee that stores p.L through the token was accepted on main 6383be76b '
                    '(oracle 0xDDDDDDDE, a use-after-free).',
     'ids': [],
     'contract': "A value passed beside a write token keeps the allocation backing of every part it holds, not only "
                 "the token's referent backing (C33, BP-R176).",
     'reason': "BorrowIssue.writeTokenRetentions gave a token-holding argument only ReferentBacking, forwarded from "
               "its place (a literal has none), and the callee checks only reads through the token, so the sibling "
               "scratch list could move into the referent. Repair (CLOSEOUT-C 17b0778a6, cherry-picked into Sprint 2): "
               "writeTokenRetentions.keeps returns every dependency it keeps, so such an aggregate also keeps its "
               "value's allocation backing. The literal is SEM329; the let-bound twin stays SEM329; the "
               "outer-allocated valid twin runs 42.",
     'trigger': 'BORROW-CORE-001 integration (BP-R176, BP-R188)', 'refs': [PAIR_VALID], 'twins': PAIR_UNSAFE,
     'distinction': "the sibling list is scratch-allocated and outlived by the token's referent (SEM329)",
     'gaps': ['integration-executed-observation']},
    {'id': 'precision/replace-result-upper-bound-includes-replacing-value', 'kind': 'false-rejection',
     'owner': 'BORROW-PRECISION-001 RELATIONS',
     'description': 'Core-integration review P3-2: Swap(change from, take spare) returning slot.Replace(take spare) '
                    'and stating backed_by(result, from) is SEM358 inside Swap, because the no-view Replace-result '
                    'upper bound (EXITS BP-R159 step 1) includes the replacing value spare.',
     'ids': ['SEM358'],
     'contract': "A MutView.Replace result is the owner moved out of the token's referent; the replacing value "
                 "goes into the referent, not into the result (FN2, BP-R185).",
     'reason': "MirRelationInference reads a no-view Replace result as backed by the token's sources at the "
               "Replace, an upper bound that includes the replacing value, so an exact two-atom contract "
               "backed_by(result, from) fails the stated-contract comparison (SEM358). Fail-closed. Repair: "
               "RELATIONS element-backing facts (BP-R185) back a Replace result by the container's element backing "
               "only. The returned-scratch-escape pin states the upper bound to keep testing the caller-side T2.12c "
               "rejection.",
     'trigger': 'BORROW-PRECISION-001 RELATIONS (BP-R185)', 'refs': [RETURNED], 'twins': [],
     'distinction': '', 'gaps': ['owning-mechanism-adjudication']},
    {'id': 'soundness/template-open-item-backing-production', 'kind': 'soundness',
     'owner': 'BORROW-PRECISION-001 CLOSEOUT-B',
     'description': 'BP-R196 (CLOSEOUT-A): a scratch-backed Shared retained into Map items whose Collect(in: storage) '
                    'result leaves the region is accepted in Production as wrong code (native 42, oracle build 125); '
                    'shadow-assert fails closed with an internal error at Instantiated.',
     'ids': [],
     'contract': "A generic template's published result backing includes the backing its item type's values carry, "
                 "even when the item type (I.Item) is opaque at SemanticGeneric (BP-R196(b)).",
     'reason': "The hole is pre-existing on main (p17w); Sprint 2 makes one instance (p17u) newly reachable. The CollectIntoList/CollectStep templates see I.Item "
               "as opaque at SemanticGeneric, so their published backing omits the item's captured backing, and "
               "Production accepts the escape; under shadow-assert the Instantiated check fails closed with an "
               "internal error. p17w: main and Sprint 2 "
               "alike accept it (wrong code). p17u: main fails closed with an unrelated earlier HIR054 internal error; "
               "Sprint 2 removes that error, so p17u is accepted as wrong code through the same hole. Observed on the "
               "Sprint 2 candidate in Production, native and oracle build (exit 125, oracle violation), and fail-closed "
               "under shadow-assert (.buk/int3-probes2). Repair: generalize TEMPLATE's open-type rule "
               "(MirFacts.openTemplateType) to an opaque item's backing (BP-R196(b)), landing on FINAL-INT before the "
               "programme's final landing.",
     'trigger': 'BORROW-PRECISION-001 CLOSEOUT-B (BP-R196)', 'refs': [P17U, P17W], 'twins': [],
     'distinction': '', 'gaps': ['owning-mechanism-adjudication']},
]
for spec in NEW_PRODUCTION_ROWS:
    key = spec['id']
    new_row = {
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': 'roadmap/assessments/borrow-core-001/integration-record.md',
                         'historicalDescription': spec['description'], 'historicalTree': None,
                         'historicalDiagnosticIds': spec['ids']},
        'censusKind': spec['kind'], 'rowKind': 'production', 'caseRefs': list(spec['refs']), 'historicalPins': [],
        'contractArgument': {'path': 'language/borrowing.md', 'section': 'Boundary relations',
                             'text': spec['contract']},
        'unsafeTwinRefs': twins(spec['owner'], spec['twins'], spec['distinction']),
        'partition': 'programme-owned', 'owner': spec['owner'],
        'mechanism': {'verdict': 'REPAIR', 'reason': spec['reason'], 'trigger': spec['trigger'], 'stdImpact': 'none'},
        'status': 'open', 'openGaps': list(spec['gaps']), 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': '6383be76b', 'sourceChanges': True, 'baseTree': '34de622105d074c09dd9506753bb283cd9a322ec'},
        'applicability': {'state': 'pending', 'candidateKind': spec['kind'], 'censusRefs': [key],
                          'reason': 'Integration row, open until the integrated tree observes it.',
                          'reviewEvidence': None},
        'historicalObservations': []}
    if key in rows:
        rows[key].update({name: new_row[name] for name in ['caseRefs', 'unsafeTwinRefs', 'owner', 'mechanism', 'sourceRecord',
                                                            'contractArgument']})
        continue
    rows[key] = new_row
    census['rows'].append(new_row)
    print('row ' + key)

# The ledger test re-derives the counters; canonicalCases counts the case entries and the
# kind histogram counts the rows (the TOTAL-MIR script's rule; a JSON merge sums deltas instead).
census['provisionalAccounting']['canonicalCases'] = len(census['cases'])
kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
census['provisionalAccounting']['candidateSourceRowsByKind'] = dict(sorted(kinds.items()))
# The row counters, by the ledger test's own definitions (BorrowBaselineLedgerTests accounting).
accounting = census['provisionalAccounting']
accounting['sourceRows'] = len(census['rows'])
applicable_open = [row for row in census['rows']
                   if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
accounting['applicableOpenSourceRows'] = len(applicable_open)
accounting['linkedOpenObligationIds'] = len({link for row in applicable_open
                                              for link in row['applicability']['censusRefs']})
accounting['nonCensusSourceRows'] = sum(1 for row in census['rows'] if row['applicability']['state'] == 'non-census')
for partition in accounting['partitionCounts']:
    accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
