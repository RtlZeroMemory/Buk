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

[<RequireQualifiedAccess>]
module DeclaredEffects =
    let ceilingDomains declared =
        if declared.DomainsSpecified then
            declared.Domains
        else
            EffectDomain.universe
