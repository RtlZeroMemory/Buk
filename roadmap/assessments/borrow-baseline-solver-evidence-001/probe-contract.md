# Probe and consumer contract

CENSUS owns `roadmap/assessments/borrow-baseline-001/census-contract.md` and
schema `buk.borrow-baseline-census.v1`. This member supplies observations using
that format, with phase `provisional`, canonical case/input SHA-256, exact tree,
compiler/assembly/driver hashes, verification policy, route, harness command,
outcome, diagnostic IDs, stage, exitCode and evidencePath. The eventual combined
ledger is not copied here. INT imports this member's observation records.

`consumer-records.json` supplies cases, observations and evidenceAnchors; each
anchor pins a retained public evidence file by SHA-256. Commit and actual tree
are distinct. The execution tree belongs to the pre/post snapshot, never to
the later documentation/evidence commit. At post-performance refresh, INT
retains these exact provisional observations as historical observations.

Raw cases name exact `BorrowRelationTests` C04/C05/C06/C07/C09 methods and bind
the source hash. They use route `raw-contract`; C04 outcome is `throw`, not a
source rejection. DenseParity case IDs are `relations/1` through
`relations/100` in its dedicated fixture, and all 19 mutation names are stable.

Production case IDs are `solver-evidence/production/<name>` test-method cases.
Their input/source hash follows the current CENSUS method contract: the exact
owning F# source hash. Each header additionally binds the theory argument,
fixture path/raw UTF-8 hash, declared Std.Kernel dependency and loader oracle.
The committed execution tree pins the unchanged library source closure.
Standalone file-case projection, if desired, remains with CENSUS's existing
discovery owner; no discovery hash is fabricated here. The exact method is
`Buk.Tests.BorrowBaselineProductionTests.baseline production experiments retain
actual phase and solve facts`, variant `name`. It retains
`.buk/borrow-baseline-solver/experiments/<name>.txt`, containing
source, SemanticGeneric body/summary, actual owner input, all issued/use/kill/
carrier/authority/edge/synthetic facts, whole solution and independently checked
admission/CodegenReady result. Replay uses the worktree's own test assembly.
Read-only test collection invokes current production stages and sole input
construction; raw-injected facts are never represented as source reachability.

An experiment observation ends in exactly `producible`, `unproducible` or
`unresolved`, with an explicit classification argument. Accepted/rejected
candidate stage results remain separately recorded. `unproducible` requires
affirmative producer/consumer evidence across its full unsafe predicate.
Unobserved effects, rejected candidates and finite searches cannot supply it.
The first confirmed existing-contract accepted-unsound shape is reported to
the coordinator immediately under programme §8, before any semantic change.

The complete retained excerpts print all 27 input and six solution fields,
atomic list rows and counts, plus relevant SemanticGeneric/CodegenReady
summaries, instructions and cancellation plans. Required values reject `...`
truncation. The production scheduling guard is explicit; test-only inspection
solves cannot be attributed to production when that flag is false. The bulky
original enclosing `%A` contexts are explicitly non-complete and excluded from
the qualifying public excerpts. Their original hashes are supplemental.

Evidence generation is deterministic for fixed input/compiler/policy. Public
assessment evidence retains authentic TRX, pre/post images, phase excerpts
and hashes so a fresh checkout can validate an anchor. Historical logs with
unavailable original identities remain non-qualifying. Final authoritative
observations require post-performance re-anchoring and fresh execution.
