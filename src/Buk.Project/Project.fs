namespace Buk.Project

open System
open System.IO
open System.Runtime.InteropServices
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open Buk.Base
open Buk.SourceSyntax

type ProjectErrorKind =
    | Manifest
    | Input
    | Infrastructure
    | Unsupported

type ProjectError =
    { Id: string
      Kind: ProjectErrorKind
      Message: string }

type ManifestNativeInputKind =
    | ManifestSystemLibrary
    | ManifestStaticArchive
    | ManifestImportLibrary
    | ManifestDynamicLibrary
    | ManifestObjectFile
    | ManifestAppleFramework

type ManifestNativeInput =
    { Id: string
      Kind: ManifestNativeInputKind
      Path: string option
      Name: string option
      Deployment: string option
      Loader: string option
      Runtime: string option }

type ManifestNativeOrder =
    | ManifestInput of string
    | ManifestGroup of string list
    | ManifestWholeArchive of string

type ManifestRuntimePayload =
    { Id: string
      Path: string
      Destination: string
      Loader: string }

type ManifestNativeTarget =
    { Triple: string
      Inputs: ManifestNativeInput list
      Order: ManifestNativeOrder list
      Runtime: ManifestRuntimePayload list }

type ManifestNativeDependency =
    { Name: string
      Headers: string list
      IncludeRoots: string list
      Defines: string list
      ClangOptions: string list
      Treaties: string list
      Language: string
      Clang: string
      Targets: ManifestNativeTarget list }

type ResolvedNativeInput =
    { Dependency: string
      Id: string
      Kind: ManifestNativeInputKind
      Path: string option
      SdkName: string option
      Identity: ContentHash }

type ResolvedNativeOrder =
    | ResolvedInput of string
    | ResolvedGroup of string list
    | ResolvedWholeArchive of string

type ResolvedRuntimePayload =
    { Id: string
      SourcePath: string
      Destination: string
      Loader: string
      Identity: ContentHash }

type ManifestDependency =
    { Alias: string
      Path: string
      Version: string option }

type PackageManifest =
    { Name: string
      Version: string
      Kind: string
      Root: string
      Entry: string option
      TargetSources: (string * string) list
      Dependencies: ManifestDependency list
      StrictUnsafeReasons: bool
      RawFfiRequested: bool
      RawFfiModules: string list
      NativeDependencies: ManifestNativeDependency list
      Hash: ContentHash }

type TargetIdentity =
    { Triple: string
      DataLayout: string
      LinkerKind: string }

type CodegenTarget =
    | WindowsX64
    | LinuxX64Llvm

type WorkspaceSnapshot =
    { ManifestPath: string
      Manifest: PackageManifest
      EntryPath: string
      EntrySource: SourceText
      Dependencies: (string * WorkspaceSnapshot) list
      NativeInputs: ResolvedNativeInput list
      NativeOrder: ResolvedNativeOrder list
      RuntimePayloads: ResolvedRuntimePayload list
      Target: TargetIdentity
      Profile: string
      ToolchainIdentity: string
      Identity: ContentHash }

[<RequireQualifiedAccess>]
module Target =
    let classifyCodegen target =
        match target.Triple, target.DataLayout, target.LinkerKind with
        | "x86_64-pc-windows-msvc",
          "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128",
          "lld-link" -> Some WindowsX64
        | "x86_64-unknown-linux-gnu",
          "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128",
          "clang" -> Some LinuxX64Llvm
        | _ -> None

    let isCodegenSupported target = classifyCodegen target |> Option.isSome

    let isAdmitted target = classifyCodegen target |> Option.isSome

    let admittedHost () =
        if
            RuntimeInformation.IsOSPlatform OSPlatform.Windows
            && RuntimeInformation.OSArchitecture = Architecture.X64
        then
            Ok
                { Triple = "x86_64-pc-windows-msvc"
                  DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
                  LinkerKind = "lld-link" }
        elif
            RuntimeInformation.IsOSPlatform OSPlatform.Linux
            && RuntimeInformation.OSArchitecture = Architecture.X64
        then
            Ok
                { Triple = "x86_64-unknown-linux-gnu"
                  DataLayout = "e-m:e-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
                  LinkerKind = "clang" }
        else
            Error
                { Id = "PRJ020"
                  Kind = Unsupported
                  Message =
                    $"unsupported host target: {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}" }

