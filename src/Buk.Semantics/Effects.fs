// What this file is:
// Shared effect-domain and blocking facts for semantic contracts, and the primitive-effect table.
// What it does:
// Defines finite effect joins, ceilings and source spellings, and what each primitive
// operation class may do (panic, trap).
// Why and how:
// A body's accumulated effects and a declaration's optional restrictions are distinct;
// missing restrictions must not accidentally assert an effect-free body.

namespace Buk.Semantics

[<RequireQualifiedAccess>]
type EffectDomain =
    | Io
    | FileSystem
    | Console
    | Network
    | Environment
    | Process
    | Ffi
    | Thread
    | WallClockRead
    | MonotonicClockRead

// EffectDomain owns the finite spelling table and universe used by parsing and ceilings;
// all consumers share this table so absence of a restriction admits the same domains.
[<RequireQualifiedAccess>]
module EffectDomain =
    let all =
        [ EffectDomain.Io, "Io"
          EffectDomain.FileSystem, "FileSystem"
          EffectDomain.Console, "Console"
          EffectDomain.Network, "Network"
          EffectDomain.Environment, "Environment"
          EffectDomain.Process, "Process"
          EffectDomain.Ffi, "Ffi"
          EffectDomain.Thread, "Thread"
          EffectDomain.WallClockRead, "WallClockRead"
          EffectDomain.MonotonicClockRead, "MonotonicClockRead" ]

    let tryParse name =
        all
        |> List.tryPick (fun (domain, spelling) -> if spelling = name then Some domain else None)

    let name domain =
        all |> List.find (fst >> (=) domain) |> snd

    let universe = all |> List.map fst |> Set.ofList

type BlockingPolicy =
    | NonBlocking
    | Blocking
    | BlockingUnknown

// BlockingPolicy joins observations and checks ceilings using NonBlocking < Blocking
// < BlockingUnknown; unknown information cannot establish a stronger promise.
[<RequireQualifiedAccess>]
module BlockingPolicy =
    let join left right =
        match left, right with
        | BlockingUnknown, _
        | _, BlockingUnknown -> BlockingUnknown
        | Blocking, _
        | _, Blocking -> Blocking
        | NonBlocking, NonBlocking -> NonBlocking

    let satisfies ceiling actual =
        match ceiling, actual with
        | BlockingUnknown, _ -> true
        | Blocking, (NonBlocking | Blocking) -> true
        | NonBlocking, NonBlocking -> true
        | _ -> false

type EffectFacts =
    { Domains: Set<EffectDomain>
      Blocking: BlockingPolicy }

// EffectFacts combines domain sets with blocking observations and checks both dimensions
// against a ceiling; unknown is the full domain universe plus unknown blocking.
[<RequireQualifiedAccess>]
module EffectFacts =
    let none =
        { Domains = Set.empty
          Blocking = NonBlocking }

    let unknown =
        { Domains = EffectDomain.universe
          Blocking = BlockingUnknown }

    let join left right =
        { Domains = Set.union left.Domains right.Domains
          Blocking = BlockingPolicy.join left.Blocking right.Blocking }

    let within ceiling actual =
        Set.isSubset actual.Domains ceiling.Domains
        && BlockingPolicy.satisfies ceiling.Blocking actual.Blocking

type DeclaredEffects =
    { Domains: Set<EffectDomain>
      DomainsSpecified: bool
      Blocking: BlockingPolicy option }

// DeclaredEffects interprets the domain portion of source contracts; the explicitness
// bit distinguishes an empty declared ceiling from an omitted, unrestricted ceiling.
[<RequireQualifiedAccess>]
module DeclaredEffects =
    let ceilingDomains declared =
        if declared.DomainsSpecified then
            declared.Domains
        else
            EffectDomain.universe

/// The canonical effect class of a primitive operation (BA4, MP1). Each IR maps its
/// operators to one class (BoundOperation, HirOperation, MirOperation); this table alone
/// decides what a class may do, so the binder's Panic edges, HIR046, the no_panic and
/// no_trap walkers, SEM168 and MIR's panic seed cannot disagree on an operator.
[<RequireQualifiedAccess>]
type PrimitiveEffect =
    /// Cannot panic, trap or fail.
    | Total
    /// Integer overflow, division by zero or a shift beyond the width.
    | CheckedArithmetic
    /// A runtime index or subrange outside its receiver.
    | CheckedIndex
    /// An addition beyond the reserved capacity.
    | CheckedCapacity
    /// A zero range step.
    | CheckedStep
    /// A Shared or Weak count overflow.
    | ClaimCount
    /// Exhausted scratch storage.
    | ScratchExhaustion
    /// A process argument read outside the argument vector traps.
    | ProcessArgument

[<RequireQualifiedAccess>]
module PrimitiveEffect =
    // Only authenticated fixed extent plus a literal index proves total access.
    // Unknown/dependent lengths and runtime span counts keep their panic edge.
    let checkedIndex (length: uint64 option) (index: uint64 option) =
        match length, index with
        | Some length, Some index when index < length -> PrimitiveEffect.Total
        | _ -> PrimitiveEffect.CheckedIndex

    let operationName =
        function
        | PrimitiveEffect.Total -> "total operation"
        | PrimitiveEffect.CheckedArithmetic -> "checked arithmetic"
        | PrimitiveEffect.CheckedIndex -> "checked indexing or slicing"
        | PrimitiveEffect.CheckedCapacity -> "reserved-capacity insertion"
        | PrimitiveEffect.CheckedStep -> "range step"
        | PrimitiveEffect.ClaimCount -> "shared ownership claim"
        | PrimitiveEffect.ScratchExhaustion -> "scratch allocation"
        | PrimitiveEffect.ProcessArgument -> "process argument access"

    let mayPanic =
        function
        | PrimitiveEffect.Total
        | PrimitiveEffect.ProcessArgument -> false
        | PrimitiveEffect.CheckedArithmetic
        | PrimitiveEffect.CheckedIndex
        | PrimitiveEffect.CheckedCapacity
        | PrimitiveEffect.CheckedStep
        | PrimitiveEffect.ClaimCount
        | PrimitiveEffect.ScratchExhaustion -> true

    let mayTrap =
        function
        | PrimitiveEffect.ProcessArgument -> true
        | PrimitiveEffect.Total
        | PrimitiveEffect.CheckedArithmetic
        | PrimitiveEffect.CheckedIndex
        | PrimitiveEffect.CheckedCapacity
        | PrimitiveEffect.CheckedStep
        | PrimitiveEffect.ClaimCount
        | PrimitiveEffect.ScratchExhaustion -> false
