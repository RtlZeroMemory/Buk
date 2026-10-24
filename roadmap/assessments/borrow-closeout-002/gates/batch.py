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
import subprocess
import sys

CENSUS = 'roadmap/assessments/borrow-baseline-001/census.json'
HERE = os.path.dirname(os.path.abspath(__file__))

FIELD_STORE = (
    'Scope (rev-gates-1 r1 F4): this argument covers PLAIN (non-view) struct holders only; a `view struct` holder is '
    'not covered until F1 (soundness/view-struct-field-store-call-result-loan) is fixed. '
    'Mechanism FIELD-STORE-LOAN-001 (PLACES, Sprint 4): a view or write token stored into a field of a LOCAL plain '
    'struct holder is not an escape. BA1/BA8 require the stored descriptor to carry every source loan until the last reachable use of '
    'the holder field; the solver keeps the loan on the holder place (field-path precise) and checks every later '
    'write of the source against it, so a write while the field is live is a located conflict (SEM202) and any '
    'route that lets the holder outlive the source (return, store into a Change parameter or list, capture, failure '
    'payload, a nested field returned, a whole copy kept live) is a located SEM351/SEM202. The valid references read '
    'the stored view before the source is written again (or never write it), and the holder dies in the frame, so no '
    'use follows an invalidation: native 42 and oracle-build 42 show no dangling read. The thirteen shared twins pin '
    'the outliving routes and the live-write routes; each row also names the twin of its own shape.')

TOKEN_TWINS = (
    ' Own-shape twin g4b2b4-field-store-token-holder-live: SEM117 (a use after move of the token, rev-gates-1 r1 F5); '
    'the twin that shows the loan following the token is gates-r3-token-read-source (SEM202 at the source write).')

HELD_F1 = (
    'HELD OPEN (rev-gates-1 r1 F1, P1): the holder is a `view struct`; a field store into a local view-struct holder '
    'loses its loan when the holder is passed by Look to a call whose result reads that field (accepted unsound, '
    'including a use after free: probes iso-i-view1-helper, p-e-row1-box-uaf). The row stays open until that fix '
    'lands and its regression is attached as a twin. ')

CRS1 = (
    'Decision CRS1 (ratified, BP-R101): a Change input that is not a write token is a retention source for its '
    'allocation backing only. A helper that adds a shared claim or a collected element into a Change container '
    'retains it into the container\'s allocation backing, and the caller keeps the loan of the claim\'s source until '
    'the container\'s last use. In the valid references the container and the claims live in the same (or an outer) '
    'storage, so the container never outlives what its elements borrow and no use follows a release (the same exit '
    'natively and in oracle builds: 42, g3c 41 on its failure path). The twins put the claim\'s backing in a scratch '
    'region that dies before the container (and the variant inside an async function), and must stay a located '
    'SEM351. The reviewer also checks the pending contract-repair '
    'review of CRS1 (BP-R101 conditions).')

FR1 = (
    'Decision FR1 (BP-R184): a typed failure payload is the function\'s second exit value with its own relation '
    'facts (stated `fails E` relations or inferred ones), followed by callers exactly as a result is. A borrowed or '
    'transferred failure payload therefore keeps its source loan at the catch or propagation site. The valid '
    'references catch or propagate payloads whose backing outlives the handler (the same exit natively and in '
    'oracle builds: 42, the two g4b2d references 9); '
    'the twins write the source while a caught payload is live (SEM202), let the payload escape the frame or return '
    '(SEM351), or state a source the body does not use (SEM358), across try, set, two exits, members, generics and '
    'source-free forms. Each must stay rejected and located.')

G10B2 = (
    'A scratch-backed value retained into a Change place is admitted only when every path from the retention to the '
    'region end overwrites it, with no controlled exit (Panic, typed failure, return) in between; the census matrix '
    'case violates this (`out = Mk()` may Panic while `out` holds the temp List; BP-R148) and is a correct rejection; '
    'the panic-free forms run 42 natively and in oracle builds. (Text of rev-gates-3 r1 F1; its pins u6 typed '
    'failure and u7 early return join g10b2-overwritten-after-block-escapes as twins. The matrix case is the row\'s '
    'source pin, which the census ledger keeps among the references and never lets a row list as its own twin, so it '
    'stays a reference whose header is the correct rejection `reject SEM351`.)')

