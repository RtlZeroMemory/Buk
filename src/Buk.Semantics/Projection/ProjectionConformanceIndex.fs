// What this file is:
// ProjectionConformanceIndex owns a bundle's conformance index (decision MR5).
// What it does:
// Derives, encodes, decodes and verifies the index rows that key each conformance a bundle
// declares by (head type identity, member name) and by (head type identity, interface identity).
// Why and how:
// A consumer looks up the conformances a member call or an interface use can reach without
// reading every conformance of every dependency, and admits only the matching ones. The index
// is derived from the declared conformances alone (whatever package owns their heads), so the
// producer and the verifier compute it with one function; it is part of the public contract.
namespace Buk.Semantics

open System
open Buk.Base

/// How an index row selects a conformance: by one member name of its interface, or by the
/// interface identity.
type ConformanceSelector =
    | MemberSelector of string
    | InterfaceSelector of StableKey

/// One conformance index row: the conformance's head type identity (the template of an
/// application head), its selector and the conformance.
type ConformanceIndexRow =
    { Head: StableKey
      Selector: ConformanceSelector
      Conformance: StableKey }

module internal ProjectionConformanceIndex =
    open ProjectionCodec

    /// The index of the conformances a bundle declares: one row per member name of each
    /// conformance's interface (read from its slot keys) and one per interface, in canonical order.
    let derive (typeApplications: TypeApplicationContract list) (conformances: ConformanceContract list) =
        let heads =
            typeApplications
            |> List.map (fun application -> application.TypeKey, application.TemplateKey)
            |> Map.ofList

        conformances
        |> List.collect (fun conformance ->
            let head =
                Map.tryFind conformance.TargetTypeKey heads
                |> Option.defaultValue conformance.TargetTypeKey

            let row selector =
                { Head = head
                  Selector = selector
                  Conformance = conformance.ConformanceKey }

            row (InterfaceSelector conformance.InterfaceKey)
            :: (conformance.MemberBindings
                |> List.choose (fun binding -> StableKey.memberOf binding.Slot)
                |> List.map (snd >> MemberSelector >> row)))
        |> List.distinct

    let private rowText (row: ConformanceIndexRow) =
        let selector =
            match row.Selector with
            | MemberSelector name -> "member:" + name
            | InterfaceSelector key -> "interface:" + StableKey.value key

        String.concat "\t" [ StableKey.value row.Head; selector; StableKey.value row.Conformance ]

    let encode (rows: ConformanceIndexRow list) =
        rows |> List.map rowText |> List.distinct |> canonicalRows |> utf8.GetBytes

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
                    match splitTabs 3 row with
                    | Ok [| head; selector; conformance |] ->
                        let selector =
                            if selector.StartsWith("member:", StringComparison.Ordinal) then
                                let name = selector.Substring "member:".Length

                                if memberName name then
                                    Ok(MemberSelector name)
                                else
                                    Error(Malformed "BKI162 invalid conformance index member name")
                            elif selector.StartsWith("interface:", StringComparison.Ordinal) then
                                key (selector.Substring "interface:".Length) |> Result.map InterfaceSelector
                            else
                                Error(Malformed "BKI162 invalid conformance index selector")

                        key head
                        |> Result.bind (fun head ->
                            selector
                            |> Result.bind (fun selector ->
                                key conformance
                                |> Result.map (fun conformance ->
                                    { Head = head
                                      Selector = selector
                                      Conformance = conformance })))
                    | _ -> Error(Malformed "BKI162 invalid conformance index row"))
                |> collect)

    /// Every row names a conformance the bundle declares (BKI247), and the rows are exactly the
    /// index of those conformances (BKI248).
    let verify
        (typeApplications: TypeApplicationContract list)
        (conformances: ConformanceContract list)
        (rows: ConformanceIndexRow list)
        =
        let declared = conformances |> List.map _.ConformanceKey |> Set.ofList

        match rows |> List.tryFind (fun row -> not (declared.Contains row.Conformance)) with
        | Some row ->
            Error(
                VerificationFailed
                    $"BKI247 conformance index names '{StableKey.value row.Conformance}', a conformance the bundle does not declare"
            )
        | None when Set.ofList rows <> Set.ofList (derive typeApplications conformances) ->
            Error(VerificationFailed "BKI248 conformance index differs from the conformances the bundle declares")
        | None -> Ok()
