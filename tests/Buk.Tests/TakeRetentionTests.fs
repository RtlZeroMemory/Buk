// What this file is:
// Tests of the Take retention summary (BORROW-CLOSEOUT-002 C6 B2, decision CLOSEOUT-C6-RETENTION1) that a
// corpus header cannot state: the facts a hands-back or diverting call publishes.
// What it does:
// Binds the corpus case run/fallible-take-routes/b11-carrier-divert-into-change-param and checks that `Use`
// publishes Committed(Keep) for its Take owner and no Discharged fact: `Keep` consumes the carrier and keeps the
// owner in its `stash` argument (parameter-reached `p`), so the `use` of its fresh Holder discharges nothing of it.
// Why and how:
// A Discharged fact tells callers that the owner's borrows ended with its cleanup (BorrowForwarding
// failureDispositionsDischarge); a diverted owner survives in `p`, so that fact would be false (rev-c6-1 F3).
namespace Buk.Tests

open System.IO
open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics")>]
type TakeRetentionTests() =
    let corpusSource relative =
        let root = Helpers.repositoryRoot System.AppContext.BaseDirectory

        File.ReadAllLines(Path.Combine(root, "tests", "corpus", relative))
        |> Array.skipWhile (fun line -> line.StartsWith "//")
        |> String.concat "\n"

    [<Fact; Trait("Category", "TakeRetention")>]
    member _.``a diverting callee is the owner's disposition, never the hands-back use``() =
        // The semantic fixture has no Option, so the case's exit-code helper `Head` reads no element here.
        let bound =
            (corpusSource "run/fallible-take-routes/b11-carrier-divert-into-change-param.buk")
                .Replace(
                    "func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 9, .Some(x) => x, }; }",
                    "func Head(s: Span[i32]): i32 { return 1; }"
                )
            |> Helpers.bind
            |> Helpers.get

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let keep = (functionNamed "Keep").FunctionId
        let published = (functionNamed "Use").TakeFailureDispositions

        Assert.Equal<(int * TakeFailureDisposition list) list>([ 2, [ Committed keep ] ], published)

        Assert.DoesNotContain(
            published |> List.collect snd,
            fun disposition ->
                match disposition with
                | Discharged _ -> true
                | _ -> false
        )

    // CO-R106: a hands-back callee that retains the owner nowhere (RetainedIn = []) beside a caller-local
    // write-capable argument is a carrier: the `use` of its Holder discharges the owner (Discharged(Close)).
    [<Theory; Trait("Category", "TakeRetention")>]
    [<InlineData("run/fallible-take-routes/bb1-u1-receiver-change-keep.buk")>]
    [<InlineData("run/fallible-take-routes/bb1-u6-write-token-keep.buk")>]
    [<InlineData("run/control/fallible-take-use-hand-back-local-change.buk")>]
    member _.``a non-retaining hands-back callee beside a caller-local argument is discharged by the use``
        (relative: string)
        =
        let bound = corpusSource relative |> Helpers.bind |> Helpers.get

        let functionNamed name =
            bound.Module.Functions |> List.find (_.Name >> (=) name)

        let close = (functionNamed "Close").FunctionId

        Assert.Equal<(int * TakeFailureDisposition list) list>(
            [ 1, [ Discharged close ] ],
            (functionNamed "Use").TakeFailureDispositions
        )