RR15 = (
    'Through a bound whose exact conformance lends nothing exclusively at its associated relations, a generic '
    'Pull/FirstItem reads its Change iterator input as lending the item shared, not exclusively: reads of the '
    'iterator stay legal while the item lives; every Change of it (including the next Pull) and every write to the '
    'item\'s source conflict (SEM202). (Text of rev-gates-3 r1 F2; residual P3-2 is recorded as row '
    'residual/stable-shared-conformance-admits-reallocating-next.)')

V11 = (
    'The caller-side loan of a non-transfer BackedBy source loans the allocation backing of the source, not the '
    'source place: `return source.One()` with a local `source` whose claim lives in outer storage returns a value '
    'backed by that outer storage, which outlives the frame, so the local\'s death invalidates nothing the result '
    'holds. An owned (non-view) result with no stated relation to self outlives nothing. The scratch twins (the claim '
    'in a scratch region that dies first, source-path and source-free) stay SEM351. The reviewer also checks the '
    'pending contract-repair review.')

BATCHES = {
    1: {
        'title': 'FIELD-STORE-LOAN-001 local holder field stores (gate 3)',
        'rows': {
            'live-matrix-mark/tests/borrow-matrix/box-take/assign-field-valid.buk':
                HELD_F1 + 'Own-shape twin box-take/assign-field-write (SEM202).',
            'live-matrix-mark/tests/borrow-matrix/g4b2b4/field-store-product-valid.buk':
                FIELD_STORE + ' Own-shape twin g4b2b4-field-store-product-holder-live (SEM202).',
            'live-matrix-mark/tests/borrow-matrix/g4b2b4/field-store-token-valid.buk':
                FIELD_STORE + TOKEN_TWINS,
            'precision/roadmap/assessments/borrow-re-review-2026-09-probes/rr19a-view-field-store-local-var.buk':
                FIELD_STORE + ' rr19a: the holder is a `var` local reassigned field-wise; same reading.',
            'precision/roadmap/assessments/borrow-re-review-2026-09-probes/rr19b-view-field-store-fresh.buk':
                HELD_F1 + 'rr19b: the view-struct holder is constructed fresh before the store.',
            'precision/tests/corpus/fail/borrow-precision/box-take-assign-field-valid.buk':
                HELD_F1 + 'Own-shape twin box-take/assign-field-write (SEM202).',
            'precision/tests/corpus/fail/borrow-precision/carrier-change-rearranges-field.buk':
                HELD_F1 + 'The carrier is rearranged by a Change call that moves fields within the holder; `a`\'s '
                'loan stays on the WHOLE holder (WC-15; rev-gates-1 r1 F6). Own-shape twin '
                'carrier-change-rearranges-field-live (SEM202).',
            'precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-product-valid.buk':
                FIELD_STORE + ' Extra twin g4b2b4-field-store-product-holder-live (SEM202).',
            'precision/tests/corpus/fail/borrow-precision/g4b2b4-field-store-token-valid.buk':
                FIELD_STORE + TOKEN_TWINS,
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
                'BP-R254: a builtin Copy scalar argument of a non-concrete type application (and a fixed array of '
                'such scalars: a fixed array holds what its element holds) is no symbolic type and carries no '
                'borrow, so a generic member that stores it retains nothing; storing it cannot outlive anything '
                '(rev-gates-2 r1 F6 wording; the template `[T; N]` retention gap is row '
                'false-rejection/template-fixed-array-T-retention-not-inferred). A stored value that can carry a borrow (a Span) keeps its retention: the '
                'twins store a scratch-backed span (directly and through an inferred fixed-array span) and must stay '
                'a located rejection. The reviewer also checks the pending contract-repair review.'),
        },
    },
    3: {
        'title': 'REPAIRS, RELATIONS, OWNERSHIP precision rows (gate 3)',
        'rows': {
            'live-matrix-mark/tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk': G10B2,
            'qualification-residual/tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk': G10B2,
            'live-matrix-mark/tests/borrow-matrix/g2b2/rr15b-generic-iterator-pull.buk': RR15,
            'qualification-residual/tests/borrow-matrix/g2b2/rr15b-generic-iterator-pull.buk': RR15,
            'live-matrix-mark/tests/borrow-matrix/g2b2/rr15d-generic-iterator-first-item.buk': RR15,
            'qualification-residual/tests/borrow-matrix/g2b2/rr15d-generic-iterator-first-item.buk': RR15,
            'integration-observation/BP-R22/plus-chain-view-recursion-SEM351': (
                'Each view result of the mutually recursive calls in one `+` chain is read (.Value) and dies inside '
                'the expression; temporary liveness ends at the read, so no later write meets a live view. The split '
                'form in separate lets is the same program. Twins keep a view past its source (stored, returned), '
                'change the source while a chain view is live, or store a non-scalar projection; each stays a '
                'located rejection. The `repair-in-progress` label is stale (REPAIRS landed at 819d2461c): the '
                'reviewer checks the executed references, not the label.'),
            'integration-observation/BP-R22/owned-method-result-return-SEM351': V11,
            'precision/v11-call-result-backing-loan': V11,
            'false-rejection/shared-retain-read-as-receiver-backed': (
                'Shared.Retain returns an owned claim (a counted handle), not a view of its receiver: the result '
                'keeps the allocation backing of the shared value, never the receiver place, so returning a retained '
                'claim past the receiver local outlives nothing. The scratch-backed twin (the shared value lives in a '
                'scratch region that dies first) stays SEM351, because the claim keeps the allocation backing.'),
            'false-rejection/BB1/fallible-take-use-handed-back-owner': (
                'A callee that hands its Take parameter back (`use lock = Keep(take incoming)`, or a constructor '
                'result owning it) returns the same owner, so the `use` binding discharges the obligation the Take '
                'input carried, on every path, including the failure edge of the fallible Take function. The twins '
                'are the four hand-back boundaries the valid case names (fallible-take-use-hand-back-{fallible-callee,'
                'late,let,local-change}) and the reviewer pins bb1-u1 (change receiver on a caller-local) and bb1-u6 '
                '(write token over a caller-local), each SEM174; join-a-p-assign (owner moved outside a recognised '
                'disposition site) stays as an extra twin (rev-gates-3 r1 F3).'),
            'repairs-residual/r4-wrap-outer-list-valid-SEM351': (
                'The returned wrapper keeps the backing of the caller\'s allocator parameter (an outer list owned by '
                'the caller), which outlives the call, so returning it escapes nothing. Thirteen twins pin every way '
                'the backing could instead be the body\'s own frame or a scratch region (scratch caller, scratch list '
                'stored outer, local then return, into a Change parameter, direct wrap, stated partial or omitted '
                'paths, own-view locals, reassigned and overwritten locals); each stays located.'),
            'false-rejection/never-returning-mixed-change-look-ceiling-SEM351': (
                'BP-R264/BP-R264a: for a body that never returns normally, the result contract holds vacuously, so the '
                'ceiling is the plain conservative reading of the signature (the one callers apply to a bodyless '
                'boundary). Callers keep every Look and Change loan the signature allows; the valid references never '
                'write a source while a result they could hold is live. The fourteen twins write the source while a '
                'kept result is live, store a callee local, or store into the Change origin, across methods, generics, '
                'failures, view-struct results and source-free; each stays located.'),
        },
    },
}

