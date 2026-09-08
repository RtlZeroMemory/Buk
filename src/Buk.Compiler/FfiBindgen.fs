namespace Buk.Compiler

open System
open System.Diagnostics
open System.IO
open System.Runtime.InteropServices
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Buk.Base
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

type BindgenReceipt =
    { Schema: string
      HeaderSha256: string
      ClangIdentity: string
      Target: string
      ModuleName: string
      NativeDependency: string
      ConfigurationSha256: string
      OutputSha256: string
      Signature: string }

type BindgenConfiguration =
    { Target: string
      ClangPath: string
      IncludeRoots: string list
      Defines: string list
      ClangOptions: string list }

type ResolvedAuthorityPackage =
    { Package: string
      ManifestSha256: string
      Identity: string
      RawFfiModules: string list
      CanonicalSemantics: string list
      TrustedPrimitives: ResolvedTrustedPrimitive list }

and ResolvedTrustedPrimitive =
    { Declaration: string
      Primitive: string }

type ResolvedAuthorityGrant =
    { Schema: string
      Root: string
      RootIdentity: string
      Target: string
      Packages: ResolvedAuthorityPackage list
      Signature: string }

[<RequireQualifiedAccess>]
module FfiBindgen =
    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type DataBlob =
        val mutable Size: int
        val mutable Data: nativeint

        new(size, data) = { Size = size; Data = data }

    [<DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)>]
    extern bool CryptProtectData(
        DataBlob& input,
        string description,
        DataBlob& entropy,
        nativeint reserved,
        nativeint prompt,
        uint32 flags,
        DataBlob& output
    )

    [<DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)>]
    extern bool CryptUnprotectData(
        DataBlob& input,
        nativeint description,
        DataBlob& entropy,
        nativeint reserved,
        nativeint prompt,
        uint32 flags,
        DataBlob& output
    )

    [<DllImport("kernel32.dll")>]
    extern nativeint LocalFree(nativeint memory)

    let private dataProtection unprotect (input: byte array) (entropy: byte array) =
        let inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned)
        let entropyHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned)
        let mutable output = DataBlob(0, 0n)

        try
            let mutable inputBlob = DataBlob(input.Length, inputHandle.AddrOfPinnedObject())

            let mutable entropyBlob =
                DataBlob(entropy.Length, entropyHandle.AddrOfPinnedObject())

            let succeeded =
                if unprotect then
                    CryptUnprotectData(&inputBlob, 0n, &entropyBlob, 0n, 0n, 1u, &output)
                else
                    CryptProtectData(&inputBlob, null, &entropyBlob, 0n, 0n, 1u, &output)

            if not succeeded then
                raise (CryptographicException(Marshal.GetLastWin32Error()))

            let result = Array.zeroCreate<byte> output.Size
            Marshal.Copy(output.Data, result, 0, result.Length)
            result
        finally
            if output.Data <> 0n then
                LocalFree output.Data |> ignore

            entropyHandle.Free()
            inputHandle.Free()

    let private protectCurrentUser input entropy = dataProtection false input entropy

    let private unprotectCurrentUser input entropy = dataProtection true input entropy

    let private signatureEntropy (purpose: string) =
        Encoding.UTF8.GetBytes("buk-authority-v1:" + purpose)

    let private injectedAuthorityKey () =
        match Environment.GetEnvironmentVariable "BUK_AUTHORITY_SIGNING_KEY" with
        | null
        | "" ->
            raise (
                InvalidOperationException(
                    "BUK_AUTHORITY_SIGNING_KEY must be injected when OS-backed authority protection is unavailable"
                )
            )
        | value -> SHA256.HashData(Encoding.UTF8.GetBytes value)

    let private protect (purpose: string) (payload: string) =
        let bytes = Encoding.UTF8.GetBytes payload

        if OperatingSystem.IsWindows() then
            protectCurrentUser bytes (signatureEntropy purpose)
            |> Convert.ToBase64String
            |> fun value -> "dpapi:" + value
        else
            use hmac = new HMACSHA256(injectedAuthorityKey ())

            Array.concat [ signatureEntropy purpose; [| 0uy |]; bytes ]
            |> hmac.ComputeHash
            |> Convert.ToHexString
            |> fun value -> "hmac-sha256:" + value.ToLowerInvariant()

    let private verify (purpose: string) (payload: string) (signature: string) =
        try
            if
                OperatingSystem.IsWindows()
                && signature.StartsWith("dpapi:", StringComparison.Ordinal)
            then
                let actual =
                    signature.Substring("dpapi:".Length)
                    |> Convert.FromBase64String
                    |> fun value -> unprotectCurrentUser value (signatureEntropy purpose)

                CryptographicOperations.FixedTimeEquals(actual, Encoding.UTF8.GetBytes payload)
            elif
                not (OperatingSystem.IsWindows())
                && signature.StartsWith("hmac-sha256:", StringComparison.Ordinal)
            then
                let expected = protect purpose payload
                let expectedBytes = Encoding.UTF8.GetBytes expected
                let actualBytes = Encoding.UTF8.GetBytes signature
                CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes)
            else
                false
        with _ ->
            false

    let private receiptPayload (receipt: BindgenReceipt) =
        String.concat
            "\n"
            [ receipt.Schema
              receipt.HeaderSha256
              receipt.ClangIdentity
              receipt.Target
              receipt.ModuleName
              receipt.NativeDependency
              receipt.ConfigurationSha256
              receipt.OutputSha256 ]

    let private sign (receipt: BindgenReceipt) =
        protect "bindgen-receipt" (receiptPayload receipt)

    let private grantPayload (grant: ResolvedAuthorityGrant) =
        let packages =
            grant.Packages
            |> List.map (fun package ->
                String.concat
                    "|"
                    [ package.Package
                      package.ManifestSha256
                      package.Identity
                      String.concat "," package.RawFfiModules
                      String.concat "," package.CanonicalSemantics
                      (package.TrustedPrimitives
                       |> List.map (fun primitive -> $"{primitive.Declaration}={primitive.Primitive}")
                       |> String.concat ",") ])

        String.concat "\n" [ grant.Schema; grant.Root; grant.RootIdentity; grant.Target; yield! packages ]

    let private signGrant (grant: ResolvedAuthorityGrant) =
        protect "resolved-authority-grant" (grantPayload grant)

    let private grantIdentity grant =
        grantPayload grant
        |> Encoding.UTF8.GetBytes
        |> SHA256.HashData
        |> Convert.ToHexString
        |> fun value -> "sha256:" + value.ToLowerInvariant()

    let private grantPath (root: WorkspaceSnapshot) =
        Path.Combine(
            Path.GetDirectoryName root.ManifestPath,
            ".buk",
            $"resolved-authority.{Uri.EscapeDataString root.Target.Triple}.grant.json"
        )

    let private trustedPrimitives (snapshot: WorkspaceSnapshot) =
        let tree = Parser.parse snapshot.EntrySource
        let moduleName = tree.ModulePath |> List.map _.Text |> String.concat "."

        let primitive =
            function
            | "trusted" -> Some "suspend-execution"
            | value when value.StartsWith("trusted(", StringComparison.Ordinal) && value.EndsWith(')') ->
                value.Substring("trusted(".Length, value.Length - "trusted(".Length - 1)
                |> TrustedPrimitive.tryParse
                |> Option.map TrustedPrimitive.name
            | _ -> None

        [ yield! tree.Functions |> List.map (fun function' -> None, function')
          yield!
              tree.Types
              |> List.collect (fun owner ->
                  owner.Methods
                  |> List.map (fun function' -> owner.Name |> Option.map _.Text, function')) ]
        |> List.choose (fun (owner, function') ->
            function'.Attributes
            |> List.tryPick (_.Text >> primitive)
            |> Option.bind (fun primitive ->
                function'.Name
                |> Option.map (fun name ->
                    { Declaration =
                        match owner with
                        | Some owner -> Ffi.trustedMemberKey snapshot.Manifest.Name moduleName owner name.Text
                        | None -> Ffi.trustedFunctionKey snapshot.Manifest.Name moduleName name.Text
                      Primitive = primitive })))
        |> List.distinct
        |> List.sort

    let private flatten (snapshot: WorkspaceSnapshot) =
        let pending = Collections.Generic.Stack<WorkspaceSnapshot>()
        let visited = Collections.Generic.HashSet<string * ContentHash>()
        let values = ResizeArray<WorkspaceSnapshot>()
        pending.Push snapshot

        while pending.Count > 0 do
            let current = pending.Pop()

            if visited.Add(current.ManifestPath, current.Identity) then
                values.Add current
                current.Dependencies |> List.rev |> List.iter (snd >> pending.Push)

        values |> Seq.toList

    let private canonicalSemantics (snapshot: WorkspaceSnapshot) =
        let tree = Parser.parse snapshot.EntrySource
        let moduleName = tree.ModulePath |> List.map _.Text |> String.concat "."

        let typeNames = tree.Types |> List.choose (_.Name >> Option.map _.Text)
        let interfaceNames = tree.Interfaces |> List.choose (_.Name >> Option.map _.Text)
        let declarationNames = Set.ofList (typeNames @ interfaceNames)

        [ yield!
              typeNames
              |> List.choose (
                  AuthenticatedTypeIdentity.tryLocal snapshot.Manifest.Name moduleName
                  >> Option.map AuthenticatedTypeIdentity.stableKey
              )
          yield!
              interfaceNames
              |> List.choose (
                  AuthenticatedProtocolIdentity.tryLocal snapshot.Manifest.Name moduleName
                  >> Option.map AuthenticatedProtocolIdentity.stableKey
              )
          yield!
              BuiltinProtocolIdentity.all
              |> List.choose (fun (identity, name) ->
                  if Set.contains name declarationNames then
                      Some(BuiltinProtocolIdentity.stableKey identity)
                  else
                      None) ]
        |> List.distinct
        |> List.sort

    let private grantPackages (root: WorkspaceSnapshot) =
        flatten root
        |> List.distinctBy (fun (snapshot: WorkspaceSnapshot) -> snapshot.ManifestPath)
        |> List.choose (fun (snapshot: WorkspaceSnapshot) ->
            let rawFfiModules =
                if snapshot.Manifest.RawFfiRequested then
                    snapshot.Manifest.RawFfiModules |> List.distinct |> List.sort
                else
                    []

            let trustedPrimitives = trustedPrimitives snapshot
            let canonicalSemantics = canonicalSemantics snapshot

            if rawFfiModules.IsEmpty && canonicalSemantics.IsEmpty && trustedPrimitives.IsEmpty then
                None
            else
                Some
                    { Package = snapshot.Manifest.Name
                      ManifestSha256 = ContentHash.value snapshot.Manifest.Hash
                      Identity = ContentHash.value snapshot.Identity
                      RawFfiModules = rawFfiModules
                      CanonicalSemantics = canonicalSemantics
                      TrustedPrimitives = trustedPrimitives })
        |> List.sortBy _.Package

    let private writeGrant path value =
        let temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp"

        try
            use stream =
                new FileStream(
                    temporary,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.WriteThrough
                )

            let bytes =
                JsonSerializer.Serialize(value, JsonSerializerOptions(WriteIndented = true))
                |> Encoding.UTF8.GetBytes

            stream.Write bytes
            stream.Flush true
            stream.Close()
            File.Move(temporary, path, true)
        finally
            if File.Exists temporary then
                File.Delete temporary

    let grantResolvedAuthority (selected: Set<string>) (root: WorkspaceSnapshot) =
        let requested = grantPackages root
        let available = requested |> List.map _.Package |> Set.ofList
        let unknown = Set.difference selected available

        let packages =
            requested |> List.filter (fun package -> Set.contains package.Package selected)

        if selected.IsEmpty then
            Error "resolved authority grant requires at least one explicit package"
        elif not unknown.IsEmpty then
            let names = unknown |> Set.toList |> String.concat ", "
            Error $"resolved authority package was not requested: {names}"
        elif packages.IsEmpty then
            Error "resolved graph does not request RawFfi or trusted authority"
        else
            let grant =
                { Schema = "buk.resolved-authority.v4"
                  Root = root.Manifest.Name
                  RootIdentity = ContentHash.value root.Identity
                  Target = root.Target.Triple
                  Packages = packages
                  Signature = "" }

            let grant =
                { grant with
                    Signature = signGrant grant }

            let path = grantPath root
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            writeGrant path grant
            Ok path

    let authorityInputs
        (cancellation: System.Threading.CancellationToken)
        (limits: QueryLimits)
        (root: WorkspaceSnapshot)
        =
        grantPath root
        :: (flatten root |> List.map (fun snapshot -> snapshot.EntryPath + ".receipt.json"))
        |> List.distinct
        |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
        |> List.fold
            (fun state path ->
                state
                |> Result.bind (fun values ->
                    cancellation.ThrowIfCancellationRequested()

                    if not (File.Exists path) then
                        Ok((path, None) :: values)
                    else
                        use stream = File.OpenRead path

                        if stream.Length > int64 limits.MaxManifestBytes then
                            Error(
                                CompilationCapacity
                                    { Key = path
                                      Limit = "authority-bytes"
                                      Maximum = limits.MaxManifestBytes
                                      Observed = stream.Length }
                            )
                        else
                            let bytes = Array.zeroCreate<byte> (int stream.Length)
                            stream.ReadExactly bytes
                            cancellation.ThrowIfCancellationRequested()

                            if stream.ReadByte() <> -1 then
                                Error(InfrastructureFailure "authority input changed while reading")
                            else
                                Ok((path, Some(ContentHash.value (ContentHash.ofBytes bytes))) :: values)))
            (Ok [])
        |> Result.map List.rev

    let private authenticateGrant (root: WorkspaceSnapshot) (snapshot: WorkspaceSnapshot) =
        try
            let path = grantPath root

            if not (File.Exists path) then
                None
            else
                let grant =
                    JsonSerializer.Deserialize<ResolvedAuthorityGrant>(File.ReadAllText path)

                let requested = grantPackages root

                let canonicalGranted =
                    grant.Packages
                    |> List.distinct
                    |> List.sortBy (fun package -> package.Package, package.Identity)

                let rowsAreCurrent =
                    grant.Packages = canonicalGranted
                    && not grant.Packages.IsEmpty
                    && (grant.Packages
                        |> List.forall (fun granted ->
                            requested
                            |> List.exists (fun current -> current.Identity = granted.Identity && current = granted)))

                if
                    grant.Schema = "buk.resolved-authority.v4"
                    && grant.Root = root.Manifest.Name
                    && grant.RootIdentity = ContentHash.value root.Identity
                    && grant.Target = root.Target.Triple
                    && rowsAreCurrent
                    && verify "resolved-authority-grant" (grantPayload { grant with Signature = "" }) grant.Signature
                then
                    grant.Packages
                    |> List.tryFind (fun package ->
                        package.Package = snapshot.Manifest.Name
                        && package.Identity = ContentHash.value snapshot.Identity)
                    |> Option.map (fun package -> package, grantIdentity grant)
                else
                    None
        with _ ->
            None

    let private authenticateResolvedGrant root snapshot = authenticateGrant root snapshot

    let private semanticArguments (configuration: BindgenConfiguration) headerPath =
        [ $"--target={configuration.Target}"
          "-x"
          "c"
          yield!
              configuration.IncludeRoots
              |> List.collect (fun path -> [ "-I"; Path.GetFullPath path ])
          yield! configuration.Defines |> List.map (fun value -> "-D" + value)
          yield! configuration.ClangOptions
          "-Xclang"
          "-ast-dump=json"
          "-fsyntax-only"
          Path.GetFullPath headerPath ]

    let private configurationHash (configuration: BindgenConfiguration) headerPath =
        String.concat "\n" (configuration.ClangPath :: semanticArguments configuration headerPath)
        |> Encoding.UTF8.GetBytes
        |> SHA256.HashData
        |> Convert.ToHexString
        |> fun value -> value.ToLowerInvariant()

    let authenticateIn (root: WorkspaceSnapshot) (snapshot: WorkspaceSnapshot) =
        let moduleName =
            Parser.parse snapshot.EntrySource
            |> _.ModulePath
            |> List.map _.Text
            |> String.concat "."

        if
            not snapshot.Manifest.RawFfiRequested
            || not (snapshot.Manifest.RawFfiModules |> List.contains moduleName)
            || Loader.verifyNativeResources snapshot |> Result.isError
        then
            None
        else
            match authenticateResolvedGrant root snapshot with
            | Some(package, receipt) when package.RawFfiModules |> List.contains moduleName ->
                Ffi.grantRawFfi true snapshot.Manifest.Name (Set.ofList package.RawFfiModules) receipt
                |> Result.toOption
            | _ ->
                let receiptPath = snapshot.EntryPath + ".receipt.json"

                try
                    if not (File.Exists receiptPath) then
                        None
                    else
                        let receipt =
                            JsonSerializer.Deserialize<BindgenReceipt>(File.ReadAllText receiptPath)

                        let sourceHash =
                            File.ReadAllBytes snapshot.EntryPath
                            |> SHA256.HashData
                            |> Convert.ToHexString
                            |> fun value -> value.ToLowerInvariant()

                        let configurationMatches =
                            snapshot.Manifest.NativeDependencies
                            |> List.filter (fun dependency -> dependency.Name = receipt.NativeDependency)
                            |> List.exists (fun dependency ->
                                let configuration: BindgenConfiguration =
                                    { Target = snapshot.Target.Triple
                                      ClangPath =
                                        if dependency.Clang = "sdk-default" then
                                            "clang"
                                        else
                                            dependency.Clang
                                      IncludeRoots =
                                        Loader.nativeResources snapshot dependency.Name NativeIncludeRoot
                                        |> List.map _.Path
                                      Defines = dependency.Defines
                                      ClangOptions = dependency.ClangOptions }

                                Loader.nativeResources snapshot dependency.Name NativeHeader
                                |> List.exists (fun header ->
                                    (File.ReadAllBytes header.Path
                                     |> SHA256.HashData
                                     |> Convert.ToHexString
                                     |> fun value -> value.ToLowerInvariant()) = receipt.HeaderSha256
                                    && configurationHash configuration header.Path = receipt.ConfigurationSha256))

                        if
                            receipt.Schema = "buk.bindgen-receipt.v2"
                            && receipt.Target = snapshot.Target.Triple
                            && receipt.ModuleName = moduleName
                            && sourceHash = receipt.OutputSha256
                            && configurationMatches
                            && verify
                                "bindgen-receipt"
                                (receiptPayload { receipt with Signature = "" })
                                receipt.Signature
                        then
                            Ffi.grantRawFfi true snapshot.Manifest.Name (Set.singleton moduleName) receiptPath
                            |> Result.toOption
                        else
                            None
                with _ ->
                    None

    let authenticate snapshot = authenticateIn snapshot snapshot

    let authenticateTrustedIn (root: WorkspaceSnapshot) (snapshot: WorkspaceSnapshot) =
        match authenticateResolvedGrant root snapshot with
        | Some(package, receipt) when not package.TrustedPrimitives.IsEmpty ->
            let primitives =
                package.TrustedPrimitives
                |> List.choose (fun primitive ->
                    TrustedPrimitive.tryParse primitive.Primitive
                    |> Option.map (fun role -> primitive.Declaration, role))

            if
                primitives.Length <> package.TrustedPrimitives.Length
                || (primitives |> List.map fst |> List.distinct |> List.length)
                   <> primitives.Length
            then
                None
            else
                Ffi.grantTrusted true snapshot.Manifest.Name (Map.ofList primitives) receipt
                |> Result.toOption
        | _ -> None

    let authenticateTrusted snapshot = authenticateTrustedIn snapshot snapshot

    let authenticateCanonicalStdIn root snapshot =
        authenticateResolvedGrant root snapshot
        |> Option.bind (fun (package, receipt) ->
            Ffi.grantCanonicalStd
                (not package.CanonicalSemantics.IsEmpty)
                snapshot.Manifest.Name
                (Set.ofList package.CanonicalSemantics)
                receipt)

    let authenticateCanonicalStd snapshot =
        authenticateCanonicalStdIn snapshot snapshot

    let authorityState (cancellation: System.Threading.CancellationToken) root =
        flatten root
        |> List.map (fun snapshot ->
            cancellation.ThrowIfCancellationRequested()

            { NumericPolicyAuthorityStateV1.Manifest = snapshot.ManifestPath
              RawFfi = (authenticateIn root snapshot).IsSome
              Trusted = (authenticateTrustedIn root snapshot).IsSome
              CanonicalStd = (authenticateCanonicalStdIn root snapshot).IsSome })

    let authenticateBuiltinProtocolIn root snapshot identity (declarations: (string * StableKey) list) =
        let semantic = BuiltinProtocolIdentity.stableKey identity

        authenticateCanonicalStdIn root snapshot
        |> Option.filter (Ffi.authorizeCanonicalStd snapshot.Manifest.Name semantic)
        |> Option.bind (fun _ ->
            declarations
            |> List.filter (fst >> (=) (BuiltinProtocolIdentity.name identity))
            |> List.map snd
            |> List.distinct
            |> function
                | [ declaration ] -> Some declaration
                | _ -> None)

    let private text (element: JsonElement) (name: string) =
        match element.TryGetProperty name with
        | true, value when value.ValueKind = JsonValueKind.String -> Some(value.GetString())
        | _ -> None

    let private children (element: JsonElement) =
        match element.TryGetProperty "inner" with
        | true, value when value.ValueKind = JsonValueKind.Array -> value.EnumerateArray() |> Seq.toList
        | _ -> []

    let private trueProperty (element: JsonElement) (name: string) =
        match element.TryGetProperty name with
        | true, value -> value.ValueKind = JsonValueKind.True
        | _ -> false

    let private clang executable arguments =
        let start = ProcessStartInfo(executable)
        start.UseShellExecute <- false
        start.RedirectStandardOutput <- true
        start.RedirectStandardError <- true
        arguments |> List.iter start.ArgumentList.Add

        try
            use child = Process.Start start
            let output = child.StandardOutput.ReadToEnd()
            let error = child.StandardError.ReadToEnd()
            child.WaitForExit()

            if child.ExitCode = 0 then
                Ok(output, error)
            else
                Error $"clang failed ({child.ExitCode}): {error}"
        with problem ->
            Error $"Clang is unavailable: {problem.Message}"

    let private canonicalType (typeNode: JsonElement) =
        text typeNode "qualType"
        |> Option.orElseWith (fun () -> text typeNode "desugaredQualType")
        |> Option.defaultValue ""

    let rec private bukType (value: string) =
        let nonNull = value.Contains("_Nonnull", StringComparison.Ordinal)

        let value =
            value
                .Replace("volatile ", "", StringComparison.Ordinal)
                .Replace("restrict ", "", StringComparison.Ordinal)
                .Replace(" _Nonnull", "", StringComparison.Ordinal)
                .Trim()

        if value.EndsWith("*", StringComparison.Ordinal) then
            let pointee = value.Substring(0, value.Length - 1).Trim()
            let readOnly = pointee.StartsWith("const ", StringComparison.Ordinal)
            let pointee = if readOnly then pointee.Substring(6).Trim() else pointee

            bukType pointee
            |> Result.map (fun item ->
                (match readOnly, nonNull with
                 | true, true -> "Ptr["
                 | false, true -> "MutPtr["
                 | true, false -> "NullablePtr["
                 | false, false -> "NullableMutPtr[")
                + item
                + "]")
        elif value.EndsWith("]", StringComparison.Ordinal) then
            let opening = value.LastIndexOf('[')

            if opening < 1 then
                Error $"unsupported Clang type '{value}'"
            else
                match UInt64.TryParse(value.Substring(opening + 1, value.Length - opening - 2)) with
                | true, length ->
                    bukType (value.Substring(0, opening).Trim())
                    |> Result.map (fun item -> $"[{item}; {length}]")
                | _ -> Error $"unsupported incomplete/variable C array '{value}'"
        else
            match value with
            | "void" -> Ok "C.Void"
            | "char" -> Ok "C.Char"
            | "signed char" -> Ok "C.SChar"
            | "unsigned char" -> Ok "C.UChar"
            | "short"
            | "short int"
            | "signed short"
            | "signed short int" -> Ok "C.Short"
            | "unsigned short"
            | "unsigned short int" -> Ok "C.UShort"
            | "int"
            | "signed"
            | "signed int" -> Ok "C.Int"
            | "unsigned"
            | "unsigned int" -> Ok "C.UInt"
            | "long"
            | "long int"
            | "signed long"
            | "signed long int" -> Ok "C.Long"
            | "unsigned long"
            | "unsigned long int" -> Ok "C.ULong"
            | "long long"
            | "long long int"
            | "signed long long"
            | "signed long long int" -> Ok "C.LongLong"
            | "unsigned long long"
            | "unsigned long long int" -> Ok "C.ULongLong"
            | "float" -> Ok "C.Float"
            | "double" -> Ok "C.Double"
            | "wchar_t" -> Ok "C.WChar"
            | "_Bool" -> Ok "C.Bool"
            | "size_t" -> Ok "C.Size"
            | "ssize_t"
            | "ptrdiff_t" -> Ok "C.SSize"
            | name when name.StartsWith("struct ", StringComparison.Ordinal) -> Ok(name.Substring(7))
            | name when name.StartsWith("union ", StringComparison.Ordinal) -> Ok(name.Substring(6))
            | name when name.StartsWith("enum ", StringComparison.Ordinal) -> Ok(name.Substring(5))
            | name when
                name
                |> Seq.forall (fun character -> Char.IsLetterOrDigit character || character = '_')
                ->
                Ok name
            | _ -> Error $"unsupported Clang type '{value}'"

    let rec private integralValue (node: JsonElement) =
        text node "value"
        |> Option.orElseWith (fun () -> children node |> List.tryPick integralValue)

    let private typeOf (node: JsonElement) =
        match node.TryGetProperty "type" with
        | true, value -> bukType (canonicalType value)
        | _ -> Error "Clang declaration omitted canonical type"

    let private collect results result =
        match result with
        | Ok value -> value :: results
        | Error error -> raise (InvalidDataException error)

    let private declaration (node: JsonElement) =
        let kind = text node "kind" |> Option.defaultValue ""
        let name = text node "name" |> Option.defaultValue ""

        if String.IsNullOrWhiteSpace name || trueProperty node "isImplicit" then
            None
        else
            match kind with
            | "RecordDecl" when children node |> List.exists (fun child -> text child "kind" = Some "FieldDecl") ->
                let isUnion = text node "tagUsed" = Some "union"

                let fields =
                    children node
                    |> List.filter (fun child -> text child "kind" = Some "FieldDecl")
                    |> List.fold
                        (fun values field ->
                            match field.TryGetProperty "isBitfield" with
                            | true, bitfield when bitfield.ValueKind = JsonValueKind.True ->
                                let fieldName = text field "name" |> Option.defaultValue "?"
                                raise (InvalidDataException $"bitfield '{name}.{fieldName}' is unsupported")
                            | _ ->
                                typeOf field
                                |> Result.map (fun type' -> text field "name" |> Option.defaultValue "Field", type')
                                |> collect values)
                        []
                    |> List.rev

                let packed =
                    children node
                    |> List.exists (fun child -> text child "kind" = Some "PackedAttr")

                let representation = if packed then "@repr(C, packed: 1)" else "@repr(C)"

                if isUnion then
                    fields
                    |> List.map (fun (field, type') -> $"{field}({type'})")
                    |> String.concat ", "
                    |> fun body -> Some $"{representation} export unsafe union {name} {{ {body} }}"
                else
                    fields
                    |> List.map (fun (field, type') -> $"{type'} {field};")
                    |> String.concat " "
                    |> fun body -> Some $"{representation} export struct {name} {{ {body} }}"
            | "EnumDecl" ->
                let constants =
                    children node
                    |> List.filter (fun child -> text child "kind" = Some "EnumConstantDecl")
                    |> List.choose (fun child ->
                        integralValue child
                        |> Option.map (fun value ->
                            let memberName = text child "name" |> Option.defaultValue "Value"
                            $"export func {memberName}(): {name} {{ return {name} {{ Value: {value} }}; }}"))
                    |> String.concat " "

                Some $"@repr(transparent) export opaque {name}: i32 {{ {constants} }}"
            | "TypedefDecl" ->
                typeOf node
                |> function
                    | Ok type' when type' = name -> None
                    | Ok type' -> Some $"@repr(transparent) export opaque {name}: {type'};"
                    | Error _ -> None
            | "FunctionDecl" ->
                let signature =
                    match node.TryGetProperty "type" with
                    | true, typeNode -> canonicalType typeNode
                    | _ -> ""

                if
                    trueProperty node "variadic"
                    || signature.Contains("...", StringComparison.Ordinal)
                then
                    raise (InvalidDataException $"variadic function '{name}' is unsupported")

                let parameters =
                    children node
                    |> List.filter (fun child -> text child "kind" = Some "ParmVarDecl")
                    |> List.mapi (fun index parameter ->
                        typeOf parameter
                        |> Result.map (fun type' ->
                            text parameter "name" |> Option.defaultValue $"arg{index + 1}", type'))
                    |> List.fold collect []
                    |> List.rev

                let result =
                    match node.TryGetProperty "type" with
                    | true, _ ->
                        let opening = signature.IndexOf(" (", StringComparison.Ordinal)

                        if opening > 0 then
                            bukType (signature.Substring(0, opening))
                        else
                            Error $"unsupported function type '{signature}'"
                    | _ -> Error "Clang function omitted canonical type"

                let result =
                    result |> Result.defaultWith (fun error -> raise (InvalidDataException error))

                let parameters =
                    parameters
                    |> List.map (fun (name, type') -> $"{type'} {name}")
                    |> String.concat ", "

                Some $"export extern unsafe func {name}({parameters}): {result};"
            | _ -> None

    let generateConfigured (configuration: BindgenConfiguration) headerPath moduleName nativeDependency outputPath =
        let headerPath = Path.GetFullPath headerPath

        if not (File.Exists headerPath) then
            Error $"header does not exist: {headerPath}"
        elif
            not (
                Set.contains
                    configuration.Target
                    (Set.ofList [ "x86_64-pc-windows-msvc"; "x86_64-unknown-linux-gnu"; "aarch64-apple-darwin" ])
            )
        then
            Error $"unsupported bindgen target '{configuration.Target}'"
        else
            let semanticArguments = semanticArguments configuration headerPath
            let configurationHash = configurationHash configuration headerPath

            clang configuration.ClangPath semanticArguments
            |> Result.bind (fun (json, _) ->
                clang configuration.ClangPath [ "--version" ]
                |> Result.bind (fun (version, _) ->
                    try
                        use document = JsonDocument.Parse json

                        let declarations =
                            children document.RootElement |> List.choose declaration |> List.distinct

                        let source =
                            [ $"@link({nativeDependency}) module {moduleName};"; yield! declarations ]
                            |> String.concat Environment.NewLine
                            |> fun value -> value + Environment.NewLine

                        let bytes = File.ReadAllBytes headerPath

                        let hash =
                            SHA256.HashData bytes
                            |> Convert.ToHexString
                            |> fun value -> value.ToLowerInvariant()

                        let clangIdentity =
                            (version.Split([| '\n' |], StringSplitOptions.RemoveEmptyEntries)[0]).Trim()

                        let outputPath = Path.GetFullPath outputPath
                        Directory.CreateDirectory(Path.GetDirectoryName outputPath) |> ignore
                        File.WriteAllText(outputPath, source, UTF8Encoding(false))

                        let receipt =
                            { Schema = "buk.bindgen-receipt.v2"
                              HeaderSha256 = hash
                              ClangIdentity = clangIdentity
                              Target = configuration.Target
                              ModuleName = moduleName
                              NativeDependency = nativeDependency
                              ConfigurationSha256 = configurationHash
                              OutputSha256 =
                                Encoding.UTF8.GetBytes source
                                |> SHA256.HashData
                                |> Convert.ToHexString
                                |> fun value -> value.ToLowerInvariant()
                              Signature = "" }

                        let receipt =
                            { receipt with
                                Signature = sign receipt }

                        File.WriteAllText(
                            outputPath + ".receipt.json",
                            JsonSerializer.Serialize(receipt, JsonSerializerOptions(WriteIndented = true)),
                            UTF8Encoding(false)
                        )

                        Ok outputPath
                    with problem ->
                        Error $"bindgen rejected Clang facts: {problem.Message}"))

    let generate headerPath moduleName nativeDependency outputPath =
        let configuration: BindgenConfiguration =
            { Target = "x86_64-pc-windows-msvc"
              ClangPath = "clang"
              IncludeRoots = []
              Defines = []
              ClangOptions = [] }

        generateConfigured configuration headerPath moduleName nativeDependency outputPath
