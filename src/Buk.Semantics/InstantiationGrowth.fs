// What this file is:
// InstantiationGrowth owns the one rule that rejects unbounded generic instantiation (GR1).
// What it does:
// Records, for every instantiation a demand creates, the instantiation that demanded it, the
// generic use site that did and the size of its arguments, and finds the earlier instantiation
// of the same use site on that chain whose arguments were strictly smaller.
// Why and how:
// Buk monomorphizes every generic, so a use site that re-enters itself with a strictly larger
// argument repeats a non-trivial substitution and never terminates; one that re-enters with an
// equal argument is memoized by the application index. Type applications use the same ledger
// (RS6): a materialization demands the applications of its substituted members, and a
// template member that re-enters its own template with strictly larger arguments is SEM080.
// The parent links also carry an application's source request syntax to the applications
// its materialization demanded. Size is the weighted number of distinct
// type identities reachable from the arguments (a constant also weighs its magnitude), computed
// with caller-supplied components. The binder's
// application closure and the source-free capsule closure both consult this ledger, so the
// source and source-free routes apply the same rule. The ledger never allocates identities.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base

/// Where a type application was demanded, for GR1 over type applications (RS6). A
/// template member's site names the declaring template, the member's index (fields, then
/// case payloads in declaration order; an opaque type's representation is member 0) and
/// the template of the demanded application, so a re-entry is compared only with applications of the
/// same template demanded by the same member. A request outside a template member never
/// matches an ancestor.
type internal TypeApplicationSite =
    | SourceTypeRequest
    | TemplateMemberSite of declaration: TypeId * member': int * template: TypeId

[<RequireQualifiedAccess>]
module internal InstantiationGrowth =
    type Entry<'Instance, 'Site> =
        { Parent: 'Instance option
          Site: 'Site
          Size: int64
          Arguments: TypeId list }

    type Ledger<'Instance, 'Site when 'Instance: equality and 'Site: equality> =
        private
            { Entries: LayerMap<'Instance, Entry<'Instance, 'Site>>
              Reported: LayerSet<'Site> }

    /// A ledger whose writes the binder's frames journal (`LayerScope`).
    let createIn scope : Ledger<'Instance, 'Site> =
        { Entries = LayerMap(scope, Dictionary())
          Reported = LayerSet(scope, HashSet()) }

    /// The worker-private ledger over the canonical ledger's forked stores (T5.2).
    let fork (scope: LayerScope) (ledger: Ledger<'Instance, 'Site>) : Ledger<'Instance, 'Site> =
        { Entries = scope.Forked ledger.Entries
          Reported = scope.Forked ledger.Reported }

    let create () : Ledger<'Instance, 'Site> = createIn (LayerScope())

    // The weighted count of distinct identities reachable from the arguments. A growing
    // chain adds a new identity (or a larger constant) at each step, so the measure grows
    // strictly; type graphs are finite, so the walk ends without a ceiling.
    let size (children: TypeId -> TypeId list) (weight: TypeId -> int64) (arguments: TypeId list) =
        let seen = HashSet<TypeId>()
        let pending = Stack<TypeId>(arguments)
        let mutable total = 0L

        while pending.Count > 0 do
            let current = pending.Pop()

            if seen.Add current then
                total <- min (total + weight current) (System.Int64.MaxValue / 2L)

                for child in children current do
                    pending.Push child

        total

    let record (ledger: Ledger<'Instance, 'Site>) instance parent site size arguments =
        ledger.Entries.TryAdd(
            instance,
            { Parent = parent
              Site = site
              Size = size
              Arguments = arguments }
        )
        |> ignore

    // The nearest earlier instantiation of `site` on the demand chain that ends at `caller`
    // whose arguments were strictly smaller than `size`, with the sites of the growing cycle
    // (the chain from `caller` up to that instantiation, and `site` itself).
    let tryGrowingAncestor (ledger: Ledger<'Instance, 'Site>) (caller: 'Instance option) (site: 'Site) size =
        let visited = HashSet<'Instance>()
        let cycle = ResizeArray<'Site>([ site ])
        let mutable current = caller
        let mutable found = None

        while found.IsNone && current.IsSome && visited.Add current.Value do
            match ledger.Entries.TryGetValue current.Value with
            | true, entry ->
                cycle.Add entry.Site

                if EqualityComparer<'Site>.Default.Equals(entry.Site, site) && size > entry.Size then
                    found <- Some(entry, Seq.toList cycle)

                current <- entry.Parent
            | _ -> current <- None

        found

    let tryEntry (ledger: Ledger<'Instance, 'Site>) instance =
        match ledger.Entries.TryGetValue instance with
        | true, entry -> Some entry
        | _ -> None

    // The demand chain above `instance`, nearest first, excluding `instance`.
    let ancestors (ledger: Ledger<'Instance, 'Site>) (instance: 'Instance) =
        let visited = HashSet<'Instance>([ instance ])
        let chain = ResizeArray<'Instance>()
        let mutable current = tryEntry ledger instance |> Option.bind _.Parent

        while current.IsSome && visited.Add current.Value do
            chain.Add current.Value
            current <- tryEntry ledger current.Value |> Option.bind _.Parent

        Seq.toList chain

    // One diagnostic per growing cycle: true when none of its sites was reported before.
    let claimReport (ledger: Ledger<'Instance, 'Site>) (cycle: 'Site list) =
        let fresh = cycle |> List.forall (ledger.Reported.Contains >> not)
        cycle |> List.iter (ledger.Reported.Add >> ignore)
        fresh
