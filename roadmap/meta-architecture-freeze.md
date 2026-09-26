# Meta architecture and delivery

Meta V2 is accepted product design (decision MV2). The language owner is
[metaprogramming](../language/metaprogramming.md), derive law is
[derivation](../language/derivation.md), and the compiler owner is
[meta evaluation](../compiler/meta-evaluation.md). The
[portfolio](../language/meta-examples.md) shows the final source family.
This plan schedules implementation, not a second semantic specification.

## Product contract

Ordinary functions and three marks—`const`, `$`, `quote`—cover value computation,
reflection, static specialization and code generation. `@derive` and `@transform`
attach ordinary functions. Code has checked categories, lexical/control bindings
and origins; it is not a public compiler AST. Quoted closures preserve ordinary
capture/backing laws. Build code declares actions through an explicit capability.
All generated output enters ordinary verification and projection.

The evaluator uses verified MIR, target semantics and logical memory, one
request graph, finite budgets and lazy source-free bodies. Materializable
constants, compile-time values and structural const keys are distinct domains.
Staged regions retain definition-fixed contracts and symbolic conformance proof.
Generation is fact-dependent, one immutable output per invocation; absence and
pending are different. The architecture has no ambient IO, source-text insertion,
privileged derive or compiler-pass escape hatch.

## Eras and milestone gates

| Era | Milestone | Required exit |
| --- | --- | --- |
| Era 1 preparation | M0 contract and existing foundations | Canonical adoption; preserve active lanes. QUERY-DRIVER, HIR owner decision, Allocator/RawStorage, literal text, basic derives and tests remain useful prerequisites. |
| Era 2 | M1 evaluator | Same ordinary helper at runtime and CT, scratch collection graph promotion, target-width failure, source-deleted companion and reentrant cycle; measured cost and invalidation budgets. |
| Era 2 | M2 reflection/static control | Quote-free field read/write and union/tuple places, structural schema identity, fixed staged contracts and ordinary test discovery. |
| Era 2 | M3 generation and product integration | User Eq/Hash/Ord/From/Debug derives, macros, schema generation and JSON derive match handwritten oracles; old generator/discovery routes removed. M1–M3 precede public preview. |
| Era 3 | M4 inspection and transformation | Stable quote patterns; tracing/RPC body providers; final semantic checks; quoted provider matches independent evaluation with exact capture behavior. |
| Era 4 | M5 build and Smart FFI | Finite declared tool DAG with actual isolation, atomic artifacts and treaty-proved ordinary safe wrappers; source-free native closure. |

Iterator yield generators (CORE-GENERATOR-001) remain the first Era 2 product
priority; they are a different feature from Meta generators. Independent JSON
runtime work can proceed before M3 and supplies its oracle. Core Meta no longer
waits for Era 3 runtime or a 20K–50K-line application. This schedule does not
interrupt current slices or alter DIST-001's pre-preview distribution gate.

## Bounded slices

The roadmap's cross-lane table is the dispatch prerequisite owner; the list below
is its Meta delivery index. A milestone is several independently reviewable
slices, not one long-running implementation task. Era 3/4 slices start only when
their era and explicit prerequisites are eligible.

