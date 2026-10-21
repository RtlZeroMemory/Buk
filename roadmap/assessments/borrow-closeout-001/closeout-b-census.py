"""BORROW-CLOSEOUT-001 CLOSEOUT-B: census re-pin and the rows CLOSEOUT-B closes or records (BP-R77, BP-R168).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/closeout-b-census.py <base>

<base> is the FINAL-INT head CLOSEOUT-B merged last; every census-pinned file this branch changed since it is
re-pinned (source files and test-method cases; file-case pins are the integration re-pin's,
borrow-core-001/integration-census-repin.py). Idempotent: rows that exist are updated, rows another branch has
not added yet are created, so the script runs again unchanged on the integrated tree.

Closure convention (CLOSEOUT-A's): the executed cases become caseRefs (new case entries take identity and header
from the ledger's own projection owner, `tools/borrow-matrix.ps1 census`); unsafe twins become unsafeTwinRefs;
the mechanism keeps REPAIR or NEW with the observed outcome and the evidence path, trigger
`BORROW-CLOSEOUT-001 CLOSEOUT-B`; openGaps become `current-execution-in-ledger` plus the gaps the ledger keeps by
rule; status stays `open` (`adjudicated` needs the S3 observation anchor).
"""
import hashlib
import json
import os
import re
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EVIDENCE = 'roadmap/assessments/borrow-closeout-001/closeout-b-evidence.md'
TRIGGER = 'BORROW-CLOSEOUT-001 CLOSEOUT-B'
base = sys.argv[1]

R = 'tests/corpus/run/borrow-closeout/'
F = 'tests/corpus/fail/borrow-closeout/'
P = 'roadmap/assessments/borrow-closeout-001/probes/'
C = 'roadmap/assessments/borrow-core-001/probes/'

# BP-R219 wrapper shapes of the open-element template rule (corpus pairs open-element-<shape>-*).
WRAPPERS = ['opt-inline', 'opt-call', 'result-inline', 'user-enum-inline', 'struct-inline', 'tuple-call']
# BP-R227 direct open fields beside an allocation (corpus pairs open-element-<shape>-*).
DIRECT = ['pair-field', 'tuple-box', 'enum-both']
# BP-R236f pattern-bound routes: a field of a Take Holder[T] parameter and the payload of a Take Option[T].
DIRECT += [shape + '-' + route + '-destructure' for route in ['field', 'option'] for shape in ['pair', 'tuple', 'enum']]
# BP-R236/BP-R236b reviewer routes (rev-closeout-b-2 pc/pe/pt/pn) and W4/W5 regressions.
R236_RUN = [R + 'open-pair-r2-' + p + '-storage.buk' for p in ['pc', 'pe', 'pt', 'pn']] + [R + 'once-getorinit-storage-init.buk']
R236_FAIL = [F + 'open-pair-r2-' + p + '-scratch-escape.buk' for p in ['pc', 'pe', 'pt', 'pn']] + [
    F + 'once-getorinit-scratch-init.buk', F + 'open-pair-buffer-scratch-escape.buk', F + 'chain-view-type-drop-escape.buk',
    F + 'lend-mutate-step-change-list.buk']

