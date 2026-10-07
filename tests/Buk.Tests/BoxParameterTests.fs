// What this file is:
// Ordinary Box parameter authority contract tests.
// What it does:
// Checks shared and exclusive parameter admission and rejects caller ownership
// consumption or mutation through shared authority.
// Why and how:
// D19 removes a temporary signature ban; checked-place, transfer and loan owners
// still determine what each admitted body can do.
namespace Buk.Tests

open Buk.Semantics
open Xunit

[<Trait("Slice", "semantics")>]
type BoxParameterTests() =
    let bind body =
        Helpers.bindKernelFixture
            (Helpers.semanticContext ())
            ("module Main; export union Never {} struct Cell { Value: i32; } "
             + body
             + " export func Main(): i32 { return 42; }")

    [<Theory>]
    [<InlineData("func Read(value: Box[Cell]): i32 { return value.Get().Value; }")>]
    [<InlineData("func Set(change value: Box[Cell]) { let payload = value.GetMut(); payload.Value = 42; }")>]
    [<InlineData("interface Reader { func Read(self, value: Box[Cell]): i32; } struct ReaderImpl {} conform ReaderImpl to Reader { func Read(self, value: Box[Cell]): i32 { return value.Get().Value; } }")>]
    [<InlineData("func Read[T](value: Box[T]): View[T] [borrows(result, value), backed_by(result, value)] { return value.Get(); }")>]
    member _.``ordinary shared and exclusive Box parameters bind``(body: string) = bind body |> Helpers.get |> ignore

    [<Theory>]
    [<InlineData("func Invalid(value: Box[Cell]) { let payload = value.GetMut(); payload.Value = 42; }", "SEM202")>]
    [<InlineData("func Invalid(value: Box[Cell]): Cell { return value.IntoInner(); }", "SEM207")>]
    [<InlineData("func Invalid(change value: Box[Cell]): Cell { return value.IntoInner(); }", "SEM207")>]
    member _.``borrowed Box parameters do not grant consumption or shared mutation``(body: string, expected: string) =
        match bind body with
        | Error problems ->
            let problem = Assert.Single problems
            Assert.Equal(expected, problem.Id)
            Assert.DoesNotContain("Box parameters require Take", problem.Message)
        | Ok _ -> failwith "borrowed Box authority was strengthened"
