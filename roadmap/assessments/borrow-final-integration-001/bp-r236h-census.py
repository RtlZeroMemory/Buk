"""BORROW-FINAL-FIX-005 (BP-R236h, BP-R236i): census rows for the open-typed input provenance fix.

Run from the worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r236h-census.py [--apply]

- Two defence-in-depth residuals for BORROW-CLOSEOUT-002 C2 (design closeout/designs/open-template-provenance.md,
  BP-R236h facts 2 and 3), masked for callers by BP-R236h/BP-R236i: a slot's stated backed_by on a Look source read as
  an access borrow, and the export check's skip of a non-Explicit result that can carry no borrow.
- One REPAIR false rejection for C2 (BP-R236i condition 3): a concrete Look-source stated retention read as access
  (valid storage form rejected SEM351 on main, f25c87075 and the fix).
- The FINAL-FIX-5 corpus pins join the soundness and MIR062 rows that fixround-census.py (FINAL-INT, 12b70e846 and
  0b7024015) adds: the tw-b pins re-pinned to SEM351, the depth-3 pin and the storage twins (soundness row), the tw-a
  scratch pin (opaque-views MIR062 row). The a9 probe (generic-span MIR062 row) is re-pinned in place.
Never sets `adjudicated` (the re-triage executor alone does, BP-R90). Idempotent; dry run without --apply.
"""
import argparse
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
CARRIED = 'carried-BORROW-CLOSEOUT-002'
OWNER = 'BORROW-CLOSEOUT-002 C2 (open-template provenance, defence in depth)'
PROBES = 'roadmap/assessments/borrow-final-integration-001/probes/'
FAIL = 'tests/corpus/fail/memory-safety/'
RUN = 'tests/corpus/run/memory-safety/'
OPEN = 'generic-interface-retention-open-input'
ESCAPES = [FAIL + OPEN + suffix for suffix in ('-escape.buk', '-nested-helper.buk', '-forward-generic.buk',
                                               '-depth3-escape.buk')]
