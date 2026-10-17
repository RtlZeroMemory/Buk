"""DIAG member census update (BORROW-WITNESS-001; rulings BP-R77, BP-R95, BP-R104).

Run from the worktree root:
    python roadmap/assessments/borrow-witness-001/members/diag-census.py ffe430cce

1. Re-pins every census sourceFiles hash and every case pin whose file changed since the base, via
   the borrow-matrix census projection (`tools/borrow-matrix.ps1 census`), never by hand. A drifted
   file must be in `git diff --name-only <base>`.
2. Adjudicates the two rows DIAG owns (BP-R95): internal/RAW-RECONSTRUCTION-DIAG-001 (C-1) and
   internal/DIAG-003/item13 (C-2), owner set to DIAG. Status stays open until the integrated ledger
   records current execution.
3. Recomputes the accounting counters.
Idempotent: a second run changes nothing.
"""
import hashlib
import json
import os
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-witness-001/members/diag.md'
TRIGGER = 'BORROW-WITNESS-001 DIAG (Sprint 3)'
OWNER = 'BORROW-WITNESS-001 DIAG'
base = sys.argv[1]


def sha(path):
    with open(path, 'rb') as handle:
        return hashlib.sha256(handle.read()).hexdigest()


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True, encoding='utf-8').stdout


changed = set(git('diff', '--name-only', base).split())
with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

# 1. Re-pins.
# 2a. Source files.
for source in census['sourceFiles']:
    current = sha(source['path'])
    if source['sha256'] != current:
        assert source['path'] in changed, 'unexplained drift ' + source['path']
        source['sha256'] = current
        report.append('source ' + source['path'])

# 2b. Test-method cases keep their method identity; a changed file is re-pinned.
for case in census['cases']:
    if case['kind'] == 'test-method' and case['path'] in changed:
        current = sha(case['path'])
        if case['sourceSha256'] != current or case['inputSha256'] != current:
            case['sourceSha256'] = case['inputSha256'] = current
            report.append('method ' + case['id'])

# 2c. File and package cases through the borrow-matrix census projection.
G5B = 'tests/corpus/fail/borrow-fix-g5b/'
RAW_CASES = [G5B + name + '.buk' for name in ['ie16-raw-view-missing-extent', 'raw-view-missing-provenance',
                                               'raw-view-dead-backing', 'raw-view-missing-alignment',
                                               'raw-mutview-from-shared-pointer']] + [
    'tests/corpus/run/borrow-fix-g5b/raw-span-proven-extent.buk']


def census_case(projected_case):
    """A projected file case in the census schema (the projection omits the route fields)."""
    path = projected_case['id']
    stem = path.rsplit('/', 1)[-1][:-len('.buk')]
    return {'id': path, 'kind': projected_case['kind'], 'path': path, 'variant': 'retained',
            'inputSha256': projected_case['inputSha256'], 'sourceSha256': projected_case['sourceSha256'],
            'header': projected_case['header'],
            'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~' + stem + '"',
            'route': 'source', 'execution': None}


census['cases'] = [census_case(case) if 'path' not in case else case for case in census['cases']]
known_paths = {case['path'] for case in census['cases']}
projected_paths = sorted(set(RAW_CASES) - known_paths | {case['path'] for case in census['cases']
                          if case['kind'] != 'test-method' and (case['path'] in changed
                                                                or any(path.startswith(case['path'].rstrip('/') + '/')
                                                                       for path in changed))})
os.makedirs('.buk/diag-census', exist_ok=True)
with open('.buk/diag-census/census-paths.json', 'w', encoding='utf-8') as handle:
    json.dump(projected_paths, handle)
if projected_paths:
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + projected_paths[0]
                    + ' -CensusPaths .buk/diag-census/census-paths.json'
                    + ' -Output .buk/diag-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/diag-census/census-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
else:
    projected = {}
for path in RAW_CASES:
    if path not in known_paths:
        census['cases'].append(census_case(projected[path]))
        report.append('new case ' + path)
for case in census['cases']:
    if case['id'] in projected and case['kind'] != 'test-method':
        fresh = projected[case['id']]
        if any(case[field] != fresh[field] for field in ['inputSha256', 'sourceSha256', 'header']):
            old_input = case['inputSha256']
            for field in ['inputSha256', 'sourceSha256', 'header']:
                case[field] = fresh[field]
            report.append('case ' + case['id'])
            for row in census['rows']:
                moved = [obs for obs in row['observations'] if obs['caseId'] == case['id'] and obs['inputSha256'] == old_input]
                if moved:
                    row['observations'] = [obs for obs in row['observations'] if obs not in moved]
                    row.setdefault('historicalObservations', []).extend(moved)
                    report.append('  observations to history ' + row['id'] + ' (' + str(len(moved)) + ')')


