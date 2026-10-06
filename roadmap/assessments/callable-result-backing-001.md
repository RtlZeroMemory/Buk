# Callable result backing closeout — 6 October 2026

Implementation candidate for CALLABLE-RESULT-BACKING-001, based on PR60
`6ba26cab0375b5c89dbcab6e848f99468fb3bb63`. Publication is pending. This
assessment supplements the [slice](../slices/CALLABLE-RESULT-BACKING-001.md);
qualification's dated reports, original failed runs and oracles are preserved.

## Owning repair and supported scope

`BorrowCalls.boundaryPlaces` recovers every finite lending origin of a computed
argument through the canonical relation reading. Borrowed closure captures
resolve to their caller places; no temporary environment slot becomes backing.
`BorrowIssue` issues all sources, `BorrowArguments` retains their authority and
`BorrowExports` follows the same borrowed captures for a helper return. Physical
access/event targets keep the single-place accessor. Empty captures are known
empty; unavailable backing and owned/Copy environment storage fail closed.

The finite controls cover direct/nested/named calls, local/view-aggregate
carriers, a helper return, two result sources, Look and Change captures,
mutation after last use and live mutation rejection. They read actual values
11 and 31 before mutating to 42. A genuine source-deleted generic producer/consumer
executes 42, rejects a live backing mutation with SEM202 and checks a scalar
result whose result contract is known empty. Fresh and retained edited inputs
agree, including changing the helper's capture to the mutated source.

The Take-capture native control transfers a span and a must-drop resource into
a one-shot callback, reads the actual span byte there and observes exactly one
cleanup before subsequent mutation. Main observes the count again after the
helper containing the original `use` scope has returned, covering its fallback
cleanup boundary. The scalar result is independent. This
does not add a borrowed result contract for a destroyed Take environment;
BA2 and `language/callables.md` keep that boundary unavailable. Exploratory
Take-environment borrow-return failures remain in ignored test evidence,
including missing-summary forwarding at `BorrowArguments` (CORE-CALLABLE-RELATION-001),
and are not claimed as newly supported shapes.

## Exact original regression identities

Matrix input identities include the runner's wrapper and are identical between
the preserved base and candidate snapshots under
`.buk/product-workers/callable-result-backing-001/`.

| Original input | Input SHA-256 | PR60 | Candidate execution |
| --- | --- | --- | --- |
| rr45-generic-callable-result-nested-argument.buk | `f67cf5bd8622c3aafe0962fc699269835e6364adbd1ac6328c23cee6ccfbc2e6` | SEM354 | executes 42 |
| m-gcall-idfn-write-if-before-same.buk | `9ee38e7defff529109a1f43770017b6df617b6a71c3f0b1c80f75f3d0f81ce89` | SEM354 | executes 42 |
| m-gcall-idfn-change-while-after-generic.buk | `4784f34c8a53ef6d240d7c8727889fac1c0658356c895fda3fb464781801e909` | SEM354 | located SEM202 |

These unchanged bodies are permanent matrix cases in
`tests/borrow-matrix/callable-result-backing/`. The original RR45 roadmap probe
and qualification's raw pair files are untouched. Baseline originals are in
`base-originals/snapshot.json`; candidate originals in
`candidate-originals/snapshot.json`. Additional exact base/candidate controls,
bounded restored-cell execution and comparisons are retained beside them.

The main comparison composes actual executions for 59 exact inputs with
per-run provenance: the three originals, nine controls and 47 restored cells.
Only generated ID/path prefixes are normalized. Compiler hashes, input hashes,
modes, unchanged oracles and each source snapshot's execution metadata remain
recorded. All 59 inputs match between base and candidate; 47 verdicts change:
21 SEM354 refusals now execute 42, the helper-return neighbor changes SEM351 to
execution 42, and 25 SEM354 refusals become the intended SEM202. Twelve controls
already had the intended outcome and remain unchanged. The comparison tool's
difference-only mode reports these intentional differences as a failing
equality check with `complete: true` and no identity/oracle problems; that is
not an S3 pass. Corpus headers are asserted by the focused CorpusTests, while
the matrix runner classifies its own unchanged verdict headers.

