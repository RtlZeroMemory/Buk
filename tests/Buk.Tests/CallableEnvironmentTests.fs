// What this file is:
// Source-free evidence for C5 (BORROW-CLOSEOUT-002) callable environment facts (decision CENV1).
// What it does:
// Builds a library whose exported helpers retain what their callable parameter returns, then
// compiles consumers against it from source and from the published bundle alone.
// Why and how:
// CENV1 resolves a callable's environment backing at the caller, where the closure was created;
// the helper's retention `backed_by(l, f)` must cross the `.bki` boundary with the source verdicts:
// the accepted consumers (the list Main's own, or a Change parameter of a helper) run 42 on both
// paths, and their twins stay rejected.
namespace Buk.Tests

open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module internal CallableEnvironmentCases =
    let library =
        CapsuleChains.library
            "cenv-put"
            [ "Std.Kernel" ]
            "module CenvPut; export func Put(change l: List[Span[i32]], f: func(): Span[i32]) { l.AddReserved(f()); } export func PutStated(change l: List[Span[i32]], f: func(): Span[i32]) [backed_by(l, f)] { l.AddReserved(f()); }"

    let prelude =
        "module Main; import CenvPut.{Put, PutStated}; func Id(s: Span[i32]): Span[i32] { return s; } func Get(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 8, .Some(v) => v, }; } "

    let main (calls: string) (write: string) =
        $"export func Main(in storage: Allocator): i32 {{ var a: [i32; 4] = [42; 4]; var l = List[Span[i32]].Create(2) catch {{ _ => trap, }}; let s = a.AsSpan(); {calls} {write} return match l.AsSpan().GetChecked(1) {{ .None => 9, .Some(x) => Get(x), }}; }}"

    // The list is Main's own: the caller keeps the callable's environment captures for as
    // long as the list lives (CENV1, CO-R49 step 3).
    let calls =
        "let f: func(): Span[i32] = || Id(s); Put(change l, f); PutStated(change l, || Id(s));"

    let accepted = prelude + main calls ""

    // The caller writes the array while the list keeps both retained results.
    let writeWhileLive = prelude + main calls "a[0] = 7;"

    // The same retentions in a helper whose Change list parameter the caller owns: the
    // captures' backing is the caller's span, so the list may outlive Fill.
    let fill =
        "func Fill(change l: List[Span[i32]], s: Span[i32]) { let f: func(): Span[i32] = || Id(s); Put(change l, f); PutStated(change l, || Id(s)); } "

    let acceptedFill = prelude + fill + main "Fill(change l, s);" ""

    let fillWriteWhileLive = prelude + fill + main "Fill(change l, s);" "a[0] = 7;"

    // The closure borrows a frame local of Fill, which Fill's Change list outlives.
    let frameLocal =
        prelude
        + "func Fill(change l: List[Span[i32]], s: Span[i32]) { let arr: [i32; 4] = [5; 4]; let f: func(): Span[i32] = || arr.AsSpan(); Put(change l, f); } "
        + main "Fill(change l, s);" ""

    let dependencies = [ "cenv-put"; "Std.Kernel" ]
    let bundles = [ "Buk.Std.Kernel", false; "cenv-put", true ]

    let rejectedSourceFree output consumer (code: string) =
        match CapsuleChains.sourceFree output bundles consumer with
        | Error(ConsumerDiagnostics diagnostics) -> Assert.Contains(code, diagnostics |> List.map _.Id)
        | Error failure -> failwithf "expected %s source-free, got %A" code failure
        | Ok _ -> failwithf "expected %s source-free, the consumer was accepted" code

    let rejectedFromSource consumer (code: string) =
        let grants = Corpus.grantedPackages [ "Std.Kernel" ]

        match CapsuleChains.build [ library ] consumer dependencies grants with
        | _, _, Error(Helpers.Diagnosed diagnostics) -> Assert.Contains(code, diagnostics |> List.map _.Id)
        | _, _, Error failure -> failwithf "expected %s from source, got %A" code failure
        | _, _, Ok _ -> failwithf "expected %s from source, the consumer was accepted" code

[<Trait("Slice", "mir")>]
[<Trait("Category", "CallableEnvironment")>]
type CallableEnvironmentTests() =
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported helper's retention of a callable parameter resolves at the caller on both paths``() =
        let grants = Corpus.grantedPackages [ "Std.Kernel" ]

        let _, output =
            CapsuleChains.assertBothPathsWith
                [ CallableEnvironmentCases.library ]
                CallableEnvironmentCases.accepted
                CallableEnvironmentCases.dependencies
                grants
                CallableEnvironmentCases.bundles

        CapsuleChains.assertBothPathsWith
            [ CallableEnvironmentCases.library ]
            CallableEnvironmentCases.acceptedFill
            CallableEnvironmentCases.dependencies
            grants
            CallableEnvironmentCases.bundles
        |> ignore

        CallableEnvironmentCases.rejectedSourceFree output CallableEnvironmentCases.writeWhileLive "SEM202"
        CallableEnvironmentCases.rejectedSourceFree output CallableEnvironmentCases.fillWriteWhileLive "SEM202"
        CallableEnvironmentCases.rejectedSourceFree output CallableEnvironmentCases.frameLocal "SEM351"

    [<Fact>]
    member _.``an imported helper's retention keeps its twins rejected from source``() =
        CallableEnvironmentCases.rejectedFromSource CallableEnvironmentCases.writeWhileLive "SEM202"
        CallableEnvironmentCases.rejectedFromSource CallableEnvironmentCases.fillWriteWhileLive "SEM202"
        CallableEnvironmentCases.rejectedFromSource CallableEnvironmentCases.frameLocal "SEM351"
