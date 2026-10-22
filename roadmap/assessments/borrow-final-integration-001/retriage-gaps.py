"""BORROW-FINAL-INTEGRATION-001 final re-triage (FINAL-INT-12): close the evidence gaps of programme-owned rows.

Run from the integration worktree root, before the final re-triage snapshot and executor:

    python roadmap/assessments/borrow-final-integration-001/retriage-gaps.py [--apply]

BP-R257(d) and the coordinator's order: the programme-owned internal-error rows that reproduce no internal error but
stay open for evidence gaps get the existing pins that execute their variants (corpus cases named in their own
records), and gaps whose evidence is a cited review or a stated argument are closed with that citation. The executor
(retriage-census.py) then executes every reference on the final commit and alone writes `adjudicated` (BP-R90).
A gap this script cannot close stays, and the row gets one line in the T5.6 register. Idempotent.
"""
import argparse
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
REVIEWS = '.buk/orchestration/borrow-programme/'
C = 'tests/corpus/'
CALLABLE = [C + 'fail/callable-execution/' + n + '.buk' for n in (
    'direct-closure-suspending-slot', 'direct-function-suspending-slot', 'suspending-closure-block-body',
    'suspending-closure-direct-slot', 'suspending-closure-erased-receiver', 'suspending-thread-scope-body')]
PANIC = [C + 'fail/generics/generic-panic-edge-' + n + '.buk' for n in (
    'overwrite-field', 'overwrite-mutview', 'overwrite-place', 'overwrite-span', 'permitted-panic', 'unbounded-drop',
    'unbounded-pass')] + [C + 'run/generics/generic-panic-edge-permitted-transfer.buk']
JOIN_C = C + 'run/control/fallible-take-join-c-discard-without-failure-edge.buk'
JOIN_D = C + 'run/control/fallible-take-join-d-commit-in-expression.buk'