# Identity of the executed evidence of batches 1-3 (rev-gates-2 r1 F1): the oracle snapshots (evidence/batch-<n>-
# executed.json, shadow-assert) and the native leg (evidence/native-results.txt: bukc-host builds without
# BUK_RUNTIME_ORACLE, then the executable) ran on integration head f4344de2b, git tree bd9f7bfc (compiler code of the
# C11 HIR023 merge 3fd849952; the commits between are records only). rev-gates-2 r1 and rev-gates-3 r1 reproduced the
# snapshots and the native table on that same tree. A later summarize records its own head and tree.
EVIDENCE_IDENTITY = {'head': 'f4344de2bf37b4a23768273dacbdea87fbc8fedc',
                     'tree': 'bd9f7bfce76ed579560336d60d3ba80b6baef84d',
                     'compilerCode': '3fd849952 (C11 HIR023 merge)',
                     'native': 'evidence/native-results.txt (CO-INT native leg, no runtime oracle)'}


def git_identity():
    """The head commit and git tree of the checkout the snapshot ran in."""
    def rev(name):
        return subprocess.run(['git', 'rev-parse', name], capture_output=True, text=True, check=True).stdout.strip()
    return {'head': rev('HEAD'), 'tree': rev('HEAD^{tree}')}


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
        json.dump({'anchor': anchor, 'identity': git_identity(), 'cases': cases}, handle, indent=2, sort_keys=True)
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
    identity = EVIDENCE_IDENTITY
    if os.path.exists(executed):
        with open(executed, encoding='utf-8') as handle:
            fresh = json.load(handle)
        identity = fresh.get('identity') or identity
        for case_id, text in fresh['cases'].items():
            seen[case_id] = text + ' (' + fresh['anchor'] + ')'
    native = os.path.join(HERE, 'evidence', 'native-results.txt')
    if os.path.exists(native):
        # The native leg (rev-gates-1 r1 F2): a bukc-host build without the runtime oracle, then the executable.
        for line in open(native, encoding='utf-8').read().splitlines():
            if '\t' in line:
                case_id, text = line.split('\t', 1)
                if case_id in seen:
                    seen[case_id] += '; ' + text + ' (CO-INT native leg)'
                else:
                    seen[case_id] = text + ' (CO-INT native leg)'
    lines = ['# BORROW-CLOSEOUT-002 gate batch %d: %s' % (number, batch['title']), '',
             'Generated by [batch.py](batch.py) from the census (do not edit by hand). For each row the reviewer',
             'checks (1) every listed unsafe twin is a genuine unsafe variant of the valid references and is',
             'rejected and located today, (2) the safety argument holds for the valid references, and (3) nothing',
             'in the shape escapes the argument. Verdict per row: `accept` (twins marked reviewed, argument recorded)',
             'or `refute` with the counterexample. Executed results are the census observations (re-triage',
             'anchor) unless stated; the reviewer may execute any case.', '',
             'Executed evidence identity: ' + '; '.join('%s `%s`' % (key, value) for key, value in identity.items()) + '.',
             '']
    for index, (row_id, argument) in enumerate(batch['rows'].items(), 1):
        row = rows[row_id]
        lines += ['## %d. `%s`' % (index, row_id), '',
                  '- Kind / partition / owner: %s / %s / %s' % (row['censusKind'], row['partition'], row['owner']),
                  '- Open gaps: ' + ', '.join('`%s`' % gap for gap in row['openGaps']),
                  '- References:']
        for ref in row['caseRefs']:
            # rev-gates-3 r2 P3-a: a reference is not necessarily a valid program (census-contract: neutral caseRefs).
            text = observed(seen, ref)
            tag = ' (correct rejection)' if text.startswith('rejected') else ''
            lines.append('  - `%s`%s: %s' % (ref, tag, text))
        twins = row.get('unsafeTwinRefs') or []
        lines.append('- Unsafe twins (%d, reviewed %d):' % (len(twins), sum(1 for twin in twins if twin.get('reviewed'))))
        for twin in twins:
            lines.append('  - `%s` (%s): %s' % (twin['caseId'], twin.get('distinction', ''), observed(seen, twin['caseId'])))
        recorded = (row.get('contractArgument') or {}).get('text')
        if recorded:
            lines.append('- Recorded contract argument: ' + recorded)
        lines += ['- Safety argument (for review):', '', '  ' + argument, '']
    with open(os.path.join(HERE, 'batch-%d.md' % number), 'w', encoding='utf-8', newline='\n') as handle:
        handle.write('\n'.join(lines).rstrip('\n') + '\n')
    print('batch-%d.md: %d rows' % (number, len(batch['rows'])))


if __name__ == '__main__':
    main()
