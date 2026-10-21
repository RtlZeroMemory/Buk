"""BORROW-CLOSEOUT-001 CLOSEOUT-A: census re-pin and the rows CLOSEOUT-A closes or records (BP-R77, BP-R168).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/closeout-a-census.py <base> [<row id>,<row id>...]

<base> is the commit CLOSEOUT-A branched from (or the FINAL-INT head it merged); every census-pinned file this
branch changed since it is re-pinned. Idempotent: rows that exist are updated, rows another branch has not
added yet are created, so the script runs again unchanged on the integrated tree.

Closure convention (the CENSUS-TRIAGE / TOTAL-MIR / RELATIONS one): the executed cases become caseRefs (new case
entries take identity and header from the ledger's own projection owner, `tools/borrow-matrix.ps1 census`);
unsafe twins become unsafeTwinRefs; the mechanism is REPAIR (a NEW row keeps NEW) with the observed outcome
and the evidence path, trigger `BORROW-CLOSEOUT-001 CLOSEOUT-A`; openGaps become `current-execution-in-ledger`
plus the gaps the ledger keeps by rule; status stays `open` (`adjudicated` needs the S3 observation anchor).
Rows CLOSEOUT-A only re-routes keep their gaps and get the new reason and owner.
"""
import hashlib
import json
import os
import re
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
EVIDENCE = 'roadmap/assessments/borrow-closeout-001/closeout-a-evidence.md'
TRIGGER = 'BORROW-CLOSEOUT-001 CLOSEOUT-A'
OWNER = 'BORROW-CLOSEOUT-001 CLOSEOUT-A'
base = sys.argv[1]

R = 'tests/corpus/run/borrow-closeout/'
F = 'tests/corpus/fail/borrow-closeout/'
M = 'tests/borrow-matrix/'

