// What this file is:
// The registry of MIR phase-chain passes (PERF-IDENTITY-001 T4.8, rulings R73 and R102): ordered,
// registered, endomorphic passes at one MIR phase, each an admitted transform whose Paranoid
// verification hook runs after it.
// What it does:
// Declares a pass (its name, the verifier check that follows it, the phase it rewrites at, and its
// transform: a whole-program rewrite or a per-function rewrite with declared reads), and applies
// one pass to a body. A per-function pass may be cached: each function's output is then a
// `<Pass>(function)` query product of the request's MIR families, keyed by the compile unit, the
// function's stable key and a hash of its input and of every row it declares it reads.
// Why and how:
// Future optimization passes (inlining, constant propagation, devirtualization) must be one
// registration, not a new scheduler (R73). The typed admission transitions (instantiate,
// specialize, primitive) stay where they are; a chain is a list of passes at one phase, and the
// ready chain (at CodegenReady, after Primitive) is the first instance. A slot at another phase,
// for example Specialized or SemanticGeneric, is one more list of passes at that phase applied by
// `apply` inside that transition, before its own verification (R102 b). Interprocedural reads
// follow the CGSCC rule (R102 c): functions are rewritten bottom-up by call-graph SCC; a function
// reads a callee's output of the same pass only when the callee's SCC is complete, a member of its
// own SCC through the pass's input, and any other read (a caller, or a function in an SCC not yet
// rewritten) is a compiler invariant failure. A cached product whose rewrite read a row it did not
// declare is transient (ruling R95), so a key never omits an input.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

/// What a per-function pass reads of another function's row: its contract (the row without
/// blocks) or its whole body; the product kind of the dependency (R73 b).
type MirChainView =
    | ChainContract
    | ChainBody

/// A per-function rewrite: the rows it declares it reads (the cached product's key binds them),
/// whether it reads across functions at all (then functions run bottom-up by SCC), whether its
/// outputs are cached query products, and the rewrite itself, given the work check and the reader
/// of other functions' rows.
type MirFunctionPass =
    { Reads: MirFunction -> (FunctionId * MirChainView) list
      Interprocedural: bool
      Cached: bool
      Rewrite: (unit -> unit) -> (FunctionId -> MirChainView -> MirFunction option) -> MirFunction -> MirFunction }

/// A registered transform: a whole-program rewrite, or a per-function one.
type MirChainTransform =
    | ProgramPass of ((unit -> unit) -> UncheckedMir -> Result<UncheckedMir, string>)
    | FunctionPass of MirFunctionPass

/// One registered pass: its name (its work segment and product family), the verifier check that
/// follows it (the Paranoid hook, skipped by Production, recorded by Shadow), the phase it rewrites
/// at, and its transform.
type MirChainPass =
    { Name: string
      Check: string
      Phase: MirPhase
      Transform: MirChainTransform }

[<RequireQualifiedAccess>]
module internal MirPhaseChain =
    /// The ready chain, after Primitive: codegen-ready first. Its rewrite is a cheap per-function
    /// map, cheaper than hashing its input, so it declares itself uncached.
    let ready =
        [ { Name = "codegen-ready"
            Check = "CodegenReady"
            Phase = CodegenReady
            Transform =
              FunctionPass
                  { Reads = fun _ -> []
                    Interprocedural = false
                    Cached = false
                    Rewrite = fun check _ function' -> MirTransforms.codegenReadyFunction check function' } } ]

    let private header (function': MirFunction) = { function' with Blocks = [] }

    let private view kind (row: MirFunction option) =
        match kind with
        | ChainContract -> Option.map header row
        | ChainBody -> row

    // The functions in rewrite order: list order, or bottom-up by call-graph SCC.
    let private order (pass: MirFunctionPass) (body: UncheckedMir) =
        if not pass.Interprocedural then
            [ body.Functions |> List.map _.FunctionId ]
        else
            let definitions =
                body.Types
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let ids = body.Functions |> List.map _.FunctionId |> Set.ofList

            let successors =
                body.Functions
                |> List.map (fun function' ->
                    function'.FunctionId,
                    MirFacts.functionFunctionTargets ignore definitions Map.empty function'
                    |> List.filter ids.Contains
                    |> List.distinct)
                |> Map.ofList

            GraphComponents.components (body.Functions |> List.map _.FunctionId) (fun id -> Map.find id successors)

    // One function's rewrite as a cached product: the key binds the function and every row it
    // declares it reads; an undeclared read makes the product transient.
    let private cachedRewrite (work: MirWork) unit name (pass: MirFunctionPass) read (function': MirFunction) =
        let declared = pass.Reads function'

        let input =
            lazy
                (StructuralFingerprint.ofValue (
                    name,
                    function',
                    declared |> List.map (fun (target, kind) -> target, kind, read target kind)
                 )
                 |> ContentHash.value)

        work.Families.Product(
            (fun () ->
                name
                + ":"
                + unit
                + "/"
                + FunctionKeys.digest function'.StableKey
                + "@"
                + input.Value),
            (fun () ->
                work.Families.Count(name + "-functions")
                let made = HashSet<FunctionId * MirChainView>()

                let recording target kind =
                    made.Add((target, kind)) |> ignore
                    read target kind

                let output = pass.Rewrite work.Check recording function'

                if made |> Seq.exists (fun read -> not (List.contains read declared)) then
                    work.Families.MarkTransient()

                output),
            (fun _ -> ContentHash.ofString input.Value)
        )

    let private applyFunctions (work: MirWork) unit name (pass: MirFunctionPass) (body: UncheckedMir) =
        let inputs =
            body.Functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let outputs = Dictionary<FunctionId, MirFunction>()

        for scc in order pass body do
            let members = Set.ofList scc

            // The CGSCC rule (R102 c): a completed callee SCC through its output, the own SCC
            // through the pass's input, even for a member already rewritten; anything else is
            // an invariant failure.
            let read target kind =
                if members.Contains target then
                    view kind (Map.tryFind target inputs)
                else
                    match outputs.TryGetValue target with
                    | true, output -> view kind (Some output)
                    | false, _ when not (inputs.ContainsKey target) -> None
                    | false, _ ->
                        invalidOp
                            $"MIR089 pass {name} read function {FunctionId.value target}, which is neither in a completed callee SCC nor in the reader's own SCC"

            if pass.Cached then
                // A cached rewrite is an executor product: publication stays on the caller
                // (S5-R74), in the SCC's canonical member order.
                for id in scc do
                    outputs[id] <- cachedRewrite work unit name pass read (Map.find id inputs)
            else
                // One SCC is one wave (T5.3): its members read the pass input and the frozen
                // outputs of completed SCCs only, so they rewrite in parallel under the
                // request's job width; `mapCanonical` replays their charges in member order.
                let rewritten =
                    MirWork.mapCanonical work scc (fun worker id -> pass.Rewrite worker.Check read (Map.find id inputs))

                for id, output in List.zip scc rewritten do
                    outputs[id] <- output

        { body with
            Functions = body.Functions |> List.map (fun function' -> outputs[function'.FunctionId]) }

    /// Applies one pass to `body`; the result is at the pass's phase.
    let apply (work: MirWork) (pass: MirChainPass) (body: UncheckedMir) : Result<UncheckedMir, string> =
        let unit = body.IdentityPackage + "@" + work.Unit

        match pass.Transform with
        | ProgramPass rewrite -> rewrite work.Check body
        | FunctionPass functions -> Ok(applyFunctions work unit pass.Name functions body)
        |> Result.map (fun rewritten -> { rewritten with Phase = pass.Phase })