# id -> (cases, unsafe twins, observed outcome)
CLOSED = {
    'soundness/template-open-item-backing-production': (
        [R + 'open-element-template-storage.buk', R + 'collect-storage-claims.buk']
        + [R + 'open-element-' + shape + '-storage.buk' for shape in WRAPPERS],
        [F + 'open-element-template-scratch-escape.buk', F + 'collect-scratch-claims-escape.buk']
        + [F + 'open-element-' + shape + '-scratch-escape.buk' for shape in WRAPPERS] + [
         P + 'p17-scratch-shared-retain-collect-wrong-code.buk', P + 'p17-scratch-shared-retain-collect-count-wrong-code.buk'],
        'BP-R196 (b): a template whose result owns elements of an open type (`List[I.Item]`, MirFacts.'
        'ownsOpenTemplateType) is inferred with values of its open types carrying what an application substitutes '
        '(MirRelationInference.inferFrom openSource), so Std.Kernel.CollectIntoList states backed_by(result, '
        'iterator, storage); a call retention of a Change source joins as backing only (CRS1, as BorrowIssue.'
        'retentionKeeps reads it). A user Collect-like template over a scratch-backed iterator was accepted wrong '
        'code with the rule off (native 42, oracle build 125) and is the located SEM351 in Production and '
        'shadow-assert; Std Collect over scratch claims is SEM351; the p17u/p17w and both p17 wrong-code probes are '
        'SEM351 in both modes; the storage twins run 42 natively and in an oracle build in both modes. BP-R219 '
        '(rev-closeout-b-r1 P1-1): the first gate read only the outer type container payload, so a template '
        'returning Option[List[I.Item]] built inline was accepted wrong code (native 42, oracle build 125); the gate '
        'now covers a result holding, at any depth (application arguments, struct, tuple and union fields, enum case '
        'payloads, inline arrays, containers), a container whose payload holds an open type. The Option (inline and '
        'Gather-call), Result, user-union and struct escapes are the located SEM351; their storage twins run 42 '
        'natively and in an oracle build. An open value held directly beside an unrelated container (Pair) is the '
        'open row soundness/template-open-field-beside-allocation.'),
    'soundness/template-open-field-beside-allocation': (
        [R + 'open-element-' + shape + '-storage.buk' for shape in DIRECT] + R236_RUN,
        [F + 'open-element-' + shape + '-scratch-escape.buk' for shape in DIRECT] + R236_FAIL,
        'BP-R227: a template whose result holds an open type and that calls an interface slot applying an '
        'associated relation no conformance selects (I.Next: applies(Self.ItemRelation, result.Some, self)) leaves '
        'its result undescribed for its applications (MirRelationInference.inferFrom deferredToApplications), as a '
        'result without facts of its own already was (Wrap). Pair[I.Item] { Item; Buf: List[u8] }, (I.Item, '
        'List[u8]) and a union case carrying both were accepted wrong code (pre-existing on main 6560eba58: native '
        '42, oracle build 125) and are the located SEM351 in Production; their storage twins run 42 natively and in '
        'an oracle build; the source-free pair tests/borrow-matrix/closeout-b/sf-open-element-pair-* passes. '
        'BP-R236 (parts 1 and 2) replaced the trigger by a provenance check, and BP-R236f names a pattern-bound '
        'local by the scrutinee place path: a field of a Take Holder[T] parameter or the payload of a Take Option[T] '
        'moved into Pair, a tuple or a union case beside a List[u8] was accepted wrong code (also on main 6560eba58: '
        'native 42, oracle build 125; the store recovery omitted the open part) and is the located SEM351 in '
        'Production and shadow-assert; the storage twins run 42 natively and in an oracle build. The reviewer routes '
        'pc/pe/pt/pn (open-pair-r2-*), a scratch-allocated buffer (caller default follows the in allocator), a '
        'Chain[Span[u8]] view (type-level drop only where the substituted type cannot hold a borrow) and a lending '
        'item stored into a Change list (BP-R251a) are located; Once.GetOrInit (a result that only borrows self stays '
        'described) runs 42 with a storage init and its scratch init is SEM329.'),
    'internal/p17-map-collect-captured-claim-shadow-instantiated': (
        [R + 'map-collect-captured-claim.buk', R + 'stored-only-backing-callable-result.buk'],
        [F + 'map-collect-scratch-claim-escape.buk', F + 'stored-only-backing-scratch-resource.buk',
         F + 'stored-only-backing-stated-scratch.buk'],
        'storesOnlyBacking (BorrowForwarding.incomingDependencies): a stored value that can hold neither a view nor '
        'a callable keeps, of the callable it was computed through, only the environment allocation backing, which '
        'the Change input retention covers (CRS1). The Map/Collect program ran in Production but failed closed with '
        'SEM351 at the CollectStep[MapIterator] instance under shadow-assert; it now runs 42 natively and in an oracle '
        'build under shadow-assert; the scratch-region twin stays SEM351. Ruling BP-R229: a Change callable parameter '
        'whose result (no view, no callable) is stored into a Change target is admitted in the callee; the caller '
        'carries the captures, so a scratch capture is SEM329 at the caller (stored-only-backing-* pair).'),
    'internal-error/replace-return-explicit-contract-MIR062': (
        [F + 'replace-span-payload-explicit-contract.buk'],
        [F + 'replace-span-payload-' + shape + '-before.buk' for shape in ('stored', 'put', 'token-write')],
        'Span-payload variant (rev-repairs-r4 P2): a Replace result of a Span payload returned under a stated '
        'contract was internal MIR062 (inference failed) on FINAL-INT. MirRelationInference.pointRead reads an '
        'element selection as its container entry (selectedEntry) and the read input itself (RootOrigin) as its '
        'entry, an upper bound; the explicit-contract program is the located SEM358, and spare reaching `from` '
        'before the Replace (AddReserved, a Put call, a token write) is the located SEM358 (BP-R231). With no store '
        'before the Replace the moved-out value is the entry element of `from`: r5-replace-spare-used-before runs 42 '
        'natively and in an oracle build (re-pinned as a run case on FINAL-INT).'),
    'false-rejection/shared-retain-read-as-receiver-backed': (
        [R + 'shared-retain-claim-past-receiver.buk', P + 'shared-retain-receiver-backing-sem351.buk'],
        [F + 'shared-retain-claim-scratch-escape.buk'],
        'a retained Shared claim returned past its receiver local runs 42 natively and in an oracle build in both '
        'verification modes on FINAL-INT 6765b2112 and on CLOSEOUT-B (SEM351 on main 6560eba58): a no-view result '
        'backed by a local source keeps the backing the source carries, not a loan of its place (BorrowIssue.'
        'resultSourceBacking, v11). The scratch-backed twin stays SEM351.'),
}


