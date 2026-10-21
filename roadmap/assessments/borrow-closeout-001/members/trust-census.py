"""CLOSEOUT-TRUST census re-pin and row closure (BORROW-CLOSEOUT-001, BP-R170; BP-R77, BP-R168).

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-001/members/trust-census.py <base> <evidence>

Re-pins the sha256 of every census sourceFiles entry and test-method case whose file this branch
changed since <base> (a test-method file must differ from <base> by pure insertion unless its only
other edits are this member's own pin), never touching an observation or a compiler, assembly or
driver identity. Then closes the BP-R130 (c) row verifier-gap/allocator-role-relabel by the member
closure convention (TOTAL-MIR, RELATIONS, PLACES, CENSUS-TRIAGE): its gap pin is renamed to the
refusal test that replaced it, the mechanism stays REPAIR with the executed outcome and <evidence>
(the TRX that ran it) in its reason, and openGaps become `current-execution-in-ledger`; status stays
`open` until S3 records the ledger observation anchor. Idempotent.
"""
import hashlib
import json
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
base, evidence = sys.argv[1], sys.argv[2]

GAP = 'verifier-gap/allocator-role-relabel'
PIN_PATH = 'tests/Buk.Tests/MirVerifierTests.fs'
OLD_NAME = 'VerifierGap allocator-role-relabel is accepted at SemanticGeneric'
NEW_NAME = 'an allocator parameter relabelled Ordinary is refused by the authority seal'
OLD_PIN = 'test/' + PIN_PATH + '#' + OLD_NAME
NEW_PIN = 'test/' + PIN_PATH + '#' + NEW_NAME
# Files whose non-insertion edits are this member's own (the pin it replaced).
OWN_FILES = {PIN_PATH}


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

for case in census['cases']:
    if case['id'] == OLD_PIN:
        case.update({'id': NEW_PIN, 'variant': NEW_NAME,
                     'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "FullyQualifiedName~'
                                            'MirVerifierTests.' + NEW_NAME + '"'})
        report.append('case ' + OLD_PIN + ' -> ' + NEW_PIN)

for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed and case['sourceSha256'] != sha(case['path']):
        assert case['path'] in OWN_FILES or pure_insertion(case['path']), case['id']
        case['sourceSha256'] = case['inputSha256'] = sha(case['path'])
        report.append('method ' + case['id'])

for row in census['rows']:
    if row['id'] != GAP:
        continue
    row['caseRefs'] = [NEW_PIN if ref == OLD_PIN else ref for ref in row['caseRefs']]
    reason = ('BP-R130 (c), closed under BP-R170 (BORROW-CLOSEOUT-001 CLOSEOUT-TRUST): the phase authority now '
              'seals each function\'s and template\'s parameter roles as trusted lowering copied them from verified '
              'HIR (MirAuthority, EventEffectAuthority.ParameterRoles, extended by afterInstantiation). A local '
              'function\'s `in storage: Allocator` parameter relabelled Ordinary is refused at SemanticGeneric with '
              '"MIR063 boundary event effect authority mismatch", and the unforged body is admitted. Executed: '
              + NEW_PIN + ' passed in Production and under BUK_VERIFY=shadow-assert (' + evidence + ').')
    if row['mechanism']['reason'] != reason:
        row['mechanism'] = {'verdict': 'REPAIR', 'reason': reason,
                            'trigger': 'BORROW-CLOSEOUT-001 CLOSEOUT-TRUST', 'stdImpact': 'none'}
        row['owner'] = 'MirAuthority (BORROW-CLOSEOUT-001 CLOSEOUT-TRUST)'
        row['openGaps'] = ['current-execution-in-ledger']
        report.append('row ' + GAP)

