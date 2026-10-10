// What this file is:
// ProjectionBundle owns archive authentication and admitted import handles.
// What it does:
// Reads one bounded archive image, loads its sections, authenticates package/cohort references and admits
// selected executable definitions.
// Why and how:
// Only this implementation constructs opaque handles. Lazy section observations are not proof, and every section read
// rechecks its content hash. Sections are read from the private image admitted at open, never from the file again, so an
// admission is immutable and may back several consumers, each with its own VerifiedBundle observation set. Because the
// image never changes, an admission also keeps each capsule verification outcome (decision WB1): later loads of the same
// capsule and cohort receive it, with the sections it observed, instead of reading and verifying the capsule again.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Concurrent
open System.Collections.Generic
open System.IO
open System.Security.Cryptography
open System.Text
open System.Runtime.CompilerServices
open System.Text.RegularExpressions
open Buk.Base

open System.Globalization

type private SectionEntry =
    { Name: string
      Offset: int64
      Length: int
      Hash: ContentHash }

// The archive bytes a bundle was opened from and their validated section directory.
// The image is a private copy that is never written after opening, so every later section
// read observes exactly the bytes whose directory and manifest were checked.
type private BundleDirectory =
    { Image: byte array
      Entries: Map<string, SectionEntry> }

// One archive image read from disk, with the content identity of its exact bytes.
type BundleImage =
    private
        { Bytes: byte array
          Identity: ContentHash }

// Everything admission reads besides the running compiler build. admit and admissionIdentity
// both take this one value, so the shared-admission key cannot omit an input admission uses.
type AdmissionInputs =
    private
        { Image: BundleImage
          Trust: ProjectionTrust
          Package: StableKey
          Cohort: string }

type ParsedBundle =
    private
        { Directory: BundleDirectory
          Manifest: BundleManifest
          Loaded: HashSet<string> }

type AuthenticatedBundle = private AuthenticatedBundle of ParsedBundle

// The immutable result of authenticating and verifying one image. It holds no per-consumer
// state, so one admission may back several consumers; AdmissionSections records the sections
// verification observed and seeds each consumer's own observation set.
type AdmittedBundle =
    private
        { Directory: BundleDirectory
          Manifest: BundleManifest
          Modules: StableKey list
          Declarations: DeclarationContract list
          OpaqueRepresentations: DeclarationContract list
          TypeApplications: TypeApplicationContract list
          FixedArrays: FixedArrayContract list
          Conformances: ConformanceContract list
          ConformanceIndex: ConformanceIndexEntry list
          PublicComparisons: ProjectionIndexVerify.PublicConformanceComparisons
          PublicCapsuleFacts: Lazy<ProjectionGenericVerify.PublicCapsuleFacts>
          // A pure function of the admitted image, computed on first demand.
          Vector: Lazy<InterfaceVector>
          AdmissionSections: string list
          // admissionIdentity of the inputs admit read; None for a bundle verified outside admit.
          Identity: ContentHash option }

// One consumer's handle on an admission. Loaded is this consumer's own record of the sections
// it observed; it is never shared with another consumer of the same admission.
type VerifiedBundle =
    private
        { Admitted: AdmittedBundle
          Loaded: HashSet<string> }

// The sections one handle observed, bound to the admission identity of its admission. Only
// observation makes one, and replay accepts it only into a handle of an admission with the same
// identity, so a handle's record holds nothing its own image's directory could not have produced.
type SectionObservation =
    private
        { Admission: ContentHash option
          Sections: string array }

// These handles retain the admitted graph and its original public/reference association.
type VerifiedGenericCapsule =
    private
        { Bundle: VerifiedBundle
          Capsule: GenericCapsule }

type SelectedGenericDefinition =
    private
        { Capsule: VerifiedGenericCapsule
          Definition: GenericDefinition }

