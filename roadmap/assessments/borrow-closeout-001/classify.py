"""BORROW-CLOSEOUT-001 CENSUS-TRIAGE: classify every applicable census row from executed evidence (BP-R168).

Run from the worktree root after the executions named in evidence/README.md:

    python roadmap/assessments/borrow-closeout-001/classify.py

Inputs: the census, the compact case outcomes evidence/cases.json (oracle-build matrix snapshots with the
ordinary native runs joined), evidence/tests.json (test-method outcomes from the TRX) and the explicit
per-row decisions below. A row without an explicit decision is FIXED only when it has executed cases and
every one of them behaves as its own oracle states (matrix verdict `ok`, or the corpus header matched,
oracle-build clean, the native run agreeing); otherwise it is reported UNDECIDED, which fails the run.
Writes triage.json (consumed by census-close.py) and triage.md.
"""
import json
import os
import re
import sys

HERE = 'roadmap/assessments/borrow-closeout-001/'
census = json.load(open('roadmap/assessments/borrow-baseline-001/census.json', encoding='utf-8'))
cases_by_id = {case['id']: case for case in census['cases']}
outcomes = json.load(open(HERE + 'evidence/cases.json', encoding='utf-8'))
tests = json.load(open(HERE + 'evidence/tests.json', encoding='utf-8'))
extra = json.load(open(HERE + 'evidence/row-cases.json', encoding='utf-8'))
EVIDENCE = json.load(open(HERE + 'evidence/identity.json', encoding='utf-8'))
SNAP = 'roadmap/assessments/borrow-closeout-001/evidence/cases.json (oracle-build snapshot, shadow-assert, + native runs)'

B = 'roadmap/assessments/borrow-backlog-2026-09-probes/'
P = HERE + 'probes/'
AUDIT = 'tests/borrow-matrix/audit/'

# Explicit decisions: id -> (class, note, owner area, suspected owner function, probe)
D = {}


def d(row_id, cls, note, area='', owner='', probe=''):
    D[row_id] = (cls, note, area, owner, probe)


NX = 'NOT-EXECUTABLE'
# ---- diagnostics (backlog DQ) ----
d('backlog/DQ-01', 'FIXED', 'dg01, w16 and the g7 regression report one SEM202 per write; i20 runs 42.')
d('backlog/DQ-02', NX, 'No retained program: the historical row names shapes only (function-header SEM202 anchor); the located-witness work of BORROW-WITNESS-001 owns positions.')
d('backlog/DQ-03', 'FIXED', "d06 now reads \"'a' is read here while 'm', which borrows from it, is still live\" (one SEM202).")
d('backlog/DQ-04', NX, 'No retained program (structured-child wording, text only).')
d('backlog/DQ-05', 'FIXED', "vt06 SEM351 now names the escaping local: \"... outlives 'local'\".")
d('backlog/DQ-06', NX, 'Historical row records the fix (S2 D-5); no retained program.')
for k in ('DQ-07', 'DQ-08', 'DQ-09', 'DQ-10', 'DQ-15', 'DQ-17', 'DQ-18', 'DQ-19', 'DQ-20'):
    d('backlog/' + k, NX, 'No retained program for this historical diagnostic-wording row; nothing to run.')
d('backlog/DQ-11', 'FIXED', 'ra04 and its corpus pin: SEM015 at the closure plus SEM357 at each call, never HIR079.')
d('backlog/DQ-13', 'STILL-DIAGNOSTIC', 'd12 `Two(Pass(take Ex(change a)), View(a))` reports SEM351 "escapes ... outlives what it borrows from" at the return instead of the argument conflict SEM125/SEM202 (row said it had become one SEM125).',
  'DIAG', 'BorrowForwarding.rejectEscapingStores / BorrowArguments (argument conflict ordering)', B + 'd12-nested-take-change-then-view.buk')
d('backlog/DQ-16', 'FIXED', 'Both pinned shapes report SEM202 with access-specific wording (corpus match).')
# ---- false rejections (backlog FR) ----
for k, n in (('FR-01', 'f20 runs 42.'), ('FR-02', 'f02 runs 42.'), ('FR-07', 'f08 runs 42.'), ('FR-08', 'f09 and g11 fr08 run 42.'),
             ('FR-09', 'f12 runs 42.'), ('FR-10', 'f13 runs 42.'), ('FR-11', 'f18 and the g6b family run (42/43); the element take stays SEM124, the backing take SEM202.'),
             ('FR-12', 'f19a runs 42; the retired grouped take is SEM117.'), ('FR-14', 'ri02 runs 42; the loop twins stay SEM202.'),
             ('FR-15', 'ra01 runs 42; the write-while-held twin is SEM202.'), ('FR-16', 'ra03 runs 42; the twin is SEM202.'),
             ('FR-17', 'vw01..vw05 (Slot.Set, span index writes through Look/let tokens, Span index read, Slot.Get) all run 42.'),
             ('FR-18', 'f11 runs 42.'), ('FR-19', 'f05 runs 42.'), ('FR-20', 'f07 runs 42.'), ('FR-22', 'vt05 runs 42.'),
             ('FR-25', 'i13 and the fr25 run cases run 42.'), ('FR-27', 'The g3b4 fr27 family runs (two-move, replace, loop) and the MustDrop twins stay SEM118/SEM170/SEM117.')):
    d('backlog/' + k, 'FIXED', n)
d('backlog/FR-13', 'FIXED', 'The successor g6b vt04 family runs 42 (field AsMutableSpan on a Change param, MutView field span) with its twins SEM202/SEM105; the original vt04 probe no longer compiles for unrelated spelling reasons (SEM205/SEM031).')
d('backlog/FR-03', 'STILL-FALSE-REJECTION', 'f03 `func Fl(take s: MutableSpan[u8]): i32 fails MutableSpan[u8] { fail s; }` is SEM351; StringMap Add failure payload and the g2b3 fr03 cases stay known-failure SEM351.',
  'RESIDUALS', 'failure relation atom (BorrowExports.verifyBoundaryExports failure-payload arm)', B + 'f03-failure-payload-take.buk')