# id -> (cases, unsafe twins, observed outcome, description of a new row or None, diagnostic ids of the new row)
CLOSED = {
    'internal-error/generic-struct-list-var-mustdrop-MIR025': (
        [R + 'generic-struct-list-var-mustdrop-valid.buk'],
        [F + 'generic-struct-list-var-mustdrop.buk'],
        'a generic `var bag = Bag[I.Item] { Items: List[I.Item]; Count }` is located SEM166 at the template, as its '
        'concrete twin Bag[Resource] (was the instance internal error MIR025 invalid parameters): BodyBinding\'s '
        'policy-discharged List permission (BF-G3 ruling A) now covers only the queried List value itself, matching '
        'MIR\'s registered-cleanup rule that exempts only a storage-owner root, so a List reached as a struct member '
        'carries its payload\'s obligation. The valid twin (a policy-discharged `var items` transferred into the '
        'returned Bag) runs 42 natively and in an oracle build, Production and shadow-assert.', None, []),
    'internal-error/nested-list-create-without-discharge-MIR037': (
        [R + 'nested-list-create-unbounded-payload-valid.buk'],
        [F + 'nested-list-create-without-discharge.buk'],
        '`List[List[I.Item]].Create(1)` without a discharge is located SEM227 at the template, as its concrete twin '
        'List[List[Resource]] (was the instance internal error MIR037 invalid List.Create discharge); an unbounded payload still needs none (valid twin, 42 native and oracle build): a container '
        'payload is stored, never the queried List local, so BodyBinding.bindDischarge asks the unexempted cleanup '
        'shape (payloadRequiresDischarge).', None, []),
    'internal-error/struct-tuple-generic-list-MIR018': (
        [R + 'generic-struct-tuple-list-field.buk', R + 'generic-struct-tuple-list-field-concrete-use.buk'],
        [F + 'generic-struct-tuple-list-field-scratch.buk'],
        'a generic struct with a tuple field holding List[T] (`Wrap[T] { P: (List[T], i32) }`), filled inline in a '
        'generic template and destructured, runs 42 natively and in an oracle build, Production and shadow-assert '
        '(was MIR018 invalid field projection): MirLowering.substitute materialized type applications but left '
        'structural tuples unsubstituted, so Wrap[i32].P kept the template tuple (List[T], i32) while the verifier '
        'saw (List[i32], i32); it now substitutes a tuple\'s elements and resolves the interned instance tuple, as '
        'for callables and applications. The scratch twin stays SEM351.',
        'MIR018 invalid field projection on a generic struct whose field is a tuple holding List[T] '
        '(`struct Wrap[T] { P: (List[T], i32); }`) filled inline in a generic template and destructured '
        '(rev-closeout-b-r2 P3-2, probe tupf-storage); the scratch twin is SEM351.', ['MIR018']),
    'internal/var-holder-field-box-get-view-MIR070': (
        [R + 'var-holder-box-get-match.buk', R + 'var-holder-box-get-is.buk', R + 'var-holder-box-get-generic.buk',
         R + 'var-holder-box-get-reassigned.buk'],
        [F + 'var-holder-box-get-write-while-bound.buk'],
        'a var holder\'s Option[Box] field read through Get() in match and `is` forms (and the generic Bag[T] a2 form) '
        'runs 42 natively and in an oracle build in both verification modes (was MIR070, MIR061 for the `is` form): '
        'MirValueVerification verifies Box.Get\'s MutView-held operand in place (verifyObserved), as HIR does; the '
        'holder written while the binding lives stays SEM202.',
        'rev-total-verify P3-5 (h1): a var holder\'s Option[Box] field matched and read through Get() fails closed '
        'with MIR070 "invalid Copy read through View" (the `is` sibling MIR061).', ['MIR070', 'MIR061']),
    'internal-error/box-get-noncopy-payload-MIR061': (
        [R + 'box-get-noncopy-payload-span.buk'],
        [F + 'box-get-noncopy-payload-move-while-viewed.buk', F + 'box-get-noncopy-payload-returned-span-move.buk'],
        'Box.Get() lends a View of any payload (StorageBinding.tryLocalUnary; the row\'s earlier "Copy-only" contract '
        'argument named no language text and is withdrawn). `r.Get().AsSpan()` over a Box[List[Span[u8]]] runs 42 '
        'natively, in an oracle build and under shadow-assert: BorrowCalls.compilerKnownOperandPlace looks through '
        'the place-preserving view read to Box.Get\'s referent. Moving the Box while the span lives is SEM202.',
        None, []),
    'internal/view-replace-allocation-backed-holder-MIR062': (
        [R + 'two-token-nested-exchange.buk'],
        [F + 'two-token-nested-exchange-scratch.buk'],
        'the non-generic nested two-token exchange z8d `a.Replace(b.Replace(take e))` (MIR056/MIR062 on earlier '
        'trees) runs 42 natively and in an oracle build on 9d4f8c57f and on CLOSEOUT-A (RELATIONS FN2 and TV-16 '
        'closed it); the scratch twin stays SEM329.', None, []),
    'internal/imported-generic-pattern-lent-view-CMP001': (
        [M + 'total-verify/tv19b-sf-imported-generic-change-receiver-unused-binding',
         M + 'total-verify/tv19b-sf-imported-generic-change-receiver-binding-used-some',
         M + 'total-verify/tv19b-sf-imported-generic-binding-write-while-bound'],
        [M + 'total-verify/tv19b-sf-imported-generic-binding-callable-write-while-bound',
         M + 'total-verify/tv19b-sf-imported-generic-binding-discard-while-bound'],
        'the consumer of an imported generic with an unused `is` binding through `change self` runs 42 in the '
        'source-path and published-artifact library modes (was CMP001, MIR022 on ffe430cce): ImportedGenericHir '
        'requests the template-level lent view of every imported template\'s pattern projection (the facts '
        'declaration completion demands per instance). The census note "the imported HIR names the subject by its '
        'value type" was inexact: the subject keeps MutView[Option[T]]; the binding\'s MutView[T] was never '
        'requested at template level. TV-19b re-adjudication (2026-10-21): the old unsafe twin (Change lend of self.Item to '
        'Touch[T] while the `is` binding lives) is sound and accepted 42 in both library modes, native and oracle '
        'build, Box[i32] instance too: the inferred Touch access summary neither changes nor invalidates its parameter, '
        'exactly as the concrete twin (accepted; a clearing Touch is SEM202), and no unbounded-T helper can discard '
        'the payload (SEM149). The real unsafe twins: a caller-supplied callable lend is SEM202 at the producer; the '
        'discarding generic helper is SEM149 at the producer.', None, []),
    'member-observation/SOLVER/C20-named-local-callable-MIR051': (
        ['solver-evidence/production/c20-take-callable-field', R + 'selectable-callable-field-direct.buk',
         R + 'selectable-callable-field-ceiling.buk', R + 'take-function-name-argument.buk'],
        [F + 'selectable-callable-field-pointer-contained.buk', M + 'closeout/selectable-callable-field-boundary'],
        'BP-R177/R180: MirAsync.prepareSpecialization refines a field-carried `suspends` callable (aggregate-only '
        'slots; a closed type with no producer refines Direct). The C20 fixture reaches CodegenReady with a Direct '
        'Run (BorrowBaselineProductionTests pin flipped); field-carried Direct and suspends-ceiling producers run 42 '
        'natively and in an oracle build. A type a pointer or a boundary type contains stays open and its '
        'invocation, or the call of an imported Selectable function, is the located SEM421 (runtime-erased '
        'Selectable dispatch), never MIR051.', None, []),
    'qualification-residual/tests/borrow-matrix/audit/b7/dg01b-mutview-array-in-look-container-getmut.buk': (
        [R + 'token-field-of-change-container-getmut.buk', R + 'token-field-of-change-self-getmut.buk',
         R + 'token-field-of-var-holder-getmut.buk'],
        [F + 'token-field-of-look-container-getmut.buk', F + 'token-field-of-look-self-getmut.buk'],
        'BP-R173: GetMutChecked through a MutView field of a Look container (and of Look self) is the binder\'s '
        'located SEM202 (BodyBinding: a token reached through a non-mutable container is shared, language/'
        'ownership.md); it was HIR055 infrastructure. Change container, change self and var holder twins run 42.',
        None, []),
    'internal/closure-look-token-capture-HIR079': (
        [R + 'closure-look-token-replace.buk'],
        [F + 'closure-look-token-replace-scratch.buk'],
        'BP-R180 item 2 (CLOSEOUT-C probe h3): a closure writing through a directly held Look write token '
        '(`slot.Replace(...)`) captures the token by Look (ClosureBinding.captureDemands, language/callables.md, '
        'OD2b); it was a Change demand of a Look parameter that HIR refused (HIR079 "invalid callable capture", '
        'infrastructure, also on main). The storage form runs 42 natively and in an oracle build; the scratch form '
        'is SEM329, as the closure-free form.',
        'A closure literal capturing a Look write token and writing through it (`var f: func change() = || { '
        'slot.Replace(...) }; f();`) fails consumer verification with HIR079 "invalid callable capture" '
        '(infrastructure), on main 6383be76b and 9d4f8c57f.', ['HIR079']),
}