# row id -> (added refs, {gap: closing citation})
PLAN = {
    'fallible-join/d/r6': ([JOIN_D], {
        'missing-pin:.buk/product-workers/final-s1-r4/variants/r6.buk':
            'r6 is pinned by ' + JOIN_D + ' (its flipped pin, ownership.md)'}),
    'internal/DIAG-003/item13': ([], {
        'TOTAL-MIR TM-35 owns the SplitAtMut cursor variant':
            'the SplitAtMut cursor MIR061 is a different defect with its own row '
            'internal/splitatmut-list-cursor-forwarded-weaken (BP-R104); it is no evidence gap of this row'}),
    'internal/FALLIBLE-TAKE-RECLAIM-001': ([JOIN_C, JOIN_D], {
        'variant:join-c-no-failure-path': 'executed by ' + JOIN_C,
        'variant:join-d-expression-commit': 'executed by ' + JOIN_D}),
    'internal/FORWARDED-LENDING-DEFAULT-ICE-001': ([], {
        'variant:q1-default-Again': 'executed by its own reference forwarded-q1.buk',
        'variant:q1d-direct-Get': 'executed by its own reference forwarded-q1d.buk',
        'variant:live-after-write-unsafe': 'executed by its own reference forwarded-live-after-write.buk'}),
    'internal/GENERIC-PANIC-EDGE-001': (PANIC, {
        'variant:gp01': 'executed by its own reference gp01-pass-mustdrop-panic.buk',
        'variant:gp02': 'executed by its own reference gp02-drop-unbounded-mustdrop.buk',
        'variant:Set-span-place-write-disposition':
            'executed by the generic-panic-edge-overwrite-{field,mutview,place,span} corpus pins'}),
    'internal/RAW-RECONSTRUCTION-DIAG-001': ([], {
        'variant:initialization':
            'unreachable from source by the stated argument (the HIR verifier asserts all four proof classes or '
            'none, derived facts are initialized): roadmap/assessments/borrow-witness-001/members/diag.md'}),
    'internal/list-span-box-token-call-MIR061': ([], {
        'variant:executed-regression': 'executed by its own reference bp-r232-var-holder-box-get-is.buk (BP-R232)'}),
    'internal/closure-await-nonsuspends-HIR079': (CALLABLE, {
        'variant:located-diagnostic': 'the corpus fail/callable-execution pins are the located SEM229 (TV-14)'}),
    'internal/opaque-call-result-field-return-MIR056': ([], {
        'variant:located-diagnostic': 'its own reference opaque-call-result-field-return.buk is the located SEM410'}),
    'integration-observation/BP-R28/move-replace-slot-MIR032': ([], {
        'contract-repair-review-pending':
            'cleared by rev-residuals r3/r4 (' + REVIEWS + 'sprint4-precision/reviews/rev-residuals-r4.md, clear)'}),
    'internal-error/never-returning-result-contract-MIR062': ([], {
        'contract-repair-review-pending':
            'cleared by rev-fix-36 r2 (FINAL-FIX-7 BP-R264a; ' + REVIEWS
            + 'sprint5-qualify/reviews/rev-fix-36-r2.md, CLEAR)'}),
    'soundness/fr04-element-read-after-in-body-write': ([], {
        'contract-repair-review-pending':
            'cleared by rev-residuals r6/r7 (' + REVIEWS + 'sprint4-precision/reviews/rev-residuals-r6-fr04.md, '
            'rev-residuals-r7-bpr252.md, clear)'}),
    'internal-error/cleanup-export-without-must-drop-BKI201': ([], {
        'repair-owner-CLOSEOUT-TRUST': 'fixed by BP-R183 (CLOSEOUT-TRUST); rev-final-s3 r2 N2'}),
    'internal-error/generic-opaque-views-retention-MIR062': ([], {
        'repair-owner-FINAL-FIX-5': 'FINAL-FIX-5 merged (MERGE 76, aa1ba81d5)'}),
    'internal-error/generic-span-retention-MIR062': ([], {
        'repair-owner-FINAL-FIX-5': 'FINAL-FIX-5 merged (MERGE 76, aa1ba81d5)'}),
    'soundness/generic-interface-retention-open-input-escape': ([], {
        'accepted-unsound': 'repaired by FINAL-FIX-5 (BP-R236h/i, MERGE 76); the escapes are located SEM351'}),
    'soundness/field-of-call-result-retention-escape': ([], {
        'accepted-unsound': 'repaired by FINAL-FIX-6/FINAL-FIX-8 (BP-R265, MERGES 71 and 73); the escapes are '
                            'located SEM351'}),
    'false-rejection/never-returning-mixed-change-look-ceiling-SEM351': ([], {
        'fixed-by-FINAL-FIX-3-pending-re-triage':
            'fixed by FINAL-FIX-3 (BP-R264, MERGE 70) and FINAL-FIX-7 (BP-R264a, MERGE 74)'}),
}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--apply', action='store_true')
    a = ap.parse_args()
    census = json.load(open(CENSUS, encoding='utf-8'))
    rows = {r['id']: r for r in census['rows']}
    cases = {c['id']: c for c in census['cases']}
    report = []
    wanted = sorted({p for refs, _ in PLAN.values() for p in refs if p not in cases})
    if wanted:
        os.makedirs('.buk/census', exist_ok=True)
        with open('.buk/census/retriage-gaps-paths.json', 'w', encoding='utf-8') as handle:
            json.dump(wanted, handle)
        subprocess.run(['pwsh', '-NoProfile', '-Command',
                        f'pwsh ./tools/borrow-matrix.ps1 census -Path {wanted[0]} -CensusPaths '
                        '.buk/census/retriage-gaps-paths.json -Output .buk/census/retriage-gaps-projection.json'],
                       check=True, capture_output=True)
        with open('.buk/census/retriage-gaps-projection.json', encoding='utf-8-sig') as handle:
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
    for row_id, (refs, gaps) in PLAN.items():
        row = rows[row_id]
        for ref in refs:
            if ref not in row['caseRefs']:
                row['caseRefs'].append(ref)
                report.append('ref ' + row_id + ' ' + ref)
        closed = [g for g in gaps if g in row['openGaps']]
        if closed:
            row['openGaps'] = [g for g in row['openGaps'] if g not in gaps] or ['current-execution']
            note = ' Final re-triage evidence (FINAL-INT-12): ' + '; '.join(g + ': ' + gaps[g] for g in closed) + '.'
            if 'Final re-triage evidence (FINAL-INT-12)' not in row['mechanism']['reason']:
                row['mechanism']['reason'] = (row['mechanism']['reason'] + note).strip()
            report.append('closed ' + row_id + ' ' + ', '.join(closed))
    acc = census['provisionalAccounting']
    acc['canonicalCases'] = len(census['cases'])
    print('\n'.join(report) or 'no change')
    if a.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