[<RequireQualifiedAccess>]
module Loader =
    let private error id kind message =
        { Id = id
          Kind = kind
          Message = message }

    let private parseQuoted lineNumber (value: string) =
        let trimmed = value.Trim()

        if trimmed.Length >= 2 && trimmed[0] = '"' && trimmed[trimmed.Length - 1] = '"' then
            let parsed = trimmed.Substring(1, trimmed.Length - 2)

            if parsed |> Seq.exists Char.IsControl then
                Error(error "PRJ003" Manifest $"line {lineNumber}: control character in quoted string")
            else
                Ok parsed
        else
            Error(error "PRJ003" Manifest $"line {lineNumber}: expected quoted string")

    let private semVer =
        Regex(
            "^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)(?:\\.(?:0|[1-9][0-9]*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\\+[0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*)?$",
            RegexOptions.CultureInvariant
        )

    let private isExactSemVer (value: string) = semVer.IsMatch value

    let private parseManifest (bytes: byte array) =
        let text = UTF8Encoding(false, true).GetString bytes
        let fields = Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal)

        let dependencies =
            Collections.Generic.Dictionary<string, string * string option>(StringComparer.Ordinal)

        let extensionFields =
            Collections.Generic.Dictionary<string * string, string>(HashIdentity.Structural)

        let errors = ResizeArray<ProjectError>()
        let mutable table = ""

        let statements = ResizeArray<int * string>()
        let mutable pending: (int * string * int) option = None

        let bracketDelta (value: string) =
            value
            |> Seq.sumBy (function
                | '[' -> 1
                | ']' -> -1
                | _ -> 0)

        for index, rawLine in text.Replace("\r\n", "\n").Split('\n') |> Array.indexed do
            let line = rawLine.Trim()

            match pending with
            | Some(lineNumber, value, depth) ->
                let combined = value + " " + line
                let nextDepth = depth + bracketDelta line

                if nextDepth = 0 then
                    statements.Add(lineNumber, combined)
                    pending <- None
                else
                    pending <- Some(lineNumber, combined, nextDepth)
            | None ->
                let separator = line.IndexOf('=')

                let depth =
                    if separator >= 0 then
                        bracketDelta (line.Substring(separator + 1))
                    else
                        0

                if separator >= 0 && depth > 0 then
                    pending <- Some(index + 1, line, depth)
                else
                    statements.Add(index + 1, line)

        if pending.IsSome then
            errors.Add(error "PRJ003" Manifest "unterminated manifest array")

        for lineNumber, line in statements do

            if line <> "" && not (line.StartsWith('#')) then
                if line.StartsWith('[') then
                    if line = "[package]" then
                        table <- "package"
                    elif line = "[dependencies]" then
                        table <- "dependencies"
                    elif
                        line = "[unsafe]"
                        || line.StartsWith("[native.", StringComparison.Ordinal)
                        || line.StartsWith("[source.targets.\"", StringComparison.Ordinal)
                    then
                        table <- line.Substring(1, line.Length - 2)
                    else
                        table <- ""
                        errors.Add(error "PRJ002" Unsupported $"line {lineNumber}: unsupported manifest table '{line}'")
                else
                    let separator = line.IndexOf('=')

                    if separator < 1 then
                        errors.Add(error "PRJ003" Manifest $"line {lineNumber}: malformed manifest assignment")
                    elif table = "" then
                        errors.Add(error "PRJ001" Manifest $"line {lineNumber}: package field outside [package]")
                    elif table = "dependencies" then
                        let alias = line.Substring(0, separator).Trim()
                        let value = line.Substring(separator + 1).Trim()
                        let path = Regex.Match(value, "(?:^|[,\\s])path\\s*=\\s*\"([^\"]+)\"")
                        let version = Regex.Match(value, "(?:^|[,\\s])version\\s*=\\s*\"([^\"]+)\"")

                        let residue =
                            Regex
                                .Replace(value, "(?:path|version)\\s*=\\s*\"[^\"]+\"", "")
                                .Replace("{", "")
                                .Replace("}", "")
                                .Replace(",", "")
                                .Trim()

                        if
                            not (Regex.IsMatch(alias, "^[A-Za-z][A-Za-z0-9_-]*$"))
                            || not path.Success
                            || residue <> ""
                        then
                            errors.Add(
                                error
                                    "PRJ003"
                                    Manifest
                                    $"line {lineNumber}: dependency must be 'name = {{ path = \"...\", version = \"x.y.z\" }}'"
                            )
                        elif version.Success && not (isExactSemVer version.Groups[1].Value) then
                            errors.Add(
                                error "PRJ003" Manifest $"line {lineNumber}: dependency version must be exact SemVer"
                            )
                        elif dependencies.ContainsKey alias then
                            errors.Add(error "PRJ004" Manifest $"line {lineNumber}: duplicate dependency '{alias}'")
                        else
                            dependencies.Add(
                                alias,
                                (path.Groups[1].Value,
                                 if version.Success then
                                     Some version.Groups[1].Value
                                 else
                                     None)
                            )
                    elif
                        table = "unsafe"
                        || table.StartsWith("native.", StringComparison.Ordinal)
                        || table.StartsWith("source.targets.\"", StringComparison.Ordinal)
                    then
                        let key = line.Substring(0, separator).Trim()
                        let value = line.Substring(separator + 1).Trim()
                        let identity = table, key

                        if extensionFields.ContainsKey identity then
                            errors.Add(error "PRJ004" Manifest $"line {lineNumber}: duplicate field '{table}.{key}'")
                        else
                            extensionFields.Add(identity, value)
                    else
                        let key = line.Substring(0, separator).Trim()

                        if
                            key <> "name"
                            && key <> "version"
                            && key <> "kind"
                            && key <> "root"
                            && key <> "entry"
                        then
                            errors.Add(
                                error "PRJ002" Unsupported $"line {lineNumber}: unsupported package field '{key}'"
                            )
                        elif fields.ContainsKey key then
                            errors.Add(error "PRJ004" Manifest $"line {lineNumber}: duplicate package field '{key}'")
                        else
                            match parseQuoted lineNumber (line.Substring(separator + 1)) with
                            | Ok value -> fields.Add(key, value)
                            | Error problem -> errors.Add problem

        if not (text.Split('\n') |> Array.exists (fun line -> line.Trim() = "[package]")) then
            errors.Add(error "PRJ001" Manifest "missing [package] table")

        for required in [ "name" ] do
            if not (fields.ContainsKey required) then
                errors.Add(error "PRJ005" Manifest $"missing package.{required}")

        let allowedExtensionField table key =
            if table = "unsafe" then
                Set.contains key (Set.ofList [ "reasons"; "raw_ffi"; "raw_ffi_modules" ])
            elif Regex.IsMatch(table, "^source\.targets\.\"[^\"]+\"$") then
                key = "path"
            elif Regex.IsMatch(table, "^native\.[A-Za-z][A-Za-z0-9_-]*$") then
                Set.contains
                    key
                    (Set.ofList
                        [ "headers"
                          "include_roots"
                          "defines"
                          "clang_options"
                          "treaties"
                          "language"
                          "clang" ])
            elif Regex.IsMatch(table, "^native\.[A-Za-z][A-Za-z0-9_-]*\.targets\.\"[^\"]+\"$") then
                key = "order" || key = "runtime"
            elif
                Regex.IsMatch(
                    table,
                    "^native\.[A-Za-z][A-Za-z0-9_-]*\.targets\.\"[^\"]+\"\.inputs\.[A-Za-z][A-Za-z0-9_-]*$"
                )
            then
                Set.contains key (Set.ofList [ "kind"; "path"; "name"; "deployment"; "loader"; "runtime" ])
            else
                false

        for KeyValue((extensionTable, extensionKey), _) in extensionFields do
            if not (allowedExtensionField extensionTable extensionKey) then
                errors.Add(error "PRJ002" Unsupported $"unsupported manifest field '{extensionTable}.{extensionKey}'")

        let fieldOr key fallback =
            match fields.TryGetValue key with
            | true, value -> value
            | false, _ -> fallback

        if errors.Count > 0 then
            Error(errors |> Seq.toList)
        elif fields.ContainsKey "version" && not (isExactSemVer fields["version"]) then
            Error [ error "PRJ003" Manifest "package.version must be exact SemVer" ]
        elif
            fieldOr "kind" "library" <> "executable"
            && fieldOr "kind" "library" <> "library"
        then
            Error [ error "PRJ006" Unsupported "package.kind must be executable or library" ]
        elif not (Regex.IsMatch(fields["name"], "^[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z][A-Za-z0-9_-]*)*$")) then
            Error [ error "PRJ008" Manifest "package.name must be a portable identifier" ]
        elif fieldOr "kind" "library" = "executable" && not (fields.ContainsKey "entry") then
            Error [ error "PRJ005" Manifest "missing package.entry" ]
        elif fieldOr "kind" "library" = "library" && fields.ContainsKey "entry" then
            Error [ error "PRJ009" Manifest "library packages omit package.entry" ]
        elif
            fields.ContainsKey "entry"
            && not (fields["entry"].EndsWith(".buk", StringComparison.OrdinalIgnoreCase))
        then
            Error [ error "PRJ007" Manifest "package.entry must name a .buk file" ]
        else
            let extension table key =
                match extensionFields.TryGetValue((table, key)) with
                | true, value -> Some value
                | _ -> None

            let quotedArray table key =
                match extension table key with
                | None -> Ok []
                | Some value when value.StartsWith('[') && value.EndsWith(']') ->
                    let matches = Regex.Matches(value, "\"([^\"]*)\"") |> Seq.cast<Match> |> Seq.toList

                    let residue =
                        Regex.Replace(value, "\"[^\"]*\"", "").Replace("[", "").Replace("]", "").Replace(",", "").Trim()

                    if residue = "" then
                        Ok(matches |> List.map (fun item -> item.Groups[1].Value))
                    else
                        Error(error "PRJ003" Manifest $"{table}.{key} must be an array of strings")
                | Some _ -> Error(error "PRJ003" Manifest $"{table}.{key} must be an array of strings")

            let quotedDefault table key fallback =
                match extension table key with
                | None -> Ok fallback
                | Some value -> parseQuoted 0 value

            let targetSources =
                extensionFields.Keys
                |> Seq.choose (fun (table, key) ->
                    let matched = Regex.Match(table, "^source\.targets\.\"([^\"]+)\"$")

                    if matched.Success && key = "path" then
                        Some(matched.Groups[1].Value, extensionFields[(table, key)])
                    else
                        None)
                |> Seq.sortBy fst
                |> Seq.map (fun (triple, value) -> parseQuoted 0 value |> Result.map (fun path -> triple, path))
                |> Seq.fold
                    (fun state item ->
                        state
                        |> Result.bind (fun values -> item |> Result.map (fun value -> value :: values)))
                    (Ok [])
                |> Result.map List.rev

            let parseKind =
                function
                | "system-library" -> Ok ManifestSystemLibrary
                | "static-archive" -> Ok ManifestStaticArchive
                | "import-library" -> Ok ManifestImportLibrary
                | "dynamic-library" -> Ok ManifestDynamicLibrary
                | "object-file" -> Ok ManifestObjectFile
                | "apple-framework" -> Ok ManifestAppleFramework
                | value -> Error(error "PRJ002" Unsupported $"unsupported native input kind '{value}'")

            let nativeNames =
                extensionFields.Keys
                |> Seq.choose (fun (table, _) ->
                    let matched = Regex.Match(table, "^native\.([A-Za-z][A-Za-z0-9_-]*)(?:\.|$)")

                    if matched.Success then
                        Some matched.Groups[1].Value
                    else
                        None)
                |> Seq.distinct
                |> Seq.sort
                |> Seq.toList

            let parseNative name =
                let baseTable = $"native.{name}"

                let targetTriples =
                    extensionFields.Keys
                    |> Seq.choose (fun (table, _) ->
                        let matched =
                            Regex.Match(table, $"^native\.{Regex.Escape name}\.targets\.\"([^\"]+)\"")

                        if matched.Success then
                            Some matched.Groups[1].Value
                        else
                            None)
                    |> Seq.distinct
                    |> Seq.sort
                    |> Seq.toList

                let parseTarget triple =
                    let table = $"{baseTable}.targets.\"{triple}\""

                    let inputs =
                        extensionFields.Keys
                        |> Seq.choose (fun (candidate, _) ->
                            let prefix = table + ".inputs."

                            if candidate.StartsWith(prefix, StringComparison.Ordinal) then
                                Some(candidate.Substring(prefix.Length))
                            else
                                None)
                        |> Seq.distinct
                        |> Seq.sort
                        |> Seq.map (fun id ->
                            let inputTable = table + ".inputs." + id

                            quotedDefault inputTable "kind" ""
                            |> Result.bind parseKind
                            |> Result.bind (fun kind ->
                                let optional key =
                                    match extension inputTable key with
                                    | None -> Ok None
                                    | Some value -> parseQuoted 0 value |> Result.map Some

                                optional "path"
                                |> Result.bind (fun path ->
                                    optional "name"
                                    |> Result.bind (fun sdkName ->
                                        optional "deployment"
                                        |> Result.bind (fun deployment ->
                                            optional "loader"
                                            |> Result.bind (fun loader ->
                                                optional "runtime"
                                                |> Result.bind (fun runtime ->
                                                    let validSource =
                                                        match kind with
                                                        | ManifestSystemLibrary
                                                        | ManifestAppleFramework -> sdkName.IsSome && path.IsNone
                                                        | _ -> path.IsSome && sdkName.IsNone

                                                    if not validSource then
                                                        Error(
                                                            error
                                                                "PRJ003"
                                                                Manifest
                                                                $"native input '{id}' has an invalid kind/source pairing"
                                                        )
                                                    else
                                                        Ok
                                                            { Id = id
                                                              Kind = kind
                                                              Path = path
                                                              Name = sdkName
                                                              Deployment = deployment
                                                              Loader = loader
                                                              Runtime = runtime })))))))
                        |> Seq.toList

                    let order =
                        match extension table "order" with
                        | None -> Error(error "PRJ005" Manifest $"missing {table}.order")
                        | Some value ->
                            let items =
                                Regex.Matches(
                                    value,
                                    "\{\s*(input|whole_archive)\s*=\s*\"([^\"]+)\"\s*\}|\{\s*group\s*=\s*\[([^\]]*)\]\s*\}"
                                )
                                |> Seq.cast<Match>
                                |> Seq.toList

                            let residue =
                                Regex
                                    .Replace(value, "\{[^{}]+\}", "")
                                    .Replace("[", "")
                                    .Replace("]", "")
                                    .Replace(",", "")
                                    .Trim()

                            if residue <> "" then
                                Error(error "PRJ003" Manifest $"invalid native order for '{name}'")
                            else
                                items
                                |> List.map (fun item ->
                                    match item.Groups[1].Value with
                                    | "input" -> ManifestInput item.Groups[2].Value
                                    | "whole_archive" -> ManifestWholeArchive item.Groups[2].Value
                                    | _ ->
                                        Regex.Matches(item.Groups[3].Value, "\"([^\"]+)\"")
                                        |> Seq.cast<Match>
                                        |> Seq.map (fun value -> value.Groups[1].Value)
                                        |> Seq.toList
                                        |> ManifestGroup)
                                |> Ok

                    let runtime =
                        match extension table "runtime" with
                        | None -> Ok []
                        | Some value ->
                            let objects = Regex.Matches(value, "\{([^{}]+)\}") |> Seq.cast<Match> |> Seq.toList

                            let residue =
                                Regex
                                    .Replace(value, "\{[^{}]+\}", "")
                                    .Replace("[", "")
                                    .Replace("]", "")
                                    .Replace(",", "")
                                    .Trim()

                            let parsePayload (item: Match) =
                                let fields =
                                    Regex.Matches(item.Groups[1].Value, "([A-Za-z_]+)\s*=\s*\"([^\"]*)\"")
                                    |> Seq.cast<Match>
                                    |> Seq.map (fun field -> field.Groups[1].Value, field.Groups[2].Value)
                                    |> Seq.toList

                                let field name =
                                    fields |> List.tryFind (fst >> (=) name) |> Option.map snd

                                let fieldResidue =
                                    Regex
                                        .Replace(item.Groups[1].Value, "[A-Za-z_]+\s*=\s*\"[^\"]*\"", "")
                                        .Replace(",", "")
                                        .Trim()

                                match field "id", field "path", field "destination", field "loader" with
                                | Some id, Some path, Some destination, Some loader when
                                    fields.Length = 4 && fieldResidue = ""
                                    ->
                                    Ok
                                        { Id = id
                                          Path = path
                                          Destination = destination
                                          Loader = loader }
                                | _ ->
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native runtime for '{name}' requires id, path, destination, and loader"
                                    )

                            if residue <> "" then
                                Error(error "PRJ003" Manifest $"invalid native runtime for '{name}'")
                            else
                                objects
                                |> List.map parsePayload
                                |> List.fold
                                    (fun state payload ->
                                        state
                                        |> Result.bind (fun values ->
                                            payload |> Result.map (fun value -> value :: values)))
                                    (Ok [])
                                |> Result.map List.rev

                    inputs
                    |> List.fold
                        (fun state input ->
                            state
                            |> Result.bind (fun values -> input |> Result.map (fun value -> value :: values)))
                        (Ok [])
                    |> Result.bind (fun inputs ->
                        order
                        |> Result.bind (fun order ->
                            runtime
                            |> Result.bind (fun runtime ->
                                let inputs = List.rev inputs
                                let ids = inputs |> List.map _.Id |> Set.ofList

                                let orderedIds =
                                    order
                                    |> List.collect (function
                                        | ManifestInput id
                                        | ManifestWholeArchive id -> [ id ]
                                        | ManifestGroup values -> values)

                                let runtimeById =
                                    runtime |> List.map (fun payload -> payload.Id, payload) |> Map.ofList

                                let invalidInput =
                                    inputs
                                    |> List.tryFind (fun input ->
                                        match input.Kind, input.Deployment, input.Loader, input.Runtime with
                                        | (ManifestImportLibrary | ManifestDynamicLibrary),
                                          Some "packaged",
                                          Some loader,
                                          Some id ->
                                            match Map.tryFind id runtimeById with
                                            | Some payload -> payload.Loader <> loader
                                            | None -> true
                                        | (ManifestImportLibrary | ManifestDynamicLibrary),
                                          Some "external",
                                          Some _,
                                          None -> false
                                        | ManifestImportLibrary, _, _, _
                                        | ManifestDynamicLibrary, _, _, _ -> true
                                        | _, None, None, None -> false
                                        | _ -> true)

                                let invalidOrder =
                                    order
                                    |> List.exists (function
                                        | ManifestGroup values ->
                                            values
                                            |> List.exists (fun id ->
                                                inputs
                                                |> List.tryFind (fun input -> input.Id = id)
                                                |> Option.exists (fun input -> input.Kind <> ManifestStaticArchive))
                                        | ManifestWholeArchive id ->
                                            inputs
                                            |> List.tryFind (fun input -> input.Id = id)
                                            |> Option.exists (fun input -> input.Kind <> ManifestStaticArchive)
                                        | ManifestInput _ -> false)

                                if orderedIds |> List.exists (ids.Contains >> not) then
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native order for '{name}' references an unknown input"
                                    )
                                elif runtime |> List.map _.Id |> List.distinct |> List.length <> runtime.Length then
                                    Error(error "PRJ004" Manifest $"native runtime for '{name}' has duplicate ids")
                                elif invalidInput.IsSome then
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native input '{invalidInput.Value.Id}' has invalid deployment"
                                    )
                                elif invalidOrder then
                                    Error(
                                        error
                                            "PRJ003"
                                            Manifest
                                            $"native archive policy for '{name}' requires static archives"
                                    )
                                else
                                    Ok
                                        { Triple = triple
                                          Inputs = inputs
                                          Order = order
                                          Runtime = runtime })))

                quotedArray baseTable "headers"
                |> Result.bind (fun headers ->
                    quotedArray baseTable "include_roots"
                    |> Result.bind (fun includeRoots ->
                        quotedArray baseTable "defines"
                        |> Result.bind (fun defines ->
                            quotedArray baseTable "clang_options"
                            |> Result.bind (fun clangOptions ->
                                quotedArray baseTable "treaties"
                                |> Result.bind (fun treaties ->
                                    quotedDefault baseTable "language" "c"
                                    |> Result.bind (fun language ->
                                        quotedDefault baseTable "clang" "sdk-default"
                                        |> Result.bind (fun clang ->
                                            targetTriples
                                            |> List.map parseTarget
                                            |> List.fold
                                                (fun state target ->
                                                    state
                                                    |> Result.bind (fun values ->
                                                        target |> Result.map (fun value -> value :: values)))
                                                (Ok [])
                                            |> Result.map (fun targets ->
                                                { Name = name
                                                  Headers = headers
                                                  IncludeRoots = includeRoots
                                                  Defines = defines
                                                  ClangOptions = clangOptions
                                                  Treaties = treaties
                                                  Language = language
                                                  Clang = clang
                                                  Targets = List.rev targets }))))))))

            let nativeDependencies =
                nativeNames
                |> List.map parseNative
                |> List.fold
                    (fun state dependency ->
                        state
                        |> Result.bind (fun values -> dependency |> Result.map (fun value -> value :: values)))
                    (Ok [])

            let unsafeReasons = quotedDefault "unsafe" "reasons" "review"
            let rawFfi = quotedDefault "unsafe" "raw_ffi" "deny"
            let rawModules = quotedArray "unsafe" "raw_ffi_modules"

            targetSources
            |> Result.bind (fun targetSources ->
                nativeDependencies
                |> Result.bind (fun nativeDependencies ->
                    unsafeReasons
                    |> Result.bind (fun unsafeReasons ->
                        rawFfi
                        |> Result.bind (fun rawFfi ->
                            rawModules
                            |> Result.bind (fun rawModules ->
                                if unsafeReasons <> "review" && unsafeReasons <> "strict" then
                                    Error(error "PRJ002" Unsupported "unsafe.reasons must be review or strict")
                                elif rawFfi <> "deny" && rawFfi <> "audited" then
                                    Error(error "PRJ002" Unsupported "unsafe.raw_ffi must be deny or audited")
                                elif rawFfi = "deny" && not rawModules.IsEmpty then
                                    Error(
                                        error "PRJ003" Manifest "raw_ffi_modules requires unsafe.raw_ffi = audited"
                                    )
                                else
                                    Ok(targetSources, nativeDependencies, unsafeReasons, rawFfi, rawModules))))))
            |> Result.map (fun (targetSources, nativeDependencies, unsafeReasons, rawFfi, rawModules) ->
                { Name = fields["name"]
                  Version = fieldOr "version" "0.0.0"
                  Kind = fieldOr "kind" "library"
                  Root = fieldOr "root" "src"
                  Entry =
                    if fields.ContainsKey "entry" then
                        Some fields["entry"]
                    else
                        None
                  TargetSources = targetSources
                  Dependencies =
                    dependencies
                    |> Seq.map (fun pair ->
                        { Alias = pair.Key
                          Path = fst pair.Value
                          Version = snd pair.Value })
                    |> Seq.sortBy _.Alias
                    |> Seq.toList
                  StrictUnsafeReasons = unsafeReasons = "strict"
                  RawFfiRequested = rawFfi = "audited"
                  RawFfiModules = rawModules
                  NativeDependencies = List.rev nativeDependencies
                  Hash = ContentHash.ofBytes bytes })
            |> Result.mapError List.singleton

    let private resolveNative
        (packagePath: string)
        (packageName: string)
        (target: TargetIdentity)
        (toolchainIdentity: string)
        (dependencies: ManifestNativeDependency list)
        =
        let packageRoot = Path.GetDirectoryName packagePath

        let prefix =
            packageRoot.TrimEnd(Path.DirectorySeparatorChar)
            + string Path.DirectorySeparatorChar

        let confined relative =
            let path = Path.GetFullPath(relative, packageRoot)

            if
                Path.IsPathRooted relative
                || not (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            then
                Error [ error "PRJ011" Manifest $"native path '{relative}' escapes the package root" ]
            else
                Ok path

        dependencies
        |> List.sortBy _.Name
        |> List.fold
            (fun state (dependency: ManifestNativeDependency) ->
                state
                |> Result.bind (fun (inputs, order, runtime) ->
                    match
                        dependency.Targets
                        |> List.tryFind (fun selected -> selected.Triple = target.Triple)
                    with
                    | None ->
                        Error
                            [ error
                                  "PRJ025"
                                  Unsupported
                                  $"native dependency '{dependency.Name}' has no target '{target.Triple}'" ]
                    | Some selected ->
                        let dependencyId = packageName + "/" + dependency.Name
                        let qualify id = dependencyId + "/" + id

                        let resolveInput (input: ManifestNativeInput) =
                            match input.Path, input.Name with
                            | Some relative, None ->
                                confined relative
                                |> Result.bind (fun path ->
                                    if not (File.Exists path) then
                                        Error [ error "PRJ026" Input $"native input does not exist: {path}" ]
                                    else
                                        Ok
                                            { Dependency = dependencyId
                                              Id = qualify input.Id
                                              Kind = input.Kind
                                              Path = Some path
                                              SdkName = None
                                              Identity = File.ReadAllBytes path |> ContentHash.ofBytes })
                            | None, Some name when
                                input.Kind = ManifestSystemLibrary || input.Kind = ManifestAppleFramework
                                ->
                                Ok
                                    { Dependency = dependencyId
                                      Id = qualify input.Id
                                      Kind = input.Kind
                                      Path = None
                                      SdkName = Some name
                                      Identity = ContentHash.ofString $"{toolchainIdentity}|{target.Triple}|{name}" }
                            | _ ->
                                Error
                                    [ error
                                          "PRJ027"
                                          Manifest
                                          $"native input '{input.Id}' has an invalid kind/source pairing" ]

                        let resolveRuntime (payload: ManifestRuntimePayload) =
                            confined payload.Path
                            |> Result.bind (fun path ->
                                if not (File.Exists path) then
                                    Error [ error "PRJ028" Input $"runtime payload does not exist: {path}" ]
                                else
                                    Ok
                                        { Id = qualify payload.Id
                                          SourcePath = path
                                          Destination = payload.Destination
                                          Loader = payload.Loader
                                          Identity = File.ReadAllBytes path |> ContentHash.ofBytes })

                        selected.Inputs
                        |> List.map resolveInput
                        |> List.fold
                            (fun current value ->
                                current
                                |> Result.bind (fun values ->
                                    value |> Result.map (fun resolved -> resolved :: values)))
                            (Ok [])
                        |> Result.bind (fun selectedInputs ->
                            selected.Runtime
                            |> List.map resolveRuntime
                            |> List.fold
                                (fun current value ->
                                    current
                                    |> Result.bind (fun values ->
                                        value |> Result.map (fun resolved -> resolved :: values)))
                                (Ok [])
                            |> Result.map (fun selectedRuntime ->
                                List.rev selectedInputs @ inputs,
                                order
                                @ (selected.Order
                                   |> List.map (function
                                       | ManifestInput id -> ResolvedInput(qualify id)
                                       | ManifestGroup ids -> ResolvedGroup(List.map qualify ids)
                                       | ManifestWholeArchive id -> ResolvedWholeArchive(qualify id))),
                                List.rev selectedRuntime @ runtime))))
            (Ok([], [], []))

    let load manifestPath target profile toolchainIdentity =
        try
            let snapshots =
                Collections.Generic.Dictionary<string, WorkspaceSnapshot>(StringComparer.OrdinalIgnoreCase)

            let rec loadManifest visiting manifestPath =
                let fullManifestPath = Path.GetFullPath manifestPath

                if
                    visiting
                    |> Set.exists (fun path -> StringComparer.OrdinalIgnoreCase.Equals(path, fullManifestPath))
                then
                    Error [ error "PRJ016" Manifest $"dependency cycle reaches: {fullManifestPath}" ]
                elif snapshots.ContainsKey fullManifestPath then
                    Ok snapshots[fullManifestPath]
                elif not (File.Exists fullManifestPath) then
                    Error [ error "PRJ010" Input $"manifest does not exist: {fullManifestPath}" ]
                else
                    let manifestBytes = File.ReadAllBytes fullManifestPath

                    match parseManifest manifestBytes with
                    | Error errors -> Error errors
                    | Ok manifest ->
                        (let packageDirectory = Path.GetDirectoryName fullManifestPath
                         let rootPath = Path.GetFullPath(manifest.Root, packageDirectory)

                         let packagePrefix =
                             packageDirectory.TrimEnd(Path.DirectorySeparatorChar)
                             + string Path.DirectorySeparatorChar

                         if
                             Path.IsPathRooted manifest.Root
                             || manifest.Entry |> Option.exists Path.IsPathRooted
                             || manifest.TargetSources |> List.exists (snd >> Path.IsPathRooted)
                             || not (rootPath.StartsWith(packagePrefix, StringComparison.OrdinalIgnoreCase))
                         then
                             Error [ error "PRJ011" Manifest "package.root or package.entry escapes the package root" ]
                         else
                             let dependencies =
                                 manifest.Dependencies
                                 |> List.fold
                                     (fun state requirement ->
                                         state
                                         |> Result.bind (fun values ->
                                             if Path.IsPathRooted requirement.Path then
                                                 Error [ error "PRJ011" Manifest "dependency.path must be relative" ]
                                             else
                                                 loadManifest
                                                     (Set.add fullManifestPath visiting)
                                                     (Path.Combine(
                                                         Path.GetFullPath(requirement.Path, packageDirectory),
                                                         "buk.toml"
                                                     ))
                                                 |> Result.bind (fun dependency ->
                                                     if dependency.Manifest.Kind <> "library" then
                                                         Error
                                                             [ error
                                                                   "PRJ018"
                                                                   Manifest
                                                                   $"dependency '{dependency.Manifest.Name}' is not a library" ]
                                                     elif
                                                         requirement.Version
                                                         |> Option.exists ((<>) dependency.Manifest.Version)
                                                     then
                                                         Error
                                                             [ error
                                                                   "PRJ022"
                                                                   Manifest
                                                                   $"dependency '{dependency.Manifest.Name}' resolved version '{dependency.Manifest.Version}', expected exact '{requirement.Version.Value}'" ]
                                                     else
                                                         Ok((requirement.Alias, dependency) :: values))))
                                     (Ok [])
                                 |> Result.map List.rev

                             dependencies
                             |> Result.bind (fun dependencies ->
                                 let sourcePath =
                                     match manifest.TargetSources with
                                     | _ :: _ ->
                                         match manifest.TargetSources |> List.tryFind (fst >> (=) target.Triple) with
                                         | Some(_, path) -> Ok(Path.GetFullPath(path, packageDirectory))
                                         | None ->
                                             Error
                                                 [ error
                                                       "PRJ021"
                                                       Unsupported
                                                       $"package '{manifest.Name}' has no source for target '{target.Triple}'" ]
                                     | [] ->
                                         match manifest.Entry with
                                         | Some entry -> Ok(Path.GetFullPath(entry, packageDirectory))
                                         | None ->
                                             let sources =
                                                 if Directory.Exists rootPath then
                                                     Directory.GetFiles(rootPath, "*.buk", SearchOption.AllDirectories)
                                                     |> Array.sortWith (fun left right ->
                                                         StringComparer.Ordinal.Compare(left, right))
                                                 else
                                                     [||]

                                             match sources with
                                             | [| source |] -> Ok(Path.GetFullPath source)
                                             | [||] ->
                                                 Error
                                                     [ error
                                                           "PRJ012"
                                                           Input
                                                           $"library source root has no .buk file: {rootPath}" ]
                                             | _ ->
                                                 Error
                                                     [ error
                                                           "PRJ015"
                                                           Unsupported
                                                           "multiple source files require the Phase-4 module/package graph" ]

                                 sourcePath
                                 |> Result.bind (fun entryPath ->
                                     let confinedPrefix =
                                         rootPath.TrimEnd(Path.DirectorySeparatorChar)
                                         + string Path.DirectorySeparatorChar

                                     if
                                         not (
                                             entryPath.StartsWith(confinedPrefix, StringComparison.OrdinalIgnoreCase)
                                         )
                                     then
                                         Error [ error "PRJ011" Manifest "package.entry escapes package.root" ]
                                     elif not (File.Exists entryPath) then
                                         Error [ error "PRJ012" Input $"entry source does not exist: {entryPath}" ]
                                     else
                                         let sourceBytes = File.ReadAllBytes entryPath

                                         match Text.admit (SourceFileId.create 1) sourceBytes with
                                         | Error message ->
                                             Error
                                                 [ error "PRJ013" Input $"entry source is not valid UTF-8: {message}" ]
                                         | Ok source ->
                                             resolveNative
                                                 fullManifestPath
                                                 manifest.Name
                                                 target
                                                 toolchainIdentity
                                                 manifest.NativeDependencies
                                             |> Result.map (fun (nativeInputs, nativeOrder, runtimePayloads) ->
                                                 let nativeIdentity =
                                                     [ nativeInputs
                                                       |> List.map (fun (input: ResolvedNativeInput) ->
                                                           $"{input.Id}={ContentHash.value input.Identity}")
                                                       |> String.concat ","
                                                       nativeOrder |> sprintf "%A"
                                                       runtimePayloads
                                                       |> List.map (fun (payload: ResolvedRuntimePayload) ->
                                                           $"{payload.Id}:{payload.Destination}:{payload.Loader}={ContentHash.value payload.Identity}")
                                                       |> String.concat "," ]
                                                     |> String.concat "|"

                                                 let identityText =
                                                     String.concat
                                                         "|"
                                                         [ ContentHash.value manifest.Hash
                                                           ContentHash.value (Text.hash source)
                                                           dependencies
                                                           |> List.map (fun (alias, dependency) ->
                                                               $"{alias}={ContentHash.value dependency.Identity}")
                                                           |> String.concat ","
                                                           nativeIdentity
                                                           target.Triple
                                                           profile
                                                           toolchainIdentity ]

                                                 let snapshot =
                                                     { ManifestPath = fullManifestPath
                                                       Manifest = manifest
                                                       EntryPath = entryPath
                                                       EntrySource = source
                                                       Dependencies = dependencies
                                                       NativeInputs = nativeInputs
                                                       NativeOrder = nativeOrder
                                                       RuntimePayloads = runtimePayloads
                                                       Target = target
                                                       Profile = profile
                                                       ToolchainIdentity = toolchainIdentity
                                                       Identity = ContentHash.ofString identityText }

                                                 snapshots.Add(fullManifestPath, snapshot)
                                                 snapshot))))

            loadManifest Set.empty manifestPath
            |> Result.bind (fun root ->
                let rec packages snapshot =
                    (snapshot.Manifest.Name, snapshot.ManifestPath)
                    :: (snapshot.Dependencies |> List.collect (snd >> packages))

                match
                    packages root
                    |> List.groupBy fst
                    |> List.tryPick (fun (name, values) ->
                        let paths = values |> List.map snd |> List.distinctBy Path.GetFullPath
                        if paths.Length > 1 then Some name else None)
                with
                | Some name -> Error [ error "PRJ017" Manifest $"package '{name}' resolves from multiple paths" ]
                | None -> Ok root)
        with
        | :? UnauthorizedAccessException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? IOException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? DecoderFallbackException as problem ->
            Error [ error "PRJ003" Manifest $"manifest is not valid UTF-8: {problem.Message}" ]
        | :? ArgumentException as problem ->
            Error [ error "PRJ011" Manifest $"invalid package path: {problem.Message}" ]
        | :? NotSupportedException as problem ->
            Error [ error "PRJ011" Manifest $"invalid package path: {problem.Message}" ]

    let private lockBytes (root: WorkspaceSnapshot) =
        let rootDirectory = Path.GetDirectoryName root.ManifestPath

        let rec collect snapshot =
            snapshot :: (snapshot.Dependencies |> List.collect (snd >> collect))

        let packages =
            collect root
            |> List.distinctBy _.ManifestPath
            |> List.sortBy (fun snapshot -> snapshot.Manifest.Name, snapshot.Manifest.Version)

        use stream = new MemoryStream()
        use writer = new Utf8JsonWriter(stream, JsonWriterOptions(Indented = true))
        writer.WriteStartObject()
        writer.WriteString("schema", "buk.lock.v2")
        writer.WriteString("target", root.Target.Triple)
        writer.WriteString("profile", root.Profile)
        writer.WriteString("toolchain", root.ToolchainIdentity)
        writer.WriteString("root", root.Manifest.Name)
        writer.WriteStartArray("packages")

        for snapshot in packages do
            writer.WriteStartObject()
            writer.WriteString("name", snapshot.Manifest.Name)
            writer.WriteString("version", snapshot.Manifest.Version)

            writer.WriteString(
                "manifest",
                Path.GetRelativePath(rootDirectory, snapshot.ManifestPath).Replace('\\', '/')
            )

            writer.WriteString("manifestHash", ContentHash.value snapshot.Manifest.Hash)
            writer.WriteString("sourceHash", ContentHash.value (Text.hash snapshot.EntrySource))
            writer.WriteString("identity", ContentHash.value snapshot.Identity)
            writer.WriteStartArray("dependencies")

            for alias, dependency in snapshot.Dependencies |> List.sortBy fst do
                writer.WriteStartObject()
                writer.WriteString("alias", alias)
                writer.WriteString("name", dependency.Manifest.Name)
                writer.WriteString("version", dependency.Manifest.Version)
                writer.WriteString("identity", ContentHash.value dependency.Identity)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteStartArray("nativeInputs")

            for input in snapshot.NativeInputs |> List.sortBy _.Id do
                writer.WriteStartObject()
                writer.WriteString("dependency", input.Dependency)
                writer.WriteString("id", input.Id)

                writer.WriteString(
                    "kind",
                    match input.Kind with
                    | ManifestSystemLibrary -> "system-library"
                    | ManifestStaticArchive -> "static-archive"
                    | ManifestImportLibrary -> "import-library"
                    | ManifestDynamicLibrary -> "dynamic-library"
                    | ManifestObjectFile -> "object"
                    | ManifestAppleFramework -> "apple-framework"
                )

                match input.Path, input.SdkName with
                | Some path, _ ->
                    writer.WriteString("path", Path.GetRelativePath(rootDirectory, path).Replace('\\', '/'))
                | _, Some name -> writer.WriteString("name", name)
                | _ -> ()

                writer.WriteString("identity", ContentHash.value input.Identity)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteStartArray("nativeOrder")

            for item in snapshot.NativeOrder do
                writer.WriteStartObject()

                match item with
                | ResolvedInput id ->
                    writer.WriteString("kind", "input")
                    writer.WriteString("id", id)
                | ResolvedGroup ids ->
                    writer.WriteString("kind", "group")
                    writer.WriteStartArray("ids")
                    ids |> List.iter writer.WriteStringValue
                    writer.WriteEndArray()
                | ResolvedWholeArchive id ->
                    writer.WriteString("kind", "whole-archive")
                    writer.WriteString("id", id)

                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteStartArray("runtime")

            for payload in snapshot.RuntimePayloads |> List.sortBy _.Id do
                writer.WriteStartObject()
                writer.WriteString("id", payload.Id)

                writer.WriteString("path", Path.GetRelativePath(rootDirectory, payload.SourcePath).Replace('\\', '/'))

                writer.WriteString("destination", payload.Destination)
                writer.WriteString("loader", payload.Loader)
                writer.WriteString("identity", ContentHash.value payload.Identity)
                writer.WriteEndObject()

            writer.WriteEndArray()
            writer.WriteEndObject()

        writer.WriteEndArray()
        writer.WriteEndObject()
        writer.Flush()
        stream.ToArray()

    let lockPath (snapshot: WorkspaceSnapshot) =
        Path.Combine(Path.GetDirectoryName snapshot.ManifestPath, "buk.lock")

    let writeLock snapshot =
        let path = lockPath snapshot
        File.WriteAllBytes(path, lockBytes snapshot)
        path

    let verifyLock snapshot =
        let path = lockPath snapshot

        if not (File.Exists path) then
            Error [ error "PRJ023" Input $"lock file does not exist: {path}" ]
        elif File.ReadAllBytes path <> lockBytes snapshot then
            Error [ error "PRJ024" Input "buk.lock does not match the resolved package graph" ]
        else
            Ok path