d('backlog/FR-04', 'STILL-FALSE-REJECTION', 'carried-loan-look-list-element-stored: an element read through a Look list stored into a Change list is SEM351 (fail-closed; retention of a Look input is missing).',
  'B', 'BorrowExports retention of Look inputs (BorrowForwarding.incomingDependencies)', 'tests/corpus/fail/memory-safety/carried-loan-look-list-element-stored.buk')
d('backlog/FR-05', 'STILL-FALSE-REJECTION', 'carried-loan-closure-environment-retains: a closure storing its Take input into a Change-captured list is SEM359 (callable types state no retention).',
  'B', 'capture-aware recovery at callable calls (CallableContract / BorrowCalls)', 'tests/corpus/fail/memory-safety/carried-loan-closure-environment-retains.buk')
d('backlog/FR-06', 'STILL-FALSE-REJECTION', 'take-transfer-callable-environment: a consumed func take environment as transfer source is SEM357.',
  'B', 'capture-aware recovery (BA2 closure lane, BorrowCalls)', 'tests/corpus/fail/memory-safety/take-transfer-callable-environment.buk')
d('backlog/FR-21', 'FIXED', 'Successor structured-child cases (g1b n-parent-local Look/Change) run 42; the f14 probe itself is now SEM019 because the must_drop callable type changed its spelling (CALLABLE-ENV-DROP-001), not a borrow rejection.')
d('backlog/FR-23', NX, 'Cross-reference row (see IE-17); no program of its own.')
d('backlog/FR-24', NX, 'Not rerun historically; no retained program (EL1 container payload readings).')
d('backlog/FR-26', NX, 'No retained R5b program; Box[MustDrop] discharge is covered by the box-take rows (#303-306) which run.')
d('backlog/FR-28', NX, 'R8 probe scope-look-mutable-span.buk was not retained.')
d('backlog/FR-29', NX, 'Design item (VIEW-WRITE-001 relaxation for directly held tokens); no program.')
# ---- internal errors (backlog IE) ----
for k in ('IE-01', 'IE-02a', 'IE-02b', 'IE-03', 'IE-04', 'IE-05', 'IE-06', 'IE-08', 'IE-09', 'IE-10', 'IE-11', 'IE-12', 'IE-14', 'IE-15', 'IE-16',
          'IE-17', 'IE-18', 'IE-19', 'IE-20', 'IE-21', 'IE-22', 'IE-23', 'IE-25', 'IE-26', 'IE-27', 'IE-28', 'IE-31', 'IE-35', 'IE-36', 'IE-37', 'IE-38', 'IE-39'):
    d('backlog/' + k, 'FIXED', 'Every retained probe and successor case is accepted with its exit or rejected with a located user diagnostic; no internal error (cases below).')
d('backlog/IE-13', 'FIXED', 'md01 runs 42; md02 (a field read of a MustDrop temporary) is the located SEM166 the contract requires, never MIR046.')
d('backlog/IE-24', 'FIXED', 'No MIR046: i19 is now the located SEM416 (the try marker spelling), and the owned List[func] take is covered by run/memory-safety g3b1 cases.')
d('backlog/IE-29', NX, 'Two-package probe in an unretained scratch directory (borrow-m8-scratch).')
d('backlog/IE-30', NX, 'Historical row: no program was ever found.')
d('backlog/IE-32', NX, 'S3/R5 review probes e03, e06, p11b were not retained.')
d('backlog/IE-07', 'FIXED', 'The S3 corpus case generic-let-copy-copy-type runs.')
d('backlog/IE-40', 'STILL-FALSE-REJECTION', 'MIR062/MIR019 are gone, but the g1c ie40 cases stay known-failure SEM351: a Scope[Span[u8]] body that fails with `fail a.AsSpan()` and its read-after twin are rejected (failure relation atom).',
  'RESIDUALS', 'failure relation atom (BorrowExports failure payload)', 'tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk')
# ---- out of scope ----
d('backlog/OOS-01', 'FIXED', 'matrix t1/closure-in-both-packages runs 42 (CALLABLE-THUNK-LINK-001).')
d('backlog/OOS-02', 'FIXED', 'The access clause after a result type parses; the g6b oos02 cases run 42 and their understated twins are SEM201.')
d('backlog/OOS-03', 'STALE', 'i18 no longer reaches codegen: it is the located SEM416 (try marker spelling, TRY-MARKER-001); the probe premise (a build) changed.', '', '', B + 'i18-llvm-ownedarray-stringview-nostd.buk')
d('backlog/OOS-04', NX, 'Aggregate count row (12 of 58 audit programs); the individual audit rows #249-302 are classified.')
for k in ('OOS-05', 'OOS-06', 'OOS-07', 'OOS-08', 'OOS-09', 'OOS-10'):
    d('backlog/' + k, NX, 'Tooling or process note; no compiler program to run.')
# ---- precision proposals (PP) ----
for k in ('PP-01', 'PP-02', 'PP-03', 'PP-04', 'PP-05', 'PP-06', 'PP-07', 'PP-08', 'PP-09', 'PP-10', 'PP-11', 'PP-12', 'PP-13', 'PP-14', 'PP-16', 'PP-17', 'PP-18'):
    d('backlog/' + k, NX, 'Precision proposal or language question recorded as text; no retained program.')
