// What this file is:
// Semantic admission and language-behavior tests. `SemanticClosureTests` is one xUnit collection in that domain.
// What it does:
// Binds source, verifies HIR/MIR neighbors and runs selected native proofs.
// Why and how:
// Unit-layer cases stay off the native pipeline so they can run beside host execution. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System
open System.IO
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type SemanticClosureTests() =

    // The merged tree of every Std.Kernel member module, as the package loader sees it.
    let kernelTree () =
        let manifest =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, "lib", "Std.Kernel", "buk.toml")

        (Loader.load manifest Helpers.target "release" "test" |> Helpers.get).Sources
        |> Parser.parsePackage

    [<Fact; Trait("Category", "SourceSyntax")>]
    member _.``interface boundary keywords remain lossless typed syntax``() =
        let tree =
            Helpers.parse
                "module Main; interface Reader { func Read(self): i32; } func Static(): opaque Reader { panic; } func Dynamic(reader: erased Reader): i32 { return 0; } export func Main(): i32 { return 42; }"

        Assert.Empty tree.Diagnostics
        Assert.Equal(OpaqueInterfaceSyntax, tree.Functions[0].ReturnType.Value.Boundary)
        Assert.Equal(ErasedInterfaceSyntax, tree.Functions[1].Parameters[0].Type.Boundary)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``represented opaque type stays nominal and reaches native layout``() =
        let source =
            "module Main; export opaque HashState: i32; export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()

        let hir =
            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get

        let opaque =
            (Hir.value hir).Types
            |> List.find (fun (definition: HirTypeDefinition) -> definition.Name = "HashState")

        Assert.Equal(HirOpaque(Helpers.i32 context), opaque.Kind)

        let unit =
            hir
            |> Pipeline.lower (Helpers.builtins context)
            |> MirText.instantiate
            |> Result.bind MirText.specialize
            |> Result.bind MirText.primitive
            |> Result.bind MirText.codegenReady
            |> Result.bind (Abi.plan Helpers.target)
            |> Helpers.get

        let layout =
            unit.Layout.Types |> List.find (fun layout -> layout.TypeId = opaque.TypeId)

        Assert.Equal(4, layout.Size)
        Assert.Equal(4, layout.Alignment)

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``canonical Std Kernel source binds and runs through an executable package``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let module' =
            kernelTree ()
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Helpers.get

        // Kernel is split by concern (SB5, SB14): the canonical declarations stay in the root
        // module, the scalar families are the generated Std.Kernel.Scalars, and the float
        // operations and float text conversions (FLOAT-001) are Std.Kernel.Float and
        // Std.Kernel.FloatText.
        let moduleOf (declarations: Map<'Id, string>) id = Map.find id declarations

        Assert.Equal<string list>(
            [ "Std.Kernel"
              "Std.Kernel.Float"
              "Std.Kernel.FloatText"
              "Std.Kernel.Format"
              "Std.Kernel.Functions"
              "Std.Kernel.Scalars"
              "Std.Kernel.Text" ],
            (module'.Modules.Types
             |> Map.values
             |> Seq.append (Map.values module'.Modules.Functions))
            |> Seq.append (Map.values module'.Modules.Conformances)
            |> Seq.distinct
            |> Seq.sort
            |> Seq.toList
        )

        for interface' in module'.Interfaces do
            let expected =
                match interface'.Name with
                | "TextWriter"
                | "DisplayFormat"
                | "StaticFormatValue" -> "Std.Kernel.Format"
                | "FloatValue" -> "Std.Kernel.Float"
                | _ -> "Std.Kernel"

            Assert.Equal(expected, moduleOf module'.Modules.Interfaces interface'.InterfaceId)

        let actualTypes =
            (module'.Types @ (module'.TypeTemplates |> List.map _.Definition))
            |> List.map _.Name
            |> List.filter (fun name -> not (name.StartsWith("<", System.StringComparison.Ordinal)))
            |> List.sort

        Assert.Equal<string list>(
            [ "BinaryText"
              "CapacityError"
              "DigitExtent"
              "DisjointIndexError"
              "FilterIterator"
              "FormatPair"
              "FormatSpecValue"
              "FormatValue"
              "HashState"
              "HexText"
              "MapErrorIterator"
              "MapIterator"
              "Never"
              "NumericConversionError"
              "Option"
              "Ordering"
              "PaddingPlan"
              "PanicReport"
              "Range"
              "RangeInclusive"
              "RangeIter"
              "Rejected"
              "Result" ],
            actualTypes
        )

        Assert.Equal<string list>(
            [ "Discharge"
              "DisplayFormat"
              "Eq"
              "FloatValue"
              "From"
              "Hash"
              "Iterator"
              "Ord"
              "StaticFormatValue"
              "TextWriter"
              "TryFrom" ],
            module'.Interfaces |> List.map _.Name |> List.sort
        )

        let tryFrom =
            module'.Interfaces |> List.find (fun interface' -> interface'.Name = "TryFrom")

        let from =
            module'.Interfaces |> List.find (fun interface' -> interface'.Name = "From")

        // 62 checked integer pairs and 20 checked float-to-integer conversions (FLOAT-001), generated
        // into Std.Kernel.Scalars, plus Rune.TryFrom(u32) in Std.Kernel.Text.
        let tryFromModules =
            module'.Conformances
            |> List.filter (fun conformance -> conformance.InterfaceId = tryFrom.InterfaceId)
            |> List.countBy (fun conformance -> moduleOf module'.Modules.Conformances conformance.ConformanceId)
            |> List.sort

        Assert.Equal<(string * int) list>([ "Std.Kernel.Scalars", 82; "Std.Kernel.Text", 1 ], tryFromModules)

        let ordinary =
            [ builtins.I8
              builtins.I16
              builtins.I32
              builtins.I64
              builtins.ISize
              builtins.U8
              builtins.U16
              builtins.U32
              builtins.U64
              builtins.USize ]

        let checkedPairs =
            module'.Conformances
            |> List.choose (fun conformance ->
                if
                    conformance.InterfaceId = tryFrom.InterfaceId
                    && List.contains conformance.InterfaceArguments.Head ordinary
                    && List.contains conformance.TargetTypeId ordinary
                then
                    Some(conformance.InterfaceArguments.Head, conformance.TargetTypeId)
                else
                    None)
            |> Set.ofList

        let exactPairs =
            ordinary
            |> List.collect (fun source ->
                ordinary
                |> List.choose (fun target ->
                    if IntegerConversion.admits builtins ExactIntegerConversion source target then
                        Some(source, target)
                    else
                        None))
            |> Set.ofList

        let exactConformances =
            module'.Conformances
            |> List.choose (fun conformance ->
                match conformance.InterfaceArguments with
                | [ source ] when
                    conformance.InterfaceId = from.InterfaceId
                    && List.contains source ordinary
                    && List.contains conformance.TargetTypeId ordinary
                    ->
                    Some(source, conformance.TargetTypeId)
                | _ -> None)
            |> Set.ofList

        let allDistinctPairs =
            ordinary
            |> List.collect (fun source ->
                ordinary
                |> List.choose (fun target -> if source = target then None else Some(source, target)))
            |> Set.ofList

        Assert.Equal<Set<TypeId * TypeId>>(exactPairs, exactConformances)
        Assert.Equal<Set<TypeId * TypeId>>(Set.difference allDistinctPairs exactPairs, checkedPairs)

        let projected =
            Service.projectPackageInterface
                (StableKey.create "Buk.Std.Kernel" |> Helpers.get)
                ProjectionCohort.current
                (Helpers.builtins context)
                module'
                []
                None
                None
            |> Helpers.get

        Assert.Equal(
            83,
            projected.Conformances
            |> List.filter (fun conformance ->
                StableKey.value conformance.InterfaceKey = AuthenticatedProtocolIdentity.stableKey TryFromProtocol)
            |> List.length
        )

        let iterator =
            module'.Interfaces |> List.find (fun interface' -> interface'.Name = "Iterator")

        Assert.Single(iterator.AssociatedRelations) |> ignore
        Assert.Empty(RelationDescriptor.relations iterator.Methods.Head.Relations)

        let executableSource =
            "module Main; import Std.Kernel.Functions.{Max, Min}; export func Main(): i32 { return Min(41, 42) + Max(1, 0); }"

        let root = Helpers.tempKernelSourcePackage executableSource

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "NumericConversion")>]
    member _.``integer conversion mode mutations fail both semantic verifiers``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let uncheckedHir =
            "module Main; func Convert(value: u32): i32 { return i32.Truncate(value); } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let mutable changedHir = false

        let forgeHirValue (value: HirExpression) =
            match value.Kind with
            | HirUnary(HirIntegerConvert TruncatingIntegerConversion, operand) ->
                changedHir <- true

                { value with
                    Kind = HirUnary(HirIntegerConvert ExactIntegerConversion, operand) }
            | _ -> value

        let forgedHir =
            { uncheckedHir with
                Bodies =
                    uncheckedHir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local, value, origin) -> HirReturn(local, forgeHirValue value, origin)
                                    | statement -> statement) }) }

        Assert.True(changedHir)
        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let generic =
            uncheckedHir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let mutable changedMir = false

        let forgeMirValue (value: MirValue) =
            match value.Kind with
            | MirUnary(MirIntegerConvert TruncatingIntegerConversion, operand) ->
                changedMir <- true

                { value with
                    Kind = MirUnary(MirIntegerConvert ExactIntegerConversion, operand) }
            | _ -> value

        let forgeMirInstruction =
            function
            | (MirInitializeLocal(local, value) | MirStoreLocal(local, value)) ->
                MirStoreLocal(local, forgeMirValue value)
            | MirEvaluate value -> MirEvaluate(forgeMirValue value)
            | instruction -> instruction

        let result =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions = block.Instructions |> List.map forgeMirInstruction
                                                Terminator =
                                                    block.Terminator
                                                    |> Option.map (function
                                                        | MirReturn value -> MirReturn(forgeMirValue value)
                                                        | terminator -> terminator) }) }) })
                generic

        Assert.True(changedMir)
        Assert.True(result |> Result.isError)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("interface Eq { func Equals(self, other: Self): bool; }")>]
    [<InlineData("interface Eq { func Equals(self, other: Self): bool; } interface Ord requires Self: Eq { func Compare(self, other: Self): i32; }")>]
    [<InlineData("interface From[S] { func From(take value: S): Self [pure, noalloc]; }")>]
    member _.``kernel interface contracts survive HIR verification``(declarations: string) =
        let context = Helpers.semanticContext ()

        let bound =
            (if declarations.StartsWith("interface From", StringComparison.Ordinal) then
                 $"module Std.Kernel; {declarations} export func Main(): i32 {{ return 42; }}"
                 |> Helpers.parse
                 |> Binding.bindPackageModule
                     "Buk.Std.Kernel"
                     None
                     None
                     (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                     context
             else
                 $"module Main; {declarations} export func Main(): i32 {{ return 42; }}"
                 |> Helpers.parse
                 |> Binding.bindModule context)
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get

        bound
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> function
            | Ok _ -> ()
            | Error problem -> failwith problem

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "NumericConversion")>]
    [<InlineData("export interface From[S] { func From(take value: S): Self [noalloc]; }")>]
    [<InlineData("export interface From[S] { func Convert(take value: S): Self [pure, noalloc]; }")>]
    [<InlineData("export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func TryFrom(value: S): Self fails NumericConversionError [pure]; }")>]
    [<InlineData("export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func Convert(value: S): Self fails NumericConversionError [pure, noalloc]; }")>]
    [<InlineData("export enum NumericConversionError { OutOfRange } export interface TryFrom[S] { func TryFrom(value: S): Self fails NumericConversionError suspends always [pure, noalloc]; }")>]
    member _.``authenticated numeric interfaces reject altered effect and execution shapes``(declarations: string) =
        let result =
            $"module Std.Kernel; {declarations} export func Main(): i32 {{ return 42; }}"
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                (Helpers.semanticContext ())

        match result with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM315")
        | Ok _ -> failwith "altered authenticated numeric interface shape was admitted"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "NumericConversion")>]
    member _.``authenticated numeric interface mutations fail HIR and MIR admission``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            "module Std.Kernel; export interface From[S] { func From(take value: S): Self [pure, noalloc]; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let fromId = hir.AuthenticatedProtocols |> Map.find FromProtocol

        let forgeHir (interface': HirInterface) =
            if interface'.InterfaceId = fromId then
                { interface' with
                    Methods = interface'.Methods |> List.map (fun method' -> { method' with Pure = false }) }
            else
                interface'

        Assert.True(
            Hir.verify
                builtins
                { hir with
                    Interfaces = hir.Interfaces |> List.map forgeHir }
            |> Result.isError
        )

        let generic = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let admitMir (update: MirInterface -> MirInterface) =
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Interfaces =
                            body.Interfaces
                            |> List.map (fun interface' ->
                                if interface'.InterfaceId = fromId then
                                    update interface'
                                else
                                    interface') })
                generic

        Assert.True(
            admitMir (fun interface' ->
                { interface' with
                    Methods = interface'.Methods |> List.map (fun method' -> { method' with Pure = false }) })
            |> Result.isError
        )

        Assert.True(
            admitMir (fun interface' ->
                { interface' with
                    FailureConversion = false
                    Methods =
                        interface'.Methods
                        |> List.map (fun method' ->
                            { method' with
                                ResultType = builtins.Unit }) })
            |> Result.isError
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``interface prerequisites require nominal conformances``() =
        let source =
            "module Main; interface Eq { func Equals(self, other: Self): bool; } interface Ord requires Self: Eq { func Compare(self, other: Self): i32; } struct Number { func Equals(self, other: Number): bool { return true; } func Compare(self, other: Number): i32 { return 0; } } conform Number to Ord; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM187")
        | Ok _ -> failwith "missing interface prerequisite reached accepted semantics"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit control ceilings reject panic implementations``() =
        let source =
            "module Main; interface PureRead { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct Bad { func Read(self): i32 { panic; } } conform Bad to PureRead; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "effectful implementation exceeded interface ceiling"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``no trap ceilings reject reserved List insertion``() =
        let source =
            "module Main; interface SafeAdd { func Add(self, change values: List[i32]) [noalloc, no_panic, no_trap]; } struct Bad { func Add(self, change values: List[i32]) { values.AddReserved(42); } } conform Bad to SafeAdd; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM191")
        | Ok _ -> failwith "trapping implementation exceeded interface ceiling"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``pure noalloc ceilings remain orthogonal to panic``() =
        let source =
            "module Main; interface PureRead { func Read(self): i32 [pure, noalloc]; } struct PanicRead { func Read(self): i32 { panic; } } conform PanicRead to PureRead; export func Main(): i32 { return 42; }"

        let context = Helpers.semanticContext ()

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> ignore

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``nonblocking ceiling rejects a blocking callable transitively``() =
        let source =
            "module Main; func Invoke(func action(): i32): i32 { return action(); } func Lie(func action(): i32): i32 [nonblocking] { return Invoke(action); } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM310")
        | Ok _ -> failwith "blocking callable escaped a nonblocking effect ceiling"

    // CALLABLE-ENV-DROP-001 (CE8): SEM418's primary text, its note at the expected type's
    // declaration, its help (a source-valid `must_drop` example), the obligation paths and the
    // "no canonical cleanup" variant. Every closure body consumes its capture: one that held it
    // would be SEM170 at the body first (ERA1 A34).
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``SEM418 names the capture, its obligation path and the must_drop fix``() =
        let prefix =
            "module Main; @must_drop struct Resource { Marker: i32; @cleanup func Close(take self) { return; } } func Release(take r: Resource): i32 { let marker = r.Marker; r.Close(); return marker; } "

        let single (source: string) =
            match Helpers.bind (prefix + source + " export func Main(): i32 { return 42; }") with
            | Error diagnostics ->
                let problem =
                    Assert.Single(diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM418"))

                problem
            | Ok _ -> failwithf "expected SEM418 for %s" source

        let annotated =
            single
                "func Run(take r: Resource): i32 { let w: scoped func take(): i32 = [take r] || Release(take r); return 0; }"

        Assert.Equal(
            "closure environment takes 'r' (Resource), which carries a cleanup obligation; the expected callable type 'scoped func take(): i32' admits only obligation-free environments",
            annotated.Message
        )

        let related = Assert.Single(annotated.Related)
        Assert.Equal("the expected type is declared here", related.Label)

        Assert.Equal<string list>(
            [ "help: declare it `must_drop` (for example `type Work = scoped must_drop func take(): i32;`) so every holder disposes of the callable explicitly; or invoke the closure here; or keep 'r' outside the closure" ],
            annotated.Notes
        )

        // A display with a restriction suffix is not source, so the help falls back to the
        // plain example.
        let restricted =
            single
                "func Drop(take w: scoped noalloc func take(): i32): i32 { return 0; } func Run(take r: Resource): i32 { return Drop([take r] || Release(take r)); }"

        Assert.Contains("(for example `type Work = must_drop func take(): i32;`)", restricted.Notes.Head)

        let field =
            single
                "struct Pair { File: Resource; Id: i32; @cleanup func Close(take self) { return match self { Pair { File: file, Id: id } => file.Close(), }; } } type Work = func take(): i32; func Finish(take pair: Pair): i32 { pair.Close(); return 1; } func Drop(take w: Work): i32 { return 0; } func Run(take pair: Pair): i32 { return Drop([take pair] || Finish(take pair)); }"

        Assert.Contains(
            "takes 'pair' (Pair), which carries a cleanup obligation through field 'File' (Resource);",
            field.Message
        )

        let nested =
            single
                "type Work = func take(): i32; func Drop(take w: Work): i32 { return 0; } func Run(take job: must_drop func take(): i32): i32 { return Drop([take job] || job()); }"

        Assert.Contains("through callable 'job' (must_drop func take(): i32)", nested.Message)

        let bare =
            single
                "@must_drop struct Bare { Value: i32; } func Open(take b: Bare): i32 { return match b { Bare { Value: value } => value, }; } func Run(take job: must_drop func take(): i32): i32 { return job(); } func Start(take b: Bare): i32 { return Run([take b] || Open(take b)); }"

        Assert.Equal(
            "closure environment takes 'b' (Bare), which has no canonical cleanup, so no callable type can hold it",
            bare.Message
        )

        Assert.Equal<string list>(
            [ "help: consume 'b' before creating the closure, or pass it to the closure as an argument" ],
            bare.Notes
        )

    // CALLABLE-ENV-DROP-001 (CE8, early review s1 F2 / s2 F6): SEM418's related note points at
    // the source that declares the expected type: a `let` annotation, the callee's parameter for
    // an argument, and the struct field for a field initializer. An alias or a type parameter
    // gives no separate origin (type identities are structural); an imported callee none.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``SEM418 relates the annotation, parameter or field that declares the expected type``() =
        let prefix =
            "module Main; @must_drop struct Resource { Marker: i32; @cleanup func Close(take self) { return; } } func Release(take r: Resource): i32 { let marker = r.Marker; r.Close(); return marker; } "

        let relatedText (body: string) =
            let source = prefix + body + " export func Main(): i32 { return 42; }"

            match Helpers.bind source with
            | Error diagnostics ->
                let problem =
                    Assert.Single(diagnostics |> List.filter (fun diagnostic -> diagnostic.Id = "SEM418"))

                let related = Assert.Single(problem.Related)
                Assert.Equal("the expected type is declared here", related.Label)
                source.Substring(related.Span.Start, related.Span.Length)
            | Ok _ -> failwithf "expected SEM418 for %s" body

        Assert.Equal(
            "scoped func take(): i32",
            relatedText
                "func Run(take r: Resource): i32 { let w: scoped func take(): i32 = [take r] || Release(take r); return 0; }"
        )

        Assert.Equal(
            "take w: scoped func take(): i32",
            relatedText
                "func Drop(take w: scoped func take(): i32): i32 { return 0; } func Run(take r: Resource): i32 { return Drop([take r] || Release(take r)); }"
        )

        Assert.Equal(
            "Second: scoped func take(): i32;",
            relatedText
                "struct Holder { First: i32; Second: scoped func take(): i32; } func Run(take r: Resource): i32 { let h = Holder { First: 1, Second: [take r] || Release(take r) }; return h.First; }"
        )

    // CALLABLE-ENV-DROP-001 (CE9, CE8): SEM419 on a repeatable callable type, and the
    // permission note on a coercion that would narrow a `must_drop` value.
    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``must_drop texts name the repeatable kind and the narrowing coercion``() =
        for spelling in [ "must_drop func(): i32"; "must_drop func change(): i32" ] do
            match Helpers.bind $"module Main; type F = {spelling}; export func Main(): i32 {{ return 42; }}" with
            | Error diagnostics ->
                let problem = Assert.Single(diagnostics)
                Assert.Equal("SEM419", problem.Id)

                Assert.Equal(
                    "must_drop applies only to a `func take` callable type: a repeatable callable cannot take ownership of its environment",
                    problem.Message
                )
            | Ok _ -> failwithf "%s was admitted" spelling

        let narrowing =
            "module Main; type Work = func take(): i32; func Plain(take w: Work): i32 { return w(); } func Run(take job: must_drop func take(): i32): i32 { use held = take job; return Plain(take held); } export func Main(): i32 { return Run(|| 42); }"

        match Helpers.bind narrowing with
        | Error diagnostics ->
            let problem = Assert.Single(diagnostics)
            Assert.Equal("SEM019", problem.Id)

            Assert.Equal<string list>(
                [ "a must_drop callable may carry cleanup obligations; 'func take(): i32' admits only obligation-free environments" ],
                problem.Notes
            )
        | Ok _ -> failwith "a must_drop value narrowed to an unmarked callable type"

        // B8: diagnostics print the permission in its canonical place, after the scope.
        let printed =
            "module Main; type T = scoped must_drop noalloc no_panic no_trap func take(): i32; func Run(): i32 { use x: T = 42; return 0; } export func Main(): i32 { return 42; }"

        match Helpers.bind printed with
        | Error diagnostics ->
            Assert.Contains(
                diagnostics,
                fun diagnostic ->
                    diagnostic.Id = "SEM022"
                    && diagnostic.Message.Contains "'scoped must_drop func take(): i32 [noalloc nopanic notrap]'"
            )
        | Ok _ -> failwith "a scalar initialized a must_drop callable binding"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``one-shot callable cannot publish a borrowed environment result``() =
        let source =
            "module Main; type Work = func take(): View[i32] [relation result = .SharedFrom(self)]; export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM311")
        | Ok _ -> failwith "one-shot callable published a result borrowed from its destroyed environment"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``repeatable callable can publish a borrowed environment result during invocation``() =
        let source =
            "module Main; type Work = func(): Span[i32] [relation result = .SharedFrom(self)]; func Use(work: Work): usize { let value = work(); return value.Count(); } export func Main(): i32 { var values = [42]; let span = values.AsSpan(); let count = Use(|| span); if count == 1 { return 42; } return 0; }"

        match Helpers.bind source with
        | Error diagnostics -> failwithf "repeatable callable environment relation was rejected: %A" diagnostics
        | Ok _ -> source |> Helpers.codegenReadySource |> ignore

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("func Value(): i32 { return 42; } func Escape(): scoped func(): i32 { return Value; }")>]
    [<InlineData("struct Holder { Callback: scoped func(): i32; }")>]
    [<InlineData("type Work = scoped func(): i32; func Value(): i32 { return 42; } func Forward[T](take value: T): T { return value; } func Escape(): Work { return Forward[Work](Value); }")>]
    [<InlineData("type Work = scoped func(): i32; struct Holder[T] { Callback: T; } func Hold(callback: Work): Holder[Work] { return Holder[Work] { Callback: callback }; }")>]
    [<InlineData("type Work = scoped func(): i32; func Value(): i32 { return 42; } struct Carrier { Tag: i32; func Forward[T](self, take value: T): T { return value; } } func Escape(): Work { let carrier = Carrier { Tag: 0 }; return carrier.Forward[Work](Value); }")>]
    member _.``scoped callables cannot enter escaping positions``(declaration: string) =
        let source = $"module Main; {declaration} export func Main(): i32 {{ return 42; }}"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "scoped callable escaped its lexical boundary"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic interface application cannot return a scoped callable``() =
        let source =
            "module Main; type Work = scoped func(): i32; func Value(): i32 { return 42; } interface Carrier { func Forward[T](self, take value: T): T; } func Use[C](carrier: C): i32 requires C: Carrier { let work: Work = C.Forward[Work](carrier, Value); return work(); } export func Main(): i32 { return 42; }"

        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM299")
        | Ok _ -> failwith "generic interface application returned a scoped callable"

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``opaque interface return keeps one static implementer through native execution``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { Value: i32; func Read(self): i32 { return self.Value; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``opaque return survives cleanup return spill natively``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { Value: i32; func Read(self): i32 { return self.Value; } } conform File to Reader; @must_drop struct Guard { Value: i32; @cleanup func Close(take self) { return; } } func Open(): opaque Reader { use guard = Guard { Value: 1 }; return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``scoped erased interface dispatch is allocation free and native``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { Value: i32; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func ReadDynamic(reader: erased Reader): i32 { return reader.Read(); } func Through[T](ignored: T): i32 { let file = File { Value: 42 }; return ReadDynamic(file); } export func Main(): i32 { return Through[i32](0); }"

        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("call i32 %", (artifact.LlvmText.Value |> Helpers.get))

    [<Fact; Trait("Category", "HIR")>]
    member _.``erased dispatch metadata and pack origin are authenticated``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { Value: i32; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } struct A[T] { Value: T; } struct B[U] { Value: U; } conform File to Reader; func ReadDynamic(reader: erased Reader): i32 { return reader.Read(); } func Identity[T](value: T): T requires T: Copy { return value; } func Other[U](value: U): U requires U: Copy { return value; } export func Main(): i32 { let unused = A[i32] { Value: 0 }; let file = File { Value: 42 }; return ReadDynamic(file); }"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let rec hirPack (value: HirExpression) =
            match value.Kind with
            | HirErasedPack _ -> Some value
            | HirPass(_, _, _, _, nested) -> hirPack nested
            | HirCall(_, _, _, arguments) -> arguments |> List.tryPick hirPack
            | _ -> None

        let main =
            program.Bodies
            |> List.find (fun body -> body.FunctionId = program.MainFunctionId.Value)

        let pack =
            main.Statements
            |> List.pick (function
                | HirReturn(_, value, _) -> hirPack value
                | _ -> None)

        let forgedOrigin =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements = HirExpressionStatement(pack, pack.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(Error "HIR052 invalid erased interface pack origin", Hir.verify builtins forgedOrigin)

        Assert.Equal(
            Error "HIR052 invalid erased interface metadata",
            Hir.verify builtins { program with ErasedInterfaces = [] }
        )

        let erased = program.ErasedInterfaces |> List.exactlyOne

        let forgedHiddenConformance =
            { program with
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            TargetTypeId = erased.TypeId }) }

        Assert.Equal(
            Error "HIR052 hidden type in interface or conformance metadata",
            Hir.verify builtins forgedHiddenConformance
        )

        let forgedAssociatedIdentity =
            { program with
                Interfaces =
                    program.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            AssociatedTypes = (erased.TypeId, None) :: interface'.AssociatedTypes })
                Conformances =
                    program.Conformances
                    |> List.map (fun conformance ->
                        { conformance with
                            AssociatedTypes = builtins.I32 :: conformance.AssociatedTypes }) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedAssociatedIdentity)

        let forgedGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.map (fun template ->
                        { template with
                            Parameters =
                                template.Parameters
                                |> List.map (fun parameter ->
                                    { parameter with
                                        TypeId = erased.TypeId }) }) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedGenericIdentity)

        let firstGeneric = program.FunctionTemplates.Head.Parameters.Head.TypeId

        let forgedUnrelatedGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 1 then
                            { template with
                                Parameters =
                                    template.Parameters
                                    |> List.map (fun parameter -> { parameter with TypeId = firstGeneric }) }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedUnrelatedGenericIdentity)

        let firstTypeGeneric = program.TypeTemplates.Head.Parameters.Head.TypeId

        let forgedUnrelatedTypeGenericIdentity =
            { program with
                TypeTemplates =
                    program.TypeTemplates
                    |> List.mapi (fun index template ->
                        if index = 1 then
                            { template with
                                Parameters =
                                    [ { TypeId = firstTypeGeneric
                                        Kind = ConcreteTypeKind } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedUnrelatedTypeGenericIdentity)

        let forgedFunctionTypeGenericIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 0 then
                            { template with
                                Parameters =
                                    [ { TypeId = firstTypeGeneric
                                        Kind = ConcreteTypeKind } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR011 duplicate type identity", Hir.verify builtins forgedFunctionTypeGenericIdentity)

        let firstTypeApplication =
            program.TypeApplications
            |> List.find (fun application -> application.TemplateTypeId = program.TypeTemplates.Head.Definition.TypeId)

        let forgedFunctionOwnerIdentity =
            { program with
                FunctionTemplates =
                    program.FunctionTemplates
                    |> List.mapi (fun index template ->
                        if index = 0 then
                            { template with
                                Body =
                                    { template.Body with
                                        OwnerTypeId = Some firstTypeApplication.TypeId }
                                Parameters =
                                    [ { TypeId = firstTypeGeneric
                                        Kind = ConcreteTypeKind } ] }
                        else
                            template) }

        Assert.Equal(Error "HIR007 invalid body", Hir.verify builtins forgedFunctionOwnerIdentity)

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.Equal(
            Error "MIR060 invalid erased interface metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked (fun body -> { body with ErasedInterfaces = [] }) generic
        )

        Assert.Equal(
            Error "MIR060 hidden type in interface or conformance metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Conformances =
                            body.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    TargetTypeId = erased.TypeId }) })
                generic
        )

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Interfaces =
                            body.Interfaces
                            |> List.map (fun interface' ->
                                { interface' with
                                    AssociatedTypes = (erased.TypeId, None) :: interface'.AssociatedTypes })
                        Conformances =
                            body.Conformances
                            |> List.map (fun conformance ->
                                { conformance with
                                    AssociatedTypes = builtins.I32 :: conformance.AssociatedTypes }) })
                generic
        with
        | Error problem -> Assert.Equal("MIR030 invalid generic application metadata", problem)
        | Ok _ -> failwith "forged function owner reached MIR"

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 0 then
                                    { template with
                                        Function =
                                            { template.Function with
                                                OwnerTypeId = Some firstTypeApplication.TypeId }
                                        Parameters =
                                            [ { TypeId = firstTypeGeneric
                                                Kind = ConcreteTypeKind } ] }
                                else
                                    template) })
                generic
        with
        | Error problem -> Assert.Equal("MIR025 invalid parameters", problem)
        | Ok _ -> failwith "forged function owner reached MIR"

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        TypeTemplates =
                            body.TypeTemplates
                            |> List.mapi (fun index template ->
                                if index = 1 then
                                    { template with
                                        Parameters =
                                            [ { TypeId = firstTypeGeneric
                                                Kind = ConcreteTypeKind } ] }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 0 then
                                    { template with
                                        Parameters =
                                            [ { TypeId = firstTypeGeneric
                                                Kind = ConcreteTypeKind } ] }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.mapi (fun index template ->
                                if index = 1 then
                                    { template with
                                        Parameters =
                                            template.Parameters
                                            |> List.map (fun parameter -> { parameter with TypeId = firstGeneric }) }
                                else
                                    template) })
                generic
        )

        Assert.Equal(
            Error "MIR030 invalid generic application metadata",
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        FunctionTemplates =
                            body.FunctionTemplates
                            |> List.map (fun template ->
                                { template with
                                    Parameters =
                                        template.Parameters
                                        |> List.map (fun parameter ->
                                            { parameter with
                                                TypeId = erased.TypeId }) }) })
                generic
        )

        let forgeMirOrigin (body: UncheckedMir) =
            let rec mirPack (value: MirValue) =
                match value.Kind with
                | MirErasedPack _ -> Some value
                | MirPass(_, _, _, _, nested) -> mirPack nested
                | MirCall(_, arguments) -> arguments |> List.tryPick mirPack
                | _ -> None

            let main =
                body.Functions
                |> List.find (fun function' -> function'.FunctionId = body.MainFunctionId.Value)

            let pack =
                main.Blocks
                |> List.collect (fun block ->
                    (block.Instructions
                     |> List.choose (function
                         | (MirInitializeLocal(_, value) | MirStoreLocal(_, value))
                         | MirEvaluate value -> Some value
                         | _ -> None))
                    @ (block.Terminator
                       |> Option.bind (function
                           | MirReturn value -> Some value
                           | _ -> None)
                       |> Option.toList))
                |> List.pick mirPack

            { body with
                Functions =
                    body.Functions
                    |> List.map (fun function' ->
                        if function'.FunctionId = main.FunctionId then
                            { function' with
                                Blocks =
                                    function'.Blocks
                                    |> List.mapi (fun index block ->
                                        if index = 0 then
                                            { block with
                                                Instructions = block.Instructions @ [ MirEvaluate pack ] }
                                        else
                                            block) }
                        else
                            function') }

        Assert.Equal(
            Error "MIR060 invalid erased interface pack origin",
            Pipeline.tryAdmitSemanticGenericUnchecked forgeMirOrigin generic
        )

    [<Fact; Trait("Category", "HIR")>]
    member _.``erased borrows preserve source authority through HIR and MIR``() =
        let source =
            "module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { Value: i32; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func Pair(reader: erased Reader, change other: File): i32 { return reader.Read(); } export func Main(): i32 { var first = File { Value: 42 }; var second = File { Value: 0 }; return Pair(first, change second); }"

        // MIR's argument rule reports the conflict (SEM125); the binder no longer does.
        let conflicting =
            Helpers.tempSourcePackage (source.Replace("change second", "change first"))

        match Service.build (Path.Combine(conflicting, "buk.toml")) (Path.Combine(conflicting, "out")) with
        | Error(Helpers.Diagnosed diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM125")
        | result -> failwithf "conflicting erased borrow reached accepted semantics: %A" result

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        program |> Hir.verify builtins |> Helpers.get |> ignore

        let rec hirErasedRoot (value: HirExpression) =
            match value.Kind with
            | HirLocal root -> Some root
            | HirErasedPack(_, _, nested)
            | HirPass(_, _, _, _, nested) -> hirErasedRoot nested
            | _ -> None

        let forgeHirArguments (arguments: HirExpression list) =
            match arguments with
            | [ first; ({ Kind = HirPass(index, mode, retires, cleanup, nested) } as second) ] ->
                match hirErasedRoot first with
                | Some root ->
                    [ first
                      { second with
                          Kind = HirPass(index, mode, retires, cleanup, { nested with Kind = HirLocal root }) } ]
                | None -> arguments
            | values -> values

        let forgedHir =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements =
                                body.Statements
                                |> List.map (function
                                    | HirReturn(local,
                                                ({ Kind = HirCall(target, owner, failure, arguments) } as value),
                                                origin) ->
                                        HirReturn(
                                            local,
                                            { value with
                                                Kind = HirCall(target, owner, failure, forgeHirArguments arguments) },
                                            origin
                                        )
                                    | statement -> statement) }) }

        // HIR027's argument rule checks imported capsule bodies only (a partial firewall);
        // source HIR is left to MIR, which reports it as SEM125 or, forged, as MIR066.
        Assert.True(Result.isOk (Hir.verify builtins forgedHir))

        let forgedCapsule =
            { forgedHir with
                ImportedFunctionTemplateBodyIds = forgedHir.Bodies |> List.map _.FunctionId |> Set.ofList }

        match Hir.verify builtins forgedCapsule with
        | Error problem -> Assert.Equal("HIR027 conflicting call authority", problem)
        | Ok verified -> failwith (Hir.dump verified)

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        let rec mirErasedRoot (value: MirValue) =
            match value.Kind with
            | MirLoadLocal root -> Some root
            | MirErasedPack(_, _, nested)
            | MirPass(_, _, _, _, nested) -> mirErasedRoot nested
            | _ -> None

        let forgeMirArguments (arguments: MirValue list) =
            match arguments with
            | [ first; ({ Kind = MirPass(index, mode, retires, cleanup, nested) } as second) ] ->
                match mirErasedRoot first with
                | Some root ->
                    [ first
                      { second with
                          Kind = MirPass(index, mode, retires, cleanup, { nested with Kind = MirLoadLocal root }) } ]
                | None -> arguments
            | values -> values

        let forgeMirValue (value: MirValue) =
            match value.Kind with
            | MirCall(target, arguments) ->
                { value with
                    Kind = MirCall(target, forgeMirArguments arguments) }
            | _ -> value

        let forgeTerminator =
            function
            | Some(MirReturn value) -> Some(MirReturn(forgeMirValue value))
            | Some(MirInvoke(target, arguments, success, failure)) ->
                Some(MirInvoke(target, forgeMirArguments arguments, success, failure))
            | Some(MirInvokePanic(target, arguments, success, panic)) ->
                Some(MirInvokePanic(target, forgeMirArguments arguments, success, panic))
            | terminator -> terminator

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Functions =
                            body.Functions
                            |> List.map (fun function' ->
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Instructions =
                                                    block.Instructions
                                                    |> List.map (function
                                                        | (MirInitializeLocal(local, value) | MirStoreLocal(local,
                                                                                                            value)) ->
                                                            MirStoreLocal(local, forgeMirValue value)
                                                        | instruction -> instruction)
                                                Terminator = forgeTerminator block.Terminator }) }) })
                generic
        with
        | Error problem -> Assert.Equal("MIR066 conflicting call authority", problem)
        | Ok() -> failwith "forged MIR erased borrow reached accepted semantics"

    [<Fact; Trait("Category", "HIR"); Trait("Category", "MIR"); Trait("Category", "Architecture")>]
    member _.``hidden interface Self rejects through aggregate fields``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let program =
            "module Main; struct Inner { Value: i32; } struct Outer { Value: Inner; } interface Reader { func Read(self): Outer [pure, noalloc, no_panic, no_trap]; } struct File { func Read(self): Outer [pure, noalloc, no_panic, no_trap] { return Outer { Value: Inner { Value: 1 } }; } } conform File to Reader; func Use(reader: erased Reader): Outer { return reader.Read(); } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let selfType = program.Interfaces |> List.exactlyOne |> _.SelfTypeId

        let forgeHir (program: HirProgram) =
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        if definition.Name = "Inner" then
                            { definition with
                                Fields = definition.Fields |> List.map (fun field -> { field with Type = selfType }) }
                        else
                            definition) }

        match Hir.verify builtins (forgeHir program) with
        | Error problem -> Assert.StartsWith("HIR052", problem)
        | Ok _ -> failwith "aggregate-hidden interface Self reached verified HIR"

        let generic =
            program |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        match
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun body ->
                    { body with
                        Types =
                            body.Types
                            |> List.map (fun definition ->
                                if definition.Name = "Inner" then
                                    { definition with
                                        Fields =
                                            definition.Fields
                                            |> List.map (fun field -> { field with Type = selfType }) }
                                else
                                    definition) })
                generic
        with
        | Error problem -> Assert.StartsWith("MIR060", problem)
        | Ok _ -> failwith "aggregate-hidden interface Self reached verified MIR"

    [<Fact; Trait("Category", "Architecture")>]
    member _.``semantic type containment follows cycle exits``() =
        let children =
            function
            | "A" -> [ "B" ]
            | "B" -> [ "A"; "Self" ]
            | _ -> []

        let contains =
            SemanticTypeGraph.containment (set [ "A"; "B"; "Self" ]) children
            |> SemanticTypeGraph.contains

        Assert.True(contains "Self" "A")

    [<Fact; Trait("Category", "HIR")>]
    member _.``HIR rejects forged opaque constructors and hidden storage``() =
        let source =
            "module Main; interface Reader { func Read(self): i32; } struct File { Value: i32; func Read(self): i32 { return self.Value; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { let reader = Open(); return reader.Read(); }"

        let context = Helpers.semanticContext ()

        let program =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower

        let opaque = program.OpaqueInterfaces |> List.exactlyOne

        let owner =
            program.Bodies |> List.find (fun body -> body.FunctionId = opaque.FunctionId)

        let pack =
            owner.Statements
            |> List.pick (function
                | HirReturn(_, ({ Kind = HirOpaquePack _ } as value), _) -> Some value
                | _ -> None)

        let main =
            program.Bodies
            |> List.find (fun body -> body.FunctionId = program.MainFunctionId.Value)

        let forgedConstructor =
            { program with
                Bodies =
                    program.Bodies
                    |> List.map (fun body ->
                        if body.FunctionId = main.FunctionId then
                            { body with
                                Statements = HirExpressionStatement(pack, pack.Origin) :: body.Statements }
                        else
                            body) }

        Assert.Equal(
            Error "HIR050 invalid opaque static pack origin",
            Hir.verify (Helpers.builtins context) forgedConstructor
        )

        let forgedStorage =
            { program with
                Types =
                    program.Types
                    |> List.map (fun definition ->
                        if definition.TypeId = opaque.ImplementerTypeId then
                            { definition with
                                Fields =
                                    definition.Fields |> List.map (fun field -> { field with Type = opaque.TypeId }) }
                        else
                            definition) }

        Assert.Equal(
            Error "HIR050 invalid opaque static type position",
            Hir.verify (Helpers.builtins context) forgedStorage
        )

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("module Main; export opaque Token; export func Main(): i32 { return 42; }", "SEM177")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } func Open(): opaque Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM186")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } func Use(reader: erased Reader): i32 { return 0; } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { Value: i32; } func Use(reader: erased Reader): i32 { return reader.Read(); } export func Main(): i32 { let file = File { Value: 42 }; return Use(file); }",
                 "SEM195")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } struct File { Value: i32; func Read(self): i32 [pure, noalloc, no_panic, no_trap] { return self.Value; } } conform File to Reader; func Use(reader: erased Reader): i32 { return reader.Read(); } export func Main(): i32 { return Use(File { Value: 42 }); }",
                 "SEM194")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; } func Open(): erased Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM180")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32 [pure, noalloc, no_panic, no_trap]; func Peek(self): i32 [pure, noalloc, no_panic, no_trap]; } func Use(reader: erased Reader): i32 { return reader.Read(); } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; interface Clone { func Clone(self): Self [pure, noalloc, no_panic, no_trap]; } func Use(value: erased Clone): i32 { return 0; } export func Main(): i32 { return 42; }",
                 "SEM193")>]
    [<InlineData("module Main; func OnlyPure(): i32 [pure] { return 1; } export func Main(): i32 { return 42; }",
                 "SEM196")>]
    [<InlineData("module Main; interface Reader { type Item; func Read(self): Self.Item; } func Open(): opaque Reader { panic; } export func Main(): i32 { return 42; }",
                 "SEM188")>]
    [<InlineData("module Main; interface Reader { func Read(self): i32; } @must_drop struct File { Value: i32; func Read(self): i32 { return self.Value; } @cleanup func Close(take self) { return; } } conform File to Reader; func Open(): opaque Reader { return File { Value: 42 }; } export func Main(): i32 { return 42; }",
                 "SEM189")>]
    member _.``unproved opaque and erased shapes fail closed``(source: string, id: string) =
        match Helpers.bind source with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = id)
        | Ok _ -> failwith "unsupported boundary reached accepted semantics"
