// What this file is:
// CommandLine, the bukc argument grammar: command table, usage text and parser.
// What it does:
// Splits arguments into a command path, positionals, `--flag value` options and boolean
// switches, then checks them against the selected command's shape. Flags may appear in any
// order; unknown, repeated, missing-value, missing-required and disallowed flags and wrong
// positional counts are usage errors. A usage error keeps the `--diagnostics` format read
// before it, so `--diagnostics json` callers receive JSON even for a malformed invocation.
// Why and how:
// Every flag has one arity across all commands, so tokens are classified before the command
// is known. The command is then the longest table path that prefixes the positionals (so
// `numeric-policy verify-inputs` wins over `numeric-policy <root>`). Parsing performs no IO
// and names no compiler operation; Program owns dispatch and exit codes. resolvePaths names
// the path-valued arguments, which Program makes absolute against the request directory.
namespace Buk.Compiler

open Microsoft.FSharp.Reflection

[<RequireQualifiedAccess>]
module CommandLine =
    /// The accepted shape of one command. Positionals exclude the command path itself.
    type Command =
        { Path: string list
          MinimumPositionals: int
          MaximumPositionals: int option
          Options: string list
          RequiredOptions: string list
          Switches: string list }

    /// A parsed invocation of one table command.
    type Invocation =
        { Path: string list
          Positionals: string list
          Options: Map<string, string>
          Switches: Set<string> }

    /// How bukc presents compiler failures and usage errors (`--diagnostics human|json`).
    [<RequireQualifiedAccess>]
    type DiagnosticFormat =
        | Human
        | Json

    type Outcome =
        | Run of Invocation
        | Help
        /// The message and the presentation format: JSON when `--diagnostics json` was read
        /// before the error, otherwise human text.
        | UsageError of message: string * format: DiagnosticFormat

    /// Every flag the CLI accepts. Callers name flags through this type, so no caller keys
    /// behavior on a literal. The parser's arity tables (`optionFlags`, `switchFlags`) are
    /// derived from this type; the command table still spells flags, and CompilerCliTests
    /// pins that every spelling there is a Flag of the declared arity.
    [<RequireQualifiedAccess>]
    type Flag =
        | Out
        | Profile
        | BuildOut
        | Report
        | NativeLinkEvidence
        | Jobs
        | Module
        | Link
        | Target
        | Diagnostics
        | Locked
        | Strict
        | Raw
        | Json
        | RotateKey
        | Requests
        | EditMember
        | EditSource
        | Pipe
        | IdleTimeout
        | HeapCeiling
        | Help

    let spelling flag =
        match flag with
        | Flag.Out -> "--out"
        | Flag.Profile -> "--profile"
        | Flag.BuildOut -> "--build-out"
        | Flag.Report -> "--report"
        | Flag.NativeLinkEvidence -> "--native-link-evidence"
        | Flag.Jobs -> "--jobs"
        | Flag.Module -> "--module"
        | Flag.Link -> "--link"
        | Flag.Target -> "--target"
        | Flag.Diagnostics -> "--diagnostics"
        | Flag.Locked -> "--locked"
        | Flag.Strict -> "--strict"
        | Flag.Raw -> "--raw"
        | Flag.Json -> "--json"
        | Flag.RotateKey -> "--rotate-key"
        | Flag.Requests -> "--requests"
        | Flag.EditMember -> "--edit-member"
        | Flag.EditSource -> "--edit-source"
        | Flag.Pipe -> "--pipe"
        | Flag.IdleTimeout -> "--idle-timeout"
        | Flag.HeapCeiling -> "--heap-ceiling"
        | Flag.Help -> "--help"

    /// Whether a parsed invocation carries the switch.
    let hasSwitch flag (invocation: Invocation) =
        invocation.Switches.Contains(spelling flag)

    /// The value of an option the invocation supplied, if any.
    let tryOption flag (invocation: Invocation) =
        invocation.Options.TryFind(spelling flag)

    /// The value of an option the command table declares as required; `parse` has checked it.
    let requiredOption flag (invocation: Invocation) = invocation.Options[spelling flag]

    // Any value other than `json` (including an invalid one, itself a usage error) is human.
    let private formatOf (options: Map<string, string>) =
        match options.TryFind(spelling Flag.Diagnostics) with
        | Some "json" -> DiagnosticFormat.Json
        | _ -> DiagnosticFormat.Human

    /// The presentation format a parsed invocation selected.
    let diagnosticFormat (invocation: Invocation) = formatOf invocation.Options

    /// Every Flag case, enumerated from the type so the arity tables cannot omit one.
    let allFlags =
        FSharpType.GetUnionCases(typeof<Flag>)
        |> Array.map (fun case -> FSharpValue.MakeUnion(case, [||]) :?> Flag)
        |> List.ofArray

    // One arity per flag, shared by every command. The match is exhaustive, so a new Flag
    // must state whether it takes the next token as its value.
    let private takesValue flag =
        match flag with
        | Flag.Out
        | Flag.Profile
        | Flag.BuildOut
        | Flag.Report
        | Flag.NativeLinkEvidence
        | Flag.Jobs
        | Flag.Module
        | Flag.Link
        | Flag.Target
        | Flag.Diagnostics -> true
        | Flag.EditMember
        | Flag.EditSource
        | Flag.Pipe
        | Flag.IdleTimeout
        | Flag.HeapCeiling -> true
        | Flag.Locked
        | Flag.Strict
        | Flag.Raw
        | Flag.Json
        | Flag.RotateKey
        | Flag.Requests
        | Flag.Help -> false

    /// Spellings of the flags that take a value.
    let optionFlags = allFlags |> List.filter takesValue |> List.map spelling |> set

    /// Spellings of the boolean switches.
    let switchFlags =
        allFlags |> List.filter (takesValue >> not) |> List.map spelling |> set

    /// Accepted by every command: `--diagnostics human|json` and `--help`.
    let private globalOptions = [ spelling Flag.Diagnostics ]

    let private command path minimum maximum options required switches : Command =
        { Path = path
          MinimumPositionals = minimum
          MaximumPositionals = maximum
          Options = options
          RequiredOptions = required
          Switches = switches }

    let commands =
        [ command
              [ "build" ]
              1
              (Some 1)
              [ "--out"; "--profile"; "--report"; "--native-link-evidence"; "--jobs" ]
              [ "--out" ]
              [ "--locked" ]
          command [ "measure"; "native" ] 1 (Some 1) [ "--out"; "--profile"; "--build-out" ] [ "--out" ] []
          command
              [ "measure"; "session" ]
              1
              (Some 1)
              [ "--out"; "--edit-member"; "--edit-source" ]
              [ "--out" ]
              [ "--requests" ]
          command [ "resolve" ] 1 (Some 1) [ "--profile" ] [] [ "--locked" ]
          command [ "package" ] 1 (Some 1) [ "--out"; "--profile" ] [ "--out" ] []
          command [ "prepare" ] 1 None [ "--profile" ] [] []
          command [ "emit"; "hir" ] 1 (Some 1) [] [] []
          command [ "emit"; "mir" ] 1 (Some 1) [] [] []
          command [ "emit"; "llvm" ] 1 (Some 1) [ "--profile" ] [] [ "--raw" ]
          command [ "emit"; "c-header" ] 1 (Some 1) [] [] []
          command [ "ffi"; "bindgen" ] 1 (Some 1) [ "--module"; "--link"; "--out" ] [ "--module"; "--link"; "--out" ] []
          command [ "ffi"; "verify" ] 1 (Some 1) [] [] []
          command [ "authority"; "grant" ] 2 None [ "--target" ] [] []
          command [ "numeric-policy" ] 1 (Some 1) [ "--out" ] [ "--out" ] [ "--strict" ]
          command [ "numeric-policy"; "verify-inputs" ] 2 (Some 2) [] [] []
          command [ "unsafe-map" ] 1 (Some 1) [] [] [ "--json" ]
          command [ "explain" ] 1 (Some 3) [] [] [ "--json" ]
          command [ "concurrency-map" ] 1 (Some 1) [] [] []
          command [ "facts" ] 2 (Some 2) [] [] []
          command [ "cache"; "clean" ] 0 (Some 0) [] [] [ "--rotate-key" ]
          command [ "host" ] 0 (Some 0) [ "--pipe"; "--idle-timeout"; "--heap-ceiling" ] [] []
          command [ "help" ] 0 None [] [] [] ]

    let private profiles = "baseline|development|o2|o3|size|size-aggressive"

    let usage =
        String.concat
            "\n"
            [ "usage:"
              $"  bukc build [--locked] <buk.toml> --out <directory> [--profile {profiles}] [--report <sample.json>] [--native-link-evidence <link.json>] [--jobs <positive integer>]"
              $"  bukc measure native <buk.toml> --out <sample.json> [--profile {profiles}] [--build-out <directory>]"
              "  bukc measure session <buk.toml> --out <sample.json> [--requests [--edit-member <member> --edit-source <replacement>]]"
              $"  bukc resolve [--locked] <buk.toml> [--profile {profiles}]"
              $"  bukc package <buk.toml> --out <archive.zip> [--profile {profiles}]"
              $"  bukc prepare <buk.toml>... [--profile {profiles}]"
              "  bukc emit <hir|mir|c-header> <buk.toml>"
              $"  bukc emit llvm <buk.toml> [--profile {profiles} [--raw]]"
              "  bukc ffi bindgen <header|buk.toml> --module <name> --link <dependency> --out <file>"
              "  bukc ffi verify <buk.toml>"
              "  bukc authority grant [--target <triple>] <buk.toml> <package>..."
              "  bukc numeric-policy <root> --out <report.json> [--strict]"
              "  bukc numeric-policy verify-inputs <root> <report.json>"
              "  bukc unsafe-map [--json] <buk.toml>"
              "  bukc explain <code>   (a diagnostic code such as SEM202)"
              "  bukc explain <ownership|failure|storage|borrow|execution|api> [--json] <buk.toml>"
              "  bukc explain api <before.toml> <after.toml> [--json]"
              "  bukc explain <ffi|concurrency> <buk.toml>"
              "  bukc concurrency-map <buk.toml>"
              "  bukc facts <check|allocation|borrow|iterator|ownership|failure|concurrency|test> <buk.toml>"
              "  bukc cache clean [--rotate-key]"
              "  bukc host [--pipe <name>] [--idle-timeout <seconds>] [--heap-ceiling <bytes>]"
              "  bukc help | bukc --help"
              ""
              "Flags may appear in any order. Every command also accepts --diagnostics human|json"
              "(failures and usage errors on stderr; json writes one buk.cli-diagnostics.v1 object)."
              "Exit codes: 0 success, 1 source diagnostics or strict policy failure, 2 infrastructure,"
              "3 cancelled, 4 capacity, 5 internal compiler error, 64 usage error."
              ""
              "Builds reuse compiled dependency libraries from the per-user persistent cache, whose"
              "entries a per-user key authenticates. BUK_CACHE_MAX_BYTES sets its size cap (default"
              "2 GiB; 0 turns it off), BUK_CACHE_DIR its location and BUK_CACHE_KEY_DIR its key directory."
              ""
              "`bukc host` serves commands for the current user over a pipe named for this compiler image"
              "(default idle timeout 600 s, managed-heap ceiling 4294967296 bytes); it exits when idle,"
              "after a request leaves the heap above the ceiling, or after `cache clean`." ]

    // Tokens that begin with "--" are flags; a value flag consumes the next token verbatim.
    // An error also returns the options read before it, which select the error's format.
    let private classify (arguments: string list) =
        let rec loop positionals (options: Map<string, string>) switches remaining =
            match remaining with
            | [] -> Ok(List.rev positionals, options, switches)
            | (flag: string) :: rest when flag.StartsWith("--", System.StringComparison.Ordinal) ->
                if Set.contains flag optionFlags then
                    match rest with
                    | value :: rest when not (Map.containsKey flag options) ->
                        loop positionals (Map.add flag value options) switches rest
                    | _ :: _ -> Error($"duplicate flag '{flag}'", options)
                    | [] -> Error($"flag '{flag}' requires a value", options)
                elif Set.contains flag switchFlags then
                    if Set.contains flag switches then
                        Error($"duplicate flag '{flag}'", options)
                    else
                        loop positionals options (Set.add flag switches) rest
                else
                    Error($"unknown flag '{flag}'", options)
            | value :: rest -> loop (value :: positionals) options switches rest

        loop [] Map.empty Set.empty arguments

    let rec private startsWith prefix (values: string list) =
        match prefix, values with
        | [], _ -> true
        | expected :: prefix, actual :: values when expected = actual -> startsWith prefix values
        | _ -> false

    let private check (command: Command) positionals options switches =
        let count = List.length positionals
        let allowedOptions = Set.ofList (command.Options @ globalOptions)
        let allowedSwitches = Set.ofList (spelling Flag.Help :: command.Switches)
        let name = String.concat " " command.Path

        let disallowed =
            (options
             |> Map.toList
             |> List.map fst
             |> List.filter (allowedOptions.Contains >> not))
            @ (switches |> Set.toList |> List.filter (allowedSwitches.Contains >> not))

        let missing =
            command.RequiredOptions
            |> List.filter (fun flag -> not (Map.containsKey flag options))

        match disallowed, missing with
        | flag :: _, _ -> Error $"'{name}' does not accept '{flag}'"
        | [], flag :: _ -> Error $"'{name}' requires '{flag}'"
        | [], [] when count < command.MinimumPositionals -> Error $"'{name}' is missing an argument"
        | [], [] when command.MaximumPositionals |> Option.exists (fun maximum -> count > maximum) ->
            Error $"'{name}' has too many arguments"
        | [], [] ->
            match Map.tryFind (spelling Flag.Diagnostics) options with
            | Some format when format <> "human" && format <> "json" ->
                Error $"'--diagnostics' must be 'human' or 'json', not '{format}'"
            | _ ->
                Ok(
                    { Path = command.Path
                      Positionals = positionals
                      Options = options
                      Switches = switches }
                    : Invocation
                )

    // Path-valued options; every other option names a member, module, dependency, triple,
    // profile or format and is never a path.
    let private pathOptions =
        [ Flag.Out
          Flag.BuildOut
          Flag.Report
          Flag.EditSource
          Flag.NativeLinkEvidence ]
        |> List.map spelling
        |> set

    // The positionals of `invocation` that are paths: each command's manifest, root or input;
    // both manifests of `explain api`; never `authority grant`'s package names, `facts`' or
    // `explain`'s subject, nor `numeric-policy verify-inputs`' report, whose text as written is
    // the report's capacity key (its reader resolves it).
    let private pathPositionals (invocation: Invocation) =
        let count = List.length invocation.Positionals

        match invocation.Path, invocation.Positionals with
        | [ "explain" ], [ "api"; _; _ ] -> set [ 1; 2 ]
        // `explain <code>` (SEM202) names no file.
        | [ "explain" ], [ _ ] -> Set.empty
        | [ "explain" ], _
        | [ "facts" ], _ -> set [ count - 1 ]
        | [ "authority"; "grant" ], _
        | [ "numeric-policy"; "verify-inputs" ], _ -> set [ 0 ]
        | [ "cache"; "clean" ], _
        | [ "help" ], _ -> Set.empty
        | _ -> set [ 0 .. count - 1 ]

    /// The invocation with its path arguments passed through `resolve` (the request's
    /// directory join, BuildRequest.resolvePath); every other argument is unchanged.
    let resolvePaths (resolve: string -> string) (invocation: Invocation) =
        let paths = pathPositionals invocation

        { invocation with
            Positionals =
                invocation.Positionals
                |> List.mapi (fun index value -> if paths.Contains index then resolve value else value)
            Options =
                invocation.Options
                |> Map.map (fun flag value -> if pathOptions.Contains flag then resolve value else value) }

    /// Parses `arguments` against the command table.
    let parse (arguments: string array) =
        match classify (List.ofArray arguments) with
        | Error(message, options) -> UsageError(message, formatOf options)
        | Ok(positionals, options, switches) ->
            let selected =
                commands
                |> List.filter (fun command -> startsWith command.Path positionals)
                |> List.sortByDescending (fun command -> command.Path.Length)
                |> List.tryHead

            let usageError message = UsageError(message, formatOf options)

            match selected with
            | _ when Set.contains (spelling Flag.Help) switches -> Help
            | Some command when command.Path = [ "help" ] -> Help
            | Some command ->
                match check command (List.skip command.Path.Length positionals) options switches with
                | Ok invocation -> Run invocation
                | Error message -> usageError message
            | None ->
                match positionals with
                | [] -> usageError "missing command"
                | first :: _ -> usageError $"unknown command '{first}'"
