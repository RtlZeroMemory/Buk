"""JOINS census re-pin and rows (BORROW-PRECISION-001 T4.4; rulings BP-R77, BP-R114, BP-R129).

Run from the worktree root: python roadmap/assessments/borrow-precision-001/members/joins-census.py ffe430cce
1. Re-pins the sha256 of every census sourceFiles entry, and of every test-method case, whose file this
   branch changed since <base>. A test-method case is re-pinned only when its own method body is
   byte-identical to <base>. No observation and no compiler, assembly or driver identity is written.
2. Re-projects the file cases whose corpus file this branch changed (header and hashes) through
   tools/borrow-matrix.ps1 census.
3. Adds the internal-error rows: the two class B unmasks (BP-R129) and g02, which class A does not fix: both fail closed, both reproduce on main
   without any mix, both stay programme-owned and open.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
PROBES = 'roadmap/assessments/borrow-precision-001/probes/'
RECORD = 'roadmap/assessments/borrow-precision-001/joins-gate.md'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


def method_body(text, method):
    # The test member named ``method``, from its attribute block to the next member.
    name = '``' + method.split('.')[-1] + '``'
    lines = text.splitlines()
    start = next((i for i, line in enumerate(lines) if name in line and 'member' in line), None)
    if start is None:
        return None
    while start > 0 and lines[start - 1].lstrip().startswith(('[<', 'InlineData', 'Trait', '//')):
        start -= 1
    end = start + 1
    while end < len(lines) and not (lines[end].startswith('    [<') or lines[end].startswith('    member ')):
        end += 1
    return '\n'.join(lines[start:end])


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

report = []
for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

files = []
for case in census['cases']:
    path = case.get('path')
    if path not in changed:
        continue
    if case.get('kind') == 'file':
        files.append(path)
        continue
    if case.get('kind') != 'test-method':
        continue
    digest = sha(path)
    if case['inputSha256'] != digest or case['sourceSha256'] != digest:
        method = (case.get('method') or case['id'].split('#', 1)[1]).split('/', 1)[0]
        before = method_body(git('show', base + ':' + path), method)
        with open(path, encoding='utf-8') as handle:
            after = method_body(handle.read(), method)
        assert before == after, 'method body changed: ' + case['id']
        case['inputSha256'] = digest
        case['sourceSha256'] = digest
        # A method absent at base and at HEAD carries a stale census name (C06 was renamed by the
        # soundness bundle before ffe430cce); its file is re-pinned and the case is reported as such.
        state = 'body identical' if before is not None else 'method name absent at base and HEAD'
        report.append('method %s (%s)' % (case['id'], state))

if files:
    paths_file = '.buk/jp/census-paths.json'
    projection_file = '.buk/jp/census-projection.json'
    with open(paths_file, 'w', encoding='utf-8') as handle:
        json.dump(sorted(files), handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {files[0]} -CensusPaths {paths_file} '
                    f'-Output {projection_file}'], check=True, capture_output=True)
    with open(projection_file, encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for case in census['cases']:
        if case.get('path') in files:
            entry = projected[case['id']]
            assert not entry['header']['problems'], (case['id'], entry['header']['problems'])
            if any(case[field] != entry[field] for field in ['inputSha256', 'sourceSha256', 'header']):
                for field in ['inputSha256', 'sourceSha256', 'header']:
                    case[field] = entry[field]
                report.append('file ' + case['id'])

NEW_ROWS = [
    ('internal/generic-take-identity-view-struct-MIR061', ['MIR061'],
     'BORROW-PRECISION-001 PLACES S2 family (BORROW-PRECISION-SURVIVORS-001; S2 killed as NEW-scale under '
     'BP-R110, so the row stays programme-owned and open)',
     'BorrowExports.weakensSource fails closed (MIR061) on a generic Take identity Id[T](take v: T) applied '
     'to a view struct: the application\'s per-field returns BackedBy(result.A, [p0.A]) and BackedBy(result.B, '
     '[p0.B]) are compared with its own whole-input contract BackedBy(result, [p0]), and p0 is a precise '
     'view-struct source. The base reproduction is a VALID program with no Look/Change mix (should run 42), '
     'so this is a precision row: MIR061 on main 6383be76b and on the JOINS branch. Class B unmasks it on '
     'the former gate pin generic-transfer-mixed (SEM410 before T4.4 masked it), which is also valid under '
     'class B. Related observation: O4 (joins-gate section 7).',
     ['generic-take-identity-view-struct-shared.buk', 'generic-transfer-mixed.buk']),
    ('internal/look-holder-write-token-forward-MIR027', ['MIR027'],
     'BORROW-PRECISION-001 RELATIONS (sibling of P3-2, the MIR027 on the b15m holder-downgrade wrapper)',
     'A write token held in a Look holder (h: Holder { M: MutableSpan[u8] }) forwarded as the exclusive '
     'source of a result fails closed at the relation signature check: MIR027 BoundaryAuthorityMismatch '
     '{ ParameterRoot 0, Path [M] }. The base reproductions (exclusive only, and the field-visible pair) are '
     'INVALID programs: a token downgraded through a Look holder is never an exclusive source, so they need '
     'a located user diagnostic, not an internal error. MIR027 on main 6383be76b and on the JOINS branch. '
     'Class B unmasks it on the former gate pin opaque-mixed-holder-forward (SEM410 before T4.4 masked it).',
     ['look-holder-write-token-forward-exclusive.buk', 'look-holder-write-token-forward-visible.buk',
      'opaque-mixed-holder-forward.buk']),
    ('internal/generic-closure-instance-whole-result-MIR079', ['MIR079'],
     'BORROW-PRECISION-001 PLACES S2 family (generic instance precision; BORROW-PRECISION-SURVIVORS-001, '
     'programme-owned and open, BP-R110)',
     'rev-a g02: a closure coerced to func(Span[u8]): Two[T] inside a generic body fails closed (MIR079 invalid '
     'callable closure) at the Use[Span[u8]] instance. The relations of the closure there carry a whole-result '
     'SharedBorrow(result, [a]) beside result.A, which no atom of the instance reading (result.A, result.B.Some) '
     'covers, so CallableContract.admits refuses it. A valid program: the T = i32 form and the concrete '
     'Two[Span[u8]] closure run 42. The gate record expected FN3 class A to fix it; class A (implemented in T4.4) '
     'does not, because rule 2 admits only an Owned path and the whole-result atom is a borrow.',
     ['generic-closure-instance-whole-result-MIR079.buk']),
]

rows = {row['id']: row for row in census['rows']}
SOURCE_INSPECTION = {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                     'baseCommit': 'f542889c50698bcf42873b74bb2dd5ba39918eeb', 'sourceChanges': True,
                     'baseTree': 'c01502c169d941a9742deec307f39015dfa36c8f'}
for key, ids, owner, reason, probes in NEW_ROWS:
    if key in rows:
        continue
    refs = [PROBES + name for name in probes]
    for ref in refs:
        open(ref, encoding='utf-8').close()
    row = {'id': key, 'sourceKey': key,
           'sourceRecord': {'sourceKey': key, 'sourcePath': RECORD,
                            'historicalDescription': 'JOINS T4.4 observation (BP-R129): ' + reason
                                                     + ' Probes: ' + ', '.join(refs) + '.',
                            'historicalTree': None, 'historicalDiagnosticIds': ids},
           'censusKind': 'internal-error', 'rowKind': 'internal-error',
           'caseRefs': [], 'historicalPins': [], 'contractArgument': None, 'unsafeTwinRefs': [],
           'partition': 'programme-owned', 'owner': owner,
           'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': 'BP-R129', 'stdImpact': 'none'},
           'status': 'open', 'openGaps': ['missing-executable-pin', 'current-execution-in-ledger', 'variant:executed-regression'],
           'observations': [], 'shrinkage': None,
           'sourceInspection': dict(SOURCE_INSPECTION),
           'applicability': {'state': 'pending', 'candidateKind': 'internal-error', 'censusRefs': [key],
                             'reason': 'JOINS T4.4 observation (BP-R129); fails closed; owner named in the row.',
                             'reviewEvidence': None},
           'requiredVariants': [{'id': 'executed-regression', 'caseRefs': [], 'status': 'open',
                                 'reason': 'An internal compiler error cannot be a pin; the owner adds the '
                                           'regression with the fix. Probes: ' + ', '.join(refs) + '.'}],
           'presentSourceAssertions': [],
           'historicalObservations': []}
    census['rows'].append(row)
    accounting = census['provisionalAccounting']
    for counter in ['sourceRows', 'applicableOpenSourceRows', 'linkedOpenObligationIds']:
        accounting[counter] += 1
    accounting['partitionCounts']['programme-owned'] += 1
    report.append('row ' + key)

kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
census['provisionalAccounting']['candidateSourceRowsByKind'] = dict(sorted(kinds.items()))
census['provisionalAccounting']['canonicalCases'] = len(census['cases'])

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')

print('\n'.join(report) if report else 'no change')
