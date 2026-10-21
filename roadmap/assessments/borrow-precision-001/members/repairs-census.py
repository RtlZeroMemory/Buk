"""REPAIRS member census update (BORROW-PRECISION-001 T4.2; rulings BP-R77, BP-R133, BP-R137, BP-R141, BP-R148).

Run from the worktree root:
    python roadmap/assessments/borrow-precision-001/members/repairs-census.py ffe430cce

1. Re-pins every census sourceFiles hash and every case pin whose file changed since the base, via the
   borrow-matrix census projection (`tools/borrow-matrix.ps1 census`), never by hand. A drifted file must
   be in `git diff --name-only <base>`; an observation of an old input moves to historicalObservations.
2. Adjudicates the rows this member owns (R1 rr15b/rr15d, R2 g10b2 in-block, R3 BP-R22 plus-chain,
   R4 generic-slot-return disagreement) and R4's neighbour `repairs-residual/r4-wrap-outer-list-valid-SEM351`
   (repaired after rev-repairs-r1 P2: BP-R167 bans carried REPAIR rows; its probe moved into the corpus).
Rows stay `open` until the member review (gap `member-review-pending`). Idempotent.
"""
import hashlib
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-precision-001/members/repairs.md'
TRIGGER = 'BORROW-PRECISION-001 REPAIRS (BORROW-PRECISION-REPAIRS-001)'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
report = []
RES_PROBE = 'roadmap/assessments/borrow-precision-001/members/repairs-probes/r4-wrap-outer-list-valid.buk'
if not os.path.exists(RES_PROBE):
    kept = [case for case in census['cases'] if case['id'] != RES_PROBE]
    if len(kept) != len(census['cases']):
        census['cases'] = kept
        report.append('removed case ' + RES_PROBE + ' (now tests/corpus/run/borrow-precision/r4-wrap-outer-list-valid.buk)')

# 1. Re-pin.
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])

for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed:
        current = sha(case['path'])
        if case['sourceSha256'] != current or case['inputSha256'] != current:
            case['sourceSha256'] = case['inputSha256'] = current
            report.append('method ' + case['id'])

library_changed = any(path.startswith('lib/') for path in changed)
projected_paths = sorted({case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (library_changed or case['path'] in changed
                                                                or any(path.startswith(case['path'].rstrip('/') + '/')
                                                                       for path in changed))})
os.makedirs('.buk/repairs-census', exist_ok=True)
with open('.buk/repairs-census/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
projected = {}
if projected_paths:
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                    + ' -CensusPaths .buk/repairs-census/census-paths.json'
                    + ' -Output .buk/repairs-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/repairs-census/census-projection.json', encoding='utf-8-sig') as handle:
        projection = json.load(handle)
    projected = {case['id']: case for case in projection['cases']}
    if census['libraryInputSha256'] != projection['libraryInputSha256']:
        assert library_changed, 'unexplained library identity drift'
        census['libraryInputSha256'] = projection['libraryInputSha256']
        report.append('library identity')
