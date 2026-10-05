# BORROW-BOX-ELEMENT-ACCESS-001 evidence

Implemented in this PR: `result[0].Get()` reads a Box payload through a checked
element place, including `[Box[Span[u8]]; 1]` transferred through generic Take
identity. It preserves shared authority, payload backing and the necessary
owner dependency. Native counters prove one final reclaim; fresh ordinary Box
and array receivers reclaim with their observing statement.

BodyBinding and StorageBinding reuse the existing Box.Get operation. HIR checks
the receiver as an observation, while ordinary owner copies remain invalid.
BorrowIssue uses the existing authenticated checked-place resolver. The existing
temporary materializers retain statement scope, and the existing MustDrop
observation guard follows the actual place root. No primitive, backend algorithm,
semantic ID, cache owner, architecture exception or verifier weakening is added.

## Executed identity and evidence

Base: `01708438570c44188594bab95bc748b27fd626f0` (PR #51 merged).
Base compiler: `b227c1681f8a4b9da7a0133faf6fb1b74d753f5661367a200dfe23d2829d1b03`.
Candidate compiler: `f2c6f3b7e7d39999447de82c2ab087ca022697b719e7acd1583733182215a6ad`.
Frozen execution tree: `9f41014c333757d84b1cba795d87389cf7335406`;
patch: `ed76c945137c0726784cc87adee0ad1c5d8dde71f2cbadc00515283eafd6e85a`.
Later assessment, review and ledger reconciliation changes documentation only.
Final commit identity is recorded by the harness and PR.

The comparison baseline explicitly combines the actual 3,122-case fresh base
snapshot and the latest 25-input supplement: 13 records replaced with corrected
exact inputs, 12 IDs added, 3,134 unique IDs. Every constituent has the same
preserved base compiler digest. This is a combined comparison view, not another
full base run. [evidence.json](evidence.json) preserves all 18 changed records,
raw paths and hashes. Raw artifacts remain in the slice worktree under
`.buk/reviews/borrow-box-element-access-001/`.

| Check | Actual result |
| --- | --- |
| Release builds | zero warnings/errors |
| Final directly affected tests | 248/248 passed, zero skipped |
| Final combined corpus/smoke/architecture/affected tests | 6,295/6,295 passed, zero skipped |
| Finite matrix and corpus mirrors | 25/25 matrix cases match; all corpus mirrors pass in the combined run |
| Whole matrix store | 2,950: 2,851 ok, 56 unsupported, 43 known failures; all error/stale classes zero |
| Full exact-record comparison | 3,134 identical IDs; 18 explained changes, 3,116 identical records |
| Isolated native exact-input supplement | base SEM039; candidate executes 42 with allocation/reclaim guards |
| Format, architecture, locks, scalars | passed; 46 architecture rejection self-tests, ten locks current |

The [final filter](final-filter.txt) includes the entire corpus, borrow smoke,
binding/HIR/MIR admission, artifact/generic consumers, native counters, directly
affected collection and MustDrop neighbors, and fact/architecture gates. Commands
use `pwsh ./tools/buk.ps1` (build, filtered test, format, profile-step, locks,
scalars, and final truth/diff checks) and the authorized `tools/borrow-matrix.ps1`
(run, snapshot, compare). Comparison exit 1 means the 18 inspected differences.
No full suite, generated triples or S3 receipt is claimed under the
owner-authorized borrow-fix workflow.

## Complete verdict dispositions

Eight newly accepted records:

| Case | Outcome and settled contract |
| --- | --- |
| `identity-payload` | 42 after whole-array Take identity; Get observes the held Box and preserves copied Span dependencies |
| `field-array-get` | 42 through a field containing a fixed array; checked element authority is unchanged |
| `last-use-reuse` | 49; NLL permits backing reuse after the final payload read |
| `two-sources` | distinct 42 and 7 observed in both branch selections, summed to 49 |
| `temporary-call-get` | 42 read within the fresh ordinary Box's statement |
| `array-temporary-get` | 42 read within the computed array's statement; native counters verify statement reclaim |
| `mustdrop-element-get` | held Look-array element observation admitted; this seed checks admission, not an executed payload read |
| historical `relation-completion/fixed-box-element-get` | 42 from the original array-through-identity payload access |

The other ten changes reach the intended rejection: seven SEM202 conflicts
(backing write/drop, owner drop, immutable-holder write, both selected backing
sources and computed-array scope expiry), two SEM166 fresh MustDrop observations
(Box and containing array), and one SEM354 kept copied Span from a fresh ordinary
Box. The array expiry is an ordinary checked-place scope loan with a located
SEM202 witness; the direct Box temporary retains the computed-argument SEM354
contract. No accepted program is lost, and no new internal/tool outcome occurs.

Five native allocation-oracle variants pass. The fixed-array variant reads 42
with both referent and Box live, then requires one release per tagged allocation.
The temporary Box and temporary array variants additionally require the Box's
release immediately after the observing statement, while the referent remains
live. Duplicate/unknown frees and allocation errors cannot return the expected
exit. The artifact-only test deletes producer source and the original consumer
source, compiles a fresh consumer through `.bki` inputs only, executes its object,
and rejects its live-backing write companion. Malformed HIR fixtures separately
reject a copied borrowed owner and a mismatched Box.Get receiver.

Three independent GPT-6.1 Sol reviews cover specification alignment, strategic
maintainability and test adequacy: [semantics](review-semantics.md),
[architecture](review-architecture.md), [outcomes](review-outcomes.md).
Confirmed fixture, MustDrop-root and statement-scope findings were repaired and
their immediate consequences rechecked.

## Retained attempts and limits

Early syntax/type probe mistakes, the first malformed-HIR assertion, and wrong
boundary diagnostic expectations remain in raw evidence. The temporary-call
MIR046 and review-discovered fresh-MustDrop/array-scope admission failures were
repaired at their existing owners. The first 6,075-test run predates those
production corrections and is historical; the actual corrected combined run
above qualifies the final compiler.

Native supplemental setup attempts rejected PRJ011 (absolute dependencies) and
PRJ010 (relative paths resolved from the runner's copied package). The executed
supplements derive relative dependencies from the actual planned package path.
The first compare invocation supplied directories and failed; the completed
comparison reused the same snapshots with explicit `snapshot.json` paths.
None of these failed setups is counted as successful execution evidence.

Look/Change Box parameters, direct generic Box arguments, element Take,
consuming Box iteration, direct Box fields and BF-G10R2 nested Box payload rules
retain their independent restrictions. No broader nested-storage or alias
precision claim is made. The resolved-authority cache defect remains owned by
BORROW-EVIDENCE-001; native supplements isolate one package per process without
weakening authority checks or claiming a tooling fix.

Six raw snapshot internal/infrastructure outcomes are unchanged: ce01/i01
admission escapes (BORROW-DIAGNOSTICS-001), i18/no-Std
(BORROW-QUALIFICATION-001), the two named mixed-opaque probes (retained relation
residue for BORROW-QUALIFICATION-001), and `t1/closure-in-both-packages`
(CALLABLE-THUNK-LINK-001, LNK006).
The 56 unsupported and 43 known-failure store records stay explicit. This PR
completes the finite Box element payload obligation, not whole-core qualification.
