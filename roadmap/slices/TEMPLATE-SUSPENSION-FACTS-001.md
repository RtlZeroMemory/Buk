# TEMPLATE-SUSPENSION-FACTS-001: type-independent suspension facts checked at the template

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow semantics, async) |
| Depends on | PERF-VERIFY-001 (landed) |
| Unblocks | BA12's "checked at the template" for every suspension fact that does not depend on a type argument |
| Decisions | BA12, VC1-T, PERF-VERIFY-001 rulings R35 and R57 |
| Profile | foundation |
| Status | queued (bug stub) |

> **Final Borrow Checker plan (accepted 13 October 2026):** member TOTAL of [BORROW-CORE-001](BORROW-CORE-001.md) (Sprint 2, task T2.13). Its internal-error census row (claim C34) closes with an executed regression; the acceptance below is unchanged.

## Goal

An unapplied generic template whose only error is a suspension fact that does not depend
on its type arguments is rejected at the template, as BA12 requires and as VC1-T already
does for defer and reclaim facts.

## Problem

PERF-VERIFY-001 moved defer, reclaim and await facts to SemanticGeneric. For defer and
reclaim facts, VC1-T checks templates at the template (ruling R57). For suspension
demands, ruling R35(2) keeps them off generic template bodies: their materialized
applications carry them, because crossing facts generally depend on the substituted
types. That is sound (templates are never emitted, and instantiation emits only what
SemanticGeneric verified), but a suspension fact that is type-independent (for example a
non-generic local kept across an await in a generic function) is then reported only when
the template is applied, in the consumer's compile, and an unapplied template with such an
error is accepted. R57 names this as BA12 completeness work outside the sprint.

## Scope

- Classify suspension demands by whether they depend on a type parameter; check the
  type-independent ones on the template body at SemanticGeneric, keep the dependent ones
  on applications (R35(2)).
- Corpus cases: an unapplied template with a type-independent crossing error (rejected at
  the template); the same template applied (one diagnostic, at the template); a template
  whose crossing depends on its type argument (unchanged: checked per application).
- Acceptance change (an unapplied template becomes rejected) is BA12's semantics; list each
  case as VC1-T does.
- Unify the Specialized planned-uses producer's inputs with the checker's (FINAL-FACTS r2
  N1): `MirTransforms.specializedPlannedUses` reads the instantiated types and the functions
  before the residual rewrites, while the frame check reads the specialized body's effective
  definitions.