d('backlog/PP-15', 'FIXED', 'The pattern move out of an immutable let holder is checked (g9 rr02a twice-bound case SEM202 as specified).')
# ---- soundness (WC) ----
for k, n in (('WC-01', 'moved-token let/closure/getmut/into-struct live-view cases are SEM202.'),
             ('WC-02', 'The shared-downgrade-look-* family is rejected (SEM202) as specified.'),
             ('WC-04', 'i15 is SEM166; Box[MustDrop] discard/let are SEM167/SEM166; a plain payload runs 42.'),
             ('WC-05', 'er02 runs 42 (no storage_leaked).'), ('WC-06', 'The let-alias token-twice cases are rejected.'),
             ('WC-07', 's1a-p19 is SEM356.'), ('WC-08', 'The g1b body-local capture family is SEM351; the parent-local twins run 42.'),
             ('WC-09', 'The g3 wc09 generic Box/Shared MustDrop family is the located SEM095.'),
             ('WC-10', 'fx04 and the g1a closure-literal family are SEM202; the dead-before-call twin runs.'),
             ('WC-11', 'The g1a fx06/fx07 successors are SEM202; the after-scope twins run.'),
             ('WC-12', 'fx08 runs 42 (the field move is a move, no double reclaim).'), ('WC-13', 'fx09 and the g4b y-family are SEM202; the after-last-use twins run.'),
             ('WC-14', 'The runtime Scope change capture with a live view is SEM202; the dead-view twin runs 42.'),
             ('WC-15', 'The g2a wc15 field-permutation family is SEM202 (SEM207 for the exclusive form).'),
             ('WC-16', 'rr01h laundering through a var holder is SEM202; the change-holder twin runs 7.'),
             ('WC-17', 'Two structured-child handles run 42.'), ('WC-18', 'The generic consume and use-list cases run 42.'),
             ('WC-19', 's5 box-create-take-live-span is SEM202.'),
             ('WC-03', 'Successor g1c/g1b structured child captures are rejected or run as specified; the w05 probe itself now stops at SEM019 (must_drop callable spelling).')):
    d('backlog/' + k, 'FIXED', n)
# ---- claims ----
for k in ('claim/C04/T1a', 'claim/C04/T1b', 'claim/C04/T1c', 'claim/C05/T2', 'claim/C05/T2b', 'claim/C05/T2c'):
    d(k, 'FIXED', 'The raw-contract test passes on this tree (BorrowRelationTests C04/C05 rows).')
for k in ('claim/C05/pipeline-divergent-kill', 'claim/C05/pipeline-kill-at-write'):
    d(k, 'FIXED', 'BorrowBaselineProductionTests passes: the program (a write through the current token after a carrier replacement) is sound and accepted; the solve reports a live carrier write-through, no C05 violation.')
d('claim/C20/place-cleanup-summary', 'FIXED', 'BorrowBaselineProductionTests passes for the static-field, whole-local and deferred-thunk experiments.')
for k in ('claim/C33/c1', 'claim/C33/c3', 'claim/C33/read-through-control'):
    d(k, 'FIXED', 'RuntimeOracleTests (BP-R32 theory) on this tree: the scratch escape is SEM351 in both instrumentation modes. The fixture needs the oracle harness module (the matrix route stops at SEM211).')
# ---- fallible join ----
d('fallible-join/a/p-let', 'FIXED', 'Rejected SEM149 + SEM174 (the let is refused before the join; the Join(a) rule covers the shape).')
d('fallible-join/d/r6', 'FIXED', 'r6 runs 42 (no internal error).')
# ---- internal stubs ----
d('internal/CLOSURE-RAW-VIEW-EVIDENCE-001', 'FIXED', 'GeneratedNameTests passes: SEM397, not HIR083.')
d('internal/DIAG-003/item13', 'FIXED', 'bp-r44-m1-splitatmut-mir061 is the located SEM202 (no MIR061). Note: the pinned ProjectionExecutionTests method fails on this tree on wording only ("\'state.Config\' is changed here" vs "\'state\' ..."), an integration test drift reported separately.')
d('internal/FORWARDED-LENDING-DEFAULT-ICE-001', 'FIXED', 'q1 runs 42, q1d runs 39 (no ICE); the live-after-write twin is SEM202.')
d('internal/SPAN-INDEX-VIEW-COPY-001', 'FIXED', 'span-index-shared-field runs 42 (no internal error).')
d('internal/RAW-RECONSTRUCTION-DIAG-001', 'FIXED', 'rr01 and the g5b family: the missing extent/alignment/provenance/backing proofs are the located SEM397; proven forms run 42.')
d('internal/GENERIC-PANIC-EDGE-001', 'FIXED', 'gp01/gp02 are the signature-level SEM095 (never MIR055).')
d('internal/TEMPLATE-SUSPENSION-FACTS-001', NX, 'Template-stage tripwire stub: no source program reaches it (null historical diagnostic); nothing to execute.')
d('internal/VERIFIER-CONFORMANCE-EMPTY-SLOT-001', NX, 'Verifier tripwire stub without an executable pin; nothing to execute.')
# ---- live matrix marks ----
d('live-matrix-mark/tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk', 'STILL-FALSE-REJECTION', 'Still SEM351 (known-failure mark holds).',
  'PLACES', 'BorrowForwarding.rejectEscapingStores (overwritten holder in a block)', 'tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk')
d('qualification-residual/tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk', 'STILL-FALSE-REJECTION', 'Still SEM351 (known-failure mark holds).',
  'PLACES', 'BorrowForwarding.rejectEscapingStores (overwritten holder in a block)', 'tests/borrow-matrix/g10b2/g10b2-overwritten-in-block-valid.buk')
for k in ('live-matrix-mark/tests/borrow-matrix/g1c/ie40-scope-fail-span-escape.buk', 'qualification-residual/tests/borrow-matrix/g1c/ie40-scope-fail-span-escape.buk'):
    d(k, 'STILL-DIAGNOSTIC', 'The escape of a span through a Scope failure payload is SEM351 instead of the specified SEM202 (known-failure mark).',
      'RESIDUALS', 'failure relation atom (failure payload escape vs conflict)', 'tests/borrow-matrix/g1c/ie40-scope-fail-span-escape.buk')
for k in ('live-matrix-mark/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk', 'qualification-residual/tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk'):
    d(k, 'STILL-FALSE-REJECTION', 'A valid read after a Scope body fails with a span payload is SEM351 (known-failure mark).',
      'RESIDUALS', 'failure relation atom', 'tests/borrow-matrix/g1c/ie40-scope-fail-span-read-after.buk')
for k in ('live-matrix-mark/tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk', 'qualification-residual/tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk',
          'qualification-historical/roadmap/assessments/borrow-re-review-2026-09-astra-probes/c04-p51-stringmap-failure-payload.buk'):
    d(k, 'STILL-FALSE-REJECTION', 'StringMap[Span[u8]].Add with a borrowed failure payload is SEM351 (known-failure mark).',
      'RESIDUALS', 'failure relation atom (BorrowExports failure payload)', 'tests/borrow-matrix/g2b3/fr03-c04-p51-stringmap-failure-payload.buk')