// One admission's capsule verification outcomes, keyed by capsule hash and expected cohort; each
// outcome keeps the section names its verification observed.
type private CapsuleOutcomes =
    ConcurrentDictionary<struct (ContentHash * string), Result<GenericCapsule, BkiError> * string array>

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

    // Section reads slice the immutable image; the directory already proved every entry lies
    // inside it. Each read still rechecks the section's content hash.
    let private sectionBytes (directory: BundleDirectory) (entry: SectionEntry) =
        Array.sub directory.Image (int entry.Offset) entry.Length

    let private loadDirectorySection (directory: BundleDirectory) (loaded: HashSet<string>) (name: string) =
        match Map.tryFind name directory.Entries with
        | None -> Error(MissingSection name)
        | Some entry ->
            let bytes = sectionBytes directory entry

            if ContentHash.ofBytes bytes <> entry.Hash then
                Error(HashMismatch $"BKI301 section '{name}' hash mismatch")
            else
                loaded.Add name |> ignore
                Ok bytes

    let private loadSection (parsed: ParsedBundle) name =
        loadDirectorySection parsed.Directory parsed.Loaded name

    let private loadVerifiedSection (verified: VerifiedBundle) name =
        loadDirectorySection verified.Admitted.Directory verified.Loaded name

    let private loadGenericSection load hash =
        let name = $"generics/{ContentHash.value hash}"

        load name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI304 generic capsule identity mismatch for '{name}'")
            else
                decodeGeneric hash bytes)

    // Observing application keys does not admit the capsule. loadGeneric's verification
    // (once per admission, capsule and cohort) still rechecks the hash and decodes private recipes.
    let private peekGenericApplicationKeys (parsed: ParsedBundle) hash =
        let name = $"generics/{ContentHash.value hash}"

        match Map.tryFind name parsed.Directory.Entries with
        | None -> Error(MissingSection name)
        | Some entry ->
            let bytes = sectionBytes parsed.Directory entry
            let identity = ContentHash.ofBytes bytes

            if identity <> entry.Hash || identity <> hash then
                Error(HashMismatch $"BKI304 generic capsule identity mismatch for '{name}'")
            else
                decodeGenericApplicationKeys bytes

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

        let interfaces =
            declarations
            |> List.choose (fun declaration ->
                match declaration.Shape with
                | InterfaceDeclaration shape -> Some(declaration.DeclarationKey, shape)
                | _ -> None)
            |> Map.ofList

        // An inherited default of another package has no row in this bundle; its application
        // key is reconstructed from the conformance (decision CP2).
        let inherited =
            conformances
            |> List.collect (inheritedDefaultApplications interfaces)
            |> List.map _.ApplicationKey
            |> Set.ofList

        conformances
        |> List.collect _.MemberBindings
        |> List.map _.Target
        |> List.distinct
        |> List.filter (declared.Contains >> not)
        |> List.map (fun target ->
            if knownApplications.Contains target || inherited.Contains target then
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

    let private emitAdmitted (signer: ProjectionSigner) (path: string) (input: ProjectionInput) =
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
                         None
                         input.Package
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
        elif ProjectionIdentity.isReservedRoot input.Package then
            Error ProjectionIdentity.reservedRootProblem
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
                [ yield "modules", encodeModules input.Modules
                  yield "declarations", declarations
                  yield "opaque-representations", encodeDeclarations input.OpaqueRepresentations
                  yield "type-applications", typeApplications
                  yield "fixed-arrays", fixedArrays
                  yield "conformances", conformances
                  yield
                      "conformance-index",
                      ProjectionConformanceIndex.encode (
                          ProjectionConformanceIndex.derive input.TypeApplications input.Conformances
                      )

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

    // Reads one archive into a private image in a single bounded read. A file that is missing,
    // oversized or changes length while it is read is rejected; the image and its identity are
    // then the only bytes any later step of this bundle's admission observes.

    // Raw scalar recipes are admitted under their whole-recipe budget before any
    // type index walks them (the index helpers assume admitted graphs).
    let emit (signer: ProjectionSigner) (path: string) (input: ProjectionInput) =
        scalarDeclarationBudget input.Declarations
        |> Result.bind (fun _ -> emitAdmitted signer path input)

    let readImage (path: string) =
        try
            let info = FileInfo path

            if not info.Exists then
                Error(Malformed $"BKI126 bundle does not exist: {path}")
            elif info.Length > maxArchiveBytes then
                Error(Malformed "BKI127 bundle exceeds size limit")
            else
                use stream =
                    new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)

                if not stream.CanSeek then
                    Error(Malformed "BKI125 bundle is not a regular file")
                elif stream.Length > maxArchiveBytes then
                    Error(Malformed "BKI127 bundle exceeds size limit")
                else
                    let bytes = readExact stream (int stream.Length)

                    if stream.ReadByte() <> -1 then
                        Error(Malformed "BKI134 bundle changed length while it was read")
                    else
                        Ok
                            { Bytes = bytes
                              Identity = ContentHash.ofBytes bytes }
        with
        | :? EndOfStreamException -> Error(Malformed "BKI134 truncated bundle")
        | :? IOException as problem -> Error(Malformed $"BKI125 {problem.Message}")
        | :? UnauthorizedAccessException as problem -> Error(Malformed $"BKI125 {problem.Message}")

    let imageLength (image: BundleImage) = int64 image.Bytes.Length

    let openImage (image: BundleImage) =
        try
            let length = int64 image.Bytes.Length
            use stream = new MemoryStream(image.Bytes, false)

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

                        if not valid || expectedOffset <> length then
                            Error(Malformed "BKI133 overlapping, gapped, or truncated sections")
                        else
                            let directory: BundleDirectory =
                                { Image = image.Bytes
                                  Entries = ordered |> List.map (fun entry -> entry.Name, entry) |> Map.ofList }

                            let loaded = HashSet<string>(StringComparer.Ordinal)

                            loadDirectorySection directory loaded "manifest"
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
                                        { Directory = directory
                                          Manifest = manifest
                                          Loaded = loaded })
        with
        | :? DecoderFallbackException -> Error(Malformed "BKI104 invalid UTF-8")
        | :? EndOfStreamException -> Error(Malformed "BKI134 truncated bundle")
        | :? InvalidDataException as problem -> Error(Malformed problem.Message)

    let openBundle (path: string) = readImage path |> Result.bind openImage

    // The channel hashes of one opened image (decision ECUT1). Each hashes the actual bytes of
    // its sections with their names, lengths and expected hashes, in directory order; Implementation
    // also covers the manifest without its Authority and Signature, so re-signing changes no
    // channel. Hashing observes no lazy section and verifies none, so a dormant malformed section
    // keeps its ordinary demand-time behavior. Companion holds relation and native companions,
    // Codegen the per-target overlays and Tooling the tooling companion; v1 consumers bind all.
    let private vectorOf (manifest: BundleManifest) (directory: BundleDirectory) =
        let digest (header: string) (selected: string -> bool) =
            use hash = IncrementalHash.CreateHash HashAlgorithmName.SHA256
            hash.AppendData(utf8.GetBytes header)

            for KeyValue(name, entry) in directory.Entries do
                if name <> "manifest" && selected name then
                    hash.AppendData(
                        utf8.GetBytes $"{name.Length}:{name}:{entry.Length}:{ContentHash.value entry.Hash}\n"
                    )

                    hash.AppendData(directory.Image, int entry.Offset, entry.Length)

            ContentHash.tryParse (Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant())
            |> Option.get

        let unsigned =
            { manifest with
                Authority = ContentHash.ofString ""
                Signature = "" }

        let prefixed (prefixes: string list) (name: string) =
            prefixes
            |> List.exists (fun prefix -> name.StartsWith(prefix, StringComparison.Ordinal))

        { PublicContract = manifest.PublicContract
          Implementation =
            digest
                ("buk.bki-physical-content.v1\n"
                 + ContentHash.value (StructuralFingerprint.ofValue unsigned))
                (fun _ -> true)
          Companion = digest "buk.bki-channel-companion.v1\n" (prefixed [ "relations/"; "native/" ])
          Tooling = digest "buk.bki-channel-tooling.v1\n" (prefixed [ "tooling/" ])
          Codegen = digest "buk.bki-channel-codegen.v1\n" (prefixed [ "targets/" ]) }

    /// The interface vector of image bytes that an earlier admission in this process already
    /// admitted (the library memo's retained images). It authenticates and verifies nothing; it
    /// only opens the archive structure.
    let imageInterfaceVector (image: BundleImage) =
        openImage image
        |> Result.map (fun parsed -> vectorOf parsed.Manifest parsed.Directory)

    // An image from bytes already held in memory: the same size bound as a file read, over a
    // private copy, so a caller that later changes its array cannot change the image.
    let imageOfBytes (bytes: byte array) =
        if int64 bytes.Length > maxArchiveBytes then
            Error(Malformed "BKI127 bundle exceeds size limit")
        else
            let copy = Array.copy bytes

            Ok
                { Bytes = copy
                  Identity = ContentHash.ofBytes copy }

    let imageBytes (image: BundleImage) = Array.copy image.Bytes

    // Re-signs an intact archive's manifest with signer, keeping its package, cohort, public
    // contract and every section byte. The image must open as a canonical archive whose manifest
    // references match its directory, and each section is reloaded through its hash check. This
    // authenticates nothing: its caller vouches for the bytes (the persistent library cache after
    // it authenticated the entry holding them), and the result still has to pass authenticate and
    // verify like any emitted bundle. It gives a signer holder no power emit does not already give.
    let reseal (signer: ProjectionSigner) (image: BundleImage) =
        openImage image
        |> Result.bind (fun parsed ->
            parsed.Manifest.Sections
            |> List.map (fun (name, _) -> loadSection parsed name |> Result.map (fun bytes -> name, bytes))
            |> collect
            |> Result.bind (fun sections ->
                let manifest =
                    encodeManifest
                        signer
                        parsed.Manifest.Package
                        parsed.Manifest.Cohort
                        parsed.Manifest.PublicContract
                        parsed.Manifest.Sections

                encodeArchive (("manifest", manifest) :: sections)))
        |> Result.bind imageOfBytes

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
        if ProjectionIdentity.isReservedRoot parsed.Manifest.Package then
            Error ProjectionIdentity.reservedRootProblem
        else

            loadSection parsed "modules"
            |> Result.bind decodeModules
            |> Result.bind (fun modules ->
                let prefix = StableKey.value parsed.Manifest.Package + "/"
                let listed = Set.ofList modules

                if
                    modules
                    |> List.exists (fun module' ->
                        not ((StableKey.value module').StartsWith(prefix, StringComparison.Ordinal)))
                then
                    Error(VerificationFailed "BKI245 projected module list names another package's module")
                else
                    Ok(modules, listed))
            |> Result.bind (fun (modules, listed) ->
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
                                loadSection parsed "conformance-index"
                                |> Result.bind ProjectionConformanceIndex.decode
                                |> Result.map (fun conformanceIndex -> conformances, conformanceIndex))
                            |> Result.bind (fun (conformances, conformanceIndex) ->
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
                                                |> Result.map (fun companion ->
                                                    companion.Requirements @ accumulated)))
                                        (Ok [])

                                let ffiRequirement (contract: DeclarationContract) =
                                    match contract.Shape with
                                    | FunctionDeclaration { Ffi = Some ffi } ->
                                        if
                                            not ffi.RawFfiAuthenticated
                                            || String.IsNullOrWhiteSpace ffi.NativeDependency
                                        then
                                            Error(VerificationFailed "BKI239 projected FFI authority is invalid")
                                        else
                                            let owner =
                                                StableKey.value contract.ModuleKey
                                                |> fun value -> value.Split('/')[0]

                                            StableKey.create $"{owner}/native/{ffi.NativeDependency}"
                                            |> Result.mapError (fun _ ->
                                                VerificationFailed
                                                    "BKI239 projected FFI native identity is invalid")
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
                                                |> Result.map (
                                                    Option.fold (fun values key -> key :: values) accumulated
                                                )))
                                        (Ok [])

                                // Every module this package's declarations name is a listed member.
                                let unlistedModule =
                                    declarations
                                    |> List.tryFind (fun declaration ->
                                        ProjectionIdentity.ownedByPackage
                                            parsed.Manifest.Package
                                            declaration.DeclarationKey
                                        && (StableKey.value declaration.ModuleKey)
                                            .StartsWith(
                                                StableKey.value parsed.Manifest.Package + "/",
                                                StringComparison.Ordinal
                                            )
                                        && not (listed.Contains declaration.ModuleKey))

                                if duplicateTargetTriples then
                                    Error(VerificationFailed "BKI207 duplicate target triple")
                                elif unlistedModule.IsSome then
                                    Error(
                                        VerificationFailed
                                            $"BKI246 module '{StableKey.value unlistedModule.Value.ModuleKey}' of a declaration is not in the projected module list"
                                    )
                                elif duplicateKeys declarationKeys || duplicateKeys conformanceKeys then
                                    Error(VerificationFailed "BKI203 duplicate semantic identity")
                                // A bundle publishes only the conformances its package
                                // declares. A dependency's conformance stays in the
                                // dependency's bundle; a consumer reaches it there.
                                elif
                                    conformanceKeys
                                    |> List.exists (
                                        ProjectionIdentity.ownedByPackage parsed.Manifest.Package >> not
                                    )
                                then
                                    Error(VerificationFailed "BKI242 conformance is not declared by this package")
                                else
                                    ProjectionConformanceIndex.verify
                                        typeApplications
                                        conformances
                                        conformanceIndex
                                    |> Result.bind (fun () -> nativeRequirements)
                                    |> Result.bind (fun nativeRequirements ->
                                        ffiRequirements
                                        |> Result.bind (fun ffiRequirements ->
                                            let available = Set.ofList nativeRequirements

                                            match
                                                ffiRequirements |> List.tryFind (available.Contains >> not)
                                            with
                                            | Some missing ->
                                                Error(
                                                    VerificationFailed
                                                        $"BKI240 projected FFI native requirement is missing: '{StableKey.value missing}'"
                                                )
                                            | None ->
                                                parsed.Directory.Entries.Keys
                                                |> Seq.choose (fun name ->
                                                    if
                                                        name.StartsWith("generics/", StringComparison.Ordinal)
                                                    then
                                                        name.Substring("generics/".Length)
                                                        |> ContentHash.tryParse
                                                    else
                                                        None)
                                                |> Seq.map (fun hash -> peekGenericApplicationKeys parsed hash)
                                                |> Seq.fold
                                                    (fun state value ->
                                                        state
                                                        |> Result.bind (fun accumulated ->
                                                            value
                                                            |> Result.map (fun keys -> keys @ accumulated)))
                                                    (Ok [])
                                                |> Result.map Set.ofList
                                                |> Result.bind (fun knownApplications ->
                                                    conformanceApplicationKeys
                                                        (loadGenericSection (loadSection parsed))
                                                        declarations
                                                        conformances
                                                        knownApplications)
                                                |> Result.bind (fun applications ->
                                                    (loadSection parsed "opaque-representations"
                                                     |> Result.bind decodeDeclarations)
                                                    |> Result.bind (fun representations ->
                                                        let semantic =
                                                            semanticDeclarations declarations representations

                                                        let comparisons =
                                                            createPublicConformanceComparisons
                                                                typeApplications
                                                                conformances

                                                        verifySemanticIndex
                                                            (Some comparisons)
                                                            parsed.Manifest.Package
                                                            (fun hash ->
                                                                let name =
                                                                    $"relations/{ContentHash.value hash}"

                                                                loadSection parsed name
                                                                |> Result.bind decodeRelation
                                                                |> Result.bind (fun descriptor ->
                                                                    let actual =
                                                                        encodeRelation
                                                                            { Hash = hash
                                                                              Descriptor = descriptor }
                                                                        |> ContentHash.ofBytes

                                                                    if actual <> hash then
                                                                        Error(
                                                                            HashMismatch
                                                                                $"BKI303 relation identity mismatch for '{name}'"
                                                                        )
                                                                    else
                                                                        Ok
                                                                            { Hash = hash
                                                                              Descriptor = descriptor }))
                                                            (fun hash ->
                                                                parsed.Directory.Entries.ContainsKey
                                                                    $"relations/{ContentHash.value hash}")
                                                            (fun hash ->
                                                                parsed.Directory.Entries.ContainsKey
                                                                    $"generics/{ContentHash.value hash}")
                                                            Set.empty
                                                            applications
                                                            semantic
                                                            typeApplications
                                                            fixedArrays
                                                            conformances
                                                        |> Result.map (fun () -> comparisons, semantic)))))
                                    |> Result.bind (fun (comparisons, semantic) ->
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
                                                    parsed.Directory.Entries.ContainsKey
                                                        $"relations/{ContentHash.value relationHash}"
                                                ))

                                        let actualPublicContract =
                                            publicContractHash
                                                modules
                                                declarations
                                                typeApplications
                                                fixedArrays
                                                (encodeConformances conformances)
                                                (ProjectionConformanceIndex.encode conformanceIndex)
                                                relationReferences

                                        match missingRelation with
                                        | Some relation ->
                                            Error(MissingSection $"relations/{ContentHash.value relation}")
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
                                                            Map.tryFind
                                                                representation.DeclarationKey
                                                                publicByKey
                                                        with
                                                        | TypeDeclaration { Kind = OpaqueInlineContract },
                                                          Some publicDeclaration ->
                                                            let redacted =
                                                                match representation.Shape with
                                                                | TypeDeclaration shape ->
                                                                    { representation with
                                                                        Shape =
                                                                            TypeDeclaration
                                                                                { shape with Fields = [] } }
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
                                                        { Admitted =
                                                            { Directory = parsed.Directory
                                                              Manifest = parsed.Manifest
                                                              Modules = modules
                                                              Declarations = declarations
                                                              OpaqueRepresentations = representations
                                                              TypeApplications = typeApplications
                                                              FixedArrays = fixedArrays
                                                              Conformances = conformances
                                                              ConformanceIndex = conformanceIndex
                                                              PublicComparisons = comparisons
                                                              PublicCapsuleFacts =
                                                                lazy
                                                                    (ProjectionGenericVerify.publicCapsuleFacts
                                                                        semantic
                                                                        typeApplications
                                                                        fixedArrays
                                                                        conformances)
                                                              Vector =
                                                                lazy (vectorOf parsed.Manifest parsed.Directory)
                                                              AdmissionSections =
                                                                parsed.Loaded |> Seq.sort |> Seq.toList
                                                              Identity = None }
                                                          Loaded = parsed.Loaded })))))))

    /// The immutable admission behind a consumer handle.
    let admission (verified: VerifiedBundle) = verified.Admitted

    let admittedImageLength (admitted: AdmittedBundle) = int64 admitted.Directory.Image.Length

    /// A new consumer handle on an admission. Its observation set starts from the sections
    /// verification observed and records only this consumer's later reads.
    let consume (admitted: AdmittedBundle) =
        { Admitted = admitted
          Loaded = HashSet<string>(admitted.AdmissionSections, StringComparer.Ordinal) }

    /// The complete input of one admission.
    let admissionInputs trust package cohort image =
        { Image = image
          Trust = trust
          Package = package
          Cohort = cohort }

    /// Content identity of one admission's inputs. It hashes every AdmissionInputs field, and
    /// admit reads nothing but those fields, so an input admission comes to read must become
    /// a field and therefore part of this identity.
    let admissionIdentity (inputs: AdmissionInputs) =
        let text = StringBuilder()

        for field in
            [ "buk.bki-admission.v1"
              ContentHash.value inputs.Image.Identity
              ContentHash.value inputs.Trust.Authority
              ContentHash.value (ContentHash.ofBytes inputs.Trust.PublicKey)
              StableKey.value inputs.Package
              inputs.Cohort ] do
            text.Append(field.Length).Append(':').Append(field).Append('\n') |> ignore

        ContentHash.ofString (text.ToString())

    /// Opens, authenticates and verifies one image, returning the shareable admission.
    let admit (inputs: AdmissionInputs) =
        openImage inputs.Image
        |> Result.bind (authenticate inputs.Trust inputs.Package inputs.Cohort)
        |> Result.bind verify
        |> Result.map (fun verified ->
            { admission verified with
                Identity = Some(admissionIdentity inputs) })

    /// The admission identity of an admission made by admit (None for one verified outside it).
    let admittedIdentity (admitted: AdmittedBundle) = admitted.Identity

    /// The sections this handle has observed so far, bound to its admission identity.
    let observation (verified: VerifiedBundle) =
        { Admission = verified.Admitted.Identity
          Sections = Seq.toArray verified.Loaded }

    /// Records in a consumer handle the sections another handle of an admission with the same
    /// admission identity observed (the same image, so the same directory), so a consumer that
    /// reuses that handle's per-bundle facts observes exactly what computing them would have. The
    /// identity check is O(1); an observation of another or an unidentified admission is a caller
    /// defect. Observations are a record of reads only: they authorize and verify nothing.
    let replay (observation: SectionObservation) (verified: VerifiedBundle) =
        if
            observation.Admission.IsNone
            || observation.Admission <> verified.Admitted.Identity
        then
            invalidOp "a section observation replays only into a handle of the same identified admission"

        verified.Loaded.UnionWith observation.Sections

    let declarations (verified: VerifiedBundle) = verified.Admitted.Declarations
    let modules (verified: VerifiedBundle) = verified.Admitted.Modules
    let opaqueRepresentations (verified: VerifiedBundle) = verified.Admitted.OpaqueRepresentations
    let typeApplications (verified: VerifiedBundle) = verified.Admitted.TypeApplications
    let fixedArrays (verified: VerifiedBundle) = verified.Admitted.FixedArrays
    let conformances (verified: VerifiedBundle) = verified.Admitted.Conformances
    let conformanceIndex (verified: VerifiedBundle) = verified.Admitted.ConformanceIndex

    let publicContract (verified: VerifiedBundle) =
        verified.Admitted.Manifest.PublicContract

    /// The admitted image's interface vector, computed once per admission. Executable keys bind
    /// it, so a physical receipt replaces preparation only for these exact admitted contents.
    let interfaceVector (verified: VerifiedBundle) = verified.Admitted.Vector.Value

    let package (verified: VerifiedBundle) = verified.Admitted.Manifest.Package

    let loadedSections (verified: VerifiedBundle) =
        verified.Loaded |> Seq.sort |> Seq.toList

    let targetHashes (verified: VerifiedBundle) =
        verified.Admitted.Directory.Entries
        |> Map.keys
        |> Seq.choose (fun name ->
            if name.StartsWith("targets/", StringComparison.Ordinal) then
                let index = name.LastIndexOf('/')
                ContentHash.tryParse (name.Substring(index + 1))
            else
                None)
        |> Seq.toList

    let findDeclaration (key: StableKey) (verified: VerifiedBundle) =
        verified.Admitted.Declarations
        |> List.tryFind (fun value -> value.DeclarationKey = key)

    let relationSectionBytes (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"relations/{ContentHash.value hash}"

        match Map.tryFind name verified.Admitted.Directory.Entries with
        | Some entry -> Ok entry.Length
        | None -> Error(MissingSection name)

    let private loadRelationWith load (hash: ContentHash) =
        let name = $"relations/{ContentHash.value hash}"

        load name
        |> Result.bind decodeRelation
        |> Result.bind (fun descriptor ->
            let actual =
                encodeRelation { Hash = hash; Descriptor = descriptor } |> ContentHash.ofBytes

            if actual <> hash then
                Error(HashMismatch $"BKI303 relation identity mismatch for '{name}'")
            else
                Ok { Hash = hash; Descriptor = descriptor })

    let loadRelation (hash: ContentHash) (verified: VerifiedBundle) =
        loadRelationWith (loadVerifiedSection verified) hash

    // Loads and verifies one capsule of an admission. Every input is a field of the immutable
    // admission, the capsule hash or the expected cohort; the sections it observes are recorded
    // in `observed` rather than in a consumer's set.
    let private verifyAdmittedCapsule
        (admitted: AdmittedBundle)
        (observed: HashSet<string>)
        (hash: ContentHash)
        (expectedCohort: string)
        =
        let load = loadDirectorySection admitted.Directory observed

        loadGenericSection load hash
        |> Result.bind (
            ProjectionGenericVerify.verifyCapsuleIndexed
                (Some admitted.PublicComparisons)
                admitted.PublicCapsuleFacts.Value
                admitted.Manifest.Package
                admitted.Manifest.Cohort
                (fun generic -> admitted.Directory.Entries.ContainsKey $"generics/{ContentHash.value generic}")
                (loadRelationWith load)
                hash
                expectedCohort
        )

    // Capsule verification outcomes of one admission, keyed by exactly the inputs that are not
    // admission fields: the capsule hash and the consumer's expected cohort. Each outcome keeps
    // the sections verification observed, which every consumer's own set receives on each load.
    // Only actual generic-section keys under the admitted cohort are retained: arbitrary missing
    // hashes or wrong cohort strings must not grow a long-lived admission's table. Both success
    // and failure of actual sections are deterministic. Racing first loads compute the same
    // outcome, and a thrown verification is never recorded.
    let private capsuleVerifications =
        ConditionalWeakTable<AdmittedBundle, CapsuleOutcomes>()

    let loadGeneric (hash: ContentHash) (expectedCohort: string) (verified: VerifiedBundle) =
        let verify () =
            let observed = HashSet<string>(StringComparer.Ordinal)
            let result = verifyAdmittedCapsule verified.Admitted observed hash expectedCohort
            result, Seq.toArray observed

        let result, observed =
            if
                expectedCohort = verified.Admitted.Manifest.Cohort
                && verified.Admitted.Directory.Entries.ContainsKey $"generics/{ContentHash.value hash}"
            then
                let outcomes =
                    capsuleVerifications.GetValue(verified.Admitted, fun _ -> CapsuleOutcomes())

                let key = struct (hash, expectedCohort)

                match outcomes.TryGetValue key with
                | true, outcome -> outcome
                | _ -> outcomes.GetOrAdd(key, verify ())
            else
                verify ()

        for name in observed do
            verified.Loaded.Add name |> ignore

        result |> Result.map (fun capsule -> { Bundle = verified; Capsule = capsule })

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
            verified.Admitted.Directory.Entries
            |> Map.keys
            |> Seq.filter (fun name ->
                name.StartsWith("targets/", StringComparison.Ordinal)
                && name.EndsWith(suffix, StringComparison.Ordinal))
            |> Seq.toList

        match matches with
        | [ name ] ->
            loadVerifiedSection verified name
            |> Result.bind (fun bytes ->
                if ContentHash.ofBytes bytes <> hash then
                    Error(HashMismatch $"BKI305 target overlay identity mismatch for '{name}'")
                else
                    decodeTarget hash bytes)
            |> Result.bind (fun overlay ->
                if overlay.Triple <> triple then
                    Error(WrongTarget $"BKI501 target overlay is for '{overlay.Triple}'")
                else
                    // Realization and the ABI type keys only check the overlay of this triple.
                    let realizedArrays =
                        realizedFixedArrayKeys
                            verified.Admitted.Declarations
                            verified.Admitted.TypeApplications
                            verified.Admitted.FixedArrays

                    tryPublicAbiTypeKeys
                        verified.Admitted.Declarations
                        verified.Admitted.TypeApplications
                        verified.Admitted.FixedArrays
                    |> Result.bind (fun targetTypes ->
                        if overlay.Layouts |> List.map fst |> Set.ofList <> targetTypes then
                            Error(
                                VerificationFailed
                                    "BKI218 target layout coverage differs from the public ABI type set"
                            )
                        elif
                            not (
                                validFixedArrayLayouts
                                    (verified.Admitted.FixedArrays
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

        loadVerifiedSection verified name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI306 tooling identity mismatch for '{name}'")
            else
                decodeTooling hash bytes)

    let loadNative (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"native/{ContentHash.value hash}"

        loadVerifiedSection verified name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI307 native identity mismatch for '{name}'")
            else
                decodeNative hash bytes)
