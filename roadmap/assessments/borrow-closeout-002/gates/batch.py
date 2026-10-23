"""BORROW-CLOSEOUT-002 (CO-INT, T5.6, ruling CO-R13 (c)): render one group-C review batch from the census.

Run from the worktree root:

    python roadmap/assessments/borrow-closeout-002/gates/batch.py <n> [<snapshot.json> <anchor>]

Writes `batch-<n>.md` beside this script: for each row of batch n, its open gaps, its valid (accepted) references
with their last executed result, its pinned unsafe twins with theirs (the census observations of the twin cases where
recorded, else the row reason's executed line), and the written safety argument (at most ten lines) that the batch
reviewer accepts or refutes. The census is read, never written; a reviewer's verdict is applied by a later script.
"""
import json
import os
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
HERE = os.path.dirname(os.path.abspath(__file__))

FIELD_STORE = (
    'Mechanism FIELD-STORE-LOAN-001 (PLACES, Sprint 4): a view or write token stored into a field of a LOCAL holder is '
    'not an escape. BA1/BA8 require the stored descriptor to carry every source loan until the last reachable use of '
    'the holder field; the solver keeps the loan on the holder place (field-path precise) and checks every later '
    'write of the source against it, so a write while the field is live is a located conflict (SEM202) and any '
    'route that lets the holder outlive the source (return, store into a Change parameter or list, capture, failure '
    'payload, a nested field returned, a whole copy kept live) is a located SEM351/SEM202. The valid references read '
    'the stored view before the source is written again (or never write it), and the holder dies in the frame, so no '
    'use follows an invalidation: native 42 and oracle-build 42 show no dangling read. The thirteen shared twins pin '
    'each outliving route and each live-write route of the same shape.')

CRS1 = (
    'Decision CRS1 (ratified, BP-R101): a Change input that is not a write token is a retention source for its '
    'allocation backing only. A helper that adds a shared claim or a collected element into a Change container '
    'retains it into the container\'s allocation backing, and the caller keeps the loan of the claim\'s source until '
    'the container\'s last use. In the valid references the container and the claims live in the same (or an outer) '
    'storage, so the container never outlives what its elements borrow and no use follows a release (42 natively and '
    'in oracle builds). The twins put the claim\'s backing in a scratch region that dies before the container (and '
    'the async-carrier variant), and must stay a located SEM351. The reviewer also checks the pending contract-repair '
    'review of CRS1 (BP-R101 conditions).')

FR1 = (
    'Decision FR1 (BP-R184): a typed failure payload is the function\'s second exit value with its own relation '
    'facts (stated `fails E` relations or inferred ones), followed by callers exactly as a result is. A borrowed or '
    'transferred failure payload therefore keeps its source loan at the catch or propagation site. The valid '
    'references catch or propagate payloads whose backing outlives the handler (42 natively and in oracle builds); '
    'the twins write the source while a caught payload is live (SEM202), let the payload escape the frame or return '
    '(SEM351), or state a source the body does not use (SEM358), across try, set, two exits, members, generics and '
    'source-free forms. Each must stay rejected and located.')