# New rows CLOSEOUT-B records (BP-R226): id -> (census kind, cases, unsafe twins, owner, verdict, description, reason).
PROBES = 'roadmap/assessments/borrow-closeout-001/probes/'
NEW = {
    'false-rejection/source-free-undescribed-template-own-backing': (
        'false-rejection', [], [],
        'BORROW-PRECISION-001 CLOSEOUT-B', 'NEW',
        'BP-R227 (2026-10-21): an imported template whose result is left undescribed for its applications '
        '(GatherX: Pair[I.Item] with the item of I.Next) is SEM358 at the consumer instantiation when the instance '
        'also carries a backing of its own (Buf in storage): the consumer compares the instance with the empty '
        'published contract (probe ' + PROBES + 'sf-open-element-pair-valid). The same program in one package runs 42 '
        'natively and in an oracle build.',
        'BP-R235: NEW. A precise reading needs a contract form that publishes the template own result facts while '
        'deferring the open-typed paths read through an unselected associated relation to each application (a mixed '
        'described/deferred contract), which .bki cannot express today. Follow-up slice '
        'roadmap/slices/BORROW-TEMPLATE-DEFERRED-PATHS-001.md. Fail closed meanwhile.'),
    'false-rejection/slot-box-option-open-item-sem351': (
        'false-rejection', [], [], 'BORROW-PRECISION-001 CLOSEOUT-B', 'REPAIR',
        'rev-closeout-b-r2 P3-1: a template returning Slot[I.Item] { S: Box[Option[I.Item]] } built from I.Next, its '
        'storage twin, is SEM351 at the instance (Box[Option[I.Item]].Create in the template body); still SEM351 after '
        'BP-R227. Probe ' + PROBES + 'slot-box-option-item-storage-sem351.buk; the scratch twin is rejected.',
        'Precision: the Box payload of an open item read from I.Next at the instance.'),
    'internal-error/struct-tuple-generic-list-MIR018': (
        'internal-error', [], [], 'BORROW-CLOSEOUT-001 CLOSEOUT-A (routed, BP-R229 message)', 'REPAIR',
        'rev-closeout-b-r2 P3-2: struct Wrap[T] { P: (List[T], i32) } filled inline is internal MIR018 invalid field '
        'projection on a valid program. Probe ' + PROBES + 'struct-tuple-generic-list-mir018.buk.',
        'MIR lowering of a field projection through a tuple field of a generic struct (CLOSEOUT-A area).'),
    'internal-error/generic-struct-list-var-mustdrop-MIR025': (
        'internal-error', [], [], 'routed by the coordinator (BP-R226 step 4)', 'REPAIR',
        'A generic `var bag = Bag[I.Item] { Items: List[I.Item] ... }` passes the binder and its instance fails '
        'MIR025 invalid parameters; the concrete twin is SEM166. Probe ' + PROBES + 'generic-struct-list-var-mustdrop-mir025.buk.',
        'Front-end MustDrop classification (BodyBinding requiresOwnedDisposition: a List of a MustDrop-scope payload '
        'reads as policy-discharged, so a struct holding one is not MustDrop in the template).'),
    'internal-error/nested-list-create-without-discharge-MIR037': (
        'internal-error', [], [], 'routed by the coordinator (BP-R226 step 4)', 'REPAIR',
        'List[List[I.Item]].Create(1) without a discharge passes the binder; the instance fails MIR037 invalid '
        'List.Create discharge. Probe ' + PROBES + 'nested-list-create-without-discharge-mir037.buk.',
        'The binder must require (or reject) the discharge the instance needs.'),
}


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
# The internal/ prefix belongs to the Sprint 1 stub rows (requiredVariants); drop a mis-keyed first write.
# A matrix case moved to a probe (it cannot pin a false rejection without a live mark) leaves the census.
MOVED = {'tests/borrow-matrix/closeout-b/sf-open-element-pair-valid'}
census['cases'] = [case for case in census['cases'] if case['id'] not in MOVED]
for row in census['rows']:
    row['caseRefs'] = [ref for ref in row['caseRefs'] if ref not in MOVED]