| Era / milestone | Slice | Lane | Prerequisites |
| --- | --- | --- | --- |
| 2 / M1 | [META-EVAL-001](slices/META-EVAL-001.md) | C | QUERY-DRIVER-001; HIR-COLLAPSE-001 (portable verified-body owner decision) |
| 2 / M1 | [META-MEMORY-001](slices/META-MEMORY-001.md) | C | META-EVAL-001; ALLOC-PROTOCOL-001; RAWSTORAGE-001; TEXT-CONST-001 |
| 2 / M1 | [META-COMPANION-001](slices/META-COMPANION-001.md) | C | META-MEMORY-001; BKI-ENCODING-001 |
| 2 / M2 | [META-REFLECTION-001](slices/META-REFLECTION-001.md) | L2 | META-COMPANION-001 |
| 2 / M2 | [META-STATIC-001](slices/META-STATIC-001.md) | L1 | META-REFLECTION-001; GENERIC-EFFECT-001 |
| 2 / M2 | [META-CONST-IDENTITY-001](slices/META-CONST-IDENTITY-001.md) | G | META-STATIC-001 |
| 2 / M2 | [META-DISCOVERY-001](slices/META-DISCOVERY-001.md) | S | META-CONST-IDENTITY-001; TEST-001 |
| 2 / M3 | [META-QUOTE-001](slices/META-QUOTE-001.md) | L1 | META-DISCOVERY-001 |
| 2 / M3 | [META-MACRO-001](slices/META-MACRO-001.md) | L1 | META-QUOTE-001 |
| 2 / M3 | [META-DERIVE-001](slices/META-DERIVE-001.md) | L2 | META-QUOTE-001; DERIVE-001; HASH-001; TEXT-DEBUG-001 |
| 2 / M3 consumer | [JSON-001](slices/JSON-001.md) | S | STRING-001; PARSE-001; FLOAT-001; GENERIC-IFACE-001; GENERIC-EFFECT-001 |
| 2 / M3 | [META-JSON-001](slices/META-JSON-001.md) | S | META-DERIVE-001; META-MACRO-001; JSON-001 |
| 3 / M4 | [META-CODE-001](slices/META-CODE-001.md) | L2 | META-JSON-001 |
| 3 / M4 | [META-TRANSFORM-001](slices/META-TRANSFORM-001.md) | L2 | META-CODE-001 |
| 3 / M4 | [META-QUOTED-001](slices/META-QUOTED-001.md) | G | META-CODE-001 |
| 4 / M5 | [META-BUILD-001](slices/META-BUILD-001.md) | C | META-TRANSFORM-001; META-QUOTED-001; DIST-001 (distribution integration) |
| 4 / M5 | [SMART-FFI-001](slices/SMART-FFI-001.md) | M | META-BUILD-001; FFI-SYMBOL-LINK-001 |

### Early useful derive delivery

DERIVE-001 remains Era 1; META-DERIVE-001 owns its Era 2 replacement and deletion.
Clone keeps CORE-CLONE-BACKING-001 as its own prerequisite; unsupported internal
views reject rather than receiving privileged rebasing. TEST-001 remains Era 1;
META-DISCOVERY-001 replaces its compiler discovery/marker with ordinary typed
metadata and a reflective runner, preserving containment and CLI behavior.
TEXT-CONST-001 supplies literal text only; META-MEMORY-001 supplies computed data.
M1 source-deleted tests are required even while the broader DIST product is parked.

## M1 feasibility and cost gate

META-EVAL-001 proves the reentrant request/verified MIR path first. Its scalar
vertical may land before logical memory and companion breadth, but M1 is only
complete after META-MEMORY-001 and META-COMPANION-001 close all five demonstrations.
Freeze a reference host/configuration, workloads, numeric time/memory/output and
companion-size ceilings before implementation measurements. Record raw samples,
input hashes, no-Meta overhead, cold/warm work and exact invalidation counts.
If the architecture cannot meet those budgets, repair its owning mechanism before
M2–M5 breadth. No speculative JIT or parallel evaluator is part of this plan.

## Shared acceptance matrix

These are future executed requirements. Each slice's acceptance selects its
surface and retains the corresponding negative and interaction cases. No docs
receipt promotes the implementation ledger. Relevant primitive inventory entries
are added only with a real semantic reason and verified implementation.

