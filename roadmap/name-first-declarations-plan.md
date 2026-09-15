# Name-first declarations — CORE-DECLARATIONS-001

Accepted 14 September 2026 following the owner's declaration-consistency
proposal (P16). This supersedes the earlier decision to retain type-first
parameters/fields as the final source target. Current source remains type-first
until the atomic migration publishes. [The roadmap](roadmap.md) schedules this
as **S12**, after S11, test-suite integration and the owner-prioritized
[compiler-throughput gate](development-throughput-plan.md); callable relations/resource lending moves to
S13. The [grammar](../language/grammar.md#name-first-declaration-target) owns exact
future productions. No syntax implementation is claimed by this plan.

N2/N3's later sealed/inline-opaque/named-static-opaque forms use the resulting
name-first slots but are not part of S12. The
[N1–N12 assessment](claude-follow-up-reassessment-2026-09-14.md) also rejects a
consuming-method rename sweep; migration preserves API names and semantics.

## Decision

Named value slots put the name before its type. Role and authority modifiers
remain prefixes; use-site labels remain `label: value`. Types still infer
where already permitted. This is a consistency choice, not a claim that a
reader study has proved a reduction in errors.

```buk
// Accepted target fragment; not current parser admission.
export func Publish(
    document: Document,
    change journal: Journal,
    take draft: Draft,
    in storage: Allocator,
    using discharge: Discharge[Entry],
): EntryId fails JournalError;

struct Frontier[T, P]
{
    Policy: P;
    Items: [Slot; GraphNodeCount];
    Length: usize;
}
```

| Named declaration | Final target |
| --- | --- |
| Ordinary parameter | `value: T`, `change value: T`, `take value: T` |
| Storage destination | `in storage: Allocator` |
| Lexical capability | `using capability: C`; existing explicit authority becomes `using change capability: C` or `using take capability: C` |
| Field / named union payload field | `Field: T`, retaining applicable defaults/attributes and delimiters |
| Static / foreign static | `unsafe static var value: T = expression;`; preserve existing extern/unsafe/mutability rules |
| Typed closure parameter | `\|change state: Counter\| ...`; `\|state\| ...` still infers |
| Named callable input | `func key(item: T): U` or a first-class signature containing `item: T` |
| Grouped callable-valued parameter | `take handler: (scoped func(Event): Result)`, preserving its actual scope/invocation contract |
| Let/var/const | Existing name-first spelling, with existing optional/required type rules |

Self/change self/take self remain implicit receiver declarations. Callable
declaration shorthand remains `func key(...): U`, just as a named function does;
its named inputs become name-first. No colon/type is forced onto names that
already have an implicit type. Anonymous callable slots `func(T): U`, tuple
types and positional union payload types `Some(T)` declare no value name and
stay type-only. Type/interface/function/associated-item declaration keywords,
generic binders, captures, patterns, constraints and return/failure clauses keep
their existing meanings and syntax.

Call sites, positional arguments, named labels, product initialization and
patterns remain unchanged: `Decode(bytes, in: arena)`, `change journal`,
`take draft`, `Header { Magic: magic }`. No parameter/field rename or call-label
change accompanies the rewrite.

StorageDestination and UsingCapability remain semantic parameter roles,
orthogonal to Look/Change/Take passing modes. Moving the colon does not merge
those roles, create allocator search or strengthen authority. There is still one
forwarded destination and lexical using-parameter resolution only.

## Corrections to the proposal's premises

The mixed ordering is real. Initializer presence is not today's rule:
defaulted fields/parameters are still type-first. Local `using files = ...`
is not current Buk syntax and this change does not add it.

Lossless syntax helps preserve comments and source identity, but a formatter
cannot alone update parser admission, binding assumptions, diagnostics, generated
source, foreign emitters, snippets embedded in tests, or projection/source maps.
The existing parser's closure parameter record has mode/name and no type field;
typed closure examples are designed breadth, not an already working form that
can simply be reordered.

This is best done before more public source is distributed. It is not literally
impossible later, but a later change would need an external compatibility and
migration policy. Buk has not authorized permanent dual syntax, editions or a
compatibility parser for this work.

## S12 scope and implementation order

One fresh GPT-5.6 Sol Medium worker owns the complete migration and publication.
S11 must first publish and stop; it does not start rewriting its own source.
Do not combine the syntax migration and all resource/lending work in one worker.

1. **Inventory and capture the existing contract.** Read the current source
   standard and canonical syntax/role/callable owners. Enumerate all active
   repository-owned Buk source, manifest target roots, F#-embedded source tests,
   code generators/formatters, diagnostics/repair renderers, foreign import/export
   output and current instructional/design examples. Include new S11 files.
   Retain real representative before/after binding/public-contract evidence.
   Do not regenerate historical compiler-refactor source inventories.
2. **Prepare syntax-directed migration while old syntax is available.** Reuse
   the existing lossless parser, canonical edit application, source fingerprints
   and normal repository command route. Map embedded snippets back to their
   actual owning literals. Preserve comments, attributes, modes, defaults,
   generic types, names/labels and execution/failure/storage contracts. Report
   unparseable or stale/overlapping input rather than guessing with regex.
   Private one-time migration preparation is permitted; no second production
   parser or permanent old-syntax formatting mode survives publication.
3. **Change the canonical declaration parser and consumers once.** Preserve
   existing admission limits for defaults/attributes and unrelated declarations;
   mention in a grammar production alone does not authorize their broader
   implementation. Ordinary,
   storage and using parameters; fields and variant fields; statics; named
   callable inputs and explicit typed closure parameters share the final
   name/type rule. Preserve declaration-shaped callback scope and outer-mode
   versus invocation-mode distinctions. Typed closure annotations constrain
   the existing principal expected-contract inference and diagnose conflicts;
   they do not introduce overload search or mandatory annotations.
4. **Apply the complete source/tooling migration.** Update every active source,
   generator, test, diagnostic example, canonical owner, reference, AGENTS and
   skill instruction. F# host syntax stays F#; only its embedded Buk and relevant
   compiler implementation change. Generated C headers remain C and retain their
   ABI; generated Buk wrappers adopt the new Buk declaration syntax. Immutable historical reports/receipts and
   archived migration evidence keep their original source and are clearly
   historical, not current teaching. Current forward-looking examples migrate.
5. **Verify and publish once.** Use the compiler-changing root profile selected
   from the actual dependency/trigger inventory; never foundation for production
   parser work. Group changes before focused checks, settle the whole slice,
   attest updated standards under deferred-combined policy, run one successful
   matching S3 and publish through the harness. Send the coordinator the exact
   completion handoff and stop. No per-helper releases or review agents.

## Acceptance matrix

| Boundary | Required evidence |
| --- | --- |
| Grammar/recovery | Ordinary/mode/using/storage parameters; fields/defaults/attributes; named variant fields; statics/extern statics; named and anonymous callable inputs; nested callable/array/generic types; malformed/missing colons and incomplete editor input |
| Closure inference | Omitted types/modes remain principal; explicit type/mode matches and conflicts; return/generic context; capture/body authority unchanged; no implicit Copy/Clone/Take escalation |
| Source migration | Complete active source/target/generator/test/example inventory; no ordinary acceptance of old typed declarations; comments and token origins preserved; idempotent output and stale-edit refusal |
| Semantic equivalence | Names, call labels, parameter roles/modes/defaults, field order/layout, failure/execution, relations/access, cleanup and source-order evaluation unchanged for rewritten existing programs |
| Projection/tooling | Normalized public contracts and semantic API meaning unchanged for pure rewrites; source fingerprints/origins and required syntax/cohort identities updated honestly; source-free named/generic/callable/storage consumers pass |
| Native product | Existing Std/Runtime/Rift/Weave and representative foreign/generated consumers compile/run on the supported Windows/Linux lanes; qualification is distinguished from native execution |
| Final source contract | Canonical grammar, standards, Normal Buk and future API examples teach only the new form; inferred locals, untyped closures, receivers and unchanged call sites remain concise |

Diagnostic/source-map coordinates may change and are verified against the new
text. Do not demand byte-identical artifacts where source origins or compiler
cohort legitimately change, or hide semantic API drift under a syntax label.

S13 then completes CORE-CALLABLE-RELATION-001 and resource/lending materialization
using this final named-input surface. Bits, ranges, validated aggregate syntax,
explicit platform authority and all later public API work inherit it. The
restricted-if human gate, explicit resource policy and strict numeric rule
remain unchanged.
