namespace Buk.Semantics

open System

[<RequireQualifiedAccess>]
module ScopedRuntimeDomain =
    [<Literal>]
    let CapabilityId = "lang.scoped-runtime-domain"

    let tryMarkerName (attribute: string) =
        let prefix = "generative("

        if
            attribute.StartsWith(prefix, StringComparison.Ordinal)
            && attribute.EndsWith(')')
        then
            Some(attribute.Substring(prefix.Length, attribute.Length - prefix.Length - 1))
        else
            None

    let tryMarkerIndex marker parameters =
        parameters |> List.tryFindIndex ((=) marker)

    let areFresh identities =
        identities |> List.distinct |> List.length = identities.Length

    let applicationMatches markerIndex arguments domain =
        match markerIndex, domain with
        | None, None -> true
        | Some index, Some identity -> arguments |> List.tryItem index = Some identity
        | _ -> false
