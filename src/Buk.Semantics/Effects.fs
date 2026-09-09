// What this file is:
// Shared effect-domain and blocking facts for semantic contracts.
// What it does:
// Defines finite effect joins, ceilings and source spellings.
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
