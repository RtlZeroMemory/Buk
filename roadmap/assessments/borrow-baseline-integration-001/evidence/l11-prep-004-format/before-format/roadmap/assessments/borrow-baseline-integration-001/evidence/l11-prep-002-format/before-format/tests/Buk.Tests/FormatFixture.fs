namespace Buk.Tests

type FormatCase =
    | Empty
    | Values of int list

type FormatRecord = { Name: string; Case: FormatCase }

[<RequireQualifiedAccess>]
module FormatFixture =
    let render value =
        match value.Case with
        | Empty -> value.Name
        | Values values ->
            values
            |> List.map string
            |> String.concat ","
            |> fun text -> $"{value.Name}:{text}"
