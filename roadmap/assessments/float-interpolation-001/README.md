# FLOAT-001 / INTERP-001 acceptance manifest

Worker B owns this finite bundle in `slice/float-001`, initially based on
`4972dbcc5f7c74685849201647009906e4d4f860`. Final integrated evidence awaits the
orchestrator's second feature publication slot. The matrix below states the
acceptance obligations; focused execution is recorded separately from final
review and S3 clearance.

| Member / contract | Canonical semantic owner | Production mechanism | Required evidence |
| --- | --- | --- | --- |
| f32/f64 identities, literals, contextual and generic inference | language/types.md, language/inference.md, language/grammar.md | SourceSyntax, Binding numeric inference, Builtins | spelling/rounding boundaries, located negatives, default/context parity, source-deleted generic consumer |
| IEEE arithmetic and comparison | language/types.md | semantic operators, HIR/MIR admission, LLVM | signed zero, NaN comparison table, infinity overflow, f32 versus f64 rounding |
| explicit exact/rounded/checked conversions | language/types.md, language/failure.md | numeric operation admission and ordinary Kernel From/TryFrom | complete width/boundary matrix, fractional/NaN/infinite rejection, source-free selection |
| named math and total comparison | language/types.md | machine operations plus ordinary Kernel policy | directional rounding, fused MulAdd, NaN/min/max/zero/order cases |
| constants and C ABI | language/types.md, language/c-abi.md, compiler/abi-layout.md, compiler/projection-interface.md | Meta evaluator, projection, AbiPlan, LLVM | exact const/runtime bits or deliberate const diagnostic; native C float/double round trips |
| interpolation parsing and static specifiers | language/grammar.md, language/syntax.md, std/formatting.md | one lexer/parser, typed formatting selection | nested expression spans, escapes, unsupported type/specifier located errors |
| format captures and direct sink | language/ownership.md, std/formatting.md | ordinary capture/backing and TextWriter calls | left-to-right/single evaluation, borrow escape denial, failing writer and cleanup, no formatting allocation |
| ordinary numeric formatting | std/formatting.md | non-generic Buk formatting cores, thin DisplayFormat shells | exact bytes for supported scalar/specifier matrix, float rounding boundaries |
| explicit owned materialization and adoption | std/formatting.md, std/foundation-api.md | String.Format with named storage; first-party sources | allocation counter/failure, native numeric-output program, migrated output |

## Review and publication

Under the 7 October Claude takeover, the coordinator runs three independent
reviews on the whole PR from its base, with Claude Opus 5.5 at medium effort.
The reviews cover language semantics, the owning mechanisms, and
behavioral/source-free/native evidence. The coordinator also runs the S3
profile. The [completion matrix](completion-matrix.md) records every handoff
item and acceptance obligation with its executed evidence. This record names
the reports, the final receipt and the limitations once they exist.

## Focused executed evidence

Focused Windows checks exercise the IEEE arithmetic, signed-zero/NaN/infinity,
math, checked conversion width matrix, direct literal rounding, constant bits,
format precision and maximum render capacity corpus. Interpolation cases cover
all admitted scalar displays, escapes, expression ordering, readonly capture,
MustDrop disposition and located malformed/missing-format/loan/escape errors.
The float and shared-capture HIR/MIR mutation tests admit their controls and
reject malformed width, arity, domains, payloads, authority and untracked places.

`NativeCollectionTests` establishes exact C.Float/C.Double width/zero/NaN ABI
round trips, all holes evaluated before the first sink write, once-only captures,
owner cleanup after sink and later-hole failure, and no formatting allocations
in that exercised direct route. The owned-materialization test observes only
the explicitly named storage and its release after initial allocation failure
and later builder-growth failure (TRX `28f930acc57641ccbacf6c2abe970c87`).

`GenericCopyBoundTests` executes floats/constants/closures from source and after
deleting their sources. Its generic interpolation case also deletes Kernel
sources and compares every byte of `42:1.25`. Projection mutation tests reject
altered f32 constant bits/payloads and instantiated float capsule bit width,
arity, operation and domain (the earlier bounded eight-case run passed in TRX
`590b5791c1084e4daeb1ca4808dc826d`; the strengthened exact-byte oracle is part of
the settling regression run). The exact-byte consumer, both fact-producer
ratchets, all float/interpolation corpus cases and the allocation/cleanup cases
passed in the broader 275-case focused run (TRX
`3a9d4a9b61484151a79f4c7b81aea379`: 272 passed, three failed). Its three failures
were the obsolete float-literal negative, missing statistics solution item and
three unrecorded canonical-identity diagnostic/import admissions; those are
repaired and require the focused recheck. That failed run is not clearance.

The numeric-policy floating-token tests require named constants even for 0.0,
1.0 and 2.0, distinguish interpolation expression tokens from literal text and
static precision, and preserve original diagnostic ranges.

The SB15 metric compares against the authentic PR66 reference: strict and
compliant, ImportedBytes 12,845,495, mirWork 4,519,379, inventory identity
`74bf9e2da23fc60e41637b0bd09adee69f7374f4c023367a5f8a060171e2fd21`, raw SHA256
`2cdacc0d5aeceb8e7f18f9d9c26c9103c15590c77f054fa852208f45b7c251ab`. No old
checkout was rebuilt to reconstruct an initial-dispatch baseline (D25).

The strict report on the PR66-integrated candidate (matrix run N1) is
compliant, with 0 violations, 40/40 qualifications, ImportedBytes 13,370,157
(+4.1%) and mirWork 7,116,952. This comes after decision FB4 removed the
discarded residual-generic materializations that had taken mirWork to 11.28M
against the unchanged 10M limit. The final candidate's report replaces N1
after the predecessor merges.

## Scoped adoption and pending integration

D-2026-10-07-22 preserves Rift's existing direct `Output.Write` report route.
`dogfood/Rift/src/main.buk` `Report` and the three `NativeDogfoodTests`
`Rift reports directly without allocation and preserves sink failure` cases
remain under GENERIC-EFFECT-001 for interpolation adoption. Their concrete
`[noalloc]` contract is not weakened or waived. INTERP's allocation-counting
acceptance covers the exercised built-in presentations and temporary cleanup;
it does not claim generic effect inference or nonallocating arbitrary sinks
and user formatters. bsum and Weave migrate output within their existing
contracts. Std.Testing currently has only Expect/ExpectEqual and no assembled
output messages to migrate.

MEMORY-SAFETY PR66 at `5b05b3e56f74cf82538adcd1763d7945bb3edd65` is an
integration prerequisite. Its tracked initialization, storage activations and
computed-Copy backing owners must be reused for captures. This branch has not
yet integrated that predecessor or executed its final S3 profile.

D-2026-10-07-23 chooses `dogfood/bsum/examples/statistics.buk`, composed in the
existing native dogfood test with current `src/aggregate.buk`. It exercises
Summary, DataLines and Combine, explicit `f64.RoundFrom`, ordinary division and
two-place typed output. The ratio counts total input bytes per nonblank data
line, combining integer totals first and printing `n/a` for zero data lines.
The production CLI and golden table contract remain unchanged. Native execution
of its unequal-size, fractional combined-ratio and zero-data cases passed on
Windows: `NativeDogfoodTests` `bsum statistics example combines exact totals
before rounded division`, 7 October 2026, TRX
`19bc803474c6484490b6269dbe04f8ed`.