census['rows'] = [row for row in census['rows'] if row['id'] not in
                  ('internal/generic-struct-list-var-mustdrop-MIR025', 'internal/nested-list-create-without-discharge-MIR037')]
rows = {row['id']: row for row in census['rows']}
case_ids = {case['id'] for case in census['cases']}
report = []

changed = set(subprocess.run(['git', 'diff', '--name-only', base], capture_output=True, text=True, check=True).stdout.split())
for source in census['sourceFiles']:
    if source['path'] in changed and os.path.isfile(source['path']) and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['sourceSha256'] != sha(case['path']):
        case['inputSha256'] = case['sourceSha256'] = sha(case['path'])
        report.append('test-method ' + case['id'])

# A file case this script registered whose source changed since is projected again below.
owned = {path for cases, twins, _ in CLOSED.values() for path in cases + twins}
owned |= {path for _, cases, twins, *_ in NEW.values() for path in cases + twins}
# Corpus pins this branch moved (BP-R231: the FN2 call-mediated write is located at the caller).
REPINNED = {'tests/corpus/fail/borrow-precision/fn2-call-mediated-write.buk'}
owned |= REPINNED
drifted = {case['id'] for case in census['cases']
           if case['id'] in owned and case['kind'] == 'file' and os.path.isfile(case['path'])
           and case['sourceSha256'] != sha(case['path'])}
if drifted:
    census['cases'] = [case for case in census['cases'] if case['id'] not in drifted]
    case_ids -= drifted
    report.extend('re-projected ' + path for path in sorted(drifted))

with open('development/test-affinity.json', encoding='utf-8') as handle:
    affinity = json.load(handle)
patterns = [rule['pattern'] for rule in affinity['rules'] if 'Category=BorrowBaselineLedger' in (rule.get('filters') or [])]
wanted = sorted({path for cases, twins, _ in CLOSED.values() for path in cases + twins} | {path for _, cases, twins, *_ in NEW.values() for path in cases + twins})
wanted = sorted(set(wanted) | (REPINNED & drifted))
wanted = sorted({path for path in wanted
                 if path not in case_ids and os.path.exists(path) and any(re.search(p, path) for p in patterns)})