for k in ('live-matrix-mark/tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk', 'qualification-residual/tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk',
          'qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/f03-failure-payload-take.buk'):
    d(k, 'STILL-FALSE-REJECTION', 'A failure payload transferring a Take span (`fail s`) is SEM351 (known-failure mark).',
      'RESIDUALS', 'failure relation atom (BorrowExports failure payload)', 'tests/borrow-matrix/g2b3/fr03-failure-payload-take.buk')
# ---- BA11 (MIR027 on this tree) ----
for k in ('precision/BA11-unnamed-neighbor/g10r-from-take-ownedarray-of-span', 'precision/BA11-unnamed-neighbor/g10r-generic-from-take-t-span-write',
          'precision/tests/corpus/fail/from-union-borrowed-case.buk'):
    d(k, 'STILL-INTERNAL', 'Regression on 9d4f8c57f: internal MIR027 "invalid interface or conformance identity (SemanticGeneric) ... relations=BackedBy(result.Held, param0) expectedRelations=[]" in Production and shadow-assert (CLI and matrix engine); the BA11 T4.1 instantiated slot reading is not applied by the conformance identity check. BorrowRelationNativeTests "source-free consumers read BA11 transfers of slots over Self" fails the same way.',
      'B', 'MirContracts conformance identity (MIR027) vs BorrowClassifier.instantiatedSlotReading', 'tests/corpus/run/from-union-borrowed-case.buk')
# ---- precision pins still rejecting ----
d('precision/tests/corpus/fail/borrow-precision/call-result-span-of-indexed-element-field.buk', 'STILL-FALSE-REJECTION', '`Items(arr[i].L)` returning a span of an indexed element field is still SEM351 (BP-R110: REPAIR in Look-argument lowering).',
  'PLACES', 'MirLowering Look-argument copy of an indexed element field', 'tests/corpus/fail/borrow-precision/call-result-span-of-indexed-element-field.buk')
for k in ('precision/tests/corpus/fail/relation-completion/parametric-method-part-coarse.buk', 'precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-fresh-part-coarse.buk',
          'precision/tests/corpus/fail/relation-completion/parametric-tuple-swap-part-coarse.buk'):
    d(k, 'STILL-FALSE-REJECTION', 'Still SEM202: a template forwarding to a coarse callable parameter (symbolic-template inference with type parameters, BP-R110 NEW-scale).',
      'PLACES', 'MirRelationInference template application contract (P3c narrowing vs P7)', k.split('/', 1)[1])
# ---- qualification-historical stale probes ----
for k in ('qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/fx06-scope-child-body-view-body-write.buk',
          'qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/w05-thread-scope-take-capture-callable.buk',
          'qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr12-look-closure-taken-into-child.buk'):
    d(k, 'STALE', 'The probe and its reconciled copy stop at SEM019 (`scoped must_drop func` is now the type of a Take-capturing closure, CALLABLE-ENV-DROP-001); the borrow premise is covered by the g1a/g1b successor cases, which behave as specified.')
d('qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/i18-llvm-ownedarray-stringview-nostd.buk', 'STALE',
  'The probe stops at the located SEM416 (try marker, TRY-MARKER-001); the CMP001 premise needs a rewritten probe.')
d('qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr15b-generic-iterator-pull.buk', 'FIXED',
  'The matrix successor g2b2/rr15b-generic-iterator-pull runs 42; the retained probe stops at SEM416 (try marker spelling).')
d('qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/vt04-owned-array-field-asmutablespan.buk', 'FIXED',
  'The g6b vt04 successor runs 42; the retained probe stops at SEM205/SEM031 spelling errors.')
d('qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/md02-mustdrop-temp-field.buk', 'FIXED',
  'md02 is the located SEM166 the contract requires (a field read of a MustDrop temporary); the reconciled copy matches.')
d('qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/fx03-generic-box-mustdrop.buk', 'FIXED',
  'fx03 is the located SEM095 (reconciled copy matches); the obligation is never silently lost.')
d('qualification-historical/roadmap/assessments/borrow-backlog-2026-09-probes/ra02b-generic-shared-on-writable.buk', 'FIXED', 'ra02b is SEM019 at the generic forward, never MIR006 (reconciled copy matches).')
d('qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr11-scratch-escape-take-capture.buk', 'FIXED', 'rr11 is SEM351 (the reconciled verdict); the scratch escape stays rejected.')
d('qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr30b-take-then-look-sem117.buk', 'FIXED', 'rr30b is SEM117 (the reconciled verdict).')
d('qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr23-token-var-reassigned-old-reborrow.buk', 'STILL-FALSE-REJECTION',
  'rr23 (a token var reassigned while an old reborrow of the previous referent is used) is still SEM202 twice (BA16).',
  'RESIDUALS', 'BorrowRecovery per-definition reborrow of a reassigned token var (BA16/rr23)', 'roadmap/assessments/borrow-re-review-2026-09-probes/rr23-token-var-reassigned-old-reborrow.buk')
d('qualification-historical/roadmap/assessments/borrow-re-review-2026-09-probes/rr29-template-look-before-change.buk', 'STILL-FALSE-REJECTION',
  'rr29 (a template Look before a Change of the same place) is still SEM125 (PP-16 per-instance checking).',
  'JOINS', 'template access reading of an unbounded T (BorrowArguments over capsule instances)', 'roadmap/assessments/borrow-re-review-2026-09-probes/rr29-template-look-before-change.buk')
