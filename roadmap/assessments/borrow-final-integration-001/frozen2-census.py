"""BORROW-FINAL-INTEGRATION-001 FROZEN-2 census items (FINAL-INT-12; rev-final-s3 r3 N7/N8, rev-final-s4 r2 F5).

Run from the worktree root after postmerge-census.py and retriage-gaps.py, before the final re-triage snapshot:

    python roadmap/assessments/borrow-final-integration-001/frozen2-census.py [--apply]

- N7 (a): an unsafe twin for each named residual row (its rejected neighbour), or a recorded argument where none
  exists.
- N8: the three defence-in-depth residuals that are sound by argument are `control` rows, not diagnostic-stage;
  the export-check row gains the open-input escape as its unsafe twin and its no-accepted-unsound-route argument.
- F5 (rev-final-s4 r2): a C1 carry row for the uncharged derived-write scans and the relation-retained-facts
  capacity at N >= 50.
Never sets `adjudicated` (BP-R90). Idempotent; dry run without --apply.
"""
import argparse
import json
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/integration-record.md'
PROBES = 'roadmap/assessments/borrow-final-integration-001/probes/'
MS = 'tests/corpus/fail/memory-safety/'
ESCAPE = MS + 'generic-interface-retention-open-input-escape.buk'

TWINS = {
    'false-rejection/concrete-look-source-stated-retention-read-as-access': [
        (ESCAPE, 'the same stated retention from a scratch region escapes: SEM351 at Make\'s return')],
    'false-rejection/free-function-generic-cleanup-lend-SEM095': [
        (PROBES + 'fi12-cleanup-lend-field-temp.buk', 'the escape form must stay rejected'),
        (PROBES + 'fi12-cleanup-lend-nest-temp.buk', 'the nested escape form must stay rejected')],
    'residual/export-check-skips-non-explicit-backing': [
        (ESCAPE, 'the program the skipped comparison let run before BP-R236h/i stays SEM351')],
    'residual/stated-retention-look-source-read-as-access': [
        (ESCAPE, 'the retained open input from a scratch region stays SEM351')],
    'residual/trusted-stub-trap-body-plain-reading': [
        ('tests/corpus/fail/borrow-fix-g1c2/ie31-runtime-spawn-change-capture-parent-write.buk',
         'a parent write while a Scope.Spawn child holds a Change capture stays SEM202')],
    'precision/fail-exit-moved-take-input-landing-order': [
        (MS + 'carried-loan-std-stringmap-add-write.buk', 'a write while the StringMap.Add failure payload is kept '
                                                         'stays rejected'),
        (MS + 'fr1-generic-failure-payload-kept-write.buk', 'a write while the generic failure payload is kept '
                                                            'stays rejected')],
    'precision/collect-into-list-template-iterator-backing': [
        (MS + 'bp-r245-collect-view-items-write.buk', 'a write while collected view items live stays rejected')],
}
# Rows with no rejected neighbour to pin: the argument recorded instead (N7 (a)).
ARGUMENTS = {
    'false-rejection/generic-use-policy-discharged-list-SEM164':
        'No unsafe twin exists: the row is a classification question (BF-G3 ruling A reads the generic List[T] as '
        'policy-discharged), not a memory-safety boundary; the concrete MustDrop list keeps `use` and the visible '
        'take (SEM164/SEM120 pins of C6), and admitting the generic form changes no ownership fact.',
    'residual/budget-ceiling-mixed-change-look-drops-contract':
        'No committed program reproduces it: the evidence is the temporary ContractScheduleTests method "FF3TEMP '
        'budget ceiling mixed" of FINAL-FIX-3 (log roadmap/assessments/borrow-final-integration-001/evidence/m70/'
        'budget-probe.log). It is fail-closed (an exhausted retaining body is rejected at its store), so no unsafe '
        'twin exists; C4b adds a committed probe with the one-plain-reading repair.',
    'precision/opaque-holder-mutview-take-slot-SEM351':
        'No located unsafe twin exists today: the scratch form of the same opaque MutView take store is the '
        'internal error of internal-error/opaque-mutview-take-store-MIR056 (BP-R257 (c), fail-closed); C2 pins the '
        'located twin with the retention-target repair.',
}
CONTROL = {
    'residual/export-check-skips-non-explicit-backing':
        'Sound by argument (FINAL-INT-12, rev-final-s3 r3 N8): no accepted-unsound route remains. BP-R236h names '
        'every open-typed input in the template (Described), and BP-R236i keeps a dependency the instance path '
        'cannot hold as backing, so the completed contract of an application states every fact the skipped '
        'comparison would have found; the program it let run is the unsafe twin, SEM351. The skip is a verifier '
        'gap (defence in depth), not a diagnostic.',
    'residual/stated-retention-look-source-read-as-access':
        'Sound by argument (rev-final-s3 r3 N8): reading the stated retention as an access borrow is stronger than '
        'the backing it means (a borrow implies the backing for the checks callers run), so it can only reject more; '
        'masked for callers by BP-R236i.',
    'residual/trusted-stub-trap-body-plain-reading':
        'Sound by argument (BP-R269, rev-fix-36): the plain conservative reading is the bodyless boundary reading '
        '(EL1); writes stay rejected and the work cannot run after Spawn returns.',
}
F5 = ('residual/derived-write-scan-uncharged-capacity',
      'BORROW-CLOSEOUT-002 C1 (BORROW-ELEMENT-BACKING-001, derived-write capacity)',
      'rev-final-s4 r2 F5: BorrowRecovery.parameterElementsWritten\'s derivedWriteSites scan and the reaches, '
      'elementStorage and rawOrigin walks are not charged to JoinWork, and the relation-retained-facts capacity '
      'grows with N for a Look List parameter root at N >= 50: pe-n50 8.6 s, pe-n100 17.0 s, ps-n100 7.2 s (their '
      'write twins SEM202). Sound and terminating; the work is uncharged (no capacity refusal before the time). '
      'Carried: charge the scans to JoinWork and bound the walks. Record: ' + RECORD + '.')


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
    wanted = sorted({c for twins in TWINS.values() for c, _ in twins if c not in cases})
    if wanted:
        import os
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/frozen2-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths '
                        '.buk/census/frozen2-paths.json -Output .buk/census/frozen2-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/frozen2-projection.json', encoding='utf-8-sig') as handle:
            projected = {case['id']: case for case in json.load(handle)['cases']}
        for path in wanted:
            entry = projected[path]
            assert not entry['header']['problems'], (path, entry['header']['problems'])
            census['cases'].append({'id': path, 'kind': 'file', 'path': path, 'variant': 'retained',
                                    'inputSha256': entry['inputSha256'], 'sourceSha256': entry['sourceSha256'],
                                    'header': entry['header'],
                                    'reproductionCommand': 'pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&'
                                                           'DisplayName~' + path.split('/', 2)[2][:50] + '"',
                                    'route': 'source', 'execution': None})
            cases[path] = census['cases'][-1]
            report.append('case ' + path)
    census['provisionalAccounting']['canonicalCases'] = len(census['cases'])
    for row_id, twins in TWINS.items():
        row = rows[row_id]
        for case_id, distinction in twins:
            assert case_id in cases, case_id
            if case_id in row['caseRefs']:
                row['caseRefs'].remove(case_id)  # a twin is never also a reference (ledger "self twin")
                report.append('ref moved to twin ' + row_id + ' ' + case_id)
            if all(t['caseId'] != case_id for t in row['unsafeTwinRefs']):
                row['unsafeTwinRefs'].append({'caseId': case_id, 'mechanism': row['owner'],
                                              'distinction': distinction, 'reviewed': False})
                report.append('twin ' + row_id + ' <- ' + case_id)
    for row_id, text in list(ARGUMENTS.items()) + list(CONTROL.items()):
        row = rows[row_id]
        if text not in row['mechanism']['reason']:
            row['mechanism']['reason'] = (row['mechanism']['reason'] + ' ' + text).strip()
            report.append('argument ' + row_id)
    for row_id in CONTROL:
        row = rows[row_id]
        if row['censusKind'] != 'control':
            row['censusKind'] = 'control'
            row['applicability']['candidateKind'] = 'control'
            report.append('kind control ' + row_id)
    row_id, owner, reason = F5
    if row_id not in rows:
        census['rows'].append({
            'id': row_id, 'sourceKey': row_id,
            'sourceRecord': {'sourceKey': row_id, 'sourcePath': RECORD,
                             'historicalDescription': 'rev-final-s4 r2 F5: uncharged derived-write scans.',
                             'historicalTree': None, 'historicalDiagnosticIds': []},
            'censusKind': 'diagnostic-stage', 'rowKind': 'production', 'caseRefs': [], 'historicalPins': [],
            'contractArgument': None, 'unsafeTwinRefs': [], 'partition': 'residual', 'owner': owner,
            'mechanism': {'verdict': 'NEW', 'reason': reason,
                          'trigger': 'BORROW-FINAL-INTEGRATION-001 FROZEN-2 (rev-final-s4 r2 F5)', 'stdImpact': 'none'},
            'status': 'open', 'openGaps': ['carried-BORROW-CLOSEOUT-002'], 'observations': [], 'shrinkage': None,
            'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None,
                                 'baseCommit': git('rev-parse', 'HEAD'), 'sourceChanges': True,
                                 'baseTree': git('rev-parse', 'HEAD^{tree}')},
            'applicability': {'state': 'pending', 'candidateKind': 'diagnostic-stage', 'censusRefs': [row_id],
                              'reason': 'Carried residual added at FROZEN-2.', 'reviewEvidence': None},
            'historicalObservations': []})
        report.append('added ' + row_id)
    acc = census['provisionalAccounting']
    acc['sourceRows'] = len(census['rows'])
    kinds = {}
    for r in census['rows']:
        kinds[r['censusKind']] = kinds.get(r['censusKind'], 0) + 1
    acc['candidateSourceRowsByKind'] = {k: kinds.get(k, 0) for k in acc['candidateSourceRowsByKind']}
    for p in acc['partitionCounts']:
        acc['partitionCounts'][p] = sum(1 for r in census['rows'] if r['partition'] == p)
    open_rows = [r for r in census['rows'] if r['applicability']['state'] != 'non-census' and r['status'] == 'open']
    acc['applicableOpenSourceRows'] = len(open_rows)
    acc['linkedOpenObligationIds'] = len({x for r in open_rows for x in r['applicability']['censusRefs']})
    print('\n'.join(report) or 'no change')
    if a.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
