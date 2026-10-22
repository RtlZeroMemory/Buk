"""BORROW-FINAL-FIX-007: census rows of ruling BP-R264a (rev-fix-36 r1 F1-F3), by script.

Run from the worktree root:

    python roadmap/assessments/borrow-final-integration-001/bp-r264a-census.py

BP-R264a, the one rule of NORETURN-CEIL1: the result reading of a body with no return exit is always the plain
conservative signature reading (MirSummaryScheduler.resultBound), for the no-return ceiling and for a template
application's result completion alike. Extends three rows: the BP-R264 false-rejection row (its generic class, F1, and
the missing unsafe twins and source-free pairs, F3), the no-return internal-error row (the Change-only MIR061 route,
F2) and the budget-exhaustion residual (the one rule does not cover it). New pins become census cases through the
borrow-matrix census projection (never by hand); the provisional accounting is recomputed as the integration census
scripts do. Idempotent.
"""
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
RECORD = 'roadmap/assessments/borrow-final-integration-001/final-fix-007.md'
MECHANISM = 'BORROW-FINAL-FIX-007 (BP-R264a, MirSummaryScheduler.resultBound)'
RUN = 'tests/corpus/run/relations/'
FAIL = 'tests/corpus/fail/relations/'
SF = 'tests/borrow-matrix/bp-r264/'

MIXED = 'false-rejection/never-returning-mixed-change-look-ceiling-SEM351'
MIXED_REFS = [
    RUN + 'never-returns-mixed-generic-valid.buk',
    RUN + 'never-returns-mixed-generic-open-result-valid.buk',
    RUN + 'never-returns-mixed-generic-method-valid.buk',
    RUN + 'never-returns-mixed-generic-failure-valid.buk',
    RUN + 'never-returns-mixed-generic-view-struct-result-valid.buk',
    RUN + 'never-returns-mixed-view-struct-result-valid.buk',
    SF + 'sf-never-returns-mixed-valid',
    SF + 'sf-never-returns-mixed-generic-valid',
]
MIXED_TWINS = [
    (FAIL + 'never-returns-mixed-generic-kept-write.buk',
     'the generic application keeps the argument array borrowed in the holder: a write while the holder is live is SEM202'),
    (FAIL + 'never-returns-mixed-generic-open-result-kept-write.buk',
     'the open-result (T = Span[u8]) generic form: a write while the holder is live is SEM202'),
    (FAIL + 'never-returns-mixed-generic-callee-local.buk',
     'a caller hands the generic retaining body a view of its own local: SEM351 at the call'),
    (FAIL + 'never-returns-mixed-generic-method-kept-write.buk',
     'the generic method form: a write while the receiver holds the argument is SEM202'),
    (FAIL + 'never-returns-mixed-generic-failure-write.buk',
     'the generic failure-payload form: a write while the caught payload is live is SEM202'),
    (FAIL + 'never-returns-mixed-generic-view-struct-result-kept-write.buk',
     'the generic view-struct result form: a write while the holder is live is SEM202'),
    (FAIL + 'never-returns-mixed-retention-failure-write.buk',
     'the concrete failure-payload form (FINAL-FIX-3 ff3-c2): a write while the caught payload is live is SEM202'),
    (FAIL + 'never-returns-mixed-retention-method-kept-write.buk',
     'the concrete method form (FINAL-FIX-3 ff3-c4): a write while the receiver holds the argument is SEM202'),
    (SF + 'sf-never-returns-mixed-kept-write',
     'source-free: the imported retention keeps the array borrowed in the holder (SEM202)'),
    (SF + 'sf-never-returns-mixed-generic-kept-write',
     'source-free generic: the application of the imported template keeps the array borrowed (SEM202)'),
]
MIXED_REASON = (
    "BP-R264 (final pre-check, SemanticExplanation failure cell): a never-returning fallible body with a mixed "
    "Change+Look signature that stores a Look parameter under a published backed_by was SEM351 at its fail exit, "
    "because the no-return ceiling (BP-R220a) was built by bodyBound, which refuses the mixed pair. FINAL-FIX-3 "
    "8db3f96da published the plain reading where bodyBound refused it. BP-R264a (rev-fix-36 r1 F1): the generic "
    "class was still rejected, because a template application re-completed its substituted signature with "
    "bodyBound, which refused the same pair, so applicationRelations fell back to relations without the retention. "
    "FINAL-FIX-7 makes it one rule (MirSummaryScheduler.resultBound): a body with no return exit reads its result by "
    "the plain conservative signature reading, at the ceiling and at every application; a body with a return exit "
    "keeps bodyBound. No return reaches the result, so that contract holds vacuously, and it is the reading callers "
    "apply to a bodyless boundary of that signature. 156 probes x 2 modes: only the intended moves; Std contract "
    "diff in the record. Record: " + RECORD + ".")

