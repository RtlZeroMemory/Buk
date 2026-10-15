namespace Buk.Tests

open Buk.Codegen

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

[<Trait("Slice", "semantics")>]
type HktTests() =
    [<Fact; Trait("Category", "HKT")>]
    member _.``semantic catalog preserves nominal duplicates and represented array selection``() =
        let context = Helpers.semanticContext ()

        let module' =
            "module Hkt; struct Cell { Value: i32; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let cell = module'.Types |> List.find (fun definition -> definition.Name = "Cell")
        let catalog = SemanticTypeCatalog.create [ cell; cell ] [] []
        let first, context = SemanticContext.addType module'.Context
        let last, context = SemanticContext.addType context
        let element = (SemanticContext.builtins context).I32

        for typeId in [ first; last ] do
            SemanticTypeCatalog.registerFixedArray
                catalog
                { TypeId = typeId
                  ElementTypeId = element
                  Length = KnownExtent 3UL }

        let selected, next =
            SemanticTypeCatalog.requestFixedArray catalog context element (KnownExtent 3UL)

        Assert.Equal(last, selected)
        Assert.Equal(context, next)
        Assert.Equal(Some first, SemanticTypeCatalog.tryFixedArray catalog first |> Option.map _.TypeId)
        let firstAlias, context = SemanticContext.addType next
        let lastAlias, _ = SemanticContext.addType context
        let builtins = SemanticContext.builtins context

        for typeId in [ firstAlias; lastAlias ] do
            SemanticTypeCatalog.registerApplicationAlias
                catalog
                { TypeId = typeId
                  TemplateTypeId = builtins.Span
                  Arguments = [ builtins.U8 ] }

        Assert.Equal(Some firstAlias, SemanticTypeCatalog.tryApplication catalog builtins.Span [ builtins.U8 ])
        let maps = SemanticTypeCatalog.completeIdentities catalog builtins ignore
        Assert.Empty maps.Types
        Assert.Equal(Some firstAlias, SemanticTypeCatalog.tryApplication catalog builtins.Span [ builtins.U8 ])
        Assert.True(SemanticTypeCatalog.tryApplicationById catalog lastAlias |> Option.isSome)
        Assert.Equal(Some last, SemanticTypeCatalog.tryFixedArrayByShape catalog element (KnownExtent 3UL))

    [<Fact; Trait("Category", "HKT")>]
    member _.``constructor parameters bind applications without runtime representation``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; union Option[T] { None, Some(T) } func Inspect[F[_], A](value: F[A]): i32 { return 0; }"

        let module' = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let parameter = module'.FunctionTemplates.Head.Parameters.Head
        Assert.Equal(ConstructorKind 1, parameter.Kind)
        Assert.Empty module'.TypeConstructors

    [<Fact; Trait("Category", "HKT")>]
    member _.``partial constructors have stable compile-time identity``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; union Result[T,E] { Ok(T), Err(E) } func Inspect[F[_],A](value: F[A]): i32 { return 0; } func Test(value: Result[i32,i32]): i32 { return Inspect[Result[_,i32],i32](value); }"

        let module' = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let constructor = Assert.Single module'.TypeConstructors
        Assert.Equal(1, constructor.HoleCount)
        Assert.Equal(2, constructor.Arguments.Length)

    [<Fact; Trait("Category", "HKT")>]
    member _.``builtin partial constructors use the same constructor model``() =
        let context = Helpers.semanticContext ()

        let module' =
            "module Hkt; func Pick[F[_]](): i32 { return 0; } func Test(): i32 { return Pick[List[_]](); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let constructor = Assert.Single module'.TypeConstructors
        Assert.Equal((SemanticContext.builtins context).List, constructor.TemplateTypeId)
        Assert.Equal<TypeId option list>([ None ], constructor.Arguments)

    [<Fact; Trait("Category", "HKT")>]
    member _.``transparent aliases normalize concrete and partial applications``() =
        let context = Helpers.semanticContext ()

        let module' =
            "module Hkt; union Option[T] { None, Some(T) } type Optional[T] = Option[T]; func Pick[F[_]](): i32 { return 0; } func Use(value: Optional[i32]): i32 { return Pick[Optional[_]](); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let alias = Assert.Single module'.TypeAliases
        let constructor = Assert.Single module'.TypeConstructors
        Assert.Equal("Optional", alias.Name)
        Assert.Equal(module'.TypeTemplates.Head.Definition.TypeId, constructor.TemplateTypeId)

        Assert.Contains(
            module'.TypeApplications,
            fun application -> application.TemplateTypeId = constructor.TemplateTypeId
        )

    [<Fact; Trait("Category", "HKT")>]
    member _.``recursive aliases diagnose with the complete chain``() =
        let context = Helpers.semanticContext ()

        match
            "module Hkt; type A[T] = B[T]; type B[T] = A[T]; func Test(): i32 { return 0; }"
            |> Helpers.parse
            |> Binding.bindModule context
        with
        | Error diagnostics ->
            let problem = diagnostics |> List.find (_.Id >> (=) "SEM292")
            Assert.Contains("A -> B -> A", problem.Message)
        | Ok _ -> failwith "recursive aliases were accepted"

    [<Fact; Trait("Category", "HKT")>]
    member _.``constructor kind mismatches diagnose``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; func Use[F[_]](): i32 { return 0; } func Test(): i32 { return Use[i32](); }"

        match source |> Helpers.parse |> Binding.bindModule context with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM282")
        | Ok _ -> failwith "concrete type satisfied a constructor parameter"

    [<Fact; Trait("Category", "HKT")>]
    member _.``generic constructor conformances obey nominal coherence``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; union Result[T,E] { Ok(T), Err(E) } interface Marker { func Keep[A](take value: Self[A]): Self[A]; }"

        let conformance parameter =
            $" conform[{parameter}] Result[_,{parameter}] to Marker {{ func Keep[A](take value: Result[A,{parameter}]): Result[A,{parameter}] {{ return take value; }} }}"

        source + conformance "E"
        |> Helpers.parse
        |> Binding.bindModule context
        |> Helpers.get
        |> ignore

        match
            source + conformance "E" + conformance "X"
            |> Helpers.parse
            |> Binding.bindModule context
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM293")
        | Ok _ -> failwith "overlapping generic constructor conformances were accepted"

    [<Fact; Trait("Category", "HKT")>]
    member _.``constructor interfaces apply Self without witness values``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; union Result[T,E] { Ok(T), Err(E) } interface Preserve { func Keep[A](take value: Self[A]): Self[A]; } conform[E] Result[_,E] to Preserve { func Keep[A](take value: Result[A,E]): Result[A,E] { return take value; } } func Inspect[F[_],A](value: F[A]): i32 requires F: Preserve { return 0; } func Test(value: Result[i32,bool]): i32 { return Inspect[Result[_,bool],i32](value); }"

        let module' = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let interface' = Assert.Single module'.Interfaces
        Assert.Equal(ConstructorKind 1, interface'.SelfKind)
        let conformance = Assert.Single module'.Conformances
        Assert.Equal("E", (Assert.Single conformance.Parameters).Name)
        Assert.Equal(module'.TypeConstructors.Head.TypeId, conformance.TargetTypeId)
        let constraint' = module'.FunctionTemplates.Head.Constraints |> Assert.Single
        Assert.Equal(module'.FunctionTemplates.Head.Parameters.Head.TypeId, constraint'.Subject)

    [<Fact; Trait("Category", "HKT")>]
    member _.``associated constructors normalize through conformances``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; union Option[T] { None, Some(T) } interface Mapper { type Family[_]; func Map[A](take value: Self.Family[A]): Self.Family[A]; } conform i32 to Mapper { type Family[_] = Option[_]; func Map[A](take value: Option[A]): Option[A] { return take value; } }"

        let module' = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let interface' = Assert.Single module'.Interfaces
        let _, family, defaultValue = Assert.Single interface'.AssociatedConstructors
        Assert.Equal(ConstructorKind 1, family.Kind)
        Assert.True(defaultValue.IsNone)

        let conformance = Assert.Single module'.Conformances
        let _, constructorId = Assert.Single conformance.AssociatedConstructors
        Assert.Contains(module'.TypeConstructors, fun constructor -> constructor.TypeId = constructorId)

    [<Fact; Trait("Category", "HKT")>]
    member _.``associated constructor arity mismatches diagnose``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; union Result[T,E] { Ok(T), Err(E) } interface Mapper { type Family[_]; } conform i32 to Mapper { type Family[_,_] = Result[_,_]; }"

        match source |> Helpers.parse |> Binding.bindModule context with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM286")
        | Ok _ -> failwith "mismatched associated constructor arity was accepted"

    [<Fact; Trait("Category", "HKT")>]
    member _.``type arguments support positional then reordered labels``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; struct Pair[A,B] { first: A; second: B; } func Read(value: Pair[i32,B:bool]): i32 { return 0; }"

        source |> Helpers.parse |> Binding.bindModule context |> Helpers.get |> ignore

    [<Fact; Trait("Category", "HKT")>]
    member _.``nested partial constructors retain only their open slots``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; struct Triple[A,B,C] { first: A; second: B; third: C; } func Use[F[_]](): i32 { return 0; } func Test(): i32 { return Use[Triple[i32,_,bool]](); }"

        let module' = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let constructor = Assert.Single module'.TypeConstructors
        Assert.Equal(1, constructor.HoleCount)
        Assert.Equal(3, constructor.Arguments.Length)

    [<Fact; Trait("Category", "HKT")>]
    member _.``constructor identity is inferred from one local type equation``() =
        let context = Helpers.semanticContext ()

        let source =
            "module Hkt; union Option[T] { None, Some(T) } func Inspect[F[_],A](value: F[A]): i32 { return 0; } func Test(value: Option[i32]): i32 { return Inspect(value); }"

        let module' = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let application = Assert.Single module'.FunctionApplications
        Assert.Equal(2, application.Arguments.Length)
        Assert.Contains(module'.TypeConstructors, fun constructor -> constructor.TypeId = application.Arguments.Head)

    [<Fact; Trait("Category", "HKT")>]
    member _.``constructor metadata projects and malformed holes fail closed``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let source =
            "module Hkt; export union Option[T] { None, Some(T) } export type Optional[T] = Option[T]; export interface Factory { type Family[_] = Option[_]; } export func Inspect[F[_],A](value: F[A]): i32 { return 0; } export func Test(): i32 { return 0; }"

        let bound = source |> Helpers.parse |> Binding.bindModule context |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "hkt_projection" |> Helpers.get

        let projection =
            Projection.projectModule package "test" builtins bound hir (Helpers.contracts builtins hir) [] None None
            |> Helpers.get

        Assert.Contains(
            projection.Declarations,
            fun declaration -> declaration.ConstructorParameters |> List.exists (snd >> (=) 1)
        )

        let constructor =
            projection.TypeApplications
            @ (projection.Generics |> List.collect _.PrivateTypeApplications)
            |> List.find (fun application -> not application.HoleIndexes.IsEmpty)

        Assert.Equal<int list>([ 0 ], constructor.HoleIndexes)

        let malformed =
            { projection with
                TypeApplications =
                    projection.TypeApplications
                    |> List.map (fun application ->
                        if application.TypeKey = constructor.TypeKey then
                            { application with HoleIndexes = [ 1 ] }
                        else
                            application)
                Generics =
                    projection.Generics
                    |> List.map (fun capsule ->
                        { capsule with
                            PrivateTypeApplications =
                                capsule.PrivateTypeApplications
                                |> List.map (fun application ->
                                    if application.TypeKey = constructor.TypeKey then
                                        { application with HoleIndexes = [ 1 ] }
                                    else
                                        application) }) }

        let signer, _ = ProjectionAuthority.createEphemeral ()

        let path =
            Path.Combine(Path.GetTempPath(), "buk-hkt-" + Guid.NewGuid().ToString("N") + ".bki")

        match Projection.emit signer path malformed with
        | Error(VerificationFailed _) -> ()
        | result -> failwithf "expected malformed constructor rejection, got %A" result

        let forgedKey = StableKey.create "forged/type" |> Helpers.get

        let forgedAlias =
            { projection with
                Declarations =
                    projection.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | TypeAliasDeclaration alias ->
                            { declaration with
                                Shape = TypeAliasDeclaration { alias with TargetTypeKey = forgedKey } }
                        | _ -> declaration) }

        match Projection.emit signer (path + ".alias") forgedAlias with
        | Error(VerificationFailed _) -> ()
        | result -> failwithf "expected forged alias rejection, got %A" result

    [<Fact; Trait("Category", "HKT")>]
    member _.``source-free caller preserves constructor identity``() =
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context
        let package = StableKey.create "hkt_source_free" |> Helpers.get
        let signer, verifier = ProjectionAuthority.createEphemeral ()
        let target = Buk.Project.Target.admittedHost () |> Helpers.get

        let root =
            Path.Combine(Path.GetTempPath(), "buk-hkt-source-free-" + Guid.NewGuid().ToString("N"))

        let path = Path.Combine(root, "hkt.bki")
        Directory.CreateDirectory root |> ignore

        try
            let bound =
                "module Hkt; export union Outcome[T,E] { Success(T), Failure(E) } export type Fallible[T] = Outcome[T,bool]; export interface Preserve { func Keep[A](take value: Self[A]): Self[A]; } conform[E] Outcome[_,E] to Preserve { func Keep[A](take value: Outcome[A,E]): Outcome[A,E] { return take value; } } export func Pick[F[_]](take value: F[i32]): F[i32] requires F: Preserve { return F.Keep[i32](take value); }"
                |> Helpers.parse
                |> Binding.bindModule context
                |> Helpers.get

            let preliminary =
                Service.projectPackageInterface package "test" builtins bound [] None None
                |> Helpers.get

            let overlay =
                Projection.publicAbiTypeKeys
                    preliminary.Declarations
                    preliminary.TypeApplications
                    preliminary.FixedArrays
                |> Set.toList
                |> List.map (fun key -> key, { Size = 8; Alignment = 4 })
                |> Projection.targetOverlay target.Triple 64

            let projection =
                Service.projectPackageInterface package "test" builtins bound [ overlay ] None None
                |> Helpers.get

            Assert.NotEmpty projection.Conformances

            Projection.emit signer path projection |> Helpers.get |> ignore

            let dependency =
                Service.loadSourceFreeDependency verifier package "test" path |> Helpers.get

            let pick: DeclarationContract =
                projection.Declarations |> List.find (_.Name >> (=) "Pick")

            let outcome: DeclarationContract =
                projection.Declarations |> List.find (_.Name >> (=) "Outcome")

            let fallible: DeclarationContract =
                projection.Declarations |> List.find (_.Name >> (=) "Fallible")

            let preserve: DeclarationContract =
                projection.Declarations |> List.find (_.Name >> (=) "Preserve")

            Assert.Equal(preserve.DeclarationKey, projection.Conformances.Head.InterfaceKey)

            let prepared =
                Service.compileSourceFree
                    [ outcome.DeclarationKey
                      fallible.DeclarationKey
                      preserve.DeclarationKey
                      pick.DeclarationKey ]
                    dependency
                |> Helpers.get

            Assert.NotEmpty prepared.Conformances

            let compiled =
                Service.compileSourceFreeConsumer
                    target
                    (SourceFileId.create 91)
                    (Encoding.UTF8.GetBytes
                        "module Main; import Hkt.{Fallible, Outcome, Pick}; export func Main(): i32 { let value = Pick[Fallible[_]](Outcome[i32,bool].Success(42)); return match value { .Failure(_) => 0, .Success(result) => result, }; }")
                    dependency
                |> Helpers.get

            Assert.NotEmpty(NativeObjects.entries compiled.Artifact.Objects)
            let ready: UncheckedMir = Pipeline.value compiled.Mir
            Assert.Empty ready.Interfaces
            Assert.Empty ready.Conformances
            Assert.Empty ready.TypeConstructors

            Assert.False(
                ready.TypeApplications
                |> List.exists (fun application -> not application.Concrete)
            )
        finally
            Directory.Delete(root, true)
