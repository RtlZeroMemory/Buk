"""BORROW-FINAL-INTEGRATION-001 FROZEN-4: the surface 2 r3 diagnostic row, by script.

Run from the integration worktree root:

    python roadmap/assessments/borrow-final-integration-001/s2r3-census.py [--apply]

Adds the residual row diagnostic/sem351-heap-local-names-allocator-as-source (NEW, diagnostic quality, carried to
BORROW-CLOSEOUT-002 C9). Its new probe becomes a census case through the borrow-matrix census projection (never by
hand); the provisional accounting is recomputed as the integration census scripts do. Dry run unless --apply.
Idempotent.
"""
import argparse
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
CARRIED = 'carried-BORROW-CLOSEOUT-002'
ROW = 'diagnostic/sem351-heap-local-names-allocator-as-source'
PROBE = 'roadmap/assessments/borrow-final-integration-001/probes/sem351-heap-local-direct-store.buk'
REFS = ['tests/corpus/fail/borrow-core/bp-r271-closure-heap-span-escape.buk', PROBE,
        'tests/corpus/fail/memory-safety/carried-loan-look-list-element-stored-callee-local.buk']
REASON = ('NEW (surface 2 r3, diagnostic quality; the verdict is right): the BorrowedResultEscape rendering in '
          'src/Buk.Compiler/MirSourceDiagnostics.fs (DIAG-003 item 10) names the allocator as what the store outlives '
          'when a heap-owned local\'s backing resolves to the allocator: "\'t\' in \'Fill\' escapes into \'l\', which '
          'outlives \'storage\'" for bp-r271-closure-heap-span-escape and for its direct-store form (probe '
          'sem351-heap-local-direct-store), and "\'m\' in \'Build\' escapes into \'l\', which outlives \'storage\'" for '
          'carried-loan-look-list-element-stored-callee-local; main 6560eba58 said the generic "outlives what it '
          'borrows from". Repair: name the owner local, or fall back to the generic text. Carried to BORROW-CLOSEOUT-002 '
          'C9 under BP-R221. Record: ' + RECORD + '.')


def git(*args):
    return subprocess.run(['git', *args], capture_output=True, text=True, check=True).stdout.strip()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--apply', action='store_true')
    a = ap.parse_args()
    census = json.load(open(CENSUS, encoding='utf-8'))
    rows = {r['id']: r for r in census['rows']}
    cases = {c['id']: c for c in census['cases']}
    report = []
    head = git('rev-parse', 'HEAD')
    tree = git('rev-parse', 'HEAD^{tree}')

    if PROBE not in cases:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/s2r3-paths.json', 'w', encoding='utf-8', newline='\n') as handle:
            json.dump([PROBE], handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {PROBE} -CensusPaths .buk/census/s2r3-paths.json '
                        '-Output .buk/census/s2r3-projection.json'], check=True, capture_output=True)
        with open('.buk/census/s2r3-projection.json', encoding='utf-8-sig') as handle:
            entry = {c['id']: c for c in json.load(handle)['cases']}[PROBE]
        assert not entry['header']['problems'], entry['header']['problems']
        census['cases'].append({'id': PROBE, 'kind': entry['kind'], 'path': PROBE, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'],
                                'reproductionCommand': 'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + PROBE
                                                       + ' -Output .buk/borrow-baseline-001/replay',
                                'route': 'source', 'execution': None})
        cases[PROBE] = census['cases'][-1]
        report.append('case ' + PROBE)
    for ref in REFS:
        assert ref in cases, ref

    if ROW not in rows:
        census['rows'].append({
            'id': ROW, 'sourceKey': ROW,
            'sourceRecord': {'sourceKey': ROW, 'sourcePath': RECORD,
                             'historicalDescription': 'Final-review surface 2 r3: SEM351 names the allocator as the '
                                                      'outlived source of a heap-owned local.',
                             'historicalTree': None, 'historicalDiagnosticIds': []},
            'censusKind': 'diagnostic-stage', 'rowKind': 'production', 'caseRefs': list(REFS), 'historicalPins': [],
            'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'residual',
            'owner': 'BORROW-CLOSEOUT-002 C9 (DIAG-003 item 10, BorrowedResultEscape wording)',
            'mechanism': {'verdict': 'NEW', 'reason': REASON,
                          'trigger': 'BORROW-FINAL-INTEGRATION-001 final review (rev-final-s2 r3)', 'stdImpact': 'none'},
            'status': 'open', 'openGaps': [CARRIED], 'observations': [], 'shrinkage': None,
            'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                                 'baseCommit': head, 'sourceChanges': True, 'baseTree': tree},
            'applicability': {'state': 'pending', 'candidateKind': 'diagnostic-stage', 'censusRefs': [ROW],
                              'reason': 'Carried residual added by the BORROW-FINAL-INTEGRATION-001 final review.',
                              'reviewEvidence': None},
            'historicalObservations': []})
        report.append('added ' + ROW)

    acc = census['provisionalAccounting']
    acc['sourceRows'] = len(census['rows'])
    acc['canonicalCases'] = len(census['cases'])
    open_rows = [r for r in census['rows'] if r['applicability']['state'] != 'non-census' and r['status'] == 'open']
    acc['applicableOpenSourceRows'] = len(open_rows)
    acc['linkedOpenObligationIds'] = len({x for r in open_rows for x in r['applicability']['censusRefs']})
    kinds = {}
    for r in census['rows']:
        kinds[r['censusKind']] = kinds.get(r['censusKind'], 0) + 1
    acc['candidateSourceRowsByKind'] = {k: kinds.get(k, 0) for k in acc['candidateSourceRowsByKind']}
    for p in acc['partitionCounts']:
        acc['partitionCounts'][p] = sum(1 for r in census['rows'] if r['partition'] == p)
    print('\n'.join(report) or 'no change')
    if a.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
