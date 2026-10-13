# Probe and consumer contract

CENSUS owns `roadmap/assessments/borrow-baseline-001/census-contract.md` and
schema `buk.borrow-baseline-census.v1`. This member supplies observations using
that format, with phase `provisional`, canonical case/input SHA-256, exact tree,
compiler/assembly/driver hashes, verification policy, route, harness command,
outcome, diagnostic IDs, stage, exitCode and evidencePath. The eventual combined
ledger is not copied here. INT imports this member's observation records.

Raw cases name exact `BorrowRelationTests` C04/C05/C06/C07/C09 methods and bind
the source hash. They use route `raw-contract`; C04 outcome is `throw`, not a
source rejection. DenseParity case IDs are `relations/1` through
`relations/100` in its dedicated fixture, and all 19 mutation names are stable.

Production case IDs are their ordinal fixture names in
`tests/fixtures/borrow-baseline/`. The input/source hash is the exact UTF-8 file
hash. The test `baseline production experiments retain actual phase and solve
facts` retains `.buk/borrow-baseline-solver/experiments/<caseId>.txt`, containing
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

Evidence generation is deterministic for fixed input/compiler/policy. Logs,
TRX and assembly hashes remain local artifacts; tracked assessment records
retain their identity and results. Final authoritative observations require
post-performance re-anchoring and fresh execution.