ICE = 'internal-error/never-returning-result-contract-MIR062'
ICE_REFS = [
    RUN + 'never-returns-change-only-result-valid.buk',
    RUN + 'never-returns-change-only-generic-result-valid.buk',
]
ICE_HISTORY_ADD = (
    " Distinct route (rev-fix-36 r1 F2, BP-R257(b)): a never-returning body with only a Change source and a borrowed "
    "result (`func Save(change d: Holder, x: i32): Span[u8] fails i32 { d.Count = 1; fail 7; }`, probe n24c, and its "
    "generic twin n24) was `internal compiler error: MIR061 forwarded relation cannot weaken its source loan` (build "
    "exit 5) on f25c87075 and FINAL-INT 378fe3969: bodyBound promoted the read-only result of the Change-only ceiling "
    "to an exclusive borrow; the returning twin n26 ran 42.")
ICE_REASON_ADD = (
    " BP-R264a (FINAL-FIX-7): the no-return result reading is the plain conservative signature reading "
    "(MirSummaryScheduler.resultBound), never promoted, so n24c and n24 run 42 natively and in oracle builds. "
    "Record: " + RECORD + ".")

BUDGET = 'residual/budget-ceiling-mixed-change-look-drops-contract'
BUDGET_ADD = (
    " BP-R264a (FINAL-FIX-7) applies the one rule to bodies without a return exit only; it does not cover this row: "
    "a budget-exhausted body may return, and its ceiling is checked against its returns like a stated contract, so "
    "it keeps bodyBound's exclusive promotion; the row stays carried.")


with open(CENSUS, encoding='utf-8') as handle:
    census = json.load(handle)
rows = {row['id']: row for row in census['rows']}
report = []

row = rows[MIXED]
refs = row['caseRefs'] + [ref for ref in MIXED_REFS if ref not in row['caseRefs']]
twins = {twin['caseId'] for twin in row['unsafeTwinRefs']}
if refs != row['caseRefs'] or row['mechanism']['reason'] != MIXED_REASON or any(t not in twins for t, _ in MIXED_TWINS):
    row['caseRefs'] = refs
    for case_id, distinction in MIXED_TWINS:
        if case_id not in twins:
            row['unsafeTwinRefs'].append({'caseId': case_id, 'mechanism': MECHANISM, 'distinction': distinction,
                                          'reviewed': False})
    row['mechanism']['reason'] = MIXED_REASON
    row['mechanism']['trigger'] = 'BORROW-FINAL-INTEGRATION-001 fix round (BP-R264, BP-R264a)'
    row['owner'] = MECHANISM
    row['openGaps'] = ['fixed-by-FINAL-FIX-7-pending-re-triage']
    report.append('extended row ' + MIXED)
# Every twin names its row's owner as its mechanism, FINAL-FIX-3's included: the owner is now resultBound.
for twin in row['unsafeTwinRefs']:
    twin['mechanism'] = MECHANISM

row = rows[ICE]
if not row['sourceRecord']['historicalDescription'].endswith(ICE_HISTORY_ADD):
    row['caseRefs'] = row['caseRefs'] + [ref for ref in ICE_REFS if ref not in row['caseRefs']]
    row['sourceRecord']['historicalDescription'] += ICE_HISTORY_ADD
    row['mechanism']['reason'] += ICE_REASON_ADD
    report.append('extended row ' + ICE)

row = rows[BUDGET]
if not row['mechanism']['reason'].endswith(BUDGET_ADD):
    row['mechanism']['reason'] += BUDGET_ADD
    report.append('extended row ' + BUDGET)

known = {case['id'] for case in census['cases']}
wanted = MIXED_REFS + [t for t, _ in MIXED_TWINS] + ICE_REFS
new_paths = [path for path in wanted if path not in known]
if new_paths:
    os.makedirs('.buk/bp-r264a-census', exist_ok=True)
    with open('.buk/bp-r264a-census/census-paths.json', 'w', encoding='utf-8') as handle:
        json.dump(new_paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command',
                    'pwsh ./tools/borrow-matrix.ps1 census -Path ' + new_paths[0]
                    + ' -CensusPaths .buk/bp-r264a-census/census-paths.json'
                    + ' -Output .buk/bp-r264a-census/census-projection.json'],
                   check=True, capture_output=True)
    with open('.buk/bp-r264a-census/census-projection.json', encoding='utf-8-sig') as handle:
        projected = {case['id']: case for case in json.load(handle)['cases']}
    for path in new_paths:
        fresh = projected[path]
        directory = os.path.isdir(path)
        census['cases'].append({
            'id': path, 'kind': 'source-path' if directory else 'file', 'path': path, 'variant': 'retained',
            'inputSha256': fresh['inputSha256'], 'sourceSha256': fresh['sourceSha256'], 'header': fresh['header'],
            'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                    + ' -Output .buk/bp-r264a-census/replay') if directory else
                                   ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                    + os.path.basename(path)[:-4][:30] + '"'),
            'route': 'source', 'execution': None})
        report.append('new case ' + path)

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
