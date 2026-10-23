"""BORROW-CLOSEOUT-002 (CO-INT, T5.6, ruling CO-R13 (c)): apply the gate-batch reviewers' dispositions, by script.

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/gates/review-census.py [--apply]

Each REVIEWS entry applies one batch reviewer's report (copied verbatim under `reviews/` beside this script):
- an accepted row records the batch argument as its `contractArgument` (the rendered `batch-<n>.md` row, with the
  report as its citation), marks its unsafe twins reviewed, adds the reviewer's extra twins and pins, and drops the
  gaps the review answers; `integration-executed-observation` stays for the re-triage executor, which alone writes
  `adjudicated` (BP-R90);
- a refuted or held row gets the corrected argument and twin set, keeps its review gaps for the reviewer's delta
  recheck, or is held behind the fix that answers the reviewer's P1 (gap `repair-owner-<fix>`);
- a finding that is a new defect becomes a new row.
New cases become census cases through the borrow-matrix census projection (never by hand). Provisional accounting is
recomputed. Dry run unless --apply. Idempotent.
"""
import argparse
import importlib.util
import json
import os
import subprocess

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
HERE = 'roadmap/assessments/borrow-closeout-002/gates/'
EXEC_GAP = 'integration-executed-observation'
BASE = '3cf422e1c'

_spec = importlib.util.spec_from_file_location('batch', HERE + 'batch.py')
batch = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(batch)

G = 'tests/corpus/fail/borrow-closeout-gates/%s.buk'
REV1 = HERE + 'reviews/rev-gates-1-r1.md'
REV2 = HERE + 'reviews/rev-gates-2-r1.md'
REV3 = HERE + 'reviews/rev-gates-3-r1.md'
REV3R2 = HERE + 'reviews/rev-gates-3-r2.md'
REPAIRS = HERE + 'reviews/rev-repairs-r2.md'
NATIVE = ('its native table (builds without BUK_RUNTIME_ORACLE: every valid reference exits as in the oracle build) '
          'on treeIdentity bd9f7bfc (integration head f4344de2b) and CO-INT\'s native leg '
          'gates/evidence/native-results.txt on the same tree')
REVIEW_GAPS = ['safety-argument', 'unsafe-twin', 'owning-repair-PLACES', 'contract-repair-review-pending',
               'repair-in-progress-BORROW-PRECISION-REPAIRS-001']
STALE = ['repair-in-progress-BORROW-PRECISION-REPAIRS-001']
FIX1 = 'repair-owner-FIX-1'

FS = 'tests/borrow-matrix/g4b2b4/'
FSC = 'tests/corpus/fail/borrow-fix-g4b2b4/'
TOKEN_READ = (G % 'gates-r3-token-read-source',
              'the source is written directly while the token stored in o.In.Span is live; the loan follows the '
              'token (SEM202 at the write; rev-gates-1 r1 F5)')
ASYNC_TWIN = 'tests/corpus/fail/memory-safety/crs1-collect-async-carrier-scratch.buk'
FR1_TWINS = [('tests/corpus/fail/relations/fr1-stated-failure-borrow-write.buk',
              'the declared twin of fr1-stated-failure-borrow-valid: the source is written while the caught payload '
              'is live (SEM202; rev-gates-2 r1 F5)'),
             ('tests/corpus/fail/relations/fr1-failure-callee-local.buk',
              'the failure payload borrows a callee local (SEM351; rev-gates-2 r1 F5)'),
             ('tests/corpus/fail/relations/fr1-stated-contract-omits-failure.buk',
              'the stated contract omits the failure relation the body uses (SEM358; rev-gates-2 r1 F5)')]
G10B2_TWINS = [('tests/borrow-matrix/g10b2/g10b2-overwritten-after-block-escapes.buk',
                'overwritten only after the scratch block ends (SEM351 at the retention; rev-gates-3 r1 F1)'),
               ('tests/corpus/fail/borrow-fix-g10b2/g10b2-overwritten-after-block-escapes.buk',
                'overwritten only after the scratch block ends (SEM351 at the retention; rev-gates-3 r1 F1)'),
               (G % 'gates-g10b2-u6-typed-failure-between',
                'a typed failure fires between the retention and the overwrite (SEM351; rev-gates-3 r1 F1)'),
               (G % 'gates-g10b2-u7-early-return-between',
                'an early return between the retention and the overwrite (SEM351; rev-gates-3 r1 F1)')]