TWINS = [RUN + OPEN + suffix + '-storage-valid.buk' for suffix in ('', '-nested-helper', '-forward', '-depth3')]
VIEWS = [FAIL + 'generic-interface-retention-opaque-views-escape.buk']
A9 = PROBES + 'a9-span-retention-generic.buk'
FACT2 = PROBES + 'fix5-template-stated-retention-read-as-access.buk'
CONCRETE = PROBES + 'fix5-concrete-look-source-retention-valid.buk'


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

    # Every FINAL-FIX-5 case is projected again: a pin FINAL-INT added red is re-pinned here, so its hashes and header
    # follow the file; a missing case is added.
    every = ESCAPES + TWINS + VIEWS + [A9, FACT2, CONCRETE]
    os.makedirs('.buk/census', exist_ok=True)
    with open('.buk/census/bp-r236h-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(every, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    f'pwsh ./tools/borrow-matrix.ps1 census -Path {every[0]} -CensusPaths '
                    '.buk/census/bp-r236h-paths.json -Output .buk/census/bp-r236h-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/census/bp-r236h-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in every:
        entry = projected[path]
        assert not entry['header']['problems'], (path, entry['header']['problems'])
        if path in cases:
            case = cases[path]
            fresh = {'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                     'header': entry['header']}
            if any(case.get(k) != v for k, v in fresh.items()):
                case.update(fresh)
                report.append('re-hashed ' + path)
            continue
        command = ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~' + path.split('/', 2)[2][:50]
                   + '"') if path.startswith('tests/corpus/') else (
            'pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path + ' -Output .buk/borrow-baseline-001/replay')
        census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                                'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                'header': entry['header'], 'reproductionCommand': command, 'route': 'source',
                                'execution': None})
        cases[path] = census['cases'][-1]
        report.append('case ' + path)

    def new_row(row_id, kind, verdict, refs, reason, description):
        if row_id in rows:
            row = rows[row_id]
            if row['mechanism']['verdict'] != verdict or row['mechanism']['reason'] != reason:
                row['mechanism']['verdict'] = verdict
                row['mechanism']['reason'] = reason
                report.append('updated ' + row_id)
            return row
        row = {
            'id': row_id, 'sourceKey': row_id,
            'sourceRecord': {'sourceKey': row_id, 'sourcePath': RECORD, 'historicalDescription': description,
                             'historicalTree': None, 'historicalDiagnosticIds': []},
            'censusKind': kind, 'rowKind': 'production', 'caseRefs': list(refs), 'historicalPins': [],
            'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'residual', 'owner': OWNER,
            'mechanism': {'verdict': verdict, 'reason': reason,
                          'trigger': 'BORROW-FINAL-FIX-005 (BP-R236h, BP-R236i)', 'stdImpact': 'none'},
            'status': 'open', 'openGaps': [CARRIED], 'observations': [], 'shrinkage': None,
            'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                                 'baseCommit': head, 'sourceChanges': True, 'baseTree': tree},
            'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [row_id],
                              'reason': 'Carried residual added by BORROW-FINAL-FIX-005 (BP-R236h).',
                              'reviewEvidence': None},
            'historicalObservations': []}
        census['rows'].append(row)
        rows[row_id] = row
        report.append('added ' + row_id)
        return row

    new_row('residual/stated-retention-look-source-read-as-access', 'diagnostic-stage', 'NEW', [FACT2],
            "BP-R236h fact 2 (defence in depth): an interface slot's stated backed_by(out, self) on a Look source reads "
            'as an access borrow (MirRelationInference retention origins keep AccessOrigin Look; only Change sources '
            'are backing-only, CRS1), so a template Build[T] states SharedBorrow(result, value) where the source reaches '
            'the result as backing. Masked for callers by BP-R236i: an application whose result path cannot hold a '
            'borrow keeps it as BackedBy (MirSummaryScheduler.applicationRelations). No accepted-unsound program is '
            'known. Fix (C2, a new reading): read a stated retention of a Look source as backing plus, when the source can carry a '
            'view, its borrow. Probe: ' + FACT2 + ' (explain borrow). Record: ' + RECORD + '.',
            'Coordinator BP-R236h: a slot stated backed_by read as a borrow (should yield backing).')
    new_row('residual/export-check-skips-non-explicit-backing', 'diagnostic-stage', 'NEW', [ESCAPES[0]],
            'BP-R236h fact 3 (defence in depth): BorrowExports.verifyResultContract skips the comparison for a '
            'non-Explicit result that can carry no borrow, so an application whose inferred facts exceed its '
            "template's stated set (a BackedBy extra) is not caught there; callers read the completed contract as "
            'exact. Before BP-R236h/BP-R236i this let ' + ESCAPES[0] + ' run (native 42, oracle 125); now masked '
            '(the template names the open input and the application keeps it as backing). Fix (C2, a new check): compare BackedBy '
            'extras for allocation-backed results. Record: ' + RECORD + '.',
            'Coordinator BP-R236h: the export check skip for non-Explicit allocation-backed results.')
    row = new_row('false-rejection/concrete-look-source-stated-retention-read-as-access', 'false-rejection', 'NEW',
                  [CONCRETE],
                  "BP-R236i condition 3: a concrete Build(value: Resource ..) retaining value through the slot's "
                  'stated backed_by(out, self) and returning out is rejected SEM351 "outlives r" with the claim in '
                  "the caller's storage (valid), on main 6560eba58, f25c87075 and FINAL-FIX-5 alike: the Look "
                  'source reads as a shared borrow of the parameter (fact 2 at a concrete function). Fail-closed. '
                  'Fixed with residual/stated-retention-look-source-read-as-access (C2). Record: ' + RECORD + '.',
                  'Coordinator BP-R236i (3): a1 storage twin rejected on main.')
    row['sourceRecord']['historicalDiagnosticIds'] = ['SEM351']

    # The coordinator-ordered rows of fixround-census.py gain the FINAL-FIX-5 pins once both are merged.
    links = {'soundness/generic-interface-retention-open-input-escape': ESCAPES + TWINS,
             'internal-error/generic-opaque-views-retention-MIR062': VIEWS}
    for row_id, refs in links.items():
        if row_id in rows:
            for ref in refs:
                if ref not in rows[row_id]['caseRefs']:
                    rows[row_id]['caseRefs'].append(ref)
                    report.append('ref ' + row_id + ' ' + ref)
        else:
            report.append('absent (merge fixround-census.py first, then rerun): ' + row_id)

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
