// What this file is:
// ProjectionBundle owns archive authentication and admitted import handles.
// What it does:
// Loads bounded sections, authenticates package/cohort references and admits selected executable definitions.
// Why and how:
// Only this implementation constructs opaque handles. Lazy section observations are not proof, and every load rechecks its content hash.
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

type private SectionEntry =
    { Name: string
      Offset: int64
      Length: int
      Hash: ContentHash }

type private BundleDirectory =
    { ArchivePath: string
      Entries: Map<string, SectionEntry>
      Loaded: HashSet<string> }

type ParsedBundle =
    private
        { ArchivePath: string
          Entries: Map<string, SectionEntry>
          Manifest: BundleManifest
          Loaded: HashSet<string> }

type AuthenticatedBundle = private AuthenticatedBundle of ParsedBundle

type VerifiedBundle =
    private
        { Parsed: ParsedBundle
          Manifest: BundleManifest
          Declarations: DeclarationContract list
          OpaqueRepresentations: DeclarationContract list
          TypeApplications: TypeApplicationContract list
          FixedArrays: FixedArrayContract list
          Conformances: ConformanceContract list }

// These handles retain the admitted graph and its original public/reference association.
type VerifiedGenericCapsule =
    private
        { Bundle: VerifiedBundle
          Capsule: GenericCapsule }

type SelectedGenericDefinition =
    private
        { Capsule: VerifiedGenericCapsule
          Definition: GenericDefinition }

