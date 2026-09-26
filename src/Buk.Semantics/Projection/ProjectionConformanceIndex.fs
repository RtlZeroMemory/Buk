// What this file is:
// ProjectionConformanceIndex owns a bundle's conformance index (decision MR5).
// What it does:
// Derives, encodes, decodes and verifies the index that keys each conformance a bundle declares
// by (head type identity, member name) and by (head type identity, interface identity).
// Why and how:
// A consumer looks up the conformances a member call or an interface use can reach without
// reading every conformance of every dependency, and admits only the matching ones. The index
// is derived from the declared conformances alone (whatever package owns their heads), so the
// producer and the verifier compute it with one function; it is part of the public contract.
// One row per conformance carries its head, interface and member names, so the section stays
// small: every (head, member) and (head, interface) key is read from those rows.
namespace Buk.Semantics

open System
open Buk.Base

/// One conformance's index entry: its head type identity (the template of an application head),
/// the conformance, its interface and the member names a call can reach through it: its
/// interface's methods (from its slot keys) and its associated constants (`Type.C`).
type ConformanceIndexEntry =
    { Head: StableKey
      Conformance: StableKey
      Interface: StableKey
      Members: string list }

module internal ProjectionConformanceIndex =
    open ProjectionCodec

    /// The index of the conformances a bundle declares, one entry per conformance, members in
    /// ordinal order.
    let derive (typeApplications: TypeApplicationContract list) (conformances: ConformanceContract list) =
        let heads =
            typeApplications
            |> List.map (fun application -> application.TypeKey, application.TemplateKey)
            |> Map.ofList

        conformances
        |> List.map (fun conformance ->
            { Head =
                Map.tryFind conformance.TargetTypeKey heads
                |> Option.defaultValue conformance.TargetTypeKey
              Conformance = conformance.ConformanceKey
              Interface = conformance.InterfaceKey
              Members =
                (conformance.MemberBindings
                 |> List.choose (fun binding -> StableKey.memberOf binding.Slot |> Option.map snd))
                @ (conformance.AssociatedItems
                   |> List.choose (function
                       | name, AssociatedConstContract _ -> Some name
                       | _ -> None))
                |> List.distinct
                |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)) })

    let private entryText (entry: ConformanceIndexEntry) =
        String.concat
            "\t"
            [ StableKey.value entry.Head
              StableKey.value entry.Conformance
              StableKey.value entry.Interface
              String.concat "," entry.Members ]

    let encode (entries: ConformanceIndexEntry list) =
        entries |> List.map entryText |> List.distinct |> canonicalRows |> utf8.GetBytes

    let private memberName (value: string) =
        not (String.IsNullOrEmpty value)
        && (Char.IsLetter value[0] || value[0] = '_')
        && value
           |> Seq.forall (fun character -> Char.IsLetterOrDigit character || character = '_')

    let decode (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if
                rows
                <> (rows
                    |> List.distinct
                    |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)))
            then
                Error(Malformed "BKI162 conformance index is noncanonical")
            else
                rows
                |> List.map (fun row ->
                    match splitTabs 4 row with
                    | Ok [| head; conformance; interface'; members |] ->
                        let members =
                            if members = "" then
                                []
                            else
                                members.Split(',') |> Array.toList

                        if
                            members |> List.exists (memberName >> not)
                            || members
                               <> (members
                                   |> List.distinct
                                   |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)))
                        then
                            Error(Malformed "BKI162 invalid conformance index member names")
                        else
                            key head
                            |> Result.bind (fun head ->
                                key conformance
                                |> Result.bind (fun conformance ->
                                    key interface'
                                    |> Result.map (fun interface' ->
                                        { Head = head
                                          Conformance = conformance
                                          Interface = interface'
                                          Members = members })))
                    | _ -> Error(Malformed "BKI162 invalid conformance index row"))
                |> collect)

    /// Every entry names a conformance the bundle declares (BKI247), and the entries are exactly
    /// the index of those conformances (BKI248).
    let verify
        (typeApplications: TypeApplicationContract list)
        (conformances: ConformanceContract list)
        (entries: ConformanceIndexEntry list)
        =
        let declared = conformances |> List.map _.ConformanceKey |> Set.ofList

        match entries |> List.tryFind (fun entry -> not (declared.Contains entry.Conformance)) with
        | Some entry ->
            Error(
                VerificationFailed
                    $"BKI247 conformance index names '{StableKey.value entry.Conformance}', a conformance the bundle does not declare"
            )
        | None when Set.ofList entries <> Set.ofList (derive typeApplications conformances) ->
            Error(VerificationFailed "BKI248 conformance index differs from the conformances the bundle declares")
        | None -> Ok()