# BP-R183: the RESIDUALS row (merged from borrow-precision-residuals-001; absent before that merge).
CLEANUP = 'internal-error/cleanup-export-without-must-drop-BKI201'
CLEANUP_PROBE = 'roadmap/assessments/borrow-closeout-001/probes/bki201-cleanup-export-without-must-drop'
CLEANUP_TEST = 'test/tests/Buk.Tests/TrustBoundaryTests.fs#an exported cleanup of a type MustDrop by its fields imports and runs'
for row in census['rows']:
    if row['id'] != CLEANUP:
        continue
    reason = ('BP-R183 (BORROW-CLOSEOUT-001 CLOSEOUT-TRUST): no longer reproduces on 9d4f8c57f. TV-12 (b8110c29d) made '
              'the index verifier read a @cleanup owner as MustDrop by what it stores, as the binder SEM162 does, so '
              'the exported cleanup Finish of Resources (no @must_drop, stores a Shared claim) is projected and admitted. '
              'Executed: ' + CLEANUP_TEST + ' builds the two-package probe ' + CLEANUP_PROBE + ' and runs 42 natively '
              'and in a poison-quarantine-v1 build (' + evidence + '); the forged non-MustDrop owner stays BKI201 '
              '(ProjectionHostileTests TV-12 negative twin). The original probe also returned source.One() past '
              'source, a separate SEM351 from source and source-free alike (Shared.Retain read as backed by its '
              'receiver), reported to the coordinator apart from this row.')
    if row['mechanism']['reason'] != reason:
        row['mechanism'] = {'verdict': 'REPAIR', 'reason': reason,
                            'trigger': 'BORROW-CLOSEOUT-001 CLOSEOUT-TRUST', 'stdImpact': 'none'}
        row['openGaps'] = ['current-execution-in-ledger']
        report.append('row ' + CLEANUP)

# BORROW-FINAL-INTEGRATION-001 dedupe (coordinator note at the RESIDUALS f1cee3880 merge): the RESIDUALS row and
# integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201 are one defect. The BP-R28 row stays (the
# ledger's integration keys pin it) and carries this closure; the RESIDUALS row is removed and its probe kept as a
# caseRef. Any applicability link to the removed row names the kept one.
DUPLICATE_OF = 'integration-observation/BP-R28/export-cleanup-without-mustdrop-BKI201'
rows = {row['id']: row for row in census['rows']}
if CLEANUP in rows and DUPLICATE_OF in rows:
    removed, kept = rows[CLEANUP], rows[DUPLICATE_OF]
    for ref in removed['caseRefs']:
        if ref not in kept['caseRefs']:
            kept['caseRefs'].append(ref)
    kept['mechanism'] = dict(removed['mechanism'])
    kept['openGaps'] = list(removed['openGaps'])
    census['rows'] = [row for row in census['rows'] if row['id'] != CLEANUP]
    for row in census['rows']:
        refs = row['applicability']['censusRefs']
        row['applicability']['censusRefs'] = list(dict.fromkeys(DUPLICATE_OF if ref == CLEANUP else ref for ref in refs))
    accounting = census['provisionalAccounting']
    accounting['sourceRows'] = len(census['rows'])
    open_rows = [row for row in census['rows']
                 if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
    accounting['applicableOpenSourceRows'] = len(open_rows)
    accounting['linkedOpenObligationIds'] = len({link for row in open_rows for link in row['applicability']['censusRefs']})
    accounting['nonCensusSourceRows'] = sum(1 for row in census['rows'] if row['applicability']['state'] == 'non-census')
    kinds = {}
    for row in census['rows']:
        kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
    accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0)
                                               for kind in accounting['candidateSourceRowsByKind']}
    for partition in accounting['partitionCounts']:
        accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)
    report.append('deduplicated ' + CLEANUP + ' into ' + DUPLICATE_OF)

census['provisionalAccounting']['canonicalCases'] = len(census['cases'])

with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
    json.dump(census, handle, indent=2, ensure_ascii=False)
    handle.write('\n')
print('\n'.join(report))
