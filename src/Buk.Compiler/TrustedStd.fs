namespace Buk.Compiler

open Buk.Base
open Buk.Semantics

module internal TrustedStd =
    let trustedStdSourceHashes =
        Map.ofList
            [ "Buk.Std.Memory", Set.singleton "568cd0d3164814b0bd1eddd327f04498cf3613d495728d11bb4cd5d99ac88f21"
              "Buk.Std.Sys.Arguments",
              Set.ofList
                  [ "e3becbfa4fbccd7e88b80a77e1aefec982ebe17b55de835c092505406945747f"
                    "611036145fce80e28b26b92baeebebc5b639d90c7f646b734fc7357e80222806" ]
              "Buk.Std.Sys.Console",
              Set.ofList
                  [ "56acdade358338a63efe2560045a84270cdf2be7a3e28bece018eb7bf9753b16"
                    "b2fde12dfc3e968d4ce4bb7e8acd1dcf71cf1a24bed3056e540430c8c6c80de4" ]
              "Buk.Std.Sys.Environment",
              Set.ofList
                  [ "c215ee3dc5c7ddbfae22398245b09dea4f72d6f58953c692963351486e969843"
                    "46ba26a5def57f8c785f1c0df804cf2e7677f7783c712a69858ba48fd6a7852a" ]
              "Buk.Std.Sys.Files",
              Set.ofList
                  [ "0c772c84130bf302b192835f1199d6fd7fdaf1b0b652c16add6e22d6dc946a05"
                    "ecc96fd7503072c8d568324450cac8c5d255d4dd3efc45b532cf651be5b97ea6" ]
              "Buk.Std.Sys.Process",
              Set.ofList
                  [ "70490de4fa4f9f3877c07fe47337d853bfa9d76b849dfdb194f04f75c0939ad0"
                    "d5863a239cfc33433bb46a111bd16ad79cc541666246daa7272c9c1b257b5c52" ]
              "Buk.Std.Sys.Scheduling",
              Set.ofList
                  [ "c4f3684f485c68a2b21225444bd2431928a50a3d30f4375ce316a7c30efc0492"
                    "ecf7fb9e4bc969f374a9804ad1d1a80a935d7a185a6fad36050aa42c0725d76e" ]
              "Buk.Std.Sys.Sync.Mutex",
              Set.ofList
                  [ "5486cbf37908980fa6ba3f1e0c884e3c4704c58a950b087c98260deede7c3af9"
                    "9d1b05837c59b6f80d9e5f7a1047156b7f9f9638306400770eee1270361866bb" ]
              "Buk.Std.Sys.Sync.RwLock",
              Set.ofList
                  [ "fd96a9a46aceac5faf4c77821d890773e8b39ea9026da32268925094fac6d726"
                    "b3dcd45b67efe8f45077b9ac6ec2193c85bb4aa7c4869431151ae2adc6672437" ]
              "Buk.Std.Sys.Time",
              Set.ofList
                  [ "c061bddfc0725e003f9b2cfaa071155afbdabc052da79ecb06401ab3ad8c1486"
                    "b582538103f2a60ad2c97ce4dd4d5b41266afe971e7f0ca33ef8aeb6be417035" ]
              "Buk.Std.Sys.Threading",
              Set.ofList
                  [ "fd0119e54aad7f29b4720457694b597a9247f446654ab873e1c153fa151ba447"
                    "051103756097736a8dba8b26c3861a67ac1380966016377ad45e0105bed1bdc5" ] ]
        |> Map.add "Buk.Std.Runtime" (Set.singleton "e52ca0a1ee237149af9f7565abe9190f5f418bd29d19527c6e24c8f03a09d1fd")

    let trustedStdPackage packageName source =
        let actual = ContentHash.value (ContentHash.ofBytes source)

        Map.tryFind packageName trustedStdSourceHashes
        |> Option.exists (Set.contains actual)

    let trustedRawFfiPackage (packageName: string) =
        packageName.StartsWith("Buk.Std.Sys.", System.StringComparison.Ordinal)

    let concurrencyPrimitive owner name =
        match owner, name with
        | "Buk.Std.Sync/Std.Sync/type/Mutex", "Lock" -> Some MutexAcquire
        | "Buk.Std.Sync/Std.Sync/type/Mutex", "WithLock" -> Some MutexScopedAcquire
        | "Buk.Std.Sync/Std.Sync/type/RwLock", "ReadLock" -> Some RwLockReadAcquire
        | "Buk.Std.Sync/Std.Sync/type/RwLock", "WriteLock" -> Some RwLockWriteAcquire
        | "Buk.Std.Sync/Std.Sync/type/RwLock", "WithRead" -> Some RwLockScopedReadAcquire
        | "Buk.Std.Sync/Std.Sync/type/RwLock", "WithWrite" -> Some RwLockScopedWriteAcquire
        | "Buk.Std.Sync/Std.Sync/type/MutexGuard", "Release"
        | "Buk.Std.Sync/Std.Sync/type/ReadGuard", "Release"
        | "Buk.Std.Sync/Std.Sync/type/WriteGuard", "Release" -> Some LockGuardRelease
        | _ -> None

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
        else
            Ok bound
