// What this file is:
// AtomicSemanticPlan data and the AtomicSemantics role table.
// What it does:
// Maps canonical case names to semantic roles and checks compare-exchange order pairs.
// Why and how:
// Callers provide the authenticated type identity and case IDs; this module validates
// the expected names and interprets roles without assigning numeric meaning to IDs.

namespace Buk.Semantics

open Buk.Base

type AtomicMemoryOrder =
    | AtomicRelaxed
    | AtomicAcquire
    | AtomicRelease
    | AtomicAcquireRelease
    | AtomicSequentiallyConsistent

type AtomicResultCases =
    { Exchanged: CaseId
      Mismatch: CaseId
      Spurious: CaseId option }

type AtomicSemanticPlan =
    { Orders: AtomicMemoryOrder list
      ResultCases: AtomicResultCases option }

type AtomicCaseRole =
    | AtomicOrderRole of AtomicMemoryOrder
    | AtomicExchangedRole
    | AtomicMismatchRole
    | AtomicSpuriousRole

[<RequireQualifiedAccess>]
module AtomicSemantics =
    let private canonicalCases =
        function
        | LoadOrderType ->
            Some
                [ "Relaxed", AtomicOrderRole AtomicRelaxed
                  "Acquire", AtomicOrderRole AtomicAcquire
                  "SeqCst", AtomicOrderRole AtomicSequentiallyConsistent ]
        | StoreOrderType ->
            Some
                [ "Relaxed", AtomicOrderRole AtomicRelaxed
                  "Release", AtomicOrderRole AtomicRelease
                  "SeqCst", AtomicOrderRole AtomicSequentiallyConsistent ]
        | RmwOrderType ->
            Some
                [ "Relaxed", AtomicOrderRole AtomicRelaxed
                  "Acquire", AtomicOrderRole AtomicAcquire
                  "Release", AtomicOrderRole AtomicRelease
                  "AcqRel", AtomicOrderRole AtomicAcquireRelease
                  "SeqCst", AtomicOrderRole AtomicSequentiallyConsistent ]
        | CompareFailureOrderType ->
            Some
                [ "Relaxed", AtomicOrderRole AtomicRelaxed
                  "Acquire", AtomicOrderRole AtomicAcquire
                  "SeqCst", AtomicOrderRole AtomicSequentiallyConsistent ]
        | CompareExchangeType -> Some [ "Exchanged", AtomicExchangedRole; "Mismatch", AtomicMismatchRole ]
        | WeakCompareExchangeType ->
            Some
                [ "Exchanged", AtomicExchangedRole
                  "Mismatch", AtomicMismatchRole
                  "Spurious", AtomicSpuriousRole ]
        | _ -> None

    // This checks canonical names after Map.ofList; it is not receipt authentication or
    // a duplicate-name/ID validator. The caller admits declarations and their case identities.
    let authenticateCases identity cases =
        canonicalCases identity
        |> Option.bind (fun expected ->
            let actual = Map.ofList cases

            if
                Map.count actual = List.length expected
                && expected |> List.forall (fst >> actual.ContainsKey)
            then
                expected
                |> List.map (fun (name, role) -> actual[name], role)
                |> Map.ofList
                |> Some
            else
                None)

    let encodeOrder =
        function
        | AtomicRelaxed -> "relaxed"
        | AtomicAcquire -> "acquire"
        | AtomicRelease -> "release"
        | AtomicAcquireRelease -> "acquire-release"
        | AtomicSequentiallyConsistent -> "sequentially-consistent"

    let tryDecodeOrder =
        function
        | "relaxed" -> Some AtomicRelaxed
        | "acquire" -> Some AtomicAcquire
        | "release" -> Some AtomicRelease
        | "acquire-release" -> Some AtomicAcquireRelease
        | "sequentially-consistent" -> Some AtomicSequentiallyConsistent
        | _ -> None

    let validComparison success failure =
        match success, failure with
        | AtomicRelaxed, AtomicRelaxed
        | AtomicAcquire, (AtomicRelaxed | AtomicAcquire)
        | AtomicRelease, AtomicRelaxed
        | AtomicAcquireRelease, (AtomicRelaxed | AtomicAcquire)
        | AtomicSequentiallyConsistent, (AtomicRelaxed | AtomicAcquire | AtomicSequentiallyConsistent) -> true
        | _ -> false
