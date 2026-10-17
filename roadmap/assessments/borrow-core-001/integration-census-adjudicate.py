"""BORROW-CORE-001 integration: census adjudications that only the integrated tree can record.

Run from the integration worktree root, after the merges and before the integrated re-pin:

    python roadmap/assessments/borrow-core-001/integration-census-adjudicate.py

1. integration-observation/BP-R28/move-replace-slot-MIR032 (owner TOTAL-MIR): with TM-34 and
   EXITS's T2.12c both on this tree (BP-R123, BP-R146), the reduced probe is SEM351 in Production
   and shadow-assert (BorrowBaselineLedgerTests), and c2, q1, into-list and returned-scratch-escape
   are pinned SEM351 corpus cases.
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
                  'fail/memory-safety/claim-change-to-change-store, owned by RESIDUALS) and returned-scratch-escape are '
                  'SEM351 corpus pins.',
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
