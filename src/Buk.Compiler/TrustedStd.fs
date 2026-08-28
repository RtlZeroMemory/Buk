namespace Buk.Compiler

open Buk.Base
open Buk.Semantics

module internal TrustedStd =
    let trustedStdSourceHashes =
        Map.ofList
            [ "Buk.Std.Memory", "568cd0d3164814b0bd1eddd327f04498cf3613d495728d11bb4cd5d99ac88f21"
              "Buk.Std.Sys", "595d6f6266a638bb050f55d44a995ceb8266f4a8495e1283d372ef25b34ef765" ]
        |> Map.add "Buk.Std.Runtime" "386a8bcca221d3eb36cf725c71aac04513e1ac82e418f6a24751438f90c3afe6"

    let trustedStdPackage packageName source =
        let actual = ContentHash.value (ContentHash.ofBytes source)
        Map.tryFind packageName trustedStdSourceHashes |> Option.contains actual

    let authenticateStdPrimitives packageName (bound: BoundModule) =
        if packageName = "Buk.Std.Memory" && bound.Name = "Std.Memory" then
            let builtins = SemanticContext.builtins bound.Context

            match
                bound.Functions
                |> List.tryFind (fun function' -> function'.Name = "TrustedUtf8View")
            with
            | Some function' when
                not function'.Exported
                && function'.Parameters.Length = 1
                && function'.ResultType = builtins.StringView
                ->
                let parameter = function'.Parameters.Head

                let statements =
                    function'.Body.Statements
                    |> List.map (function
                        | BoundReturn(local, _, origin) ->
                            BoundReturn(
                                local,
                                { Kind =
                                    BoundUnary(
                                        BoundSpanUtf8View,
                                        { Kind = BoundLocal parameter.LocalId
                                          Type = parameter.Type
                                          Origin = origin }
                                    )
                                  Type = builtins.StringView
                                  Origin = origin },
                                origin
                            )
                        | statement -> statement)

                Ok
                    { bound with
                        Functions =
                            bound.Functions
                            |> List.map (fun candidate ->
                                if candidate.FunctionId = function'.FunctionId then
                                    { candidate with
                                        Body =
                                            { candidate.Body with
                                                Statements = statements } }
                                else
                                    candidate) }
            | _ -> Error "authenticated Std.Memory UTF-8 bridge has the wrong declaration shape"
        elif
            (packageName = "Buk.Std.Sys" && bound.Name = "Std.Sys")
            || (packageName = "Buk.Std.Runtime" && bound.Name = "Std.Runtime")
        then
            Ok
                { bound with
                    Functions =
                        bound.Functions
                        |> List.map (fun function' ->
                            if TrustedPrimitive.tryParse function'.Name |> Option.isSome then
                                { function' with
                                    Pure = false
                                    NoAlloc =
                                        TrustedPrimitive.tryParse function'.Name
                                        <> Some TrustedPrimitiveId.CurrentProcessArguments }
                            else
                                function') }
        else
            Ok bound

    let trustedStdPrimitives packageName (bound: BoundModule) =
        if
            (packageName = "Buk.Std.Sys" && bound.Name = "Std.Sys")
            || (packageName = "Buk.Std.Runtime" && bound.Name = "Std.Runtime")
        then
            bound.Functions
            |> List.choose (fun function' ->
                TrustedPrimitive.tryParse function'.Name
                |> Option.map (fun primitive -> function'.FunctionId, primitive))
            |> Map.ofList
        else
            Map.empty