# ---- qualification residual audit probes ----
AUDIT_STALE = {
    'b1/a05-fixed-array-of-views.buk': 'b2/a05b', 'b1/a08-closure-capture.buk': 'b2/a08b', 'b1/a09-closure-captures-array.buk': 'b2/a09b',
    'b2/a21-for-over-span-write.buk': 'b3/a21b', 'b2/a23-interface-view.buk': 'b3/a23b', 'b2/s02-getdisjointmut-source-write.buk': 'b4/s02c',
    'b2/s03-mutablespan-iter-next-source-write.buk': 'b4/s03c', 'b2/s04-getmutchecked-source-write.buk': 'b4/s04c', 'b2/s06-split-list-add.buk': '',
    'b3/g02-two-borrows-one-call-via-identity.buk': 'b4/g02b', 'b3/l01-list-view-then-add.buk': 'b4/l01b', 'b3/l02-list-view-then-change-param-add.buk': 'b4/l02b',
    'b3/l03-list-view-then-generic-change-param-add.buk': 'b4/l03b', 'b3/l04-list-view-closure-change-capture-add.buk': 'b4/l04b',
    'b3/l05-list-view-interface-change-add.buk': 'b4/l05b', 'b3/l06-list-view-callable-param-grow.buk': 'b4/l06b',
    'b3/s02b-getdisjointmut-source-write.buk': '', 'b3/s06b-split-list-add.buk': '', 'b4/g09-closure-literal-arg-change-capture-and-view.buk': '',
    'b4/l08-list-view-other-field-grow-accepted.buk': '', 'b4/s02c-getdisjointmut-source-write.buk': '', 'b4/s09-split-shared-iter-source-write.buk': '',
    'b5/aw01-exclusive-across-await-other-task.buk': 'b6/aw01b', 'b5/gc01-copy-out-of-look-generic.buk': '', 'b5/wt04-token-downgrade-closure-capture.buk': '',
    'b6/aw04-await-for-return-relation.buk': '', 'b6/cv04-callable-in-field-change.buk': '', 'b6/dg01-mutview-array-in-look-container-getmut.buk': '',
    'b6/dg02-mutview-array-in-look-container-asmutablespan.buk': '', 'b6/it01-return-span-iterator.buk': '', 'b6/mr01-counter-then-slice-change-param.buk': 'b7/mr01b',
    'b6/ms01-two-overlapping-mutable-slices.buk': 'b7/ms01b', 'b6/ms02-mutable-slice-then-source-read.buk': 'b7/ms02b', 'b6/sp04-var-alias-of-getdisjointmut.buk': '',
    'b6/th01-thunk-in-struct-then-list-add.buk': '', 'b6/th02-thunk-in-option-then-write.buk': '', 'b7/dg02b-mutview-array-in-look-container-asmutablespan.buk': '',
    'b7/dg04-mutview-array-in-look-param-direct.buk': '', 'b7/gr03-generic-callable-result-change-capture.buk': '', 'b8/as05-nested-pass-generic.buk': '',
    'sf1/token-look-lends-exclusive': '', 'sf2/look-transfer-with': '',
}
for name, corrected in AUDIT_STALE.items():
    note = 'Probe error by construction (its header says so); it still stops at a located user diagnostic, no internal error.'
    if corrected:
        note += ' The corrected probe ' + corrected + ' is executed (batch 2).'
    d('qualification-residual/' + AUDIT + name, 'STALE', note)
for name, note in (('b1/a12-match-arm-write.buk', 'Now compiles past the old syntax error and is the audit-expected SEM202.'),
                   ('b2/a22-generic-body-conflict.buk', 'Now the audit-expected SEM202 (was the probe error SEM019).'),
                   ('b3/p01-match-arm-binding-escapes.buk', 'Now the audit-expected SEM202.'),
                   ('b3/s03b-mutablespan-iter-next-source-write.buk', 'The binder limit SEM124 is gone: the audit-expected SEM202.'),
                   ('b3/s04b-getmutchecked-source-write.buk', 'The binder limit SEM124 is gone: the audit-expected SEM202.'),
                   ('b6/dg03-mutablespan-in-look-container-field-write.buk', 'The binder limit SEM124 is gone: one located SEM202 (shared downgrade).'),
                   ('b5/ct03-failure-payload-borrows-arg.buk', 'Now the audit-expected rejection (SEM351).'),
                   ('b5/gc02-copy-bounded-view-read.buk', 'Now the audit-expected acceptance, 42.'),
                   ('b5/gc05-copy-bounded-view-struct-field.buk', 'Now the audit-expected acceptance, 42.'),
                   ('b6/pp03-parenthesized-change-change.buk', 'Now the audit-expected SEM125.'),
                   ('sf1/shared-identity-disjoint-accepted', 'Now a located SEM202, which the audit expectation (either) admits.')):
    d('qualification-residual/' + AUDIT + name, 'FIXED', note)
d('qualification-residual/' + AUDIT + 'b7/dg01b-mutview-array-in-look-container-getmut.buk', 'STILL-INTERNAL',
  'Infrastructure failure: bukc exit 2, ConsumerVerification "HIR055 invalid Span checked access" (the probe expects located SEM105/SEM124).',
  'OTHER', 'HIR ConsumerVerification of a checked access through a MutView[[P; 2]] reached from a Look container (HIR055)', AUDIT + 'b7/dg01b-mutview-array-in-look-container-getmut.buk')
d('qualification-residual/roadmap/assessments/borrow-backlog-2026-09-probes/gp01-pass-mustdrop-panic.buk', 'FIXED', 'SEM095 at the call, never MIR055.')
d('qualification-residual/roadmap/assessments/borrow-backlog-2026-09-probes/gp02-drop-unbounded-mustdrop.buk', 'FIXED', 'SEM095 at the call, never MIR055.')
d('qualification-residual/roadmap/assessments/borrow-backlog-2026-09-probes/ra06-overlapping-sources.buk', 'FIXED', 'ra06 runs 42; the folded-part write is SEM202.')
d('qualification-residual/tests/borrow-matrix/relation-completion/fixed-box-consuming-read.buk', 'FIXED', 'Accepted, 42 (the SEM150 admission limit is gone).')
d('qualification-residual/tests/borrow-matrix/relation-completion/fixed-box-look-helper.buk', 'FIXED', 'Accepted, 42 (the SEM149 admission limit is gone).')
# ---- members ----
d('member-observation/SOLVER/C20-named-local-callable-MIR051', 'STILL-INTERNAL',
  'BorrowBaselineProductionTests still asserts and observes the CodegenReady invariant "MIR051 unresolved Selectable execution" for c20-take-callable-field (an admitted program).',
  'A', 'MIR Selectable execution of a Take callable field (MirAsync/Execution selection, TV-14 Selectable closures)', 'tests/fixtures/borrow-baseline/c20-take-callable-field.buk')
