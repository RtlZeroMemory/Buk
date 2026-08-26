namespace Buk.Project

open System
open System.IO
open System.Runtime.InteropServices
open System.Text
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

type PackageManifest =
    { Name: string
      Kind: string
      Root: string
      Entry: string option
      Hash: ContentHash }

type TargetIdentity =
    { Triple: string
      DataLayout: string
      LinkerKind: string }

type WorkspaceSnapshot =
    { ManifestPath: string
      Manifest: PackageManifest
      EntryPath: string
      EntrySource: SourceText
      Target: TargetIdentity
      Profile: string
      ToolchainIdentity: string
      Identity: ContentHash }

[<RequireQualifiedAccess>]
module Target =
    let isAdmitted target =
        target.Triple = "x86_64-pc-windows-msvc"
        && target.DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
        && target.LinkerKind = "lld-link"

    let admittedHost () =
        if
            RuntimeInformation.IsOSPlatform OSPlatform.Windows
            && RuntimeInformation.OSArchitecture = Architecture.X64
        then
            Ok
                { Triple = "x86_64-pc-windows-msvc"
                  DataLayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
                  LinkerKind = "lld-link" }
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

    let private parseManifest (bytes: byte array) =
        let text = UTF8Encoding(false, true).GetString bytes
        let fields = Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal)
        let errors = ResizeArray<ProjectError>()
        let mutable inPackage = false

        for index, rawLine in text.Replace("\r\n", "\n").Split('\n') |> Array.indexed do
            let lineNumber = index + 1
            let line = rawLine.Trim()

            if line <> "" && not (line.StartsWith('#')) then
                if line.StartsWith('[') then
                    if line = "[package]" then
                        inPackage <- true
                    else
                        inPackage <- false
                        errors.Add(error "PRJ002" Unsupported $"line {lineNumber}: unsupported manifest table '{line}'")
                else
                    let separator = line.IndexOf('=')

                    if separator < 1 then
                        errors.Add(error "PRJ003" Manifest $"line {lineNumber}: malformed manifest assignment")
                    elif not inPackage then
                        errors.Add(error "PRJ001" Manifest $"line {lineNumber}: package field outside [package]")
                    else
                        let key = line.Substring(0, separator).Trim()

                        if key <> "name" && key <> "kind" && key <> "root" && key <> "entry" then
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

        for required in [ "name"; "kind"; "root" ] do
            if not (fields.ContainsKey required) then
                errors.Add(error "PRJ005" Manifest $"missing package.{required}")

        if errors.Count > 0 then
            Error(errors |> Seq.toList)
        elif fields["kind"] <> "executable" && fields["kind"] <> "library" then
            Error [ error "PRJ006" Unsupported "package.kind must be executable or library" ]
        elif not (Regex.IsMatch(fields["name"], "^[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z][A-Za-z0-9_-]*)*$")) then
            Error [ error "PRJ008" Manifest "package.name must be a portable identifier" ]
        elif fields["kind"] = "executable" && not (fields.ContainsKey "entry") then
            Error [ error "PRJ005" Manifest "missing package.entry" ]
        elif fields["kind"] = "library" && fields.ContainsKey "entry" then
            Error [ error "PRJ009" Manifest "library packages omit package.entry" ]
        elif
            fields.ContainsKey "entry"
            && not (fields["entry"].EndsWith(".buk", StringComparison.OrdinalIgnoreCase))
        then
            Error [ error "PRJ007" Manifest "package.entry must name a .buk file" ]
        else
            Ok
                { Name = fields["name"]
                  Kind = fields["kind"]
                  Root = fields["root"]
                  Entry =
                    if fields.ContainsKey "entry" then
                        Some fields["entry"]
                    else
                        None
                  Hash = ContentHash.ofBytes bytes }

    let load manifestPath target profile toolchainIdentity =
        try
            let fullManifestPath = Path.GetFullPath manifestPath

            if not (File.Exists fullManifestPath) then
                Error [ error "PRJ010" Input $"manifest does not exist: {fullManifestPath}" ]
            else
                let manifestBytes = File.ReadAllBytes fullManifestPath

                match parseManifest manifestBytes with
                | Error errors -> Error errors
                | Ok manifest ->
                    let packageDirectory = Path.GetDirectoryName fullManifestPath
                    let rootPath = Path.GetFullPath(manifest.Root, packageDirectory)

                    let packagePrefix =
                        packageDirectory.TrimEnd(Path.DirectorySeparatorChar)
                        + string Path.DirectorySeparatorChar

                    if
                        Path.IsPathRooted manifest.Root
                        || manifest.Entry |> Option.exists Path.IsPathRooted
                        || not (rootPath.StartsWith(packagePrefix, StringComparison.OrdinalIgnoreCase))
                    then
                        Error [ error "PRJ011" Manifest "package.root or package.entry escapes the package root" ]
                    else
                        let sourcePath =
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
                                    Error [ error "PRJ012" Input $"library source root has no .buk file: {rootPath}" ]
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

                            if not (entryPath.StartsWith(confinedPrefix, StringComparison.OrdinalIgnoreCase)) then
                                Error [ error "PRJ011" Manifest "package.entry escapes package.root" ]
                            elif not (File.Exists entryPath) then
                                Error [ error "PRJ012" Input $"entry source does not exist: {entryPath}" ]
                            else
                                let sourceBytes = File.ReadAllBytes entryPath

                                match Text.admit (SourceFileId.create 1) sourceBytes with
                                | Error message ->
                                    Error [ error "PRJ013" Input $"entry source is not valid UTF-8: {message}" ]
                                | Ok source ->
                                    let identityText =
                                        String.concat
                                            "|"
                                            [ ContentHash.value manifest.Hash
                                              ContentHash.value (Text.hash source)
                                              target.Triple
                                              profile
                                              toolchainIdentity ]

                                    Ok
                                        { ManifestPath = fullManifestPath
                                          Manifest = manifest
                                          EntryPath = entryPath
                                          EntrySource = source
                                          Target = target
                                          Profile = profile
                                          ToolchainIdentity = toolchainIdentity
                                          Identity = ContentHash.ofString identityText })
        with
        | :? UnauthorizedAccessException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? IOException as problem -> Error [ error "PRJ014" Infrastructure problem.Message ]
        | :? DecoderFallbackException as problem ->
            Error [ error "PRJ003" Manifest $"manifest is not valid UTF-8: {problem.Message}" ]
        | :? ArgumentException as problem ->
            Error [ error "PRJ011" Manifest $"invalid package path: {problem.Message}" ]
        | :? NotSupportedException as problem ->
            Error [ error "PRJ011" Manifest $"invalid package path: {problem.Message}" ]