BATCHES = {
    1: {
        'title': 'FIELD-STORE-LOAN-001 local holder field stores (gate 3)',
        'rows': {
            'live-matrix-mark/tests/borrow-matrix/box-take/assign-field-valid.buk': FIELD_STORE,
            'live-matrix-mark/tests/borrow-matrix/g4b2b4/field-store-product-valid.buk': FIELD_STORE,
            'live-matrix-mark/tests/borrow-matrix/g4b2b4/field-store-token-valid.buk': FIELD_STORE,
            'precision/roadmap/assessments/borrow-re-review-2026-09-probes/rr19a-view-field-store-local-var.buk':
                FIELD_STORE + ' rr19a: the holder is a `var` local reassigned field-wise; same reading.',
            'precision/roadmap/assessments/borrow-re-review-2026-09-probes/rr19b-view-field-store-fresh.buk':
                FIELD_STORE + ' rr19b: the holder is constructed fresh before the store; same reading.',
            'precision/tests/corpus/fail/borrow-precision/box-take-assign-field-valid.buk':
                FIELD_STORE + ' Extra twin box-take/assign-field-write: writing the source while the field is live.',
            'precision/tests/corpus/fail/borrow-precision/carrier-change-rearranges-field.buk':
                FIELD_STORE + ' The carrier is rearranged by a Change call that moves fields within the holder; the '
                'loan follows the moved field path (live twin carrier-change-rearranges-field-live, SEM202).',
            'precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-product-valid.buk':
                FIELD_STORE + ' Extra twin g4b2b4-field-store-product-holder-live (SEM202).',
            'precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-token-valid.buk':
                FIELD_STORE + ' Extra twin g4b2b4-field-store-token-holder-live (SEM202).',
            'integration-observation/BP-R53/x-field-loop-view-SEM351':
                'h is a local, so storing a view of `list` in h.S escapes nothing; the stored span is read through '
                'Pass(h.S) before the next reallocating Add and overwritten before any later read, so no use follows '
                'an invalidation (the read-first program exits 89 as written). Its twin bp-r53-x-field reads h.S AFTER '
                'the reallocating Add and must stay rejected. Closed by FIELD-STORE-LOAN-001 (BP-R133 re-owned it to '
                'PLACES); its open gap `owning-repair-PLACES` is answered by that landed repair.',
        },
    },
    2: {
        'title': 'RESIDUALS contracts: CRS1 Change-container retention, FR1 failure payloads, FR-04, BP-R254 (gate 3)',
        'rows': {
            'residual/CRS1/g10b-collect-shared-claim-change-helper': CRS1,
            'residual/CRS1/g10b-loop-shared-claim-change-helper': CRS1,
            'residual/CRS1/g3c-default-collect-claim-change-helper': CRS1,
            'residual/CRS1/confref-collect-forwarded-item-field-change-helper': CRS1,
            'residual/CRS1/claim-change-to-change-store': CRS1,
            'live-matrix-mark/tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk': FR1,
            'live-matrix-mark/tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk': FR1,
            'qualification-residual/tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk': FR1,
            'qualification-residual/tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk': FR1,
            'backlog/FR-04': (
                'BP-R221: an element read through a span iterator over a Look list or span keeps what the element '
                'keeps, not the input storage. Copy retains it into the Change list, so the caller keeps the loan of '
                'the original source for the life of the list and a write to that source while the list is live is '
                'a located SEM202. The valid references read the list while every element source is alive (or the '
                'elements own their data); the twins let the source die first (scope), store a callee local, store '
                'the list\'s own storage, retain into an outer list, write through a mutable view after, and repeat '
                'the shape generically and source-free; each must stay rejected and located. The reviewer also '
                'checks the pending contract-repair review (BP-R221 records).'),
            'false-rejection/bp-r254-generic-member-scalar-retention-SEM356': (
                'BP-R254: a builtin Copy scalar (or a fixed array) argument of a non-concrete type application is no '
                'symbolic type and carries no borrow, so a generic member that stores it retains nothing; storing it '
                'cannot outlive anything. A stored value that can carry a borrow (a Span) keeps its retention: the '
                'twins store a scratch-backed span (directly and through an inferred fixed-array span) and must stay '
                'a located rejection. The reviewer also checks the pending contract-repair review.'),
        },
    },
}