RR15_TWINS = [('tests/borrow-matrix/g2b2/rr15b-pull-item-kept-across-write.buk',
               'the closest neighbour of rr15b: the pulled item is kept across a write of its source (SEM202; '
               'rev-gates-3 r1 P3-1)')]
BB1_TWINS = [('tests/corpus/fail/control/fallible-take-use-hand-back-%s.buk' % name,
              'hand-back boundary named by the valid case (%s): SEM174 (rev-gates-3 r1 F3)' % name)
             for name in ('fallible-callee', 'late', 'let', 'local-change')] + [
    (G % 'gates-bb1-u1-receiver-change-keep',
     'the hand-back callee is a change method on a caller-local receiver that may keep the owner (SEM174; '
     'rev-gates-3 r1 F3)'),
    (G % 'gates-bb1-u6-write-token-keep',
     'the hand-back callee receives a write token over a caller-local array beside the owner (SEM174; '
     'rev-gates-3 r1 F3)')]


def batch_rows(number):
    return list(batch.BATCHES[number]['rows'])


B1, B2, B3 = batch_rows(1), batch_rows(2), batch_rows(3)


def new_row(row_id, kind, partition, owner, record, history, refs, verdict, reason, trigger, gaps, contract=None):
    tree = subprocess.run(['git', 'rev-parse', BASE + '^{tree}'], capture_output=True, text=True,
                          check=True).stdout.strip()
    return {
        'id': row_id, 'sourceKey': row_id,
        'sourceRecord': {'sourceKey': row_id, 'sourcePath': record, 'historicalDescription': history,
                         'historicalTree': None, 'historicalDiagnosticIds': []},
        'censusKind': kind, 'rowKind': 'production', 'caseRefs': list(refs), 'historicalPins': [],
        'contractArgument': contract, 'unsafeTwinRefs': [], 'partition': partition, 'owner': owner,
        'mechanism': {'verdict': verdict, 'reason': reason, 'trigger': trigger, 'stdImpact': 'none'},
        'status': 'open', 'openGaps': list(gaps), 'observations': [], 'shrinkage': None,
        'sourceInspection': {'tree': None, 'kind': 'source-inspection', 'actualExecution': None, 'baseCommit': BASE,
                             'sourceChanges': True, 'baseTree': tree},
        'applicability': {'state': 'pending', 'candidateKind': kind, 'censusRefs': [row_id],
                          'reason': 'Gate-review row (BORROW-CLOSEOUT-002 T5.6), open until its owner closes it.',
                          'reviewEvidence': None},
        'historicalObservations': []}


# Row dispositions. accept: argument recorded, twins reviewed, review gaps closed. recheck: corrected argument and
# twins recorded, review gaps kept for the reviewer's delta recheck. hold: gap repair-owner-FIX-1.
ROWS = {}


def rule(row_ids, number, disposition, report, twins=(), to_twins=(), extra_close=(), note=''):
    for row_id in row_ids:
        ROWS[row_id] = {'batch': number, 'disposition': disposition, 'report': report, 'twins': list(twins),
                        'to_twins': list(to_twins), 'extra_close': list(extra_close), 'note': note}


# rev-gates-1 r1 (batch 1): BLOCKED by F1 (P1, view-struct holder); plain-struct rows accepted with the scoped text.
rule([B1[3], B1[9]], 1, 'accept', REV1)
rule([B1[7]], 1, 'accept', REV1)
rule([B1[8]], 1, 'accept', REV1, twins=[TOKEN_READ])
rule([B1[1]], 1, 'accept', REV1, twins=[(FSC + 'g4b2b4-field-store-product-holder-live.buk',
                                          'own-shape twin: the product holder field is live across a write of the '
                                          'source (SEM202)')])
rule([B1[2]], 1, 'accept', REV1, twins=[(FSC + 'g4b2b4-field-store-token-holder-live.buk',
                                          'own-shape twin: the token is used after it moved into the holder (SEM117, '
                                          'a use after move; rev-gates-1 r1 F5)'), TOKEN_READ])
rule([B1[0]], 1, 'hold', REV1, twins=[('tests/corpus/fail/box-take/assign-field-write.buk',
                                        'own-shape twin: the source is written while the assigned field is live '
                                        '(SEM202)')])
