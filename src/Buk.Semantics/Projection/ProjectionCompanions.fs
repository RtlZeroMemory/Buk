// What this file is:
// ProjectionCompanions constructs content-addressed companion facts.
// What it does:
// Hashes relation, executable, target and public API contracts using the canonical codec.
// Why and how:
// Public semantic identity remains separate from companion content and target identities.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

module internal ProjectionCompanions =
    open ProjectionIdentity
    open ProjectionCodec

    // The member-module list is part of the public contract: it decides which import paths
    // resolve (decision MN9). So is the conformance index: it decides which conformances a
    // consumer's member calls reach (decision MR5).
    let publicContractHash
        modules
        declarations
        typeApplications
        fixedArrays
        conformances
        (conformanceIndex: byte array)
        relationHashes
        =
        let publicDeclarations =
            declarations
            |> List.map (fun (declaration: DeclarationContract) ->
                { declaration with
                    GenericCapsule = None
                    CodeSymbol = None })
            |> encodeDeclarations

        [ ContentHash.value (ContentHash.ofBytes (encodeModules modules))
          ContentHash.value (ContentHash.ofBytes publicDeclarations)
          ContentHash.value (ContentHash.ofBytes (encodeTypeApplications typeApplications))
          ContentHash.value (ContentHash.ofBytes (encodeFixedArrays fixedArrays))
          ContentHash.value (ContentHash.ofBytes conformances)
          ContentHash.value (ContentHash.ofBytes conformanceIndex)
          relationHashes
          |> List.distinct
          |> List.sort
          |> List.map ContentHash.value
          |> String.concat "|" ]
        |> String.concat "|"
        |> hashText

    let relationSummary descriptor =
        let provisional =
            { Hash = ContentHash.ofString ""
              Descriptor = descriptor }

        { provisional with
            Hash = encodeRelation provisional |> ContentHash.ofBytes }

    let rehashGenericCapsule (capsule: GenericCapsule) =
        let provisional =
            { capsule with
                Hash = ContentHash.ofString "" }

        { provisional with
            Hash = encodeGeneric provisional |> ContentHash.ofBytes }

    let executableGenericCapsule definition body privateClosure relationInputs cohort definitions applications =
        { Hash = ContentHash.ofString ""
          DefinitionKey = definition
          BodyKey = body
          PrivateClosure = privateClosure
          RelationInputs = relationInputs
          Cohort = cohort
          Definitions = definitions
          Applications = applications
          PrivateDeclarations = []
          PrivateTypeApplications = []
          PrivateFixedArrays = []
          PrivateConformances = [] }
        |> rehashGenericCapsule

    let targetOverlayWithAsyncContracts triple pointerBits layouts asyncAbis asyncAbiAnchors =
        let provisional =
            { Hash = ContentHash.ofString ""
              Triple = triple
              PointerBits = pointerBits
              Layouts = layouts
              AsyncAbis = asyncAbis
              AsyncAbiAnchors = asyncAbiAnchors }

        { provisional with
            Hash = encodeTarget provisional |> ContentHash.ofBytes }

    let asyncAbiAnchor package runtimeDigest =
        StableKey.value package + ":" + runtimeDigest
        |> System.Text.Encoding.UTF8.GetBytes
        |> System.Security.Cryptography.SHA256.HashData
        |> Convert.ToHexString
        |> _.ToLowerInvariant()
        |> (+) "__buk_async_abi_"

    let nativeThreadAbiAnchor digest = "__buk_native_thread_abi_" + digest

    let targetOverlayWithAsyncAbis triple pointerBits layouts asyncAbis =
        let digest =
            [ triple
              string pointerBits
              layouts
              |> List.map (fun (key, layout) -> $"{StableKey.value key}:{layout.Size}:{layout.Alignment}")
              |> String.concat "|"
              asyncAbis
              |> List.map (fun (symbol, value) -> $"{symbol}:{value}")
              |> String.concat "|" ]
            |> String.concat "|"
            |> System.Text.Encoding.UTF8.GetBytes
            |> System.Security.Cryptography.SHA256.HashData
            |> Convert.ToHexString
            |> _.ToLowerInvariant()

        targetOverlayWithAsyncContracts triple pointerBits layouts asyncAbis [ "__buk_async_abi_" + digest ]

    let targetOverlay triple pointerBits layouts =
        targetOverlayWithAsyncAbis triple pointerBits layouts []

    let toolingCompanion declarations =
        let provisional =
            { Hash = ContentHash.ofString ""
              Declarations = declarations }

        { provisional with
            Hash = encodeTooling provisional |> ContentHash.ofBytes }

    let nativeCompanion requirements =
        let provisional =
            { Hash = ContentHash.ofString ""
              Requirements = requirements }

        { provisional with
            Hash = encodeNative provisional |> ContentHash.ofBytes }

    let declarationRelationHashes (declarations: DeclarationContract list) =
        declarations
        |> List.collect (fun declaration ->
            declaration.Relations
            @ (match declaration.Shape with
               | TypeDeclaration { Kind = CallableTypeContract(_, _, _, _, _, _, _, _, _, _, _, _, _, _, relations, _) } ->
                   relations
               | _ -> []))

    let inputPublicContract (input: ProjectionInput) =
        let relationHashes =
            (declarationRelationHashes input.Declarations)
            @ (input.Conformances
               |> List.collect _.AssociatedItems
               |> List.choose (function
                   | _, AssociatedRelationContract hash -> Some hash
                   | _ -> None))

        publicContractHash
            input.Modules
            input.Declarations
            input.TypeApplications
            input.FixedArrays
            (encodeConformances input.Conformances)
            (ProjectionConformanceIndex.encode (
                ProjectionConformanceIndex.derive input.TypeApplications input.Conformances
            ))
            relationHashes