# 2. Adjudications.
PT = 'test/tests/Buk.Tests/ProjectionExecutionTests.fs#real bound package projects and compiles source-free through stable contracts'


def adjudicate(key, reason, variants, gaps):
    row = rows[key]
    earlier = row['mechanism']['reason'].split(' Earlier reason: ')[-1]
    row['mechanism'] = {'verdict': 'REPAIR', 'reason': reason + ' Record: ' + RECORD + '. Earlier reason: ' + earlier,
                        'trigger': TRIGGER, 'stdImpact': 'none'}
    row['owner'] = OWNER
    for variant in row.get('requiredVariants', []):
        if variant['id'] in variants:
            status, text, refs = variants[variant['id']]
            variant['status'] = status
            variant['reason'] = text
            variant['caseRefs'] = refs
    row['openGaps'] = gaps + ['variant:' + variant['id'] for variant in row.get('requiredVariants', [])
                              if not variant['caseRefs']]
    report.append('adjudicated ' + key)


adjudicate(
    'internal/RAW-RECONSTRUCTION-DIAG-001',
    'No internal error remains: a raw view reconstruction without one of its proofs is the located user '
    'diagnostic SEM397 at View.FromRaw (exit 1), never MIR083. The spec repro is ' + G5B
    + 'ie16-raw-view-missing-extent.buk; each reachable missing proof has a fail case and the proved extent a run '
    'case. Initialization and change access are unreachable from source: the HIR verifier asserts all four proof '
    'classes or none, derived facts are initialized, and the binder requires a MutPtr for a mutable view (SEM312).',
    {'rr01-extent': ('closed', 'One SEM397, exit 1.', [G5B + 'ie16-raw-view-missing-extent.buk']),
     'extent-positive': ('closed', 'Runs.', ['tests/corpus/run/borrow-fix-g5b/raw-span-proven-extent.buk']),
     'provenance': ('closed', 'SEM397.', [G5B + 'raw-view-missing-provenance.buk']),
     'backing': ('closed', 'SEM397.', [G5B + 'raw-view-dead-backing.buk']),
     'alignment': ('closed', 'SEM397.', [G5B + 'raw-view-missing-alignment.buk']),
     'initialization': ('unreachable', 'Unreachable from source: derived raw facts are initialized and the HIR '
                                       'verifier asserts all four proof classes or none.', []),
     'change-authority': ('closed', 'The binder rejects a mutable view from a shared pointer (SEM312) '
                                    'before any raw proof.', [G5B + 'raw-mutview-from-shared-pointer.buk'])},
    ['current-execution-in-ledger'])
adjudicate(
    'internal/DIAG-003/item13',
    'The imported-place MIR061 is gone: a consumer that borrows a Box payload through a published Borrow and '
    'then Exclusive gets the same user diagnostics with and without its producer source, with or without the '
    'fallible wrapper (ProjectionExecutionTests "real bound package projects and compiles source-free through '
    'stable contracts", DIAG-003 item 13 parity loop). The reduced List SplitAtMut cursor program that fails '
    'with "MIR061 forwarded relation cannot weaken its source loan" is a different defect, owned by TOTAL-MIR '
    'as TM-35 (census row internal/splitatmut-list-cursor-forwarded-weaken, BP-R104); DIAG classifies that text '
    'as an invariant in compiler/diagnostics.md.',
    {'historical-MIR061-imported-place': ('closed', 'Parity loop: no MIR061; user diagnostics only.', [PT]),
     'present-source-SEM354': ('closed', 'Parity loop: the with-source build reports the same user diagnostics.', [PT]),
     'nested-BorrowFallible-SEM202': ('closed', 'Parity loop, BorrowFallible variant: identical diagnostics.', [PT]),
     'source-and-source-free-parity': ('closed', 'Parity loop asserts (Id, Message, Range) equality.', [PT]),
     'present-source-MIR061-splitatmut-cursor': ('open', 'TOTAL-MIR TM-35 (BP-R104); not DIAG scope.', ['roadmap/assessments/borrow-baseline-integration-001/probes/bp-r44-m1-splitatmut-mir061.buk'])},
    ['current-execution-in-ledger', 'TOTAL-MIR TM-35 owns the SplitAtMut cursor variant'])

# 3. Accounting.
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
print('\n'.join(report))
