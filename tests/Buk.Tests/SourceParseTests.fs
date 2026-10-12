// What this file is:
// SourceParseTests owns the file-relative parse products of PERF-IDENTITY-001 T4.2.
// What it does:
// Proves that a member's parse product is reused across an edit that shifts it, that
// `Parser.rebase` moves every syntax range by exactly the member's base and changes nothing else,
// and that every package-space tree of the repository equals the parent commit's (golden t4-2).
// Why and how:
// A reflection walk over the syntax records and unions is an oracle independent of the
// hand-written rebase: it collects every TextRange in order and renders a canonical text whose
// SHA-256 is compared with the golden captured at the parent, where members were lexed at their
// base. BUK_PARITY_CAPTURE=<directory> writes t4-2.json there instead of comparing.
namespace Buk.Tests

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Threading
open Microsoft.FSharp.Reflection
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

module internal SourceParseOracle =
    let private flags =
        Reflection.BindingFlags.Public ||| Reflection.BindingFlags.NonPublic

    /// Walks a syntax value in field order, calling `visit` on every node before its children.
    let rec walk (visit: obj -> bool) (value: obj) =
        if not (isNull value) && visit value then
            match value with
            | :? string -> ()
            | :? Collections.IEnumerable as values ->
                for item in values do
                    walk visit item
            | _ ->
                let kind = value.GetType()

                if FSharpType.IsRecord(kind, flags) then
                    for field in FSharpValue.GetRecordFields(value, flags) do
                        walk visit field
                elif FSharpType.IsUnion(kind, flags) then
                    let _, fields = FSharpValue.GetUnionFields(value, kind, flags)

                    for field in fields do
                        walk visit field
                elif FSharpType.IsTuple kind then
                    for field in FSharpValue.GetTupleFields value do
                        walk visit field

    /// Every TextRange of a value in walk order.
    let ranges (value: obj) =
        let found = ResizeArray<TextRange>()

        walk
            (fun node ->
                match node with
                | :? TextRange as range ->
                    found.Add range
                    false
                | _ -> true)
            value

        found |> Seq.toList

    /// A canonical rendering of a syntax value: union case names, record fields in order,
    /// primitives invariantly; `masked` renders every TextRange as `#` and every file identity
    /// (SourceFileId, a module header's File) as `@`.
    let canonical masked (value: obj) =
        let text = StringBuilder()

        let rec render (value: obj) =
            match value with
            | null -> text.Append "null" |> ignore
            | :? string as value -> text.Append('"').Append(value.Replace("\"", "\\\"")).Append('"') |> ignore
            | :? TextRange when masked -> text.Append '#' |> ignore
            | :? SourceFileId when masked -> text.Append '@' |> ignore
            | :? IFormattable as value when value.GetType().IsPrimitive ->
                text.Append(value.ToString(null, CultureInfo.InvariantCulture)) |> ignore
            | :? bool as value -> text.Append(if value then "true" else "false") |> ignore
            | :? Collections.IEnumerable as values ->
                text.Append '[' |> ignore

                for item in values do
                    render item
                    text.Append ',' |> ignore

                text.Append ']' |> ignore
            | _ ->
                let kind = value.GetType()

                if FSharpType.IsRecord(kind, flags) then
                    text.Append '{' |> ignore

                    for field, item in
                        Array.zip (FSharpType.GetRecordFields(kind, flags)) (FSharpValue.GetRecordFields(value, flags)) do
                        text.Append(field.Name).Append('=') |> ignore

                        if masked && kind = typeof<ModuleSyntax> && field.Name = "File" then
                            text.Append '@' |> ignore
                        else
                            render item

                        text.Append ';' |> ignore

                    text.Append '}' |> ignore
                elif FSharpType.IsUnion(kind, flags) then
                    let case, fields = FSharpValue.GetUnionFields(value, kind, flags)
                    text.Append(case.Name).Append('(') |> ignore

                    for field in fields do
                        render field
                        text.Append ',' |> ignore

                    text.Append ')' |> ignore
                elif FSharpType.IsTuple kind then
                    render (FSharpValue.GetTupleFields value |> box)
                else
                    text.Append(string value) |> ignore

        render value
        text.ToString()

    let sha256 (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    /// Every package directory of the repository (a directory with a `buk.toml` under `lib`,
    /// `dogfood` or `tests/corpus`) with two or more `.buk` files, as one package source space of
    /// all its `.buk` files: a realistic multi-member layout for every syntax form in use.
    let packages (repository: string) =
        [ "lib"; "dogfood"; Path.Combine("tests", "corpus") ]
        |> List.collect (fun root ->
            Directory.GetFiles(Path.Combine(repository, root), "buk.toml", SearchOption.AllDirectories)
            |> Array.map Path.GetDirectoryName
            |> Array.toList)
        |> List.sortWith (fun left right -> String.CompareOrdinal(left, right))
        |> List.choose (fun directory ->
            let files =
                Directory.GetFiles(directory, "*.buk", SearchOption.AllDirectories)
                |> Array.map (fun path ->
                    path, Path.GetRelativePath(directory, path).Replace('\\', '/'), File.ReadAllBytes path)
                |> Array.toList

            if files.Length < 2 then
                None
            else
                PackageSources.create (Path.Combine(directory, "buk.toml")) None files
                |> Result.toOption
                |> Option.map (fun sources -> Path.GetRelativePath(repository, directory).Replace('\\', '/'), sources))

    let golden (repository: string) =
        let path = Path.Combine(repository, "tests", "fixtures", "perf-parity", "t4-2.json")
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText path)