| Owner / invariant | Discriminating positive, negative and interaction cases |
| --- | --- |
| One evaluator | Same ordinary helper at runtime/compile time; target-width arithmetic/overflow; branches and short-circuit; typed failure/catch; cleanup; source-deleted helper; executed forbidden operation rejects |
| Constant admission | Repeated Copy reads; move-only rejection; static and scratch views nested in records; list of names sliced from text; shared/subspan backing; raw address/handle hidden in a Copy field; Freeze validates every reachable edge |
| Structural identity | Equal separately allocated schemas and equal subspans give one type; field reorder/value/nominal-type changes differ; custom Eq cannot alter identity; target-sized values; cycles and excluded values reject; source-free canonical replay |
| Stage boundaries | Code/Type-returning helper chains work; static field and text leave the enclosing call runtime; runtime argument into CTFE rejects; nested quotes; mixed-stage rejection and explicit lift; runtime local in a late splice rejects |
| Static controls | Empty/single/large sequence; chosen branch only; invalid unselected syntax still rejects; all list categories; duplicate names/labels; runtime break/continue with cleanup; generated match exhaustiveness and constructor completeness |
| Places and authority | Single base evaluation; Look/Change/Take; sealed/opaque construction; partial moves; nested and zero-sized fields; foreign handle rejection; union tag change while a payload loan lives; tuple authority |
| Staged contracts | Effects/allocation/suspension solely in a static loop; empty instance does not imply pure contract; conservative bound or required annotation; narrow ceiling violation; source-free same envelope; ordinary generic definition errors remain early |
| Conformance selection | Pending is not true/false; conditional Box[NoEq] rejects; unrelated Eq query within Debug succeeds; exported/open interface branching rejects; closed owner-local branching; failed derive never caches success |
| Requirement synthesis | Concrete and symbolic fields; skipped/phantom field; recursive and mutually recursive derives terminate; declared subsumption only; unrelated new conformance does not weaken public requirements |
| Macro evaluation | Simple Assert observes move-only Eq values once; side effects and short-circuit retained; duplicated Code evaluates twice or fails ownership; caller temporary-name collision; malformed input; explicit fallible-generator propagation |
| Control hygiene | Caller return/break/continue/failure through inserted cleanup; body-provider return binds owned destination; function inside quote binds itself; caller return moved into a new closure rejects; added handler cannot capture an already-bound exit |
| Code contexts | Raw fragment with caller locals; expected-type-dependent literal without context rejects semantic query; symbolic generic expression; unknown generated name; declaration Code without destination; same Code inspect/insert identity; incompatible reinsertion rejects |
| Quote patterns | Trivia/parentheses normalization; different same-spelled identity; casts/try/await/take preserved; member spelling insufficient for semantic rewrite; binder alpha-matching; fallback; original-tree traversal and no recursive visitation of replacement |
| Generation graph | Source type referencing independently generated field type; member-generated shape waits; complete-own-set cycle; explicit Code chaining; unknown producer cycle trace; generated attrs finite/budgeted; query/thread order independence |
| Transform chain | Bodyless provider and second wrapping transform; fixed signature/requirements/modes; recomputed relations and effects; explicit ceiling rejection; module target snapshot includes eligible generated helper once; generator self-dependency rejects |
| Final rules | NoHeap observes transitive allocation added by a transform; queries on target input vs final body distinguished; own-final-fact transform cycle; failed check prevents publication |
| Quoted closures | Same signature/opposite predicates; repeated instances of one site; enclosing generic substitutions; Look observes later mutation, explicit Copy snapshots; escaping borrowed capture rejection; mode enforcement; forged Quoted evidence rejection |
| Provider semantics | SQL translation against an independent runtime oracle; nullability, overflow, widths, strings, short-circuit and failure mismatches map exactly or reject; runtime capture values never enter translation cache identity |
| Inputs and build | Declared file changes, missing file, directory membership, symlink escape; logical caller location; target/features invalidation; dependency input read rejects; tools with real isolation vs explicit unrestricted opt-out; atomic output on failure |
| Source-free and cache | Source removed; missing/corrupt companion rejects; same output/errors cold and warm; stale/forged authority; private body inaccessible despite executable companion; input, negative fact and body-only changes invalidate; cached budget enforcement |
| User/Std parity | Eq/Hash/Ord/From/Debug/JSON generated through ordinary APIs; user derive and privileged builtin cannot differ; Clone's internal-view rebasing and failure cleanup need the ordinary proof or reject; old production path removed after parity |

**Learning gate.** With only the [introductory model](../language/metaprogramming.md#const-decide-it-now), a Buk programmer should
be able to (1) build a const table with an ordinary helper, (2) write fieldwise
serialization without quotes, (3) author a small derive, and (4) explain why
the simple Assert and Timed examples preserve evaluation and exits. If these
tasks require knowledge of MIR, compiler scheduling or an AST class hierarchy,
the common path has failed even if all implementation tests pass.

**Cost gate.** Record generator execution, expanded code size, peak memory,
companion size and cold/warm invalidation on the actual portfolio. Budgets cover
recursive queries and emitted output as well as evaluator instructions. No
zero-cost claim follows from resemblance to handwritten syntax.
