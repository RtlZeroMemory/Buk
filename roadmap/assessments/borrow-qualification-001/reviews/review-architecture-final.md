# BORROW-QUALIFICATION-001 final architecture settlement

Reviewer: GPT-6.1 Sol XHIGH, Codex agent `/root/review_architecture`.
Date: 2026-10-06. Independent read-only review; no build or test launched.

Base: `915bc76fc9dcd1ad78703fe5197178ee92ba55c2`.
Final documented HEAD: `5af1d897467bb1242f5cd2e317f3e926097c3586`.
Exact harness treeIdentity: `b1564af20085f999d3904e0825ab1696f78afb30`.
Tracked digest: `8628c6ef81eacd7e5d4cccfb59d9f3c6977444166a3c09a13f7ae02f2bbfa589`.
Patch identity: `17dd3c33da7a68957061938c59b152f893ede01000549f6aee5447b540b499b6`.

**Verdict: clear within the declared supported architecture, standards and
harness surface. No unresolved confirmed in-scope findings.** This settles
the bounded corrections and final documentary/evidence delta. The original
`review-architecture.md` is preserved. Clearance does not convert failed full
suite/S3 invocations into passing runs, remove deferred precision, or perform
the owner's completion audit or merge.

Required lenses applied: `spec-alignment`, `strategic-maintainability`,
`test-adequacy`, `architecture`, `correctness`, `buk-source-ergonomics`, `harness`.

## Contract and owning corrections

The initial independent contract derivation remains valid: authenticated
no-Std StringView is legal; allocation width belongs to
`Codegen.ValueLayout.tryBuiltin`, with exact nominal layout fallback and
target-policy errors retained as backend invariants. `LlvmTypes.fs:371`
consumes that existing owner. Box/OwnedArray/List creation and reserve share
the same consumer. Admission, semantic IDs, borrowed backing, target policy,
verifiers and the primitive inventory are unchanged. No production source
changed after full-suite HEAD `d4d9fe1a8e46cade5d573d85cdbb3f4c27d5624d`.

The complete-root golden correction in `StructuralFingerprintTests.fs:353`
accounts for accepted PR56's `InstantiationOrigin=None` field in the generic
application record. Canonical structural encoding includes record fields;
the four later phase hashes are unchanged. Complete-root, fresh/concurrent,
forged-root and fail-closed encoding assertions remain. The exact
`ImportedDeclarations.fs` SyntheticOrigin count correction at
`CompilerPrimitiveInventoryTests.fs:745` accounts for PR56's imported interface
method declaration metadata (`ImportedDeclarations.fs:232`). It adds no file,
category or diagnostic exception; diagnostic synthetic-origin filtering and
other deny-by-default admissions remain intact.

`BorrowMatrixEngine.writeEngine`, in `BorrowMatrixToolTests.fs:648`, now trims
only the ending directory separator from the loaded assembly directory.
This repairs the metadata producer shared by run/sample; the independent
loaded-assembly directory assertion covers it. The canonical classifier's
exact engine/plan/input/binary/driver checks remain unchanged. The original
fake infrastructure parity failure consumed the fixture's two-second budget
under load; its isolated unchanged replay passed. Real case limits, stopping
after timeouts, error normalization and equality assertions were not relaxed.
The retained timing sensitivity is an explicit confidence boundary, not proof
of an engine semantic discrepancy or a deterministic fixture repair.

The owner-authorized RR45 guard at `tools/generate-borrow-matrix.ps1:310`
excludes exactly `C=gcall,K=idfn`: `IdS(Call(lambda))`. It follows prior scope
admissions and precedes carrier construction. Excluded bases cannot emit
twins; K=idfn has no generic rewrite that would change this nested shape.
Direct Call and generic Take-identity neighbors remain admitted. Skip reasons
and `notCovered` preserve intended read-before-write42/live-overlapSEM202;
SEM354 is recorded as unsupported precision, not an alternate language law.
The boundary fixture and existing determinism/admissible-cell controls passed
5/5. `CALLABLE-RESULT-BACKING-001` and the live roadmap link retain the original
oracle, borrowed versus owned/Copy environment distinctions, real backing,
cleanup, source-free and fresh/reused controls without changing immediate
delivery order. The compiler and canonical PR54 judge/comparator were not
edited to implement or hide this limitation.

## Final evidence and its limits

Inspected raw TRX, snapshots, comparison results, execution identities,
generator manifest, retained S3 plan/results, and portable documentary records.
Verified the eight current compiler assembly hashes and all 17 preserved base
binary hashes. Current driver/generator hashes match the final execution
identity. Referenced retained logs/snapshots/identities and test-result hashes
were checked; historical baseline engine paths remain historical, with their
original bytes preserved in the copied base directory.