module internal ProjectionBundle =
    open ProjectionIdentity
    open ProjectionCodec
    open ProjectionTypeIndex
    open ProjectionIndexVerify
    open ProjectionCompanions

    let private readExact (stream: Stream) (count: int) =
        let bytes = Array.zeroCreate<byte> count
        let mutable offset = 0

        while offset < count do
            let read = stream.Read(bytes, offset, count - offset)

            if read = 0 then
                raise (EndOfStreamException())

            offset <- offset + read

        bytes

    let private loadDirectorySection (parsed: BundleDirectory) (name: string) =
        match Map.tryFind name parsed.Entries with
        | None -> Error(MissingSection name)
        | Some entry ->
            try
                use stream =
                    new FileStream(parsed.ArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read)

                stream.Position <- entry.Offset
                let bytes = readExact stream entry.Length

                if ContentHash.ofBytes bytes <> entry.Hash then
                    Error(HashMismatch $"BKI301 section '{name}' hash mismatch")
                else
                    parsed.Loaded.Add name |> ignore
                    Ok bytes
            with :? IOException as problem ->
                Error(Malformed $"BKI125 {problem.Message}")

    let private loadSection (parsed: ParsedBundle) name =
        loadDirectorySection
            { ArchivePath = parsed.ArchivePath
              Entries = parsed.Entries
              Loaded = parsed.Loaded }
            name

    let private loadGenericSection parsed hash =
        let name = $"generics/{ContentHash.value hash}"

        loadSection parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI304 generic capsule identity mismatch for '{name}'")
            else
                decodeGeneric hash bytes)

    // Observing application keys does not admit the capsule. loadGeneric still
    // rechecks the hash and decodes private recipes.
    let private peekGenericApplicationKeys parsed hash =
        let name = $"generics/{ContentHash.value hash}"

        match Map.tryFind name parsed.Entries with
        | None -> Error(MissingSection name)
        | Some entry ->
            try
                use stream =
                    new FileStream(parsed.ArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read)

                stream.Position <- entry.Offset
                let bytes = readExact stream entry.Length

                let identity = ContentHash.ofBytes bytes

                if identity <> entry.Hash || identity <> hash then
                    Error(HashMismatch $"BKI304 generic capsule identity mismatch for '{name}'")
                else
                    decodeGenericApplicationKeys bytes
            with :? IOException as problem ->
                Error(Malformed $"BKI125 {problem.Message}")

    let private conformanceApplicationKeys
        load
        (declarations: DeclarationContract list)
        (conformances: ConformanceContract list)
        (knownApplications: Set<StableKey>)
        =
        let capsules = Dictionary<ContentHash, Result<GenericCapsule, BkiError>>()

        let read hash =
            match capsules.TryGetValue hash with
            | true, value -> value
            | _ ->
                let value = load hash
                capsules.Add(hash, value)
                value

        let declared = declarations |> List.map _.DeclarationKey |> Set.ofList

        conformances
        |> List.collect _.MemberBindings
        |> List.map _.Target
        |> List.distinct
        |> List.filter (declared.Contains >> not)
        |> List.map (fun target ->
            if knownApplications.Contains target then
                Ok(Some target)
            else
                declarations
                |> List.tryFind (fun declaration ->
                    declaration.GenericCapsule.IsSome
                    && (StableKey.value target)
                        .StartsWith(
                            StableKey.value declaration.DeclarationKey + "/application/",
                            StringComparison.Ordinal
                        ))
                |> function
                    | None -> Ok None
                    | Some declaration ->
                        read declaration.GenericCapsule.Value
                        |> Result.map (fun (capsule: GenericCapsule) ->
                            capsule.Applications
                            |> List.tryFind (fun application ->
                                application.ApplicationKey = target
                                && application.TemplateKey = declaration.DeclarationKey
                                && genericFunctionApplicationKey application.TemplateKey application.ArgumentKeys = target
                                && (capsule.Definitions
                                    |> List.exists (fun definition ->
                                        definition.DefinitionKey = application.TemplateKey
                                        && definition.GenericParameters.Length = application.ArgumentKeys.Length)))
                            |> Option.map _.ApplicationKey))
        |> collect
        |> Result.map (List.choose id >> Set.ofList)

    let private semanticDeclarations declarations representations =
        let byKey =
            representations
            |> List.map (fun (declaration: DeclarationContract) -> declaration.DeclarationKey, declaration)
            |> Map.ofList

        declarations
        |> List.map (fun (declaration: DeclarationContract) ->
            Map.tryFind declaration.DeclarationKey byKey |> Option.defaultValue declaration)

    let emit (signer: ProjectionSigner) (path: string) (input: ProjectionInput) =
        let targetTypes =
            tryPublicAbiTypeKeys input.Declarations input.TypeApplications input.FixedArrays

        let semanticIndex =
            lazy
                (conformanceApplicationKeys
                    (fun hash ->
                        input.Generics
                        |> List.tryFind (fun capsule -> capsule.Hash = hash)
                        |> Option.map Ok
                        |> Option.defaultValue (Error(MissingSection $"generics/{ContentHash.value hash}")))
                    input.Declarations
                    input.Conformances
                    (input.Generics
                     |> List.collect _.Applications
                     |> List.map _.ApplicationKey
                     |> Set.ofList)
                 |> Result.bind (fun applications ->
                     verifySemanticIndex
                         (fun hash ->
                             input.Relations
                             |> List.tryFind (fun relation -> relation.Hash = hash)
                             |> Option.map Ok
                             |> Option.defaultValue (Error(MissingSection $"relations/{ContentHash.value hash}")))
                         (fun hash -> input.Relations |> List.exists (fun relation -> relation.Hash = hash))
                         (fun hash -> input.Generics |> List.exists (fun generic -> generic.Hash = hash))
                         Set.empty
                         applications
                         (semanticDeclarations input.Declarations input.OpaqueRepresentations)
                         input.TypeApplications
                         input.FixedArrays
                         input.Conformances))

        let realizedArrays =
            realizedFixedArrayKeys input.Declarations input.TypeApplications input.FixedArrays

        let invalidTargetCoverage =
            match targetTypes with
            | Error _ -> false
            | Ok targetTypes ->
                input.Targets
                |> List.exists (fun target ->
                    target.Layouts |> List.map fst |> Set.ofList <> targetTypes
                    || not (
                        validFixedArrayLayouts
                            (input.FixedArrays
                             |> List.filter (fun array -> realizedArrays.Contains array.TypeKey))
                            target
                    ))

        let duplicateTargetTriples =
            input.Targets |> List.countBy _.Triple |> List.exists (snd >> (<) 1)

        let asyncSymbols =
            Seq.append input.Declarations (input.Generics |> Seq.collect _.PrivateDeclarations)
            |> Seq.choose (fun declaration ->
                match declaration.Shape, declaration.CodeSymbol with
                | FunctionDeclaration function', Some symbol when function'.ActualExecution = SuspendingContract ->
                    Some symbol
                | _ -> None)
            |> Set.ofSeq

        let invalidAsyncCoverage =
            input.Targets
            |> List.exists (fun target ->
                let symbols = target.AsyncAbis |> List.map fst

                let validAnchor (symbol: string) =
                    [ "__buk_async_abi_"; "__buk_native_thread_abi_" ]
                    |> List.tryFind symbol.StartsWith
                    |> Option.exists (fun prefix ->
                        symbol.Length = prefix.Length + 64
                        && symbol.Substring(prefix.Length)
                           |> Seq.forall (fun value -> Uri.IsHexDigit value && not (Char.IsUpper value)))

                let asyncAnchors =
                    target.AsyncAbiAnchors
                    |> List.filter (_.StartsWith("__buk_async_abi_", StringComparison.Ordinal))

                let nativeThreadAnchors =
                    target.AsyncAbiAnchors
                    |> List.filter (_.StartsWith("__buk_native_thread_abi_", StringComparison.Ordinal))

                Set.ofList symbols <> asyncSymbols
                || List.distinct symbols |> List.length <> symbols.Length
                || asyncAnchors.Length <> 1
                || nativeThreadAnchors.Length > 1
                || target.AsyncAbiAnchors.Length
                   <> (target.AsyncAbiAnchors |> List.distinct |> List.length)
                || target.AsyncAbiAnchors |> List.exists (validAnchor >> not)
                || target.AsyncAbis
                   |> List.exists (fun (_, digest) ->
                       digest.Length <> 64
                       || digest
                          |> Seq.exists (fun value -> not (System.Uri.IsHexDigit value) || Char.IsUpper value)))

        // The producer refuses to sign a republished conformance; loading
        // enforces the same ownership rule (BKI242 in verify).
        if
            input.Conformances
            |> List.exists (_.ConformanceKey >> ProjectionIdentity.ownedByPackage input.Package >> not)
        then
            Error(VerificationFailed "BKI242 conformance is not declared by this package")
        elif Result.isError targetTypes then
            targetTypes |> Result.map (fun _ -> ContentHash.ofString "")
        elif Result.isError semanticIndex.Value then
            semanticIndex.Value |> Result.map (fun () -> ContentHash.ofString "")
        elif duplicateTargetTriples then
            Error(VerificationFailed "BKI207 duplicate target triple")
        elif invalidTargetCoverage then
            Error(VerificationFailed "BKI218 target layout coverage differs from the public ABI type set")
        elif invalidAsyncCoverage then
            let expected = asyncSymbols |> Set.toList |> String.concat ","

            let actual =
                input.Targets |> List.collect _.AsyncAbis |> List.map fst |> String.concat ","

            Error(VerificationFailed $"BKI220 target async ABI coverage differs: expected={expected} actual={actual}")
        elif
            input.Relations
            |> List.exists (fun value -> ContentHash.ofBytes (encodeRelation value) <> value.Hash)
            || input.Generics
               |> List.exists (fun value -> ContentHash.ofBytes (encodeGeneric value) <> value.Hash)
            || input.Targets
               |> List.exists (fun value ->
                   ContentHash.ofBytes (encodeTarget value) <> value.Hash
                   || not (validTriple value.Triple)
                   || (value.PointerBits <> 32 && value.PointerBits <> 64)
                   || value.Layouts |> List.exists (snd >> validLayout >> not))
            || input.Tooling
               |> Option.exists (fun value -> ContentHash.ofBytes (encodeTooling value) <> value.Hash)
            || input.Native
               |> Option.exists (fun value -> ContentHash.ofBytes (encodeNative value) <> value.Hash)
        then
            Error(VerificationFailed "BKI206 companion identity does not match canonical content")
        else
            let declarations = encodeDeclarations input.Declarations
            let typeApplications = encodeTypeApplications input.TypeApplications
            let fixedArrays = encodeFixedArrays input.FixedArrays
            let conformances = encodeConformances input.Conformances

            let payloads =
                [ yield "declarations", declarations
                  yield "opaque-representations", encodeDeclarations input.OpaqueRepresentations
                  yield "type-applications", typeApplications
                  yield "fixed-arrays", fixedArrays
                  yield "conformances", conformances

                  for relation in input.Relations do
                      yield $"relations/{ContentHash.value relation.Hash}", encodeRelation relation

                  for capsule in input.Generics do
                      yield $"generics/{ContentHash.value capsule.Hash}", encodeGeneric capsule

                  for target in input.Targets do
                      yield $"targets/{target.Triple}/{ContentHash.value target.Hash}", encodeTarget target

                  match input.Tooling with
                  | Some tooling -> yield $"tooling/{ContentHash.value tooling.Hash}", encodeTooling tooling
                  | None -> ()

                  match input.Native with
                  | Some native -> yield $"native/{ContentHash.value native.Hash}", encodeNative native
                  | None -> () ]

            let references =
                payloads
                |> List.map (fun (name, bytes) -> name, ContentHash.ofBytes bytes)
                |> List.sortBy fst

            let publicContract = inputPublicContract input

            let manifest =
                encodeManifest signer input.Package input.Cohort publicContract references

            writeArchive path (("manifest", manifest) :: payloads)
            |> Result.map (fun () -> publicContract)

    let openBundle (path: string) =
        try
            let info = FileInfo path

            if not info.Exists then
                Error(Malformed $"BKI126 bundle does not exist: {path}")
            elif info.Length > maxArchiveBytes then
                Error(Malformed "BKI127 bundle exceeds size limit")
            else
                use stream =
                    new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)

                if readExact stream magic.Length <> magic then
                    Error(Malformed "BKI128 invalid bundle magic")
                else
                    let count = BinaryPrimitives.ReadInt32LittleEndian(readExact stream 4)

                    if count < 1 || count > maxSections then
                        Error(Malformed "BKI129 invalid section count")
                    else
                        let entries = ResizeArray<SectionEntry>()

                        for _ in 1..count do
                            let nameLength = int (BinaryPrimitives.ReadUInt16LittleEndian(readExact stream 2))

                            if nameLength < 1 || nameLength > 240 then
                                raise (InvalidDataException "BKI130 invalid section name length")

                            let name = utf8.GetString(readExact stream nameLength)
                            let offset = BinaryPrimitives.ReadInt64LittleEndian(readExact stream 8)
                            let length = BinaryPrimitives.ReadInt32LittleEndian(readExact stream 4)
                            let hashText = utf8.GetString(readExact stream 64)

                            match contentHash hashText with
                            | Error _ -> raise (InvalidDataException "BKI131 invalid directory hash")
                            | Ok hash ->
                                entries.Add
                                    { Name = name
                                      Offset = offset
                                      Length = length
                                      Hash = hash }

                        let payloadStart = stream.Position
                        let ordered = entries |> Seq.toList

                        if
                            ordered |> List.map _.Name
                            <> (ordered
                                |> List.map _.Name
                                |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)))
                            || ordered |> List.distinctBy _.Name |> List.length <> ordered.Length
                            || ordered
                               |> List.exists (fun entry ->
                                   not (validateSectionName entry.Name)
                                   || entry.Length < 0
                                   || entry.Length > maxSectionBytes)
                        then
                            Error(Malformed "BKI132 noncanonical or invalid directory")
                        else
                            let mutable expectedOffset = payloadStart
                            let mutable valid = true

                            for entry in ordered do
                                valid <- valid && entry.Offset = expectedOffset
                                expectedOffset <- expectedOffset + int64 entry.Length

                            if not valid || expectedOffset <> info.Length then
                                Error(Malformed "BKI133 overlapping, gapped, or truncated sections")
                            else
                                let directory: BundleDirectory =
                                    { ArchivePath = info.FullName
                                      Entries = ordered |> List.map (fun entry -> entry.Name, entry) |> Map.ofList
                                      Loaded = HashSet<string>(StringComparer.Ordinal) }

                                loadDirectorySection directory "manifest"
                                |> Result.bind decodeManifest
                                |> Result.bind (fun manifest ->
                                    let directoryRefs =
                                        ordered
                                        |> List.filter (fun entry -> entry.Name <> "manifest")
                                        |> List.map (fun entry -> entry.Name, entry.Hash)

                                    if manifest.Sections <> directoryRefs then
                                        Error(HashMismatch "BKI302 manifest/directory references differ")
                                    else
                                        Ok
                                            { ArchivePath = directory.ArchivePath
                                              Entries = directory.Entries
                                              Loaded = directory.Loaded
                                              Manifest = manifest })
        with
        | :? DecoderFallbackException -> Error(Malformed "BKI104 invalid UTF-8")
        | :? EndOfStreamException -> Error(Malformed "BKI134 truncated bundle")
        | :? InvalidDataException as problem -> Error(Malformed problem.Message)
        | :? IOException as problem -> Error(Malformed $"BKI125 {problem.Message}")

    let authenticate
        (trust: ProjectionTrust)
        (expectedPackage: StableKey)
        (expectedCohort: string)
        (parsed: ParsedBundle)
        =
        if parsed.Manifest.Package <> expectedPackage then
            Error(AuthenticationFailed "BKI402 package identity mismatch")
        elif parsed.Manifest.Cohort <> expectedCohort then
            Error(WrongCohort $"BKI403 expected cohort '{expectedCohort}'")
        elif parsed.Manifest.Authority <> trust.Authority then
            Error(AuthenticationFailed "BKI404 signing authority mismatch")
        else
            let unsigned =
                manifestUnsigned
                    parsed.Manifest.Authority
                    parsed.Manifest.Package
                    parsed.Manifest.Cohort
                    parsed.Manifest.PublicContract
                    parsed.Manifest.Sections

            let valid =
                try
                    use authority = RSA.Create()
                    let mutable read = 0
                    authority.ImportSubjectPublicKeyInfo(trust.PublicKey, &read)

                    authority.VerifyData(
                        utf8.GetBytes unsigned,
                        Convert.FromBase64String parsed.Manifest.Signature,
                        HashAlgorithmName.SHA256,
                        RSASignaturePadding.Pkcs1
                    )
                with
                | :? FormatException
                | :? CryptographicException -> false

            if valid then
                Ok(AuthenticatedBundle parsed)
            else
                Error(AuthenticationFailed "BKI405 manifest signature verification failed")

    let verify (AuthenticatedBundle parsed) =
        loadSection parsed "declarations"
        |> Result.bind decodeDeclarations
        |> Result.bind (fun declarations ->
            loadSection parsed "type-applications"
            |> Result.bind decodeTypeApplications
            |> Result.bind (fun typeApplications ->
                loadSection parsed "fixed-arrays"
                |> Result.bind decodeFixedArrays
                |> Result.bind (fun fixedArrays ->
                    loadSection parsed "conformances"
                    |> Result.bind decodeConformances
                    |> Result.bind (fun conformances ->
                        let duplicateKeys values =
                            values |> List.countBy id |> List.exists (snd >> (<) 1)

                        let declarationKeys = declarations |> List.map _.DeclarationKey
                        let conformanceKeys = conformances |> List.map _.ConformanceKey

                        let duplicateTargetTriples =
                            parsed.Manifest.Sections
                            |> List.choose (fun (name, _) ->
                                let parts = name.Split('/')

                                if parts.Length = 3 && parts[0] = "targets" then
                                    Some parts[1]
                                else
                                    None)
                            |> List.countBy id
                            |> List.exists (snd >> (<) 1)

                        let nativeRequirements =
                            parsed.Manifest.Sections
                            |> List.choose (fun (name, _) ->
                                if name.StartsWith("native/", StringComparison.Ordinal) then
                                    name.Substring("native/".Length) |> ContentHash.tryParse
                                else
                                    None)
                            |> List.map (fun hash ->
                                loadSection parsed $"native/{ContentHash.value hash}"
                                |> Result.bind (decodeNative hash))
                            |> List.fold
                                (fun state value ->
                                    state
                                    |> Result.bind (fun accumulated ->
                                        value
                                        |> Result.map (fun companion -> companion.Requirements @ accumulated)))
                                (Ok [])

                        let ffiRequirement (contract: DeclarationContract) =
                            match contract.Shape with
                            | FunctionDeclaration { Ffi = Some ffi } ->
                                if
                                    not ffi.RawFfiAuthenticated || String.IsNullOrWhiteSpace ffi.NativeDependency
                                then
                                    Error(VerificationFailed "BKI239 projected FFI authority is invalid")
                                else
                                    let owner =
                                        StableKey.value contract.ModuleKey |> fun value -> value.Split('/')[0]

                                    StableKey.create $"{owner}/native/{ffi.NativeDependency}"
                                    |> Result.mapError (fun _ ->
                                        VerificationFailed "BKI239 projected FFI native identity is invalid")
                                    |> Result.map Some
                            | _ -> Ok None

                        let ffiRequirements =
                            declarations
                            |> List.map ffiRequirement
                            |> List.fold
                                (fun state value ->
                                    state
                                    |> Result.bind (fun accumulated ->
                                        value
                                        |> Result.map (Option.fold (fun values key -> key :: values) accumulated)))
                                (Ok [])

                        if duplicateTargetTriples then
                            Error(VerificationFailed "BKI207 duplicate target triple")
                        elif duplicateKeys declarationKeys || duplicateKeys conformanceKeys then
                            Error(VerificationFailed "BKI203 duplicate semantic identity")
                        // A bundle publishes only the conformances its package
                        // declares. A dependency's conformance stays in the
                        // dependency's bundle; a consumer reaches it there.
                        elif
                            conformanceKeys
                            |> List.exists (ProjectionIdentity.ownedByPackage parsed.Manifest.Package >> not)
                        then
                            Error(VerificationFailed "BKI242 conformance is not declared by this package")
                        else
                            nativeRequirements
                            |> Result.bind (fun nativeRequirements ->
                                ffiRequirements
                                |> Result.bind (fun ffiRequirements ->
                                    let available = Set.ofList nativeRequirements

                                    match ffiRequirements |> List.tryFind (available.Contains >> not) with
                                    | Some missing ->
                                        Error(
                                            VerificationFailed
                                                $"BKI240 projected FFI native requirement is missing: '{StableKey.value missing}'"
                                        )
                                    | None ->
                                        parsed.Entries.Keys
                                        |> Seq.choose (fun name ->
                                            if name.StartsWith("generics/", StringComparison.Ordinal) then
                                                name.Substring("generics/".Length) |> ContentHash.tryParse
                                            else
                                                None)
                                        |> Seq.map (fun hash -> peekGenericApplicationKeys parsed hash)
                                        |> Seq.fold
                                            (fun state value ->
                                                state
                                                |> Result.bind (fun accumulated ->
                                                    value |> Result.map (fun keys -> keys @ accumulated)))
                                            (Ok [])
                                        |> Result.map Set.ofList
                                        |> Result.bind (fun knownApplications ->
                                            conformanceApplicationKeys
                                                (loadGenericSection parsed)
                                                declarations
                                                conformances
                                                knownApplications)
                                        |> Result.bind (fun applications ->
                                            (loadSection parsed "opaque-representations"
                                             |> Result.bind decodeDeclarations)
                                            |> Result.bind (fun representations ->
                                                verifySemanticIndex
                                                    (fun hash ->
                                                        let name = $"relations/{ContentHash.value hash}"

                                                        loadSection parsed name
                                                        |> Result.bind decodeRelation
                                                        |> Result.bind (fun descriptor ->
                                                            let actual =
                                                                encodeRelation
                                                                    { Hash = hash; Descriptor = descriptor }
                                                                |> ContentHash.ofBytes

                                                            if actual <> hash then
                                                                Error(
                                                                    HashMismatch
                                                                        $"BKI303 relation identity mismatch for '{name}'"
                                                                )
                                                            else
                                                                Ok { Hash = hash; Descriptor = descriptor }))
                                                    (fun hash ->
                                                        parsed.Entries.ContainsKey
                                                            $"relations/{ContentHash.value hash}")
                                                    (fun hash ->
                                                        parsed.Entries.ContainsKey
                                                            $"generics/{ContentHash.value hash}")
                                                    Set.empty
                                                    applications
                                                    (semanticDeclarations declarations representations)
                                                    typeApplications
                                                    fixedArrays
                                                    conformances))))
                            |> Result.bind (fun () ->
                                let relationReferences =
                                    ProjectionCompanions.declarationRelationHashes declarations
                                    @ (conformances
                                       |> List.collect (fun conformance ->
                                           conformance.AssociatedItems
                                           |> List.choose (function
                                               | _, AssociatedRelationContract hash -> Some hash
                                               | _,
                                                 (AssociatedTypeContract _ | AssociatedConstructorContract _ | AssociatedConstContract _) ->
                                                   None)))

                                let missingRelation =
                                    relationReferences
                                    |> List.distinct
                                    |> List.tryFind (fun relationHash ->
                                        not (
                                            parsed.Entries.ContainsKey
                                                $"relations/{ContentHash.value relationHash}"
                                        ))

                                let actualPublicContract =
                                    publicContractHash
                                        declarations
                                        typeApplications
                                        fixedArrays
                                        (encodeConformances conformances)
                                        relationReferences

                                match missingRelation with
                                | Some relation -> Error(MissingSection $"relations/{ContentHash.value relation}")
                                | None when actualPublicContract <> parsed.Manifest.PublicContract ->
                                    Error(HashMismatch "BKI308 public contract identity mismatch")
                                | None ->
                                    loadSection parsed "opaque-representations"
                                    |> Result.bind decodeDeclarations
                                    |> Result.bind (fun representations ->
                                        let publicByKey =
                                            declarations
                                            |> List.map (fun declaration ->
                                                declaration.DeclarationKey, declaration)
                                            |> Map.ofList

                                        let invalid =
                                            representations
                                            |> List.exists (fun representation ->
                                                match
                                                    representation.Shape,
                                                    Map.tryFind representation.DeclarationKey publicByKey
                                                with
                                                | TypeDeclaration { Kind = OpaqueInlineContract },
                                                  Some publicDeclaration ->
                                                    let redacted =
                                                        match representation.Shape with
                                                        | TypeDeclaration shape ->
                                                            { representation with
                                                                Shape =
                                                                    TypeDeclaration { shape with Fields = [] } }
                                                        | _ -> representation

                                                    redacted <> publicDeclaration
                                                | _ -> true)

                                        if
                                            invalid
                                            || (representations
                                                |> List.map _.DeclarationKey
                                                |> List.distinct
                                                |> List.length)
                                               <> representations.Length
                                        then
                                            Error(
                                                VerificationFailed
                                                    "BKI229 invalid opaque representation companion"
                                            )
                                        else
                                            Ok
                                                { Parsed = parsed
                                                  Manifest = parsed.Manifest
                                                  Declarations = declarations
                                                  OpaqueRepresentations = representations
                                                  TypeApplications = typeApplications
                                                  FixedArrays = fixedArrays
                                                  Conformances = conformances }))))))

    let declarations (verified: VerifiedBundle) = verified.Declarations
    let opaqueRepresentations (verified: VerifiedBundle) = verified.OpaqueRepresentations
    let typeApplications (verified: VerifiedBundle) = verified.TypeApplications
    let fixedArrays (verified: VerifiedBundle) = verified.FixedArrays
    let conformances (verified: VerifiedBundle) = verified.Conformances
    let publicContract (verified: VerifiedBundle) = verified.Manifest.PublicContract

    let loadedSections (verified: VerifiedBundle) =
        verified.Parsed.Loaded |> Seq.sort |> Seq.toList

    let targetHashes (verified: VerifiedBundle) =
        verified.Parsed.Entries
        |> Map.keys
        |> Seq.choose (fun name ->
            if name.StartsWith("targets/", StringComparison.Ordinal) then
                let index = name.LastIndexOf('/')
                ContentHash.tryParse (name.Substring(index + 1))
            else
                None)
        |> Seq.toList

    let findDeclaration (key: StableKey) (verified: VerifiedBundle) =
        verified.Declarations |> List.tryFind (fun value -> value.DeclarationKey = key)

    let relationSectionBytes (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"relations/{ContentHash.value hash}"

        match Map.tryFind name verified.Parsed.Entries with
        | Some entry -> Ok entry.Length
        | None -> Error(MissingSection name)

    let loadRelation (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"relations/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind decodeRelation
        |> Result.bind (fun descriptor ->
            let actual =
                encodeRelation { Hash = hash; Descriptor = descriptor } |> ContentHash.ofBytes

            if actual <> hash then
                Error(HashMismatch $"BKI303 relation identity mismatch for '{name}'")
            else
                Ok { Hash = hash; Descriptor = descriptor })

    let loadGeneric (hash: ContentHash) (expectedCohort: string) (verified: VerifiedBundle) =
        loadGenericSection verified.Parsed hash
        |> Result.bind (
            ProjectionGenericVerify.verifyCapsule
                verified.Manifest.Package
                verified.Manifest.Cohort
                (semanticDeclarations verified.Declarations verified.OpaqueRepresentations)
                verified.TypeApplications
                verified.FixedArrays
                verified.Conformances
                (fun generic -> verified.Parsed.Entries.ContainsKey $"generics/{ContentHash.value generic}")
                (fun relation -> loadRelation relation verified)
                hash
                expectedCohort
        )
        |> Result.map (fun capsule -> { Bundle = verified; Capsule = capsule })

    let capsuleFacts (verified: VerifiedGenericCapsule) = verified.Capsule

    let selectDefinition (verified: VerifiedGenericCapsule) (definitionKey: StableKey) =
        match
            verified.Capsule.Definitions
            |> List.tryFind (fun definition -> definition.DefinitionKey = definitionKey)
        with
        | Some definition ->
            Ok
                { Capsule = verified
                  Definition = definition }
        | None ->
            Error(
                VerificationFailed
                    $"BKI229 generic capsule does not contain definition '{StableKey.value definitionKey}'"
            )

    let selectedDefinitionFacts (selected: SelectedGenericDefinition) = selected.Definition

    let loadTarget (hash: ContentHash) (triple: string) (verified: VerifiedBundle) =
        let suffix = "/" + ContentHash.value hash

        let matches =
            verified.Parsed.Entries
            |> Map.keys
            |> Seq.filter (fun name ->
                name.StartsWith("targets/", StringComparison.Ordinal)
                && name.EndsWith(suffix, StringComparison.Ordinal))
            |> Seq.toList

        match matches with
        | [ name ] ->
            loadSection verified.Parsed name
            |> Result.bind (fun bytes ->
                if ContentHash.ofBytes bytes <> hash then
                    Error(HashMismatch $"BKI305 target overlay identity mismatch for '{name}'")
                else
                    decodeTarget hash bytes)
            |> Result.bind (fun overlay ->
                let realizedArrays =
                    realizedFixedArrayKeys verified.Declarations verified.TypeApplications verified.FixedArrays

                let targetTypes =
                    tryPublicAbiTypeKeys verified.Declarations verified.TypeApplications verified.FixedArrays

                if overlay.Triple <> triple then
                    Error(WrongTarget $"BKI501 target overlay is for '{overlay.Triple}'")
                else
                    targetTypes
                    |> Result.bind (fun targetTypes ->
                        if overlay.Layouts |> List.map fst |> Set.ofList <> targetTypes then
                            Error(
                                VerificationFailed
                                    "BKI218 target layout coverage differs from the public ABI type set"
                            )
                        elif
                            not (
                                validFixedArrayLayouts
                                    (verified.FixedArrays
                                     |> List.filter (fun array -> realizedArrays.Contains array.TypeKey))
                                    overlay
                            )
                        then
                            Error(VerificationFailed "BKI218 invalid fixed-array target layout")
                        else
                            Ok overlay))
        | [] -> Error(MissingSection $"target/{ContentHash.value hash}")
        | _ -> Error(VerificationFailed "BKI207 duplicate target overlay identity")

    let loadTooling (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"tooling/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI306 tooling identity mismatch for '{name}'")
            else
                decodeTooling hash bytes)

    let loadNative (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"native/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI307 native identity mismatch for '{name}'")
            else
                decodeNative hash bytes)
