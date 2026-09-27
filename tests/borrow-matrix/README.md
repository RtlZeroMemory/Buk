# Borrow matrix programs

The program store and case format of the borrow matrix
([BORROW-MATRIX-001](../../roadmap/slices/BORROW-MATRIX-001.md) part 1). The
matrix is a measurement tool during BORROW-STORY-001, not a gate: no program
here is compiled by the corpus run, S3 or any harness gate. Only the tools'
own self-test (`BorrowMatrixToolTests`: generator determinism, the runner's
compiler-free self-test and this store's headers) runs in the test suite.
Part 2 adds the S3 sample.

- `audit/`: the 518 programs of the [borrow audit](../../roadmap/assessments/borrow-audit-2026-09.md)
  (sections 2, 6 and 7), staged here until the slice that owns each hole turns
  it into a corpus case:
  - `p0/` and `b1/` to `b10/`: the 213 hand-written probes;
  - `sf1/` and `sf2/`: the 18 source-free (two-package) probes;
  - `mall/`: the 287 programs of the audit's matrix prototype.
- `t1/`: programs this slice found outside the audit (today one: a closure
  literal in both a library and its consumer fails to link, LNK006).
- `m6/`: the 34 programs of [CALL-ACCESS-002](../../roadmap/slices/CALL-ACCESS-002.md)
  (slice M6), found by M2's review outside the audit: a Change pass of a field
  of an array element (`i1-`), a write through a write token held by Look
  (`i2-`, BR-80) and by-value Look arguments read by the caller (`i3-`).
- `m7/`: the programs of [CARRIED-LOAN-CONTAINERS-001](../../roadmap/slices/CARRIED-LOAN-CONTAINERS-001.md)
  (no audit hole): Box, Shared and Weak payloads (`i1-*`), values retained by
  Change inputs and container mutators (`i2-*`), and the `using`-witness closure
  of `Channel.Create` (`i3-*`). Run them with `-Path tests/borrow-matrix/m7`.
- `holes.json`: the audit's holes H-01 to H-26 with their severity, owning spec
  and story slice, so a run can report by hole and by slice.

Generated programs are never stored here: `tools/generate-borrow-matrix.ps1`
writes them into the run directory.

## Running

Build first (`pwsh ./tools/buk.ps1 build`), then:

```powershell
pwsh ./tools/borrow-matrix.ps1 run                              # the 518 audit programs
pwsh ./tools/borrow-matrix.ps1 run -Filter M2                    # one story slice's holes (or -Filter H-06, or a path)
pwsh ./tools/borrow-matrix.ps1 run -Selection pairs -Twins       # the generated pairwise set with its twins
pwsh ./tools/borrow-matrix.ps1 run -Selection slice:C=split,U=after   # a fix's acceptance slice
pwsh ./tools/borrow-matrix.ps1 snapshot -Path tests/corpus/fail/memory-safety -Output .buk/snap-before
pwsh ./tools/borrow-matrix.ps1 compare -Baseline .buk/snap-before/snapshot.json -Output .buk/snap-after/snapshot.json
pwsh ./tools/borrow-matrix.ps1 selftest                         # no compiler needed
```

A snapshot records, per case, the outcome, the exit code and every diagnostic's
ID, position, message, related spans and notes, and for an accepted case under
a `memory-safety` directory the text of `bukc explain borrow` (today bukc
explains only programs without source dependencies; for the others the
snapshot records its SVC007 refusal). `compare` exits 1 when a case differs.

A run writes `results.json` and `report.md` into its directory (default
`.buk/borrow-matrix/<timestamp>`) and exits 1 when a case has an internal error
(`-FailOn` names other classes). `-Jobs` sets the worker processes (default
half the hardware threads, at most 8); each worker has its own compiler cache
under `.buk/borrow-matrix/cache`, never the user's cache.

Selections of the generator: `pairs` (all-pairs over the six dimensions C, K,
W, X, U and B), `triples` (the full C × K × W product, the other three
pairwise), `nightly` (triples with every twin), `full`, and
`slice:<dim>=<value>[,<dim>=<value>...]` (the product with those values fixed).
Every selection is a pure function of `-Seed`; `matrix.json` in the programs
directory records the seed, the generator revision, every case and every
skipped combination with its reason, and the dimensions the model does not
cover yet.

## Case format

A case is a `.buk` file (built as the entry `src/main.buk` of an executable
package), or a directory holding `main.buk` and `lib.buk`: `lib.buk` is module
`Lib` of a separate library package that `main.buk` imports through its `.bki`
(a source-free case). The header is the comment block before the first code
line:

```text
// deps: Std.Kernel, Std.Runtime              lib/ packages of main (and of Lib)
// expect-verdict: reject SEM202|SEM125       rejected, and every diagnostic ID is in the set
// expect-verdict: accept 42                  builds, runs and exits 42
// expect-verdict: reject SEM202 or accept 42 either (only for a program that is safe either way)
// expect-verdict: unsupported <reason>       outside the oracle: only "no internal error" applies
// hole: H-01, H-04                           the audit holes the case belongs to
// matrix: C=split K=direct W=write X=plain U=after B=same   generated coordinates
// twin: m-split-direct-write-plain-after-same.buk block      a rewrite of that case
```

A comment whose text starts with a lowercase `key:` must be one of these keys
(the corpus keys `corpus`, `expect-exit`, `expect-stdout` and `expect-error`
are ignored, so corpus files can be snapshotted); other comments are free text.
The audit's own expectation text is kept as `// Audit expectation: …`.

## Classes

| Class | Meaning |
| --- | --- |
| `ok` | the outcome meets the expected verdict |
| `wrong-code` | accepted although it must be rejected, or ran to another exit code (P1) |
| `false-rejection` | rejected although it must build (P3) |
| `wrong-diagnostic` | rejected with an ID outside the expected set (a misleading diagnostic, or a program invalid for another reason) |
| `internal-error` | bukc exit 2, 3, 4, 5 or 64, or `internal compiler error` or `infrastructure:` text, whatever the expectation (P2) |
| `twin-mismatch` | a metamorphic or source-free twin whose verdict (accepted with its exit code, or rejected) differs from its base case's |
| `unsupported` | the case states no verdict the oracle can check; the reason is in its header |
| `no-verdict` | the case has no `expect-verdict` (a corpus file in a snapshot) |
| `tool-error` | the runner could not build the case (an invalid header, a failed grant) |

An expected exit code does not prove memory safety: an accepted program can
read freed memory and still return the expected byte (H-08 did). Compile
rejection stays the oracle for invalid programs.

## The model

`tools/generate-borrow-matrix.ps1` states the verdict model of the audit's
section 6.3 in its header: reject with SEM202 exactly when the access overlaps
the loan and the carrier is used afterwards, SEM125 for a call's own argument
conflict, exit 42 otherwise, and `either` only for a Count-only method whose
precision decides. The eight metamorphic rewrites (let-bind, reorder, block,
closure, generic, helper, library, parenthesize) each state the precondition
that keeps them an equivalence; the `library` twin of every helper case is the
source-free comparison.
