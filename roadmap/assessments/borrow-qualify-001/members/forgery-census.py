"""FORGERY census re-pin and rows (BORROW-QUALIFY-001 T5.2; BP-R77, BP-R130 (c)).

Run from the worktree root: python roadmap/assessments/borrow-qualify-001/members/forgery-census.py <base>
Re-pins the sha256 of every census sourceFiles entry and test-method case whose file this branch
changed since <base> (a test-method file must differ from <base> by pure insertion unless the case is
one this member adds), never touching an observation or a compiler, assembly or driver identity.
Then adds the carried verifier-gap row of BP-R130 (c) with its test-method pin. Idempotent.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base = sys.argv[1]

GAP = 'verifier-gap/allocator-role-relabel'
PIN_PATH = 'tests/Buk.Tests/MirVerifierTests.fs'
PIN_NAME = 'VerifierGap allocator-role-relabel is accepted at SemanticGeneric'
PIN = 'test/' + PIN_PATH + '#' + PIN_NAME
OWN = {PIN}


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def pure_insertion(path):
    diff = subprocess.run(['git', 'diff', '-U0', base, '--', path], capture_output=True, text=True, check=True).stdout
    return all(line.split(' ')[1].endswith(',0') for line in diff.splitlines() if line.startswith('@@'))


changed = set(subprocess.run(['git', 'diff', '--name-only', base], capture_output=True, text=True,
                             check=True).stdout.split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)

report = []
for source in census['sourceFiles']:
    if source['path'] in changed and source['sha256'] != sha(source['path']):
        source['sha256'] = sha(source['path'])
        report.append('source ' + source['path'])

cases = {case['id']: case for case in census['cases']}
if PIN not in cases:
    census['cases'].append({'id': PIN, 'kind': 'test-method', 'path': PIN_PATH, 'variant': PIN_NAME,
                            'inputSha256': sha(PIN_PATH), 'sourceSha256': sha(PIN_PATH), 'header': None,
                            'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~'
                                                   'MirVerifierTests.' + PIN_NAME + '"',
                            'route': 'source', 'execution': None})
    report.append('case ' + PIN)

for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['sourceSha256'] != sha(case['path']):
        assert case['id'] in OWN or pure_insertion(case['path']), case['id']
        case['sourceSha256'] = case['inputSha256'] = sha(case['path'])
        report.append('method ' + case['id'])

rows = {row['id']: row for row in census['rows']}
if GAP not in rows:
    reason = ('BP-R130 (c): SemanticGeneric admits an `in storage: Allocator` parameter of a local function relabelled '
              'Role=Ordinary (forged MIR through Pipeline.tryAdmitSemanticGenericUnchecked; MirLowering copies the HIR '
              'Role). HIR ties Role to a declaration only for Main and the entry failure reporter, and no '
              'authenticated MIR fact records a local function\'s declared roles, so there is no rule to mirror. '
              'Reachable only through forged input: lowering takes roles from verified HIR. REPAIR in MirContracts: '
              'authenticate each function\'s parameter roles against its HIR declaration. Pinned by the named gap '
              'pin ' + PIN + ' (asserts today\'s acceptance; it fails when the gap closes).')
    census['rows'].append({
        'id': GAP, 'sourceKey': GAP,
        'sourceRecord': {'sourceKey': GAP,
                         'sourcePath': 'roadmap/assessments/borrow-qualify-001/members/forgery.md',
                         'historicalDescription': 'BP-R122/BP-R130 converted vacuous MIR064 site '
                                                  '(MirVerifierTests, allocator Role relabel) routed to MirContracts.',
                         'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': 'internal-error', 'rowKind': 'verifier-tripwire', 'caseRefs': [PIN], 'historicalPins': [],
        'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'programme-owned',
        'owner': 'MirContracts (BORROW-QUALIFY-001 FORGERY carry)',
        'mechanism': {'verdict': 'REPAIR', 'reason': reason, 'trigger': 'MirContracts parameter-role authentication',
                      'stdImpact': 'none'},
        'status': 'open', 'openGaps': ['owning-mechanism-repair'], 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                             'baseCommit': '6383be76b54aaabc18e105b15d34cce4b5b47822', 'sourceChanges': True,
                             'baseTree': '34de622105d074c09dd9506753bb283cd9a322ec'},
        'applicability': {'state': 'pending', 'candidateKind': 'internal-error', 'censusRefs': [GAP],
                          'reason': 'Verifier gap found by the BP-R122 site conversion (BP-R130 (c)); carried '
                                    'REPAIR, pinned by its named gap test.',
                          'reviewEvidence': None},
        'historicalObservations': []})
    accounting = census['provisionalAccounting']
    for counter in ['sourceRows', 'applicableOpenSourceRows', 'linkedOpenObligationIds']:
        accounting[counter] += 1
    accounting['partitionCounts']['programme-owned'] += 1
    report.append('row ' + GAP)

kinds = {}
for row in census['rows']:
    kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
census['provisionalAccounting']['candidateSourceRowsByKind'] = dict(sorted(kinds.items()))
census['provisionalAccounting']['canonicalCases'] = len(census['cases'])

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