rule([B1[4], B1[5]], 1, 'hold', REV1)
rule([B1[6]], 1, 'hold', REV1, twins=[('tests/corpus/fail/borrow-precision/carrier-change-rearranges-field-live.buk',
                                        'own-shape twin: the rearranged carrier field is live across a write of the '
                                        'source (SEM202)')])
# rev-gates-2 r1 (batch 2): CLEAR 11/11 with P3 records.
rule([B2[0], B2[1]], 2, 'accept', REV2)
rule([B2[2]], 2, 'accept', REV2, twins=[
    ('tests/corpus/fail/memory-safety/scratch-claim-container-failure-%s.buk' % name,
     'the failure path of the valid program with the claim in a scratch region (%s; SEM351; rev-gates-2 r1 F3)' % name)
    for name in ('caught', 'propagated')])
rule([B2[3]], 2, 'accept', REV2, twins=[(G % 'gates-crs1-p10-confref-forwarded-scratch-return',
                                          'the exact confref program with a scratch Shared and the list returned '
                                          'out of the region (SEM351; rev-gates-2 r1 F3)')])
rule([B2[4]], 2, 'accept', REV2, twins=[(G % 'gates-crs1-p3-move-helper-return-from-scratch',
                                          'the exact Move-helper program with its claims in a scratch region and '
                                          'the container returned out of it (SEM351; rev-gates-2 r1 F3)')])
rule(B2[5:9], 2, 'accept', REV2, twins=FR1_TWINS)
rule([B2[9]], 2, 'accept', REV2, to_twins=[
    ('tests/corpus/fail/memory-safety/carried-loan-look-list-element-stored.buk',
     'the element source is written while the list is live (SEM202; rev-gates-2 r1 F2)'),
    ('tests/corpus/fail/memory-safety/carried-loan-look-view-of-views-element-stored.buk',
     'the view-of-views source is written while the list is live (SEM202; rev-gates-2 r1 F2)')])
rule([B2[10]], 2, 'accept', REV2)
# rev-gates-3 r1 (batch 3): BLOCKED on records (F1-F3); rows 7-10, 12, 13 accepted.
# rev-gates-3 F1 asks to move the matrix case to unsafeTwinRefs, but it is these rows' source pin, which the ledger
# keeps in caseRefs ("lost source pin"), and a reference is never its row's twin ("self twin"). It stays a reference
# whose header is `reject SEM351` (BP-R148); the argument names it as the correct rejection.
rule(B3[0:2], 3, 'accept', REV3 + ', ' + REV3R2, twins=G10B2_TWINS,
     note='The census matrix case stays the source-pin reference (ledger rule) and is the BP-R148 correct '
          'rejection the argument names (reject SEM351), not an unsafe twin. Closing disposition (rev-gates-3 r2 '
          'P3-b): not a false rejection (BP-R148 correct rejection; the panic-free forms run 42), not repaired.')
rule(B3[2:6], 3, 'accept', REV3 + ', ' + REV3R2, twins=RR15_TWINS)
rule([B3[6]], 3, 'accept', REV3, twins=[(G % 'gates-r3-u1-view-temp-arg-across-change',
                                          'the chain view temporary is an argument held across a later argument '
                                          'that changes its source (SEM202; rev-gates-3 r1 P3-3)')])
rule([B3[7]], 3, 'accept', REV3)
rule([B3[8]], 3, 'accept', REV3, twins=[
    ('tests/corpus/fail/memory-safety/v11-call-result-backing-local-scratch.buk',
     'the local source\'s claim lives in a scratch region that dies first (SEM351; rev-gates-3 r1 P3-4)'),
    ('tests/borrow-matrix/g10b/sf-v11-call-result-backing',
     'source-free form of the scratch twin (SEM351 in both library modes; rev-gates-3 r1 P3-4)')])
rule([B3[9]], 3, 'accept', REV3, twins=[
    (G % 'gates-sh-u1-get-view-past-receiver', 'Shared.Get (a view) returned past the receiver local (SEM351; '
                                               'rev-gates-3 r1 P3-5)'),
    (G % 'gates-sh-u2-downgrade-from-scratch', 'Downgrade of a scratch Shared returned out of the region (SEM351; '
                                               'rev-gates-3 r1 P3-5)'),
    (G % 'gates-sh-u3-direct-retain-from-scratch', 'a direct Retain of a scratch Shared returned out of the region '
                                                   '(SEM351; rev-gates-3 r1 P3-5)')])