for k in ('member-observation/SOLVER/raw/C06-coincident', 'member-observation/SOLVER/raw/C06-after', 'member-observation/SOLVER/raw/C07-reserved',
          'member-observation/SOLVER/raw/C07-killed', 'member-observation/SOLVER/raw/C09-product', 'member-observation/SOLVER/raw/C09-ceiling',
          'member-observation/SOLVER/raw/dense-every-live-field'):
    d(k, 'FIXED', 'The raw solver test passes on this tree (BorrowRelationTests / DenseParityTests seeded fields).')
for i in range(1, 8):
    d('member-observation/CONTRACT/contracts-evidence/callable/EL1-0%d' % i, 'FIXED', 'Category=CallableIdentity passes on this tree.')
d('member-observation/CONTRACT/diagnostic/sem356-multi-member', 'FIXED', 'The multi-member package is SEM356 at the member in its own file (8:5), as pinned.')
d('precision/REPLACE-native-mutateOld-false', 'FIXED', 'BorrowRelationNativeTests concrete view exchange (mutateOld=false) passes; the exchange corpus case runs 42.')
# ---- integration observations ----
d('integration-observation/BP-R22/owned-method-result-return-SEM351', 'STILL-FALSE-REJECTION', 'v11 (an owned method result returned) is still SEM351.',
  'B', 'BorrowExports caller-side backing loan of a non-transfer BackedBy source (loans the source place, not its allocation backing)', 'roadmap/assessments/borrow-baseline-integration-001/probes/bp-r22-owned-method-result-return.buk')
d('integration-observation/BP-R22/plus-chain-view-recursion-SEM351', 'STILL-FALSE-REJECTION', 'The one-module plus-chain view recursion is still SEM351 (the split variant runs 42).',
  'B', 'MirRelationInference recursive relation over a view chain (SCC fixpoint)', 'roadmap/assessments/borrow-baseline-integration-001/probes/bp-r22-plus-chain-view-recursion.buk')
d('integration-observation/BP-R28/move-replace-slot-MIR032', 'FIXED', 'The reduced probe is the located SEM351 (CRS1 residual), no MIR032; the four Replace pins match.')
d('integration-observation/BP-R61/mutable-alias-retention', 'STILL-SOUNDNESS',
  'Accepted (oracle build exit 42, no violation) where SEM174 is required: Save publishes Committed(Keep) while Keep stores the Take owner through a MutView into caller-local storage, a false failure fact (contract-unsound; no runtime corruption observed).',
  'OWNERSHIP', 'FALLIBLE-TAKE-RECLAIM-001 / BB1 Join(a) disposition (Committed through a MutView store)', 'roadmap/assessments/borrow-baseline-integration-001/probes/bp-r61-mutview-retention.buk')
# ---- residual NEW rows (still rejecting by design, closeout owners) ----
for k, owner in (('residual/CB1/g10b-collect-shared-claim-change-helper', 'RESIDUALS'), ('residual/CB1/g10b-loop-shared-claim-change-helper', 'RESIDUALS'),
                 ('residual/CB1/g3c-default-collect-claim-change-helper', 'RESIDUALS'), ('residual/CB1/confref-collect-forwarded-item-field-change-helper', 'RESIDUALS'),
                 ('residual/CB1/claim-change-to-change-store', 'RESIDUALS')):
    d(k, 'STILL-FALSE-REJECTION', 'Still SEM351 (a Change input as a retention source for allocation backing, CB1 NEW mechanism).',
      owner, 'BorrowExports allocation-backing retention from a Change input (CB1)', cases_by_id.get(k, {}).get('path', '') or '')
d('residual/token-allocator-or-look-claim-retained', 'STILL-FALSE-REJECTION', 'q4/q5/r4 token-referent retention cases still rejected (callee store fact for token referents, OD2b follow-up).',
  'RESIDUALS', 'BorrowForwarding.incomingDependencies (token referent store fact)', 'tests/corpus/fail/memory-safety/scratch-claim-container-token-allocator-unstored.buk')
d('residual/token-referent-buffer-backing', 'STILL-FALSE-REJECTION', 'r3b still rejected (own-buffer backing fact).',
  'RESIDUALS', 'BorrowIssue backing loan naming the scratch region (own-buffer-only backing fact)', 'tests/corpus/fail/memory-safety/scratch-claim-container-token-buffer-unstored.buk')
d('residual/token-inside-aggregate-callee-store', 'STILL-FALSE-REJECTION', 'The aggregate-token family is still rejected (retention for tokens inside aggregate parameters).',
  'RESIDUALS', 'BorrowForwarding.incomingDependencies (aggregate-held write tokens)', 'tests/corpus/fail/memory-safety/scratch-claim-container-token-aggregate-outer.buk')
d('false-rejection/BB1/fallible-take-sound-false-rejections', 'STILL-FALSE-REJECTION', 'The ten sound shapes are still SEM174 (general disposition tracking, BB1 NEW).',
  'OWNERSHIP', 'FALLIBLE-JOIN-DISPOSITION-001 Join(a) totality (disposition sites)', 'tests/corpus/fail/control/fallible-take-sound-false-rejections.buk')
d('false-rejection/BB1/fallible-take-use-handed-back-owner', 'FIXED', 'The three hand-back shapes run 42 natively and in the oracle build.')
d('precision/v11-call-result-backing-loan', 'STILL-FALSE-REJECTION', 'Same program class as BP-R22 v11 (owned-method-result-return): `return source.One()` with a local source is still SEM351.',
  'B', 'BorrowExports caller-side backing loan of a non-transfer BackedBy source', 'roadmap/assessments/borrow-baseline-integration-001/probes/bp-r22-owned-method-result-return.buk')