for case in census['cases']:
    if case['id'] in projected and case['kind'] != 'test-method':
        fresh = projected[case['id']]
        if any(case[field] != fresh[field] for field in ['inputSha256', 'sourceSha256', 'header']):
            old_input = case['inputSha256']
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[field]
            report.append('case ' + case['id'])
            for row in census['rows']:
                moved = [obs for obs in row['observations']
                         if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = [obs for obs in row['observations'] if obs not in moved]
                    row.setdefault('historicalObservations', []).extend(moved)
                    report.append('  observations to history ' + row['id'] + ' (' + str(len(moved)) + ')')

# 2. Adjudications.
rows = {row['id']: row for row in census['rows']}


def adjudicate(key, verdict, reason, refs=None, twins=None, impact='none'):
    row = rows[key]
    earlier = row['mechanism']['reason'].split(' Earlier reason: ')[-1]
    row['mechanism'] = {'verdict': verdict, 'reason': reason + ' Record: ' + RECORD + '. Earlier reason: ' + earlier,
                        'trigger': TRIGGER, 'stdImpact': impact}
    row['openGaps'] = ['member-review-pending']
    row['owner'] = TRIGGER
    row['partition'] = 'programme-owned'
    for ref in refs or []:
        if ref not in row['caseRefs']:
            row['caseRefs'].append(ref)
    for twin in twins or []:
        twin = dict(twin, mechanism=TRIGGER)
        row['unsafeTwinRefs'] = [existing for existing in row['unsafeTwinRefs'] if existing['caseId'] != twin['caseId']]
        row['unsafeTwinRefs'].append(twin)
    report.append('adjudicated ' + key)


def rows_for(tail):
    return [key for key in rows if key.endswith(tail) and key.split('/', 1)[0] in
            ('live-matrix-mark', 'qualification-residual', 'qualification-historical')]


RG = 'tests/corpus/run/borrow-fix-g2b2/'
FG = 'tests/corpus/fail/borrow-fix-g2b2/'
R1 = ("R1 (RR-15, REPAIR inside today's associated-relation contract): MirSummaryScheduler.copyForwarded reads a "
      'Change input whose template type is a bare type parameter, reached only through bounds whose exact '
      'conformances lend nothing exclusively at their associated relations, as a shared item source; the '
      'materialized body is checked against that reading. rr15b and rr15d run 42 natively and in an oracle '
      'build, in Production and shadow-assert, and source-free (BorrowRelationNativeTests).')
for tail in ['g2b2/rr15b-generic-iterator-pull.buk', 'g2b2/rr15d-generic-iterator-first-item.buk']:
    name = tail.split('/')[1]
    for key in rows_for(tail):
        adjudicate(key, 'REPAIR', R1, refs=[RG + name],
                   twins=[{'caseId': FG + 'rr15b-change-cursor-while-item.buk', 'mechanism': 'R1',
                           'distinction': 'the cursor changed while the shared item is live (SEM202)', 'reviewed': False},
                          {'caseId': FG + 'rr15d-write-before-read.buk', 'mechanism': 'R1',
                           'distinction': 'the array the item views written before the read (SEM202)', 'reviewed': False}],
                   impact='generic iterator adapters over borrowed items (Pull, FirstItem) are accepted')

RB = 'tests/corpus/run/borrow-fix-g10b2/'
FB = 'tests/corpus/fail/borrow-fix-g10b2/'
R2 = ('R2 reclassified (BP-R148): a correct rejection, not a false one. `out = Mk()` can panic while `out` holds '
      "the List retained from the scratch region; Panic is a controlled cleanup exit, so the caller's cleanup "
      'drops it through the freed scratch allocator (storesLocalAllocation reaches only that Panic exit). The '
      'matrix verdict is now reject SEM351; the panic-free forms (in-block-nopanic-valid, read-before-valid) run '
      '42 natively and in an oracle build on ffe430cce already; one-branch and loop twins stay SEM351. No '
      'compiler change.')
for key in rows_for('g10b2/g10b2-overwritten-in-block-valid.buk'):
    adjudicate(key, 'unresolved', R2,
               refs=[RB + 'g10b2-overwritten-in-block-nopanic-valid.buk', RB + 'g10b2-overwritten-read-before-valid.buk'],
               twins=[{'caseId': FB + 'g10b2-overwritten-one-branch-escapes.buk', 'mechanism': 'R2',
                       'distinction': 'overwrite on one branch only (SEM351)', 'reviewed': False},
                      {'caseId': FB + 'g10b2-overwritten-in-loop-escapes.buk', 'mechanism': 'R2',
                       'distinction': 'overwrite in a possibly-skipped loop (SEM351)', 'reviewed': False}])

RP = 'tests/corpus/run/borrow-precision/'
FP = 'tests/corpus/fail/borrow-precision/'
R3_KEY = 'integration-observation/BP-R22/plus-chain-view-recursion-SEM351'
R3 = ('R3 (BP-R22, REPAIR inside the current contract; BorrowForwarding, not BorrowSolve): '
      'exactMaterialization admitted a borrowed call result read by a scalar projection only when every root of '
      'the entry was that projection; a checked `+` also reads the other operand. A scalar projection beside '
      'operands that do not hold the result now consumes it exactly. The chain and a three-term chain run 42 '
      'natively and in an oracle build in both modes, and source-free; twins (a view returned or stored past its '
      'source, SEM351; a view kept across a write, SEM202) stay rejected.')
adjudicate(R3_KEY, 'REPAIR', R3, refs=[RP + 'r3-plus-chain-view-recursion.buk', RP + 'r3-plus-chain-three-terms.buk'],
           twins=[{'caseId': FP + 'r3-plus-chain-view-stored-past-source.buk', 'mechanism': 'R3',
                   'distinction': 'a view temporary of the chain stored into a Change parameter (SEM351)',
                   'reviewed': False},
                  {'caseId': FP + 'r3-plus-chain-view-returned-past-source.buk', 'mechanism': 'R3',
                   'distinction': 'a view of the local cells returned (SEM351)', 'reviewed': False},
                  {'caseId': FP + 'r3-plus-chain-change-source-view-live.buk', 'mechanism': 'R3',
                   'distinction': 'the chain changes the source of a view read later in it (SEM202, rev-repairs-r1 r3u1)',
                   'reviewed': False},
                  {'caseId': FP + 'r3-nonscalar-projection-stored.buk', 'mechanism': 'R3',
                   'distinction': 'a non-scalar projection of the result escapes (SEM351, rev-repairs-r1 r3u2)',
                   'reviewed': False}])

R4 = ('R4 (BP-R137, REPAIR inside today\'s contract): BorrowExports.scanLocalBacking read a BackedBy source whose '
      'argument lends nothing (an owner moved into the call, `P(take l, a)`) as callee-local storage; that backing '
      'travels with the moved value and the scratch exits check it. g4-direct-wrap and g1 run 42 natively and in '
      'an oracle build in both modes (g1 passes shadow-assert after the EXITS T2.12b merge).')
R4_KEY = 'internal/generic-slot-return-instantiated-disagreement'
if R4_KEY in rows:
    adjudicate(R4_KEY, 'REPAIR', R4, refs=[RP + 'r4-slot-described-take-transfer-scratch-use.buk',
                                           RP + 'r4-direct-wrap-take-transfer-beside-view.buk'],
               twins=[{'caseId': FP + 'r4-direct-wrap-result-views-take-parameter.buk', 'mechanism': 'R4',
                       'distinction': "the result views Wrap's Take parameter (SEM351)", 'reviewed': False}])
else:
    report.append('absent on this branch: ' + R4_KEY + ' (RELATIONS adds it; R4 evidence is in ' + RECORD + ')')

DQ13_KEY = 'backlog/DQ-13'
DQ13 = ("DQ-13 (routed from DIAG to REPAIRS, the exactMaterialization owner; REPAIR inside today's contract): "
        "`Two(Pass(take Ex(change a)), View(a))` and its sound twin with View(b) were both SEM351 (MIR061 'borrowed "
        "result requires direct immutable storage') at Pass's argument entry: BorrowForwarding.argumentConsumesTake "
        "counted a Take argument as consumed only when the callee neither transfers nor retains it, and Pass transfers "
        "it. A transfer at an invoke now counts when the invoke's success value materializes the borrowed result again "
        "(materializedBorrowedCalls follows a result that lends nothing into its arguments), so every entry that reads "
        "Pass's result checks the borrow. d12 is now one located SEM125 (the argument conflict); the twins run 42 "
        "natively and in an oracle build.")
if DQ13_KEY in rows:
    adjudicate(DQ13_KEY, 'REPAIR', DQ13,
               refs=[RP + 'dq13-take-transfer-then-look-valid.buk', RP + 'dq13-nested-take-transfer-valid.buk',
                     RP + 'dq13-transfer-into-field-valid.buk',
                     FP + 'dq13-take-transfer-argument-conflict.buk'],
               twins=[{'caseId': FP + 'dq13-nested-take-transfer-conflict.buk', 'mechanism': 'DQ-13',
                       'distinction': 'the borrow transferred through two Take calls meets View(a) (SEM125)',
                       'reviewed': False},
                      {'caseId': FP + 'dq13-take-transfer-returned-local.buk', 'mechanism': 'DQ-13',
                       'distinction': 'the transferred borrow of a local array is returned (SEM351)', 'reviewed': False},
                      {'caseId': FP + 'dq13-transfer-into-field-conflict.buk', 'mechanism': 'DQ-13',
                       'distinction': "the borrow transferred into a view struct's field meets View(a) (SEM125, r3 d5b)",
                       'reviewed': False}])

R5_KEY = 'internal-error/replace-return-explicit-contract-MIR062'
R5 = ("R5 (BP-R153, REPAIR inside today's contract; MirRelationInference.replacingParameter, BP-R175): after the "
      "CORE-INT/FINAL-INT merge the probe gave SEM358, not MIR062: the inferred relation named spare beside from as a "
      "source of the Replace result, because BP-R175 dropped a Take parameter from that upper bound only when the "
      "Replace was its single use, and spare is also closed in the None arm. The rule now asks whether any other use "
      "of the parameter can reach the Replace's block (CFG reachability, reflexive); a use on a disjoint arm cannot "
      "have put it into the referent. The probe runs 42 natively and in an oracle build in both modes; the twin that "
      "reads spare on the path to the Replace stays SEM358 (fails closed).")
if R5_KEY in rows:
    adjudicate(R5_KEY, 'REPAIR', R5, refs=[RP + 'r5-replace-return-explicit-contract.buk'],
               twins=[{'caseId': FP + 'r5-replace-spare-used-before.buk', 'mechanism': 'R5',
                       'distinction': 'spare read on the path to the Replace (SEM358)', 'reviewed': False}])
else:
    report.append('absent on this branch: ' + R5_KEY)

# The R4 neighbour, first carried by the coordinator (BP-R141), repaired after rev-repairs-r1 P2 (BP-R167).
RES_KEY = 'repairs-residual/r4-wrap-outer-list-valid-SEM351'
RES_CASE = RP + 'r4-wrap-outer-list-valid.buk'
if RES_KEY not in rows:
    census['rows'].append({
        'id': RES_KEY, 'sourceKey': RES_KEY,
        'sourceRecord': {'sourceKey': RES_KEY, 'sourcePath': RECORD,
                         'historicalDescription': 'REPAIRS R4 neighbour: Wrap allocates the List in its caller-supplied '
                                                  'storage and returns P(take l, a); SEM351 (outlives storage) on '
                                                  'ffe430cce and on this branch.',
                         'historicalTree': None, 'historicalDiagnosticIds': ['SEM351']},
        'censusKind': 'false-rejection', 'rowKind': 'production', 'caseRefs': [RES_CASE], 'historicalPins': [],
        'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': TRIGGER,
        'mechanism': {'verdict': 'REPAIR',
                      'reason': 'Carried (BP-R141): a sound imprecision inside the current contract; the returned '
                                "result keeps the backing of the body's allocator parameter, which the export check "
                                'reads as an escape. Not repaired by R3 or R4. Record: ' + RECORD + '.',
                      'trigger': TRIGGER,
                      'stdImpact': 'constructors returning a view beside an owner allocated in the caller storage'},
        'status': 'open', 'openGaps': ['repair-carried-BP-R141'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': git('rev-parse', base).strip(), 'sourceChanges': True,
                             'baseTree': git('rev-parse', base + '^{tree}').strip()},
        'applicability': {'state': 'pending', 'candidateKind': 'false-rejection', 'censusRefs': [RES_KEY],
                          'reason': 'Carried REPAIR residual of REPAIRS (BP-R141); open and owned.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    report.append('added ' + RES_KEY)
    rows[RES_KEY] = census['rows'][-1]

R4N = ("R4 neighbour (rev-repairs-r1 P2, REPAIR inside today's contract; BorrowExports and BorrowForwarding, not "
       "relation inference: Wrap's inferred relation already states BackedBy(result.L, storage)). Two readings lost "
       "the moved List's backing on its result path. (1) BorrowExports.authenticatesReturnedLoan matched a "
       "relation's result path only against an aggregate's places, so a returned call `P(take l, a)` that carries "
       "the backing as a whole value matched no path; returnedCallPaths now routes the loan through the call's "
       "result relations to every path whose source argument holds it, and each such path must be authenticated "
       "(fail closed when none is found). (2) BorrowForwarding.scalarBorrowedSource read the Take-moved List (a "
       'type that carries no borrow but holds the backing loan) as an inexact scalar source; an argument the '
       "call's relations transfer into its result (resultTransfers) is no longer one, since (1) checks that "
       'backing. (3) The same result moved through a single-store local (`let q = P(take l, a); return q;`, '
       'SEM351 on base): scanLocalBacking reads a moved local as its value, and returnedCallPaths sees the call '
       'through the move and the initializer. Result relations are read through the one projection '
       'RelationDescriptor.resultSources (rev-repairs r2 P3-1). The valid cases run 42 natively and in an oracle '
       'build in both modes; the scratch, own-view and stated-contract twins stay rejected, located.')
adjudicate(RES_KEY, 'REPAIR', R4N, refs=[RES_CASE, RP + 'r4-wrap-outer-two-moved-fields-valid.buk',
                                         RP + 'r4-wrap-local-then-return-valid.buk',
                                         RP + 'r4-wrap-take-param-local-then-return-valid.buk'],
           twins=[{'caseId': FP + 'r4-wrap-outer-list-scratch-caller.buk', 'mechanism': 'R4 neighbour',
                   'distinction': "Wrap's result built in a scratch region kept past it (SEM329)", 'reviewed': False},
                  {'caseId': FP + 'r4-scratch-list-stored-outer.buk', 'mechanism': 'R4 neighbour',
                   'distinction': 'a scratch-backed List moved through Wrap stored into an outer local (SEM329, r4u1)',
                   'reviewed': False},
                  {'caseId': FP + 'r4-scratch-list-local-then-return.buk', 'mechanism': 'R4 neighbour',
                   'distinction': 'a scratch-backed List moved through Wrap returned from its region (SEM351, r4u2)',
                   'reviewed': False},
                  {'caseId': FP + 'r4-scratch-list-into-change-param.buk', 'mechanism': 'R4 neighbour',
                   'distinction': 'a scratch-backed List moved through Wrap stored into a Change parameter (SEM351, r4u3)',
                   'reviewed': False},
                  {'caseId': FP + 'r4-direct-wrap-scratch-list-escapes.buk', 'mechanism': 'R4 neighbour',
                   'distinction': 'Wrap allocates the List in its own scratch region and returns it (SEM351)',
                   'reviewed': False},
                  {'caseId': FP + 'r4-stated-partial-view-path.buk', 'mechanism': 'R4 neighbour',
                   'distinction': 'a stated contract names one of two routed view paths (SEM358, rev-repairs r2 q1)',
                   'reviewed': False},
                  {'caseId': FP + 'r4-stated-omits-take-transfer-path.buk', 'mechanism': 'R4 neighbour',
                   'distinction': 'a stated contract omits a Take transfer path (SEM358, rev-repairs r2 q2b)',
                   'reviewed': False},
                  {'caseId': FP + 'r4-local-then-return-own-view.buk', 'mechanism': 'R4 neighbour',
                   'distinction': "the moved local views Wrap's own array (SEM351)", 'reviewed': False},
                  {'caseId': FP + 'r4-reassigned-local-own-view.buk', 'mechanism': 'R4 neighbour',
                   'distinction': "a reassigned local's last value views Wrap's own array (SEM351)", 'reviewed': False},
                  {'caseId': FP + 'r4-local-aggregate-own-view.buk', 'mechanism': 'R4 neighbour',
                   'distinction': "the moved local aggregate views Wrap's own array (SEM351)", 'reviewed': False},
                  {'caseId': FP + 'r4-local-two-path-stores.buk', 'mechanism': 'R4 neighbour',
                   'distinction': "one path re-stores the local with a view of Wrap's own array (SEM351, r3 l1)",
                   'reviewed': False},
                  {'caseId': FP + 'r4-local-partial-overwrite-view.buk', 'mechanism': 'R4 neighbour',
                   'distinction': "a field of the local overwritten with a view of Wrap's own array (SEM351, r3 l2)",
                   'reviewed': False},
                  {'caseId': FP + 'r4-local-scratch-field-overwrite.buk', 'mechanism': 'R4 neighbour',
                   'distinction': 'a field of the local overwritten with a scratch-backed List (SEM329, r3 l8)',
                   'reviewed': False}],
           impact='constructors returning a view beside an owner allocated in the caller storage are accepted')
residual = rows[RES_KEY]
residual['caseRefs'] = [ref for ref in residual['caseRefs'] if ref != RES_PROBE]
residual['applicability']['reason'] = 'Repaired by REPAIRS after rev-repairs-r1 P2 (BP-R167); open until the member recheck.'

# New case pins (every caseRef and unsafe twin of the rows above must be a census case).
known = {case['id'] for case in census['cases']}
wanted = sorted({ref for row in census['rows'] if row['owner'] == TRIGGER for ref in row['caseRefs']}
                | {twin['caseId'] for row in census['rows'] if row['owner'] == TRIGGER for twin in row['unsafeTwinRefs']})
new_paths = [path for path in wanted if path not in known and os.path.exists(path)]
if new_paths:
    with open('.buk/repairs-census/new-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + new_paths[0]
                    + ' -CensusPaths .buk/repairs-census/new-paths.json'
                    + ' -Output .buk/repairs-census/new-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/repairs-census/new-projection.json', encoding='utf-8-sig') as handle:
        fresh_cases = {case['id']: case for case in json.load(handle)['cases']}
    for path in new_paths:
        fresh = fresh_cases[path]
        if fresh['kind'] == 'file' and path.startswith('tests/corpus/'):
            command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                       + os.path.basename(path)[:-4][:30] + '"')
        else:
            command = 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output .buk/repairs-census/replay'
        census['cases'].append({
            'id': path, 'kind': fresh['kind'], 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': command, 'route': 'source', 'execution': None})
        report.append('new case ' + path)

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
print('\n'.join(report))
