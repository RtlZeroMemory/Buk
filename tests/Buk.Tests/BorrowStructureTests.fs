// What this file is:
// Finite MIR producer/consumer controls for BORROW-STRUCTURE-FOLLOWUP-001.
// What it does:
// Checks executable generic domains, retirement loans and reconstruction operands.
// Why and how:
// Valid source seeds are lowered once; each mutation changes one relevant fact.
// Direct verifier tests isolate the independent owner from earlier source checks.
namespace Buk.Tests

open Buk.Base
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "mir")>]
type BorrowStructureTests() =
    static let lower source =
        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let generic =
            Hir.lower bound |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable raw = None

        Pipeline.tryAdmitSemanticGenericUnchecked
            (fun body ->
                raw <- Some body
                body)
            generic
        |> Helpers.get
        |> ignore

        builtins, generic, raw.Value

    [<Theory;
      InlineData("func Keep[T](take value: T): T { return value; }");
      InlineData("interface Getter { type Item; func Get(take self): Self.Item; } struct Holder[T] { Value: T; } conform[T] Holder[T] to Getter { type Item = T; func Get(take self): T { return self.Value; } }");
      InlineData("interface Identity { func Keep(take self): Self { return take self; } }");
      InlineData("interface Identity { func Keep[T](self, take value: T): T { return value; } }");
      Trait("Category", "MIR")>]
    member _.``structure executable generic parameters retain unknown borrow shape``(declarations: string) =
        let builtins, _, body =
            lower $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"

        let narrow = MirFacts.genericParameterTypes body
        let broad = MirFacts.typeParameters body

        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let arrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let classify parameters =
            MirParameterPassing.borrowClassifier builtins.StringView parameters definitions arrays

        let executable =
            body.FunctionTemplates
            |> List.collect (fun template ->
                (template.Function.Parameters |> List.map _.Type)
                @ (template.Function.Blocks
                   |> List.collect (fun block ->
                       (block.Instructions |> List.collect MirInstruction.values)
                       @ MirTerminator.blockValues block.Terminator)
                   |> List.collect BorrowPlaces.values
                   |> List.map _.Type))
            |> List.filter broad.Contains

        Assert.NotEmpty executable

        for typeId in executable do
            Assert.Equal(UnknownBorrow, (classify narrow.Contains).BorrowShape typeId)
            Assert.Equal(None, BorrowClassifier.authority (classify narrow.Contains) Take typeId)

    [<Fact; Trait("Category", "MIR")>]
    member _.``structure empty case retirement rejects a live shell loan``() =
        let _, generic, raw =
            lower
                "module Main; @move_only union Choice { Some, None } func Read(choice: Choice): i32 { return 42; } func Consume(take choice: Choice): i32 { var observer: scoped func(): i32 = || Read(choice); let count = observer(); return match choice { .Some => count, .None => 0, }; } export func Main(): i32 { return Consume(Choice.Some); }"

        let definitions =
            raw.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let mutable changed = 0

        let mutation useAfter (body: UncheckedMir) =
            let functions =
                body.Functions
                |> List.map (fun function' ->
                    let borrowed =
                        function'.Blocks
                        |> List.collect _.Instructions
                        |> List.tryPick (function
                            | MirStoreLocal(local, value) when
                                Map.tryFind value.Type definitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirCallable _ -> true
                                    | _ -> false)
                                ->
                                Some(local, value)
                            | _ -> None)

                    let blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            let instructions =
                                block.Instructions
                                |> List.collect (fun instruction ->
                                    match instruction, borrowed with
                                    | MirRetireLocal(retired, _), Some(local, closure) ->
                                        changed <- changed + 1

                                        let rec captureShell (value: MirValue) =
                                            match value.Kind with
                                            | MirLoadLocal _ ->
                                                { value with
                                                    Kind = MirLoadLocal retired }
                                            | MirPass(projection, mode, retires, authority, nested) ->
                                                { value with
                                                    Kind =
                                                        MirPass(
                                                            projection,
                                                            mode,
                                                            retires,
                                                            authority,
                                                            captureShell nested
                                                        ) }
                                            | _ -> failwith "expected a place capture"

                                        let captured =
                                            match closure.Kind with
                                            | MirClosedThunk(target, captures, cleanup, environment, storage) ->
                                                { closure with
                                                    Kind =
                                                        MirClosedThunk(
                                                            target,
                                                            captures
                                                            |> List.map (fun (field, value) ->
                                                                field, captureShell value),
                                                            cleanup,
                                                            environment,
                                                            storage
                                                        ) }
                                            | _ -> failwith "expected the source closure"

                                        [ yield MirStoreLocal(local, captured)
                                          yield instruction
                                          if useAfter then
                                              yield
                                                  MirEvaluate
                                                      { Kind = MirLoadLocal local
                                                        Type = closure.Type } ]
                                    | _ -> [ instruction ])

                            { block with
                                Instructions = instructions })

                    { function' with Blocks = blocks })

            { body with Functions = functions }

        Pipeline.tryAdmitSemanticGenericUnchecked (mutation false) generic
        |> Helpers.get
        |> ignore

        let actual = Pipeline.tryAdmitSemanticGenericUnchecked (mutation true) generic
        Assert.Equal(4, changed)

        match actual with
        | Error problem -> Assert.Contains("MIR061", problem)
        | other -> Assert.Fail(sprintf "expected empty-shell retirement conflict, got %A" other)

    [<Fact; Trait("Category", "MIR")>]
    member _.``structure retirement rejects a live loan of the decomposed shell``() =
        let _, generic, _ =
            lower
                "module Main; @move_only struct Pair { Value: [i32; 2]; } func Consume(take pair: Pair): i32 { let observer = pair.Value.AsSpan(); let count = observer.Count(); return match pair { Pair { Value: value } => value[0] + i32.Truncate(count), }; } export func Main(): i32 { return Consume(take Pair { Value: [40, 0] }); }"

        let mutable changed = 0

        let mutation (body: UncheckedMir) =
            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        let borrowed =
                            function'.Blocks
                            |> List.collect _.Instructions
                            |> List.tryPick (function
                                | MirStoreLocal(local, ({ Kind = MirUnary(MirFixedArrayAsSpan, _) } as value)) ->
                                    Some
                                        { Kind = MirLoadLocal local
                                          Type = value.Type }
                                | _ -> None)

                        let blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                let instructions =
                                    block.Instructions
                                    |> List.collect (fun instruction ->
                                        match instruction, borrowed with
                                        | MirRetireLocal _, Some view ->
                                            changed <- changed + 1
                                            [ instruction; MirEvaluate view ]
                                        | _ -> [ instruction ])

                                { block with
                                    Instructions = instructions })

                        { function' with Blocks = blocks }) }

        let actual = Pipeline.tryAdmitSemanticGenericUnchecked mutation generic
        Assert.Equal(1, changed)

        match actual with
        | Error problem -> Assert.Contains("MIR061", problem)
        | other -> Assert.Fail(sprintf "expected retirement loan conflict, got %A" other)

    [<Theory;
      InlineData("plain");
      InlineData("callable-argument");
      InlineData("callable-receiver");
      InlineData("structured");
      InlineData("checked-binary");
      InlineData("checked-refcount");
      Trait("Category", "MIR")>]
    member _.``structure provenance checks every evaluated reconstruction operand``(form: string) =
        let source =
            match form with
            | "callable-argument" ->
                "unsafe func Rebuild(pointer: Ptr[i32], callback: func(View[i32]): i32): i32 { unsafe \"the caller supplies one live initialized aligned element\" { let observer = View.FromRaw(pointer); return callback(observer); } }"
            | "callable-receiver"
            | "structured" ->
                "unsafe func Rebuild(pointer: Ptr[func(): i32]): i32 { unsafe \"the caller supplies one live initialized aligned callable\" { let observer = View.FromRaw(pointer); return 42; } }"
            | "checked-refcount" ->
                "unsafe func Rebuild(pointer: Ptr[Shared[i32]]): i32 { unsafe \"the caller supplies one live initialized aligned shared descriptor\" { let observer = View.FromRaw(pointer); return 42; } }"
            | _ ->
                "unsafe func Rebuild(pointer: Ptr[i32]): i32 { unsafe \"the caller supplies one live initialized aligned element\" { let observer = View.FromRaw(pointer); return observer; } }"

        let builtins, _, body =
            lower $"module Main; {source} export func Main(): i32 {{ return 42; }}"

        let definitions =
            body.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let seed =
            body.Functions |> List.find (fun function' -> not function'.Parameters.IsEmpty)

        let reconstruction =
            seed.Blocks
            |> List.collect _.Instructions
            |> List.collect MirInstruction.values
            |> List.collect BorrowPlaces.values
            |> List.find (fun value ->
                match value.Kind with
                | MirUnary(MirViewFromRaw _, _) -> true
                | _ -> false)

        let read (value: MirValue) =
            let payload =
                body.TypeApplications
                |> List.find (fun application -> application.TypeId = value.Type)
                |> _.Arguments
                |> List.exactlyOne

            { Kind = MirUnary(MirViewRead, value)
              Type = payload }

        let wrap (value: MirValue) =

            match form with
            | "callable-argument" ->
                let callback =
                    seed.Parameters
                    |> List.find (fun parameter -> parameter.Mode = Look && parameter.Type <> seed.Parameters.Head.Type)

                { Kind =
                    MirCallableCall(
                        { Kind = MirLoadLocal callback.LocalId
                          Type = callback.Type },
                        [ value ]
                    )
                  Type = builtins.I32 }
            | "callable-receiver" ->
                { Kind = MirCallableCall(read value, [])
                  Type = builtins.I32 }
            | "structured" ->
                { Kind = MirStructuredCallbackScope(seed.FunctionId, [ read value ])
                  Type = builtins.I32 }
            | _ -> read value

        let functionFor (value: MirValue) =
            { seed with
                Blocks =
                    [ { seed.Blocks.Head with
                          Instructions = []
                          Terminator =
                              match form with
                              | "checked-binary" ->
                                  Some(
                                      MirCheckedBinary(
                                          read value,
                                          MirAdd,
                                          read value,
                                          builtins.I32,
                                          BlockId.create 100,
                                          BlockId.create 101
                                      )
                                  )
                              | "checked-refcount" ->
                                  Some(
                                      MirCheckedRefCount(
                                          MirSharedRetain,
                                          read value,
                                          (read value).Type,
                                          BlockId.create 100,
                                          BlockId.create 101
                                      )
                                  )
                              | _ -> Some(MirReturn(wrap value)) } ] }

        let applications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let verify value =
            Provenance.verifyFunction builtins definitions applications Map.empty Set.empty (functionFor value)

        Assert.True(verify reconstruction |> Result.isOk)

        let missing =
            match reconstruction.Kind with
            | MirUnary(MirViewFromRaw evidence, pointer) ->
                { reconstruction with
                    Kind =
                        MirUnary(
                            MirViewFromRaw
                                { evidence with
                                    AssertedProofClasses = Set.empty },
                            pointer
                        ) }
            | _ -> failwith "expected raw view seed"

        match verify missing with
        | Error(SourceViolation violation) ->
            Assert.Equal("MIR083 raw reconstruction is missing provenance", violation.VerifierProblem)
        | other -> Assert.Fail(sprintf "expected missing reconstruction proof, got %A" other)
