# Generator iterators: implementation and modernization

Accepted future amendment, 2026-09-16. Gate CORE-GENERATOR-001; canonical
semantics: [generator iterators](../language/generators.md). No parser, compiler,
Std or native evidence is claimed by these documents. The owner explicitly
requested generator/yield after reviewing the adapter boilerplate.

Amended by decisions IT6, IT8, IT9 and IT10 (ratified by the owner on
24 September 2026, see the [decision log](../development/decision-log.md)).
Std adapters first return `opaque Iterator[...]` results (ITER-ADAPT-001, after
[OPAQUE-RESULT-001](slices/OPAQUE-RESULT-001.md)) and migrate their bodies to
generators in [CORE-GENERATOR-001](slices/CORE-GENERATOR-001.md), the first item
of Era 2. Iteration is fused (IT9), so `yield next`, the nonterminal-failure
boundary, parked-candidate abandonment for forwarded failures and the matrix
cells below that test recovery after failure ("source/predicate failures then
recovery") or treat fused None as a defect ("Accidental fused None") are
superseded: adapter bodies are ordinary `for`/`yield` loops with `try`.
Adapter errors compose as failure sets (IT1–IT5), which supersedes the
constraint-pair signatures in the prospective source below; private generators
may write bare `fails` (IT4); transforming callbacks take the item (IT10).
CORE-GENERATOR-001 rewrites this plan accordingly.

## Placement and scope

Preserve S13 closure, S14 early exits, finite scalars/bits/flags, ranges and the
bounded OPT-GEN-001 ordinary optimized-build lane. During subsequent language
completion, qualify ordinary generic/static opaque results and their complete
associated/backing/cleanup/import contracts, then implement this lane. It must
precede the generator-based Iterator modernization and any generator-specific
optimization campaign. Do not force the whole Meta program, named opaque syntax
or full Runtime breadth ahead of it. Suspending Next requires the relevant
already-owned async/runtime containment contracts and actual native evidence.
Assign a slice number at dispatch from the published predecessor, not here.

One integrated language lane owns syntax, semantics, lifecycle, lowering,
projection, diagnostics and a small real adapter migration. Do not publish
syntax-only generators with unimplemented cleanup/import behavior. Broader Std
algorithms, collections and OS API modernization remain the separately scoped
future program requested by the owner.

## Implementation order and ownership

1. **Opaque prerequisite closure.** Repair the general opaque result owner,
   associated projections, generic/default and ordinary callable opaque-result
   identity/projection, finite layout,
   cleanup/backing and authenticated body capsules. Current investigation found
   bounded refusals SEM182/SEM188/SEM189 in FunctionSignatures.prepareResultType,
   DeclarationContracts.admitOpaque and MemberBinding.completeOpaqueReturn;
   TypeSyntaxBinding also has SEM179 outside verified static return positions;
   recheck these at dispatch. Solve their actual contracts, not generator-specific
   exemptions. Qualify ordinary non-generator consumers first.
2. **Typed source contract.** Extend the existing FunctionSyntax/declaration
   owner with a generator contract and yield statements. Keep factory versus
   Next failures/execution separate from initial binding onward. Require block
   bodies; diagnose invalid result/yield/control contexts. Construct the hidden
   ordinary Next and conformance through sealed Iterator inference.
3. **State and ownership.** Introduce resumable iterator continuations in typed
   HIR/MIR, using existing ownership, relation and cleanup owners. Authenticate
   capture acquisition, NotStarted, parked, pending Next and Done transitions.
   No hidden heap, async coloring, universal drop flags or resource finalizers.
   Implement yield-next's nonterminal typed-failure boundary explicitly.
4. **Projection, execution and tooling.** Round-trip contracts and body capsules
   source-free before broad Std migration. Reuse the existing async ABI for a
   pending Next, prove Direct scheduling erasure, and preserve iterator state.
   Add source mapping, explain output, formatter syntax and compiler-service
   facts; CLion/debug UI consumes these facts rather than reconstructing them.
5. **Equivalent consumer and closure.** Migrate one real adapter family only
   after differential outcome/callback/cleanup evidence. Preserve resource and
   lending cases admitted by that point, keeping explicit contracts where
   required. Remove replaced adapter structs and forwarding-only helpers in
   the same change. Keep manually authored Iterator available for state/layout
   control and genuinely unrepresentable generator contracts; do not leave two
   production implementations of one migrated adapter.

Before edits, trace one concrete consumer end to end through source, binding,
HIR, MIR, projection and native execution. After repeated or migrating failures,
write the violated invariant and earliest wrong producer fact, examine sibling
paths, and change the hypothesis before editing. Do not patch one diagnostic
after another or relax exact-contract verifiers to finish the slice.

## Prospective source after modernization

These are future declaration/body shapes, not executable examples today. Item
handling below illustrates the existing obligation-free/Copy input-item road;
it is not blanket evidence for resource items, arbitrary callback backing or
partition relations. Generator admission still verifies concrete item transfer,
captured policy, body-local cleanup and returned backing. MustDrop output
temporaries transfer at yield under the ordinary rules. Do not silently change
an observing callback to Take to make a resource example pass.

No source Copy trait or implicit item-discharge policy is added. As with the
current generic adapters, each concrete application must pass existing
specialization ownership/cleanup checks. These declarations are the bounded
target for their currently admitted Copy input road, not a promise that every
Iterator instantiation is legal. Source and callback Discharge parameters do
not discharge individual items. Reject resource-item applications whenever the
observing Map callback, Filter rejection, or predicate-failure parking path
leaves an item obligation without an existing explicit discharge route.

The protocol remains the same. Default generators replace the three adapter
structs, separate conformances and trivial Invoke wrappers. Explicit capture
policies use existing using/default-noop selection; they need not add call-site
arguments for verified obligation-free sources and callbacks. Public failure
constraints remain real contracts and stay visible.

```buk
export interface Iterator
{
    type Item;
    type Error = Never;

    relation ItemRelation = .Independent;
    func Next(change self): Option[Self.Item] fails Self.Error suspends
        [applies(Self.ItemRelation, result.Some, self)];

    func Map[Item, CallbackError, Error](
        take self,
        take transform: (func change(Self.Item): Item fails CallbackError),
        using sourceDischarge: Discharge[Self],
        using transformDischarge: Discharge[(func change(Self.Item): Item fails CallbackError)],
    ) yields Item fails Error
        requires Error: From[Self.Error], Error: From[CallbackError]
    {
        loop
        {
            yield next match (await self.Next())
            {
                .None => .None,
                .Some(item) => .Some(transform(item)),
            };
        }
    }

    func Filter[CallbackError, Error](
        take self,
        take keep: (func change(Self.Item): bool fails CallbackError),
        using sourceDischarge: Discharge[Self],
        using keepDischarge: Discharge[(func change(Self.Item): bool fails CallbackError)],
    ) yields Self.Item fails Error
        requires Error: From[Self.Error], Error: From[CallbackError]
    {
        loop
        {
            let candidate = await self.Next() catch
            {
                error =>
                {
                    yield next fail take error;
                    continue;
                },
            };

            if candidate is .Some(item)
            {
                let accepted = keep(item) catch
                {
                    error =>
                    {
                        yield next fail take error;
                        continue;
                    },
                };

                if accepted
                {
                    yield item;
                }
            }
            else
            {
                yield next .None;
            }
        }
    }

    func MapError[Error](
        take self,
        take convert: (func (take Self.Error): Error),
        using sourceDischarge: Discharge[Self],
        using convertDischarge: Discharge[(func (take Self.Error): Error)],
    ) yields Self.Item fails Error
    {
        loop
        {
            yield next (await self.Next() catch
            {
                error => fail convert(take error),
            });
        }
    }

    func Collect[Error, D](
        change self,
        using discharge: D,
        in storage: Allocator,
    ): List[Self.Item] fails Error suspends
        requires D: Discharge[Self.Item],
                 Error: From[Self.Error], Error: From[AllocError]
    {
        return await CollectIntoList[Self, Error, D](change self, discharge: discharge, in: storage);
    }
}
```

Filter deliberately forwards source and predicate failures before continuing
at the next call, and skips rejected items iteratively within the current call.
It preserves source order, one callback per candidate and no callback on None.
No recursive rejection helper or invented value-returning loop is necessary.
For resource input items, failed predicates and rejected candidates require
explicit disposal; the above Copy illustration is insufficient and cannot be
used to claim that coverage. The dispatch consumer must reconcile the actual
then-current S13 contracts rather than assume this sketch exhausts them.
In particular, forwarding a predicate failure parks the current candidate until
resumption: an owning candidate requires a complete abandonment plan at that
point, not just a promise to clean it on the next call.

Collect stays an ordinary terminal operation. Its reserve-before-Next and
partial-destination/residual-source failure/discharge behavior must remain
unchanged; a naive for/Add rewrite can change the consumed prefix on allocation
failure. Omitted generic arguments disappear only where the existing principal
inference rules determine them. Callers generally see the same
`source.Map(callback).Filter(predicate)` road, with explicit Error/storage/
policy arguments where their real contract requires them.

## Acceptance matrix

| Surface | Positive/runtime oracle | Required counterexamples and boundaries |
| --- | --- | --- |
| Declaration and control | Named free, inherent and default bodies; normal loops/branches; fresh independent calls | yields with return type, extern/meta/bodyless/expression/conformance body; value-return; out-of-scope/nested yield; yield in yield-next operand |
| Laziness and order | Factory evaluates captures once, no body/callback before Next; exact source/callback/conversion event log | Failing argument before entry, never-started frame; duplicated/reordered evaluation; construction allocation |
| Outcome continuation | Some, None, error, Some from a scripted source; same sequence through Map/MapError and equivalent manual implementation | Accidental fused None; repeated failed callback; wrong terminal fail cleanup; multiple Next after Done |
| Filter | Empty/all accepted/all rejected; long rejected prefix in bounded stack; source/predicate failures then recovery | Callback on None, duplicates, skipped accepted value, recursion, resource rejection without policy |
| Failure domains | Omitted Never/identity merge; explicit one direct From; MapError conversion timing | Heterogeneous omitted merge, ambiguous/ineligible/transitive From, enclosing fails or expected result selects Error, borrowed frame error |
| Capture and local resources | Exact counters for never-started/parked/terminal/failure/Panic cleanup; partial init; transfer out; LIFO; owned provider outlives dependent payload cleanup | Missing policy, unknown callback env, stale no-op cache, replacement with owned env, policy lifetime escape, provider cleaned too early, dependency cycle, duplicate/omitted cleanup |
| Loans and relations | Shared/exclusive lend, exact external backing, preserved callable relations, authenticated fresh partition | Repeated mutable yield/reset, next-call invalidation, frame move/release with live item, hidden self-reference, fabricated Independent/Disjoint |
| Execution and cancellation | Direct Next; real pending suspending Next; cancel/drain then cleanup; no async overhead in Direct | Reentry/concurrent Next, pending free, NoSuspend value parked, cross-thread violation; Trap is not caught/unwound |
| Layout and lowering | Finite inline frame; state transition/cleanup trace; no allocation at factory; original source locations | Infinite recursive layout, forged continuation/failure disposition, state/capture mismatch, universal destructor fallback |
| Generic and distribution | Generic opaque/default-selected Next; inferred named factory function value with exact opaque result identity; source-deleted fresh-process consumer with matching native behavior | Wrong associated/error/relation identity, missing resume capsule, forged cleanup/policy/layout, default/inherent mismatch, unqualified opaque callable escape, consumer source rebind |
| Tooling | Stable formatter output, factory/Next hover/explain, yield/await/cleanup mapping, opaque contract API diff | Semantic changes hidden by formatting, misleading factory failure, locals reported live after transfer, missing source target |

Use deterministic event traces and resource counters, not compile-success-only
tests. Distinguish Windows native behavior from Linux cross-target qualification;
only claim Linux execution when actually run. Exercise ZST, generic substitution,
source-free and malformed HIR/MIR/projection paths where the new representation
crosses those boundaries. Reuse existing test domains/harness; do not build a
parallel generator test runner. Keep fixtures finite and explain each negative
oracle, including the previously accepted companion case it must not reject.

Include the explicit loop/abandonment oracle: ordinary for stops on a forwarded
nonterminal None while an explicitly retained generator remains resumable;
abandoning it at that point discharges residual captures and reached body scopes
exactly once. Loop termination must neither exhaust the frame by invention nor
silently skip its ownership obligations.

Three independent end-of-slice reviewers attack: (1) syntax, binding and complete
failure/outcome semantics; (2) capture/loan/resource lifecycle and cancellation;
(3) opaque identity, lowering, imports, tooling and evidence integrity. Each
also checks specification alignment, strategic fixes, unnecessary intrinsics/
shims and adversarial test adequacy. Consolidate and verify findings, fix the
owning mechanism, add regressions and obtain final rechecks. Publish only with
the strict review attestation, matching terminal S3 and normal harness receipt.

## Design-review reconciliation

Three independent Luna design reviews were read and reconciled before this
amendment. Their old-ban objections are resolved by the owner's explicit new
request, not treated as implementation evidence. The lifecycle review correctly
identified never-started cleanup and callable policy gaps; the final contract
requires exact construction-time coverage. Its suggestion that all anonymous
opaque results need source-level named opaque was narrowed to actual stored-
name consumers. The syntax review correctly identified the factory/Next split
and current opaque refusal sites. Its initial terminal yield-next proposal was
rejected because it changes existing adapter behavior; its recheck accepted
nonterminal forwarding. The error review confirmed the three-outcome forwarding
and unchanged local Error law. Direct erasure means async machinery only; no
reviewer's wording permits erasing required persistent iterator state or adding
universal drop flags. These are design reviews, not compiler clearance.