def summarize(snapshot_path, anchor, output):
    """Condense a borrow-matrix snapshot of a batch's cases into the batch's executed evidence."""
    with open(snapshot_path, encoding='utf-8-sig') as handle:
        snapshot = json.load(handle)
    cases = {}
    for case in snapshot['cases']:
        ids = ','.join(diagnostic['id'] + ('@%d:%d' % (diagnostic['position']['line'], diagnostic['position']['column'])
                                           if diagnostic.get('position') else '')
                       for diagnostic in case.get('diagnostics') or [])
        text = case['outcome'] + (' ' + ids if ids else '')
        if case.get('runExit') is not None:
            text += ' exit %s' % case['runExit']
        cases[case['id']] = text
    os.makedirs(os.path.dirname(output), exist_ok=True)
    with open(output, 'w', encoding='utf-8', newline='\n') as handle:
        json.dump({'anchor': anchor, 'cases': cases}, handle, indent=2, sort_keys=True)
        handle.write('\n')


def observed(census_cases_obs, case_id):
    return census_cases_obs.get(case_id, 'not observed in the census (reviewer: execute it)')


def main():
    number = int(sys.argv[1])
    if len(sys.argv) > 3:
        # batch.py <n> <snapshot.json> <anchor>: record the executed evidence of the batch's cases first.
        summarize(sys.argv[2], sys.argv[3], os.path.join(HERE, 'evidence', 'batch-%d-executed.json' % number))
    batch = BATCHES[number]
    with open(CENSUS, encoding='utf-8') as handle:
        census = json.load(handle)
    rows = {row['id']: row for row in census['rows']}
    seen = {}
    for row in census['rows']:
        for observation in row.get('observations') or []:
            text = observation['outcome'] + ' ' + ','.join(observation.get('diagnosticIds') or [])
            if observation.get('exitCode') is not None:
                text += ' exit %s' % observation['exitCode']
            seen.setdefault(observation['caseId'], '%s (%s)' % (text.strip(), observation.get('anchorId')))
    executed = os.path.join(HERE, 'evidence', 'batch-%d-executed.json' % number)
    if os.path.exists(executed):
        with open(executed, encoding='utf-8') as handle:
            fresh = json.load(handle)
        for case_id, text in fresh['cases'].items():
            seen[case_id] = text + ' (' + fresh['anchor'] + ')'
    lines = ['# BORROW-CLOSEOUT-002 gate batch %d: %s' % (number, batch['title']), '',
             'Generated by [batch.py](batch.py) from the census (do not edit by hand). For each row the reviewer',
             'checks (1) every listed unsafe twin is a genuine unsafe variant of the valid references and is',
             'rejected and located today, (2) the safety argument holds for the valid references, and (3) nothing',
             'in the shape escapes the argument. Verdict per row: `accept` (twins marked reviewed, argument recorded)',
             'or `refute` with the counterexample. Executed results are the census observations (re-triage',
             'anchor) unless stated; the reviewer may execute any case.', '']
    for index, (row_id, argument) in enumerate(batch['rows'].items(), 1):
        row = rows[row_id]
        lines += ['## %d. `%s`' % (index, row_id), '',
                  '- Kind / partition / owner: %s / %s / %s' % (row['censusKind'], row['partition'], row['owner']),
                  '- Open gaps: ' + ', '.join('`%s`' % gap for gap in row['openGaps']),
                  '- Valid references:']
        for ref in row['caseRefs']:
            lines.append('  - `%s`: %s' % (ref, observed(seen, ref)))
        twins = row.get('unsafeTwinRefs') or []
        lines.append('- Unsafe twins (%d, reviewed %d):' % (len(twins), sum(1 for twin in twins if twin.get('reviewed'))))
        for twin in twins:
            lines.append('  - `%s` (%s): %s' % (twin['caseId'], twin.get('distinction', ''), observed(seen, twin['caseId'])))
        recorded = (row.get('contractArgument') or {}).get('text')
        if recorded:
            lines.append('- Recorded contract argument: ' + recorded)
        lines += ['- Safety argument (for review):', '', '  ' + argument, '']
    with open(os.path.join(HERE, 'batch-%d.md' % number), 'w', encoding='utf-8', newline='\n') as handle:
        handle.write('\n'.join(lines) + '\n')
    print('batch-%d.md: %d rows' % (number, len(batch['rows'])))


main()