d('soundness/era1-n9-list-token-for-take', 'FIXED', 'The n9 program stays rejected; the retained file now stops at SEM206 (Std imports), and the TOTAL-MIR N9-1 corpus pins (see row) carry the SEM202.')
d('internal/list-span-box-token-call-MIR061', 'STILL-DIAGNOSTIC',
  'No MIR061: the reborrow and bound exchange run 42 and the scratch escape is SEM329. But the pinned twin fail/borrow-core/list-span-token-call-result-reserve (expect SEM202 @ 16:5) is now ACCEPTED and runs 42 with a clean oracle build: the call result is the old Box payload moved out by value, so acceptance looks sound and the pin stale (it fails the corpus suite).',
  'B', 'BorrowCalls prior_backed_by application to an owned Box payload (FN2) vs the stale corpus pin', 'tests/corpus/fail/borrow-core/list-span-token-call-result-reserve.buk')
d('diagnostic/sf-default-body-application-unlocated', 'STILL-DIAGNOSTIC', 'tv4-sf-default-stated-violated: the verdict SEM358 is right in both library modes, but it has no source position and names the generated "Lib.Src.Src_Again_default" instead of the call or conformance that instantiates the default body.',
  'DIAG', 'MirSourceDiagnostics origin of an applied imported default body (capsule instance origins)', 'tests/borrow-matrix/total-verify/tv4-sf-default-stated-violated')
d('internal/closure-await-nonsuspends-HIR079', 'FIXED', 'corpus fail/callable-execution/* are the located SEM229 (batch 2).')
d('internal/opaque-call-result-field-return-MIR056', 'FIXED', 'corpus fail/borrow-core/opaque-call-result-field-return is SEM410; the token-field run case runs 42 (batch 2).')
d('internal/view-replace-allocation-backed-holder-MIR062', 'FIXED', 'The tv20 one-token, two-token bound and nested exchanges run 42 (no MIR062); their scratch twins are SEM329.')
d('internal/imported-generic-pattern-lent-view-CMP001', 'STILL-INTERNAL', 'tv19b: CMP001 "pattern projection below a view has no lent view application" (bukc exit 2) in source-path mode, and the engine fails the same way in published-artifact mode.',
  'A', 'MirLowering pattern projection type / ExecutionBodyDependencies.PatternProjections over imported template HIR (HirFacts lent level)', 'roadmap/assessments/borrow-core-001/members/tv19b-imported-generic-change-receiver-unused-binding-CMP001')
d('internal/p17-map-collect-captured-claim-shadow-instantiated', 'STILL-INTERNAL',
  'Production accepts and runs 42; BUK_VERIFY=shadow-assert fails closed at the Instantiated phase (rule BorrowedResultEscape, SEM351): a Production/Instantiated disagreement.',
  'A', 'MIR Instantiated-phase BorrowedResultEscape vs SemanticGeneric admission of the captured claim (MirSummaryScheduler)', 'roadmap/assessments/borrow-core-001/probes/p17-map-collect-captured-claim.buk')
d('verifier-gap/allocator-role-relabel', 'STILL-INTERNAL', 'MirVerifierTests "VerifierGap allocator-role-relabel is accepted at SemanticGeneric" still passes: the forged Role relabel is admitted (verifier gap, no rule).',
  'A', 'MirContracts allocator Role check (no authenticated MIR fact for local function roles)', 'tests/Buk.Tests/MirVerifierTests.fs')
d('internal-error/box-get-noncopy-payload-MIR061', 'STILL-INTERNAL', 'Get() on Box[List[Span[u8]]] is the internal MIR061 "invalid compiler-known view source" instead of a located user diagnostic.',
  'A', 'binder Box.Get admission for a non-Copy payload / MIR view-source check (MIR061)', 'roadmap/assessments/borrow-precision-001/members/probes/box-get-noncopy-payload-MIR061.buk')

d('backlog/DQ-14', 'STILL-DIAGNOSTIC', '`Pick(take buffer, buffer)` still reports SEM117 "binding buffer was retired" instead of the argument conflict SEM125 (CENSUS-TRIAGE probe).',
  'DIAG', 'argument evaluation order vs retirement (BodyBinding take of an argument before the sibling Look read; BorrowArguments)', P + 'dq14-pick-take-and-look.buk')
d('internal/RELATION-ANY-SOURCE-002', 'FIXED', 'ra02b is SEM019 at the generic forward (the reconciled verdict), the closure form SEM359, the holder forwards SEM202; never MIR006 or MIR027.')
d('backlog/DQ-12', 'FIXED', 'A nested defer reports one SEM168 (CENSUS-TRIAGE probe).')
d('backlog/IE-33', 'FIXED', 'Both CENSUS-TRIAGE probes (let of a non-Copy tuple field; a field moved into an aggregate let) run 42; no MIR056.')
d('backlog/IE-34', 'FIXED', 'The CENSUS-TRIAGE probe (field of a field of an element read) runs 42; no HIR027.')
UNKNOWN = sorted(set(D) - {r['id'] for r in census['rows']})
assert not UNKNOWN, UNKNOWN


def good(path):
    o = outcomes.get(path)
    if o is None:
        return None
    if o['outcome'] in ('internal', 'tool-error') or (o.get('failure') and 'ORACLE' in str(o['failure'])):
        return False
    if 'corpus' in o:
        ok = o['corpus'] == 'match'
    else:
        ok = o['class'] in ('ok',)
    native = o.get('native', '')
    if ok and o['outcome'] == 'accepted' and native and native != 'ran:%s' % o['exit'] and not native.startswith('not-run'):
        return False
    return ok