rule([B3[10]], 3, 'accept', REV3 + ', ' + REV3R2, twins=BB1_TWINS)
rule([B3[11]], 3, 'accept', REV3, extra_close=['member-review-pending'],
     note='member-review-pending answered (rev-gates-3 r2 P3-c): the member review of the R4 return '
          'authentication (returnedCallPaths) is rev-repairs-1 r2, CLEAR on 50fc463ec (' + REPAIRS + '), and its '
          'let-local relaxation (r4-wrap-local-then-return) rev-repairs-1 r3, CLEAR (' + HERE
          + 'reviews/rev-repairs-r3.md).')
rule([B3[12]], 3, 'accept', REV3, extra_close=['current-execution-in-ledger'],
     note='current-execution-in-ledger: the reviewer executed the theory 34/34 in both modes (report, row 13).')
REVIEW_GAPS_KEEP = {}
# Notes an earlier run appended that a later review superseded.
STALE_NOTES = [' member-review-pending is kept: the gate review is not the member review.']

DISTINCTIONS = {ASYNC_TWIN: 'c1 inside an async function (rev-gates-2 r1 F4: the await precedes the scratch block, '
                            'since a region cannot span a suspension, SEM330)'}

NEW_ROWS = {
    'soundness/view-struct-field-store-call-result-loan': lambda: new_row(
        'soundness/view-struct-field-store-call-result-loan', 'soundness', 'programme-owned',
        'BORROW-CLOSEOUT-002 FIX-1', REV1,
        'rev-gates-1 r1 F1 (P1): a view or token stored into a field of a local `view struct` holder loses its loan '
        'when the holder is passed by Look to a call whose result reads that field: accepted unsound, including a '
        'use after free. Reviewer probes F:/Buk-worktrees/rev-gates-1/.buk/rev/probes3/iso-i-view1-helper.buk and '
        'probes4/p-e-row1-box-uaf.buk.',
        [], 'REPAIR',
        'Accepted wrong code on the integration tree (rev-gates-1 r1 F1): FIELD-STORE-LOAN-001 keeps the loan on a '
        'plain struct holder place, but a Look call result that reads a field of a local view-struct holder does not '
        'carry the stored field loan. Repair owner FIX-1 (the coordinator\'s fix writer); its pins (failing before '
        'the fix, native and oracle exits) become this row\'s caseRefs, and rows 1, 5, 6, 7 of gate batch 1 close '
        'behind it.', 'BORROW-CLOSEOUT-002 gate batch 1 review (rev-gates-1 r1 F1)', [FIX1]),
    'false-rejection/template-fixed-array-T-retention-not-inferred': lambda: new_row(
        'false-rejection/template-fixed-array-T-retention-not-inferred', 'false-rejection', 'programme-owned',
        'BORROW-CLOSEOUT-002 C4b', REV2,
        'rev-gates-2 r1 F6: a template storing `[T; N]` into a Change input infers no retention '
        '(MirSummaryScheduler symbolicTypes excludes fixed arrays), so the instance decides SEM351 in the callee: '
        'sound (fails closed) but a false rejection of valid programs.',
        [G % 'gates-template-fixed-array-t-retention-s7', G % 'gates-template-fixed-array-t-retention-s2v'], 'NEW',
        'NEW pending C4b: retention inference treats a fixed array of an open element as holding what its element '
        'holds; the two pins (valid programs rejected SEM351 today) flip to run cases with the C4b fix.',
        'BORROW-CLOSEOUT-002 gate batch 2 review (rev-gates-2 r1 F6)', ['repair-owner-C4b']),
    'residual/stable-shared-conformance-admits-reallocating-next': lambda: new_row(
        'residual/stable-shared-conformance-admits-reallocating-next', 'control', 'residual',
        'Std rewrite iteration facility (conformance inference, SEM356/SEM358 site)', REV3,
        'rev-gates-3 r1 P3-2: a stated `.StableShared` conformance whose Next reallocates its own List and yields a '
        'view of it is admitted at the conformance and rejected only at the caller.',
        [G % 'gates-rr15-u1-stableshared-growing-next'], 'NEW',
        'NEW (latent risk, sound today): the program is rejected at the caller (SEM202 at the second Pull) only '
        'because an item reads as a shared loan of its iterator (rev-gates-3 r1 F2). The conformance must be refused '
        'where it is stated before any "a later Next does not invalidate" precision (language/iteration.md) lands. '
        'Carried to the Std rewrite\'s iteration facility; pin gates-rr15-u1-stableshared-growing-next.',
        'BORROW-CLOSEOUT-002 gate batch 3 review (rev-gates-3 r1 P3-2)', ['carried-BORROW-CLOSEOUT-002']),
}