# Rows CLOSEOUT-A adjudicated but does not close: new reason and owner, gaps kept.
ROUTED = {
    'internal/p17-map-collect-captured-claim-shadow-instantiated': (
        'BP-R196: the Instantiated reading is the right phase in kind. A scratch-backed twin (a Shared allocated in '
        'a scratch region, Retain()ed by the Map closure into a Collect result that leaves the region) is ACCEPTED '
        'by Production on main 6383be76b, the Sprint 2 candidate and FINAL-INT 9d4f8c57f (native 42, oracle build '
        'exit 125 BUK_RUNTIME_ORACLE_VIOLATION_V1) and rejected only by shadow-assert at Instantiated (SEM351 in '
        'Std.Kernel.CollectStep): probes roadmap/assessments/borrow-closeout-001/probes/p17-scratch-shared-retain-'
        'collect-{wrong-code,count-wrong-code}.buk. p17 itself (Shared in storage) is the false rejection of the '
        'same reading. Repair (ruling BP-R196 (b)): a template whose result type is open infers BackedBy(result, the '
        'sources its returned values flow from) so SemanticGeneric callers see the backing in Production.',
        'BORROW-CLOSEOUT-001 CLOSEOUT-B successor (BP-R196)'),
}


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


# An optional second argument names the rows to process (comma-separated): a rerun on a tree that integrated
# newer adjudications of the other rows leaves those rows as they are.
if len(sys.argv) > 2:
    only = set(sys.argv[2].split(','))
    CLOSED = {key: value for key, value in CLOSED.items() if key in only}
    ROUTED = {key: value for key, value in ROUTED.items() if key in only}

