// What this file is:
// The ScopedRuntimeDomain generative-marker helpers.
// What it does:
// Recognizes marker text and checks marker positions, distinctness and application identity.
// Why and how:
// These are local structural predicates; callers supply authenticated declarations and
// allocated domain identities rather than deriving authority from marker spelling alone.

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

    // Freshness here means pairwise distinct supplied identities, not global allocation
    // freshness or proof that the originating declaration had generative authority.
    let areFresh identities =
        identities |> List.distinct |> List.length = identities.Length

    let applicationMatches markerIndex arguments domain =
        match markerIndex, domain with
        | None, None -> true
        | Some index, Some identity -> arguments |> List.tryItem index = Some identity
        | _ -> false