Every newly accepted input is a borrowed-source case. They comprise the two
accepted originals above, `tests/corpus/run/callable-result-backing/neighbors.buk`,
and these generated bases and available twins (the `m-gcall-idfn-` prefix and
`.buk` suffix apply, except the artifact directory's `~library`):

| Generated tail | Newly accepted variants |
| --- | --- |
| callable-while-before-same | base, block, helper, parenthesize |
| change-catch-before-generic | base, block, parenthesize |
| method-if-before-helper | base, block, library, parenthesize |
| other-catch-after-same | base, block, helper, parenthesize |
| read-match-before-same | base, block, helper, parenthesize |

The backing's final use precedes mutation or cleanup in each accepted case;
the corresponding live-use negatives still reject. Exact per-input changes
and hashes are retained in `comparison-final/classification.json` and raw
comparison snapshots. No owned/Copy temporary or dying Box gains a lifetime.

Independent semantic review also supplies an exact capture-free environment
pair, promoted unchanged to `empty-with-argument.buk` and
`empty-with-argument-live.buk` in the permanent matrix directory. The callback
`[] |p| p` borrows its surviving Span argument: an empty environment contributes
no source, while the argument backing remains live. Intended outcomes are
execution 42 and SEM202 at mutation. The preserved base executes the positive
and rejects the live counterpart with SEM354; the reviewer candidate rejects
with SEM202 and its byte-identical short-path native positive executes 42.
The original 260-character launch failure is retained as a tool error rather
than relabelled as a green matrix run. Final focused execution of both permanent
inputs passes (two ok) in `final-empty/`; raw sources and input hashes remain
identical. Its exact baseline reuses the reviewer's actual PR60 executions with
only the permanent case IDs normalized. The supplemental comparison is complete
with one intended SEM354-to-SEM202 difference and no identity/oracle problems.
Together, the main scope and disjoint promoted pair cover 61 exact inputs:
22 rejection-to-execution changes, 26 corrected SEM202 refusals and 13 unchanged
outcomes. The corrected post-scope cleanup native control also passes in its
focused run; loaded S3 remains required.

## Generator, timing and deferred linkage

The sole removed generator guard is `C=gcall,K=idfn`. Bounded admission and
execution restore its twelve C/K/W access cells and 35 available twins: 47 actual
executions, 47 ok, zero timeouts or twin disagreements; four execute through
published-artifact boundaries (one accepted 42, three intended refusals). Only
the `m-gcall-idfn-` rows of the triples generation are executed. The
normal S3 sample supplies the broad generated check; this closeout performs
no new whole triples execution campaign. Other exclusions and reasons remain,
including the direct-span-only midarg model and two-package closure LNK006.

The fake-compiler parity fixture gives ordinary outcomes a bounded 30-second
startup budget in one plan and keeps the intentional hang in a separate
2-second plan. Both engines still time out the real process, stop after that
timeout, skip the successor and agree on classifications, normalized paths
and truncation. A focused execution and the loaded terminal S3 establish the
fixture evidence; an unchanged retry does not substitute for the repair.

The source-free control's initial producer also contained a closure and hit
the existing duplicate `buk_callable_1` LNK006 in producer/consumer objects.
That exact failure is preserved in ignored TRX/artifact evidence. The final
generic producer has no closure literal, as the assignment requires.
`src/Buk.Backend.Llvm/LlvmCallables.fs` invocation/adapter/cleanup symbol ownership
remains the responsibility of CALLABLE-THUNK-LINK-001, scheduled after this
closeout and INFER-CALL-ANCHOR-001. No link workaround or semantic change is made.

Independent review retains two unchanged precision boundaries with their
intended oracles. Projecting a computed helper result's field before Id
(`Id(Wrap(...).Value)`) still gets SEM354, including an ordinary non-callable
twin. The general computed `MirField` source traversal belongs to the later
view/field propagation queue in `BorrowCalls`; whole aggregate carriers and
the local aggregate path covered here work. A zero-argument static StringView
closure still gets SEM359 at coercion on both compilers, before result backing
recovery; its owner is the deferred CORE-CALLABLE-RELATION-001 contract/refinement
producer. Neither limitation is called a new language ban or newly supported.

## Review and publication evidence

Use three independent GPT-6.1 Sol XHIGH reviews on the final frozen tree,
covering semantics, architecture/standards and tests/harness/live scheduling.
The authentic `stdlib-core` receipt must come from this candidate's single
terminal `validate` full suite. Final reports, exact standard hashes,
attestation and receipt live in ignored `.buk/reviews/callable-result-backing-001/`
and `.buk/receipts/stdlib-core/` storage to avoid tracked self-reference. The PR names
their actual identities and paths; this document does not substitute for a receipt.