app = [r for r in census['rows'] if r['applicability']['state'] != 'non-census']
result = []
undecided = []
for r in app:
    refs = []
    for x in list(r['caseRefs']) + [t['caseId'] for t in r['unsafeTwinRefs']] + extra.get(r['id'], []):
        p = cases_by_id[x]['path'] if x in cases_by_id else x
        if p.endswith('/main.buk') and os.path.exists(os.path.join(os.path.dirname(p), 'lib.buk')):
            p = os.path.dirname(p)
        if p not in refs:
            refs.append(p)
    executed = [p for p in refs if p in outcomes]
    entry = {'id': r['id'], 'sourceKey': r['sourceKey'], 'censusKind': r['censusKind'], 'cases': executed}
    if r['id'] in D:
        cls, note, area, owner, probe = D[r['id']]
    else:
        # A qualification-era reconciled copy pins the verdict of its day; the original probe's own oracle decides.
        judged = [p for p in executed if '/reconciled/' not in p] or executed
        verdicts = [good(p) for p in judged]
        if executed and all(verdicts):
            cls, note, area, owner, probe = 'FIXED', 'Every executed case behaves as its oracle states.', '', '', ''
        else:
            cls, note, area, owner, probe = 'UNDECIDED', 'needs a decision', '', '', ''
    if cls.startswith('UNDECIDED'):
        undecided.append((r['id'], [(p, outcomes.get(p)) for p in executed]))
    obs = []
    for p in executed:
        o = outcomes[p]
        if o['outcome'] == 'accepted':
            obs.append('%s accepted, oracle-build exit %s%s' % (os.path.basename(p), o['exit'], (', native ' + o['native']) if o.get('native') else ''))
        else:
            obs.append('%s %s %s' % (os.path.basename(p), o['outcome'], ','.join(i for i in o['ids'][:3] if i)))
    entry.update({'class': cls, 'note': note, 'area': area, 'owner': owner, 'probe': probe,
                  'observed': note + (' Executed: ' + '; '.join(obs[:8]) + ('; ...' if len(obs) > 8 else '') + '.' if obs else ''),
                  'evidence': SNAP if executed else 'evidence/tests.json (test-method TRX)'})
    result.append(entry)

json.dump({'evidence': EVIDENCE, 'rows': result}, open(HERE + 'triage.json', 'w', encoding='utf-8', newline='\n'), indent=1, ensure_ascii=False)
from collections import Counter
counts = Counter(e['class'] for e in result)
ORDER = ['STILL-SOUNDNESS', 'STILL-INTERNAL', 'STILL-FALSE-REJECTION', 'STILL-DIAGNOSTIC']
md = ['# Census triage on the final integration tree (BORROW-CLOSEOUT-001, BP-R168)', '',
      'Executed on commit `%s` (tree `%s`), compiler image SHA-256 `%s`. Every census case path was built in an '
      'oracle build (`BUK_RUNTIME_ORACLE=poison-quarantine-v1`, matrix engine, `BUK_VERIFY=shadow-assert`), and every '
      'accepted file case was also built and run natively without the oracle (all native exits equal the oracle-build '
      'exits). Test-method rows ran in one filtered selection under shadow-assert. Generated by `classify.py`; '
      'evidence in `evidence/` (README there).' % (EVIDENCE['commit'], EVIDENCE['tree'], EVIDENCE['compilerSha256']), '',
      'Counts: ' + ', '.join('%s %d' % (k, counts[k]) for k in ORDER + ['FIXED', 'STALE', 'NOT-EXECUTABLE'] if counts[k]) + ' (of %d applicable rows).' % len(result), '',
      'FIXED rows are closed by `census-close.py` (REPAIR/NEW with the one gap `current-execution-in-ledger`, the member convention).', '']
for cls in ORDER:
    rows = [e for e in result if e['class'] == cls]
    if not rows:
        continue
    md += ['## ' + cls, '']
    for area in sorted({e['area'] for e in rows}):
        md += ['### Owner area ' + (area or 'OTHER'), '']
        for e in [x for x in rows if x['area'] == area]:
            md += ['- **%s** (sourceKey `%s`)' % (e['id'], e['sourceKey']),
                   '  - probe: `%s`' % (e['probe'] or (e['cases'][0] if e['cases'] else '-')),
                   '  - observed: %s' % e['note'],
                   '  - suspected owner: %s' % (e['owner'] or '-')]
        md.append('')
for cls in ('STALE', 'NOT-EXECUTABLE'):
    md += ['## ' + cls, '']
    md += ['- %s: %s' % (e['id'], e['note']) for e in result if e['class'] == cls]
    md.append('')
md += ['## Findings outside the census rows (same runs)', '',
       '- `tests/corpus/fail/borrow-core/list-span-token-call-result-reserve.buk` (expects SEM202 @ 16:5) is accepted and runs 42 with a clean oracle build '
       '(CLI, matrix engine and corpus route); the corpus suite fails on it. The result is the old Box payload moved out by value, so the acceptance looks sound '
       'and the pin stale. Area B (row internal/list-span-box-token-call-MIR061).',
       '- Matrix `tests/borrow-matrix/total-verify/tv11-sf-iterator-generic-step` (header accept 42) is rejected with SEM358 at app main.buk:65 '
       "(\"this return in 'Lib.StepG' borrows from a source outside the function's stated result relation\"): a false rejection with no census row. Area B.",
       '- Test-method selection under shadow-assert: ProjectionExecutionTests "real bound package projects and compiles source-free through stable contracts" '
       "expects \"'state' is changed here\" but gets \"'state.Config' is changed here\" (place-naming drift, DIAG); DenseParityTests \"pinned borrow cases decide and "
       'charge as at the parent commit" has a golden drift on fail/borrow-aliases/alias-write-live-closure.buk; BorrowRelationNativeTests "source-free consumers read '
       'BA11 transfers of slots over Self" fails with the BA11 MIR027 (BP-R171).', '']
md += ['## FIXED', '', 'Closed rows (%d); each row\'s mechanism reason in the census names the executed cases.' % counts['FIXED'], '']
md += ['- %s' % e['id'] for e in result if e['class'] == 'FIXED']
open(HERE + 'triage.md', 'w', encoding='utf-8', newline='\n').write('\n'.join(md) + '\n')
print(counts)
for row_id, executed in undecided:
    print('UNDECIDED', row_id)
    for p, o in executed:
        print('    ', p, o and (o['outcome'], o['exit'], o['ids'][:3], o['class'], o.get('corpus'), o.get('native')))
sys.exit(1 if undecided else 0)