def project(paths):
    os.makedirs('.buk/census', exist_ok=True)
    listing = '.buk/census/review-paths.json'
    output = '.buk/census/review-projection.json'
    with open(listing, 'w', encoding='utf-8') as handle:
        json.dump(paths, handle)
    subprocess.run(['pwsh', '-NoProfile', '-Command', 'pwsh ./tools/borrow-matrix.ps1 census -Path ' + paths[0]
                    + ' -CensusPaths ' + listing + ' -Output ' + output], check=True, capture_output=True)
    with open(output, encoding='utf-8-sig') as handle:
        return {case['id']: case for case in json.load(handle)['cases']}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    with open(CENSUS, encoding='utf-8') as handle:
        census = json.load(handle)
    rows = {row['id']: row for row in census['rows']}
    cases = {case['id']: case for case in census['cases']}
    report = []

    for row_id, make in NEW_ROWS.items():
        if row_id not in rows:
            row = make()
            census['rows'].append(row)
            rows[row_id] = row
            report.append('added row ' + row_id)

    wanted = sorted({path for entry in ROWS.values() for path, _ in entry['twins'] + entry['to_twins']}
                    | {ref for row_id in NEW_ROWS for ref in rows[row_id]['caseRefs']})
    wanted = [path for path in wanted if path not in cases]
    if wanted:
        projected = project(wanted)
        for path in wanted:
            entry = projected[path]
            assert not (entry['header'] or {}).get('problems'), (path, entry['header'])
            matrix = os.path.isdir(path) or path.startswith('tests/borrow-matrix')
            cases[path] = {'id': path, 'kind': 'source-path' if os.path.isdir(path) else 'file', 'path': path,
                           'variant': 'retained', 'inputSha256': entry['inputSha256'],
                           'sourceSha256': entry['sourceSha256'], 'header': entry['header'],
                           'reproductionCommand': ('pwsh ./tools/borrow-matrix.ps1 snapshot -Path ' + path
                                                   + ' -Output .buk/census/replay') if matrix else
                                                  ('pwsh ./tools/buk.ps1 test -Filter "Category=Corpus&DisplayName~'
                                                   + os.path.basename(path)[:-4][:50] + '"'),
                           'route': 'source', 'execution': None}
            census['cases'].append(cases[path])
            report.append('case ' + path)

    for row_id, entry in ROWS.items():
        row = rows[row_id]
        changed = []
        number = entry['batch']
        for path, distinction in entry['to_twins']:
            if path in row['caseRefs']:
                row['caseRefs'].remove(path)
                changed.append('ref->twin ' + path)
        for path, distinction in entry['to_twins'] + entry['twins']:
            if not any(twin['caseId'] == path for twin in row['unsafeTwinRefs']):
                row['unsafeTwinRefs'].append({'caseId': path, 'mechanism': row['owner'], 'distinction': distinction,
                                              'reviewed': False})
                changed.append('twin ' + path)
        for twin in row['unsafeTwinRefs']:
            if twin['caseId'] in DISTINCTIONS and twin['distinction'] != DISTINCTIONS[twin['caseId']]:
                twin['distinction'] = DISTINCTIONS[twin['caseId']]
                changed.append('distinction ' + twin['caseId'])
        text = batch.BATCHES[number]['rows'][row_id]
        index = list(batch.BATCHES[number]['rows']).index(row_id) + 1
        disposition = entry['disposition']
        if disposition in ('accept', 'recheck'):
            verdict = ('accepted by the batch reviewer' if disposition == 'accept' else
                       'corrected to the batch reviewer\'s text; awaiting the reviewer\'s delta recheck')
            argument = {'path': HERE + 'batch-%d.md' % number, 'section': '%d. %s' % (index, row_id), 'text': text,
                        'argument': 'Gate batch %d row %d, %s (%s; %s).' % (number, index, verdict, entry['report'],
                                                                           NATIVE)}
            if row.get('contractArgument') != argument:
                row['contractArgument'] = argument
                changed.append('argument')
        close = list(STALE)
        if disposition == 'accept':
            close += REVIEW_GAPS + entry['extra_close']
            for twin in row['unsafeTwinRefs']:
                if not twin['reviewed']:
                    twin['reviewed'] = True
                    changed.append('reviewed ' + twin['caseId'])
        close = [gap for gap in close if gap not in REVIEW_GAPS_KEEP.get(row_id, [])]
        closed = [gap for gap in row['openGaps'] if gap in close]
        if closed:
            row['openGaps'] = [gap for gap in row['openGaps'] if gap not in closed]
            changed.append('closed ' + ', '.join(closed))
        if disposition == 'hold' and FIX1 not in row['openGaps']:
            row['openGaps'].append(FIX1)
            changed.append('held ' + FIX1)
        if disposition == 'accept' and EXEC_GAP not in row['openGaps']:
            row['openGaps'].append(EXEC_GAP)
        note = {'accept': ' CLOSEOUT-002 gate batch %d review (%s): accepted; argument recorded, twins reviewed.',
                'recheck': ' CLOSEOUT-002 gate batch %d review (%s): argument and twins corrected to the reviewer\'s '
                           'findings; awaiting the delta recheck.',
                'hold': ' CLOSEOUT-002 gate batch %d review (%s): held behind the view-struct holder fix (row '
                        'soundness/view-struct-field-store-call-result-loan, FIX-1).'}[disposition] % (
            number, entry['report'])
        note += (' ' + entry['note']) if entry['note'] else ''
        for stale in STALE_NOTES:
            if stale in row['mechanism']['reason']:
                row['mechanism']['reason'] = row['mechanism']['reason'].replace(stale, '')
                changed.append('stale note')
        if note not in row['mechanism']['reason']:
            row['mechanism']['reason'] += note
            changed.append('reason')
        if changed:
            report.append('row %s [%s]: %s' % (row_id, disposition, '; '.join(changed)))

    # An observation belongs to a current case reference of its row (ledger: "observation unrelated case"). A
    # reference that became an unsafe twin (here) or a historical pin (drift-census.py, CO-R20 a) keeps its executed
    # observation as history.
    for row in census['rows']:
        moved = [obs for obs in row.get('observations') or [] if obs['caseId'] not in row['caseRefs']]
        if moved:
            row['observations'] = [obs for obs in row['observations'] if obs['caseId'] in row['caseRefs']]
            row.setdefault('historicalObservations', []).extend(moved)
            report.append('row %s: %d observation(s) of former references -> historicalObservations'
                          % (row['id'], len(moved)))

    accounting = census['provisionalAccounting']
    accounting['sourceRows'] = len(census['rows'])
    accounting['canonicalCases'] = len(census['cases'])
    open_rows = [row for row in census['rows']
                 if row['applicability']['state'] != 'non-census' and row['status'] == 'open']
    accounting['applicableOpenSourceRows'] = len(open_rows)
    accounting['linkedOpenObligationIds'] = len({link for row in open_rows
                                                 for link in row['applicability']['censusRefs']})
    accounting['nonCensusSourceRows'] = sum(1 for row in census['rows']
                                            if row['applicability']['state'] == 'non-census')
    kinds = {}
    for row in census['rows']:
        kinds[row['censusKind']] = kinds.get(row['censusKind'], 0) + 1
    accounting['candidateSourceRowsByKind'] = {kind: kinds.get(kind, 0)
                                               for kind in accounting['candidateSourceRowsByKind']}
    for partition in accounting['partitionCounts']:
        accounting['partitionCounts'][partition] = sum(1 for row in census['rows'] if row['partition'] == partition)

    print('\n'.join(report) or 'no change')
    if args.apply:
        with open(CENSUS, 'w', encoding='utf-8', newline='\n') as handle:
            json.dump(census, handle, indent=2, ensure_ascii=False)
            handle.write('\n')


main()