- The actual full-suite TRX contains 7,566 passes and four failures out of
  7,570, zero skips. Focused correction TRX records 40/40; generator TRX records
  5/5. Final cheap check records architecture-gate33/33 plus truth, format,
  architecture, build reuse, locks, scalars and diff-check. These are separate
  runs. The README/evidence explicitly preserve every original failure and
  do not claim a green full suite or authentic S3 receipt.
- Whole3288 retains 3155ok,60unsupported,41known,25false-rejection and
  7wrong-diagnostic. Original store3064 strict comparison passes unchanged.
  Raw3248 comparison correctly remains failed for 32 historical oracle
  disagreements and records one original i18 internal-to42 repair. Corrected
  supplements pass strict39+1 scopes, with five reviewed layout repairs and
  unchanged negative backing SEM202/local-escapeSEM351 outcomes. All33
  historical rows retain original and corrected final records; residual scope
  retains60unsupported+41known rather than relabelling them as implementation.
- Planned triples seed1 has 1475bases+4585twins=6060, every record ok, zero
  unexpected classes and zero twin differences. The manifest records1255
  unadmitted cells and204 unavailable twin attempts, including12 newly excluded
  RR45 cells and the existing midarg exclusion. No excluded row or prospective
  twin is claimed as executed coverage.
- Artifact9 retains four consumer accepts (three43/new42), three consumer
  rejections (SEM351/SEM095/SEM202), a distinct producer SEM351 rejection and
  named LNK006. The actual consumer paths record source unavailable/import
  reached with artifact hashes; the producer rejection correctly records no
  source-free consumer reached. Strict artifact comparison passes with one
  reviewed no-Std generic layout repair. The initial driver review established
  real source/manifests removal before the source-free service call.
- Original replay S3 remains failed:3000completed, zero timeouts,
  2954ok/3unsupported/41known and two RR45 disagreements. Exact PR59 inputs
  reproduce SEM354. The2998 retained-record comparison uses the same snapshot
  on both sides for canonical oracle rejudgment; the docs explicitly state
  that this is neither a new S3 test nor a differential baseline. Its execution
  identity retains the original generator/driver, while the final triples
  carry the new generator identity.

Publication's sole fixture change is the first free-text i18 disposition
comment. Independently verified executed raw SHA
`87c5fbc87a08a5b255413ca37859c0503ff878c304e2fc04ac3acf6a90c42e0d`,
publication raw SHA
`3cc95d2a1db005b91b810ff98d6e4b5740a132c9cde8a63455c044eb83651c55`,
and byte-identical suffix after that first comment line. Oracle/body/EOF and
executed input identity remain preserved; no new execution is claimed.

Compositions remain precisely bounded: real iterator bytes/count and last-use,
callback item/failure ownership, and observed runtime success/cancellation
cleanup. The ready public-completer Abandon value test does not claim pending
native cancellation containment. Deferred precision, stable closure storage,
failure/item relations, pending Abandon and Linux remain outside qualification.
LNK006 retains its named scheduled owner. Effective-on-reviewed-merge strict
harness restoration under BA5/BA7/BA18 is clear; this exception creates no
receipt and does not replace the subsequent ordinary full-suite/profile gates.

## Commands and applied standards

Actual reviewer work used read-only `git status --short`, `git rev-parse`,
`git log`, base/correction/documentation `git diff`, accepted PR56 `git show`,
`rg`, `Get-Content`, JSON/TRX extraction and `Get-FileHash`; exact byte-tail
comparison used .NET SHA-256. Earlier `buk.ps1 identity/context/help` reads
remain in the preserved initial report. No build, test, compiler probe,
tracked write, publication or additional audit was launched by this reviewer.
Only this ignored final report was written.

Applied current standards, each `applied: true`:

- Buk source: `development/buk-code-standards.md`, SHA-256
  `2749ea2ecd4177902f1bc3ca181cbb3628ee6260da23a1c8dee7354f1df8f205`.
  Explicit authority/storage/backing, typed failure, actual unsafe reasons and
  ordinary source ergonomics remain checked.
- Std: `development/buk-stdlib-code-standards.md`, SHA-256
  `c9830aede3bc56750c8e1d2b73b373439a10c67981360050170f1fa765fcda30`.
  Fixture/API and cleanup claims are bounded; no Std API/numeric policy edit.
- F#: `development/fsharp-code-standards.md`, SHA-256
  `8a359aa0729ad6fe008be99343c5e3dcbcfce82f7286a3bc9271eff073ca722a`.
  Maintainer/dependency ownership, helper-before-member ordering, exact admitted
  errors and the existing single layout owner remain intact.

No additional executable check is essential for this bounded final settlement.