if wanted:
    os.makedirs('.buk/census', exist_ok=True)
    with open('.buk/census/closeout-b-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(wanted, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths .buk/census/closeout-b-paths.json '
                    '-Output .buk/census/closeout-b-projection.json'], check=True, capture_output=True)
    with open('.buk/census/closeout-b-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in wanted:
        entry = projected[path]
        assert not entry['header']['problems'], (path, entry['header']['problems'])
        kind = 'file' if os.path.isfile(path) else entry['kind']
        census['cases'].append({'id': path, 'kind': kind, 'path': path, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'],
                                'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                       + ' -Output .buk/borrow-baseline-001/replay',
                                'route': 'source', 'execution': None})
        case_ids.add(path)
        report.append('case ' + path)

for key, (cases, twins, observed) in CLOSED.items():
    if key not in rows:
        report.append('absent row ' + key)
        continue
    row = rows[key]
    for path in cases:
        if path in case_ids and path not in row['caseRefs']:
            row['caseRefs'].append(path)
    # A case the row already lists is no twin of itself (the ledger's self-twin rule).
    row['unsafeTwinRefs'] = [twin for twin in row['unsafeTwinRefs'] if twin['caseId'] not in row['caseRefs']]
    known = {twin['caseId'] for twin in row['unsafeTwinRefs']}
    for twin in row['unsafeTwinRefs']:
        if twin['caseId'] in twins:
            twin['mechanism'] = row['owner']
    for path in twins:
        if path in case_ids and path not in known and path not in row['caseRefs']:
            row['unsafeTwinRefs'].append({'caseId': path, 'mechanism': row['owner'],
                                          'distinction': 'the unsafe twin of the row repair; stays rejected',
                                          'reviewed': False})
    for variant in row.get('requiredVariants', []):
        if not variant['caseRefs']:
            variant['caseRefs'] = [path for path in cases if path in case_ids]
            if variant['caseRefs']:
                variant['status'] = 'covered'
    verdict = 'NEW' if row['mechanism']['verdict'] == 'NEW' else 'REPAIR'
    reason = 'Executed by CLOSEOUT-B: ' + observed + ' Evidence: ' + EVIDENCE + '.'
    previous = row['mechanism'].get('reason', '')
    if previous and not previous.startswith('Executed by CLOSEOUT-B'):
        reason += ' Earlier reason: ' + previous
    elif ' Earlier reason: ' in previous:
        reason += ' Earlier reason: ' + previous.split(' Earlier reason: ', 1)[1]
    row['mechanism'] = {'verdict': verdict, 'reason': reason, 'trigger': TRIGGER,
                        'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    kept = [gap for gap in row['openGaps'] if gap.startswith('missing-pin:')]
    variants = ['variant:' + variant['id'] for variant in row.get('requiredVariants', []) if not variant['caseRefs']]
    row['openGaps'] = ['current-execution-in-ledger'] + kept + [gap for gap in variants if gap not in kept]
    report.append('closed ' + key)

base_commit = subprocess.run(['git', 'rev-parse', base], capture_output=True, text=True, check=True).stdout.strip()
base_tree = subprocess.run(['git', 'rev-parse', base + '^{tree}'], capture_output=True, text=True, check=True).stdout.strip()
for key, (kind, cases, twins, owner, verdict, description, reason) in NEW.items():
    if key in rows:
        # A row another member's record superseded (its executed fix) keeps that record.
        if (rows[key]['mechanism'].get('reason') or '').startswith('Dated 2026-10-21 (BP-R226).'):
            rows[key]['mechanism'].update({'verdict': verdict, 'reason': 'Dated 2026-10-21 (BP-R226). ' + reason})
        continue
    row = {'id': key, 'sourceKey': key,
           'sourceRecord': {'sourceKey': key, 'sourcePath': EVIDENCE, 'historicalDescription': description,
                            'historicalTree': None, 'historicalDiagnosticIds': []},
           'censusKind': kind, 'rowKind': 'production', 'caseRefs': [path for path in cases if path in case_ids],
           'historicalPins': [],
           'contractArgument': {'path': 'language/borrowing.md', 'section': 'Boundary relations',
                                'text': 'A generic template published result relations cover every value its result '
                                        'can hold, including values of its open types.'},
           'unsafeTwinRefs': [{'caseId': path, 'mechanism': owner, 'distinction': 'the unsafe twin; must be rejected',
                               'reviewed': False} for path in twins if path in case_ids],
           'partition': 'programme-owned', 'owner': owner,
           'mechanism': {'verdict': verdict, 'reason': 'Dated 2026-10-21 (BP-R226). ' + reason, 'trigger': TRIGGER,
                         'stdImpact': 'none'},
           'status': 'open', 'openGaps': ['owning-repair'], 'observations': [], 'shrinkage': None,
           'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                                'baseCommit': base_commit, 'sourceChanges': True, 'baseTree': base_tree},
           'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [key],
                             'reason': 'New CLOSEOUT-B row (BP-R226).', 'reviewEvidence': None},
           'historicalObservations': []}
    census['rows'].append(row)
    rows[key] = row
    report.append('added ' + key)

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
