namespace Buk.Tests

open System
open System.IO
open System.Text.RegularExpressions
open Xunit

[<Trait("Category", "SourceErgonomics")>]
type SourceErgonomicsPolicyTests() =
    let repository = Helpers.repositoryRoot AppContext.BaseDirectory

    let sourceFiles roots =
        roots
        |> List.collect (fun relative ->
            let root = Path.Combine(repository, relative)
            if Directory.Exists root then
                Directory.GetFiles(root, "*.buk", SearchOption.AllDirectories) |> Array.toList
            else
                [])

    let relative path = Path.GetRelativePath(repository, path).Replace('\\', '/')

    let assertNoMatch description pattern files =
        let regex = Regex(pattern, RegexOptions.CultureInvariant ||| RegexOptions.Multiline ||| RegexOptions.Singleline)
        let offenders =
            files
            |> List.choose (fun path ->
                let text = File.ReadAllText path
                if regex.IsMatch text then Some(relative path) else None)
        Assert.True(List.isEmpty offenders, $"{description}: {String.Join(", ", offenders)}")

    [<Fact>]
    member _.``first party bodies do not spell exact suspending execution``() =
        sourceFiles [ "lib"; "dogfood" ]
        |> assertNoMatch
            "body-bearing `suspends always` is noncanonical"
            @"\bsuspends\s+always(?:(?!;).)*\{"

    [<Fact>]
    member _.``synchronization callbacks do not use modifier stacks``() =
        [ Path.Combine(repository, "lib", "Std.Sync", "src", "sync.buk")
          Path.Combine(repository, "lib", "Std.Runtime", "src", "runtime.buk") ]
        |> List.filter File.Exists
        |> assertNoMatch
            "ordinary callback parameters must use declaration-shaped syntax"
            @"\b(?:change\s+)?scoped\s+(?:nonblocking\s+)?func(?:\s+(?:change|take))?\b"

    [<Fact>]
    member _.``try owns Result consumption in first party source``() =
        sourceFiles [ "lib"; "dogfood" ]
        |> assertNoMatch
            "`try take` is obsolete; `try` consumes the Result operand"
            @"\btry\s+take\b"
