namespace Buk.Compiler

open System
open System.Diagnostics
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open Buk.Base
open Buk.Project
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

type RawFfiGrant =
    { Schema: string
      ManifestSha256: string
      Package: string
      Target: string
      Modules: string list
      Signature: string }

[<RequireQualifiedAccess>]
module FfiBindgen =
    let private authorityKey () =
        let root =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Buk")

        let path = Path.Combine(root, "ffi-authority.key")
        Directory.CreateDirectory root |> ignore

        if not (File.Exists path) then
            let key = RandomNumberGenerator.GetBytes 32

            try
                use stream =
                    new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)

                stream.Write key
            with :? IOException ->
                ()

        File.ReadAllBytes path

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
        use hmac = new HMACSHA256(authorityKey ())

        receiptPayload receipt
        |> Encoding.UTF8.GetBytes
        |> hmac.ComputeHash
        |> Convert.ToHexString
        |> fun value -> value.ToLowerInvariant()

    let private grantPayload (grant: RawFfiGrant) =
        String.concat
            "\n"
            [ grant.Schema
              grant.ManifestSha256
              grant.Package
              grant.Target
              String.concat "," grant.Modules ]

    let private signGrant (grant: RawFfiGrant) =
        use hmac = new HMACSHA256(authorityKey ())

        grantPayload grant
        |> Encoding.UTF8.GetBytes
        |> hmac.ComputeHash
        |> Convert.ToHexString
        |> fun value -> value.ToLowerInvariant()

    let private grantPath (snapshot: WorkspaceSnapshot) =
        Path.Combine(Path.GetDirectoryName snapshot.ManifestPath, ".buk", "raw-ffi.grant.json")

    let grant (snapshot: WorkspaceSnapshot) =
        if not snapshot.Manifest.RawFfiRequested || snapshot.Manifest.RawFfiModules.IsEmpty then
            Error "manifest must request audited exact RawFfi modules"
        else
            let modules = snapshot.Manifest.RawFfiModules |> List.distinct |> List.sort

            let grant =
                { Schema = "buk.raw-ffi-grant.v1"
                  ManifestSha256 = ContentHash.value snapshot.Manifest.Hash
                  Package = snapshot.Manifest.Name
                  Target = snapshot.Target.Triple
                  Modules = modules
                  Signature = "" }

            let grant =
                { grant with
                    Signature = signGrant grant }

            let path = grantPath snapshot
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            File.WriteAllText(path, JsonSerializer.Serialize(grant, JsonSerializerOptions(WriteIndented = true)))
            Ok path

    let private authenticateGrant (snapshot: WorkspaceSnapshot) =
        try
            let path = grantPath snapshot

            if not (File.Exists path) then
                false
            else
                let grant = JsonSerializer.Deserialize<RawFfiGrant>(File.ReadAllText path)
                let expected = signGrant { grant with Signature = "" } |> Convert.FromHexString
                let actual = Convert.FromHexString grant.Signature

                grant.Schema = "buk.raw-ffi-grant.v1"
                && grant.ManifestSha256 = ContentHash.value snapshot.Manifest.Hash
                && grant.Package = snapshot.Manifest.Name
                && grant.Target = snapshot.Target.Triple
                && grant.Modules = (snapshot.Manifest.RawFfiModules |> List.distinct |> List.sort)
                && CryptographicOperations.FixedTimeEquals(expected.AsSpan(), actual.AsSpan())
        with _ ->
            false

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

    let authenticate (snapshot: WorkspaceSnapshot) =
        let moduleName =
            Parser.parse snapshot.EntrySource
            |> _.ModulePath
            |> List.map _.Text
            |> String.concat "."

        if
            not snapshot.Manifest.RawFfiRequested
            || not (snapshot.Manifest.RawFfiModules |> List.contains moduleName)
        then
            false
        elif authenticateGrant snapshot then
            true
        else
            let receiptPath = snapshot.EntryPath + ".receipt.json"

            try
                if not (File.Exists receiptPath) then
                    false
                else
                    let receipt =
                        JsonSerializer.Deserialize<BindgenReceipt>(File.ReadAllText receiptPath)

                    let sourceHash =
                        File.ReadAllBytes snapshot.EntryPath
                        |> SHA256.HashData
                        |> Convert.ToHexString
                        |> fun value -> value.ToLowerInvariant()

                    let expected = sign { receipt with Signature = "" }
                    let expectedBytes = Convert.FromHexString expected
                    let signatureBytes = Convert.FromHexString receipt.Signature

                    let configurationMatches =
                        snapshot.Manifest.NativeDependencies
                        |> List.filter (fun dependency -> dependency.Name = receipt.NativeDependency)
                        |> List.exists (fun dependency ->
                            let root = Path.GetDirectoryName snapshot.ManifestPath

                            let configuration: BindgenConfiguration =
                                { Target = snapshot.Target.Triple
                                  ClangPath =
                                    if dependency.Clang = "sdk-default" then
                                        "clang"
                                    else
                                        dependency.Clang
                                  IncludeRoots =
                                    dependency.IncludeRoots
                                    |> List.map (fun path -> Path.GetFullPath(Path.Combine(root, path)))
                                  Defines = dependency.Defines
                                  ClangOptions = dependency.ClangOptions }

                            dependency.Headers
                            |> List.exists (fun header ->
                                let path = Path.GetFullPath(Path.Combine(root, header))

                                File.Exists path
                                && (File.ReadAllBytes path
                                    |> SHA256.HashData
                                    |> Convert.ToHexString
                                    |> fun value -> value.ToLowerInvariant()) = receipt.HeaderSha256
                                && configurationHash configuration path = receipt.ConfigurationSha256))

                    receipt.Schema = "buk.bindgen-receipt.v1"
                    && receipt.Target = snapshot.Target.Triple
                    && snapshot.Manifest.RawFfiModules |> List.contains receipt.ModuleName
                    && sourceHash = receipt.OutputSha256
                    && configurationMatches
                    && CryptographicOperations.FixedTimeEquals(expectedBytes.AsSpan(), signatureBytes.AsSpan())
            with _ ->
                false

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
                            { Schema = "buk.bindgen-receipt.v1"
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