[<Trait("Slice", "syntax")>]
type SourceParseTests() =
    static let repository () =
        Helpers.repositoryRoot AppContext.BaseDirectory

    static let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    // Inserting text before the first declaration of the first member shifts every later member
    // in the package source space; only the edited member's product is computed again.
    [<Fact; Trait("Category", "Query")>]
    member _.``an insertion in the first member recomputes only that member's parse``() =
        let root = Helpers.testArtifactRoot "source-parse"

        write
            root
            "buk.toml"
            "[package]\nname = \"parse\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n"

        write root "src/a.buk" "module Main.A;\ninternal func A(): i32 { return 1; }\n"
        write root "src/b.buk" "module Main.B;\ninternal func B(): i32 { return 2 +; }\n"
        write root "src/main.buk" "module Main;\nexport func Main(): i32 { return 0; }\n"
        let manifest = Path.Combine(root, "buk.toml")
        let request = BuildRequest.ofProcess ()

        let session () =
            PackageCompilation.createSessionWithPolicyMeasured request QueryLimits.defaults manifest true
            |> Helpers.get
            |> fst

        let first = session ()

        let parsed () =
            first.Queries.Counters()
            |> List.tryFind (fst >> (=) "files-parsed")
            |> Option.map snd
            |> Option.defaultValue 0L

        let before = first.Parse() |> Helpers.get
        Assert.Equal(3L, parsed ())

        write root "src/a.buk" "module Main.A;\nfunc Shift(): i32 { return 0; }\ninternal func A(): i32 { return 1; }\n"
        let clean = session ()
        // The edited snapshot through the first session's executor: a retained executor sees a
        // new workspace as an invalidated manifest query.
        let edited =
            PackageCompilation.sessionFromSnapshot LibraryCompilationMemo.shared request first.Queries clean.Snapshot
            |> Helpers.get

        for record in
            first.Queries.Records()
            |> List.filter (fun record -> record.Key.StartsWith "Manifest:package@") do
            first.Queries.Invalidate(QueryKey.create<WorkspaceSnapshot> record.Key)

        let reused = edited.Parse() |> Helpers.get
        Assert.Equal(4L, parsed ())

        let fresh = clean.Parse() |> Helpers.get
        Assert.Equal(fresh, reused)
        Assert.NotEmpty reused.Diagnostics
        Assert.Equal<SyntaxDiagnostic list>(fresh.Diagnostics, reused.Diagnostics)
        // The shifted member's syntax moved with its base.
        Assert.NotEqual<SyntaxDiagnostic list>(before.Diagnostics, reused.Diagnostics)

    // Rebase oracle: for every member at a nonzero base, every range of the rebased product is the
    // file-relative range plus the base, in the same order, and the products are otherwise equal
    // except for the member's file identity.
    [<Fact>]
    member _.``rebase moves every syntax range by the member base and nothing else``() =
        let mutable checkedMembers = 0

        for _, sources in SourceParseOracle.packages (repository ()) do
            for member' in PackageSources.members sources |> List.filter (fun value -> value.Base > 0) do
                let product = Parser.parseFile CancellationToken.None member'.Source
                let rebased = Parser.rebase member' product

                let expected =
                    SourceParseOracle.ranges product
                    |> List.map (fun range -> TextRange.create (range.Start + member'.Base) range.Length)

                Assert.Equal<TextRange list>(expected, SourceParseOracle.ranges rebased)

                Assert.Equal(SourceParseOracle.canonical true product, SourceParseOracle.canonical true rebased)

                Assert.Equal(Text.fileId member'.Source, rebased.FileId)

                Assert.All(
                    rebased.Modules,
                    fun module' ->
                        Assert.Equal(member'.RelativePath, module'.File)
                        Assert.Equal(Text.fileId member'.Source, module'.FileId)
                )

                checkedMembers <- checkedMembers + 1

        Assert.True(checkedMembers > 100, $"only {checkedMembers} members at a nonzero base")

    // Golden t4-2 (captured at the parent 68061041, where each member was lexed at its base):
    // every package-space tree is unchanged.
    [<Fact; Trait("Category", "PerfParity")>]
    member _.``T4.2 every package-space tree equals the parent golden``() =
        let actual =
            SourceParseOracle.packages (repository ())
            |> List.map (fun (name, sources) ->
                name,
                SourceParseOracle.canonical false (Parser.parsePackage sources)
                |> SourceParseOracle.sha256)

        match Environment.GetEnvironmentVariable "BUK_PARITY_CAPTURE" with
        | null
        | "" ->
            let expected = SourceParseOracle.golden (repository ())
            Assert.Equal(expected.Count, actual.Length)

            for name, hash in actual do
                Assert.Equal(expected[name], hash)
        | directory ->
            Directory.CreateDirectory directory |> ignore
            let values = SortedDictionary<string, string>(StringComparer.Ordinal)

            for name, hash in actual do
                values[name] <- hash

            File.WriteAllText(
                Path.Combine(directory, "t4-2.json"),
                JsonSerializer.Serialize(values, JsonSerializerOptions(WriteIndented = true))
            )