with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
case_ids = {case['id'] for case in census['cases']}
report = []

# Re-pin the census-pinned files this branch changed.
changed = set(subprocess.run(['git', 'diff', '--name-only', base], capture_output=True, text=True, check=True).stdout.split())
for source in census['sourceFiles']:
    if source['path'] in changed and os.path.isfile(source['path']) and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['sourceSha256'] != sha(case['path']):
        case['inputSha256'] = case['sourceSha256'] = sha(case['path'])
        report.append('test-method ' + case['id'])

# New case entries, projected by the ledger's own owner.
with open('development/test-affinity.json', encoding='utf-8') as handle:
    affinity = json.load(handle)
patterns = [rule['pattern'] for rule in affinity['rules'] if 'Category=BorrowBaselineLedger' in (rule.get('filters') or [])]
wanted = sorted({path for cases, twins, _, _, _ in CLOSED.values() for path in cases + twins
                 if path not in case_ids and os.path.exists(path) and any(re.search(p, path) for p in patterns)})
# Existing case entries whose inputs this branch changed are re-projected in place (a re-pinned header).
refreshed = sorted({case['id'] for case in census['cases'] if case['kind'] != 'test-method'
                    and any(c == case['path'] or c.startswith(case['path'] + '/') for c in changed)})
wanted = sorted(set(wanted) | set(refreshed))
if wanted:
    os.makedirs('.buk/census', exist_ok=True)
    with open('.buk/census/closeout-a-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(wanted, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths .buk/census/closeout-a-paths.json '
                    '-Output .buk/census/closeout-a-projection.json'], check=True, capture_output=True)
    with open('.buk/census/closeout-a-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in wanted:
        entry = projected[path]
        assert not entry['header']['problems'], (path, entry['header']['problems'])
        if path in case_ids:
            existing = next(case for case in census['cases'] if case['id'] == path)
            existing.update({'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                             'header': entry['header']})
            report.append('case re-projected ' + path)
            continue
        kind = 'file' if os.path.isfile(path) else entry['kind']
        census['cases'].append({'id': path, 'kind': kind, 'path': path, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'],
                                'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                       + ' -Output .buk/borrow-baseline-001/replay',
                                'route': 'source', 'execution': None})
        case_ids.add(path)
        report.append('case ' + path)


BASE_TREE = subprocess.run(['git', 'rev-parse', base + '^{tree}'], capture_output=True, text=True, check=True).stdout.strip()


def new_row(key, description, diagnostics, cases):
    return {
        'id': key, 'sourceKey': key,
        'sourceRecord': {'sourceKey': key, 'sourcePath': EVIDENCE, 'historicalDescription': description,
                         'historicalTree': None, 'historicalDiagnosticIds': diagnostics},
        'censusKind': 'internal-error', 'rowKind': 'internal-error', 'caseRefs': [], 'historicalPins': [],
        'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'programme-owned', 'owner': OWNER,
        'mechanism': {'verdict': 'REPAIR', 'reason': '', 'trigger': TRIGGER, 'stdImpact': 'none'},
        'status': 'open', 'openGaps': [], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': base, 'sourceChanges': True, 'baseTree': BASE_TREE},
        'applicability': {'state': 'pending', 'candidateKind': 'internal-error', 'censusRefs': [key],
                          'reason': 'Closeout observation (CLOSEOUT-A).', 'reviewEvidence': None},
        # An internal/ row keeps its required variants (BorrowBaselineLedgerTests requiredVariants).
        'requiredVariants': [{'id': 'acceptance-runs', 'caseRefs': [], 'status': 'open',
                              'reason': 'The valid forms are accepted and run natively and in an oracle build; '
                                        'the unsafe twins stay rejected.'}],
        'historicalObservations': [], 'presentSourceAssertions': []}


for key, (cases, twins, observed, description, diagnostics) in CLOSED.items():
    if key not in rows:
        assert description is not None, key
        row = new_row(key, description, diagnostics, cases)
        census['rows'].append(row)
        rows[key] = row
        report.append('new row ' + key)
    row = rows[key]
    if key == 'internal-error/box-get-noncopy-payload-MIR061':
        row['contractArgument'] = None
    for path in cases:
        if path in case_ids and path not in row['caseRefs']:
            row['caseRefs'].append(path)
    # A case re-adjudicated as a valid case of the row is no longer its unsafe twin.
    row['unsafeTwinRefs'] = [twin for twin in row['unsafeTwinRefs'] if twin['caseId'] not in cases]
    known = {twin['caseId'] for twin in row['unsafeTwinRefs']}
    for twin in row['unsafeTwinRefs']:
        if twin['caseId'] in twins:
            twin['mechanism'] = row['owner']  # the ledger binds a twin to its row's owner
    for path in twins:
        if path in case_ids and path not in known:
            row['unsafeTwinRefs'].append({'caseId': path, 'mechanism': row['owner'],
                                          'distinction': 'the unsafe twin of the row repair; stays rejected',
                                          'reviewed': False})
    for variant in row.get('requiredVariants', []):
        if not variant['caseRefs']:
            variant['caseRefs'] = [path for path in cases if path in case_ids]
            if variant['caseRefs']:
                variant['status'] = 'covered'
    verdict = 'NEW' if row['mechanism']['verdict'] == 'NEW' else 'REPAIR'
    reason = 'Executed by CLOSEOUT-A: ' + observed + ' Evidence: ' + EVIDENCE + '.'
    previous = row['mechanism'].get('reason', '')
    if previous and not previous.startswith('Executed by CLOSEOUT-A'):
        reason += ' Earlier reason: ' + previous
    elif ' Earlier reason: ' in previous:
        reason += ' Earlier reason: ' + previous.split(' Earlier reason: ', 1)[1]
    row['mechanism'] = {'verdict': verdict, 'reason': reason, 'trigger': TRIGGER,
                        'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    kept = [gap for gap in row['openGaps'] if gap.startswith('missing-pin:')]
    variants = ['variant:' + variant['id'] for variant in row.get('requiredVariants', []) if not variant['caseRefs']]
    row['openGaps'] = ['current-execution-in-ledger'] + kept + [gap for gap in variants if gap not in kept]
    report.append('closed ' + key)

for key, (reason, owner) in ROUTED.items():
    if key not in rows:
        continue
    row = rows[key]
    previous = row['mechanism'].get('reason', '')
    text = 'Adjudicated by CLOSEOUT-A: ' + reason
    if previous and not previous.startswith('Adjudicated by CLOSEOUT-A'):
        text += ' Earlier reason: ' + previous
    elif ' Earlier reason: ' in previous:
        text += ' Earlier reason: ' + previous.split(' Earlier reason: ', 1)[1]
    row['mechanism'] = {'verdict': 'REPAIR', 'reason': text, 'trigger': owner,
                        'stdImpact': row['mechanism'].get('stdImpact') or 'none'}
    row['owner'] = owner
    report.append('routed ' + key)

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
