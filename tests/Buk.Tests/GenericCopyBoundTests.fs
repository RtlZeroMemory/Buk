// What this file is:
// Native-domain tests for the structural Copy bound (`requires T: Copy`, decision GC4) across packages.
// What it does:
// Builds bounded library generics, runs consumers on the source path and the published source-free path,
// and forges bundles whose Copy rows, conformances or capsule applications break the bound.
// Why and how:
// The bound is checked from the signature, so a consumer's diagnostic must be the same located one on both
// paths; a bundle that forges or drops a Copy row must be refused on load, never instantiated.
namespace Buk.Tests

open System
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Project
open Buk.Semantics
open Xunit

[<Trait("Slice", "native")>]
type GenericCopyBoundTests() =

    // A bounded library: a Copy-bound function, a reader of a Look field under the bound,
    // a Copy-bound generic struct whose member relies on the type's bound, and a
    // Copy-bound conformance of a generic type.
    static let boundedLibrary =
        CapsuleChains.library
            "gcb-lib"
            []
            "module Bound; export interface Getter { type Item; func Get(self): Self.Item; } export func Larger[T](left: T, right: T): T requires T: Copy { return right; } export struct Pair[T] { A: T; } export func Peek[T](value: Pair[T]): T requires T: Copy { return value.A; } export struct Cell[T] requires T: Copy { Value: T; export func Read(self): T { return self.Value; } } export struct Holder[T] { Value: T; } conform[T] Holder[T] to Getter requires T: Copy { type Item = T; func Get(self): T { return self.Value; } } export func Wrap[T](take value: T): Holder[T] { return Holder { Value: value }; }"

    // Builds the consumer against the library's sources, then compiles it again against the
    // published bundle only; both must refuse it with `code` at the consumer's `marker`.
    static let refusedOnBothPaths (consumer: string) (code: string) (marker: string) =
        let start = consumer.IndexOf(marker, StringComparison.Ordinal)
        Assert.True(start >= 0, $"marker '{marker}' is not in the consumer")

        let located (failure: string) =
            Assert.Contains(code, failure)
            Assert.Contains($"Start = {start}", failure)

        let _, output =
            CapsuleChains.assertBothPaths
                [ boundedLibrary ]
                "module Main; import Bound.{Larger}; export func Main(): i32 { return Larger(1, 42); }"
                [ "gcb-lib" ]
                [ "gcb-lib", true ]

        let _, _, built = CapsuleChains.build [ boundedLibrary ] consumer [ "gcb-lib" ] []

        match built with
        | Ok _ -> failwith "a consumer that breaks a Copy bound built from source"
        | Error failure -> located (sprintf "%A" failure)

        match CapsuleChains.sourceFree output [ "gcb-lib", true ] consumer with
        | Ok _ -> failwith "a consumer that breaks a Copy bound compiled source-free"
        | Error failure -> located (sprintf "%A" failure)

    // The bounded generics instantiate for Copy arguments, and `take` admits a @move_only
    // one, on the source path and with every source deleted.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``bounded library generics instantiate for Copy arguments on both paths``() =
        // 2 + 20 + 10 + 10 + 0 = 42, then the Token's 0 through Wrap.
        let consumer =
            "module Main; import Bound.{Getter, Larger, Pair, Peek, Cell, Holder, Wrap}; @move_only struct Token { V: i32; } export func Main(): i32 { let pair = Pair { A: 20 }; let cell = Cell { Value: 10 }; let holder = Holder { Value: 10 }; let token = Wrap(Token { V: 0 }); return Larger(1, 2) + Peek(pair) + cell.Read() + holder.Get() + token.Value.V; }"

        CapsuleChains.assertBothPaths [ boundedLibrary ] consumer [ "gcb-lib" ] [ "gcb-lib", true ]
        |> ignore

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a move only argument to a Copy bound is refused at the consumer call on both paths``() =
        refusedOnBothPaths
            "module Main; import Bound.{Larger}; @move_only struct Token { V: i32; } export func Main(): i32 { let bigger = Larger(Token { V: 1 }, Token { V: 2 }); return 0; }"
            "SEM095"
            "Larger(Token"

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported bounded struct constructed with a move only argument is refused at the literal on both paths``
        ()
        =
        refusedOnBothPaths
            "module Main; import Bound.{Cell}; @move_only struct Token { V: i32; } export func Main(): i32 { let cell = Cell { Value: Token { V: 1 } }; return 0; }"
            "SEM095"
            "Cell { Value: Token"

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported Copy bound conformance does not match a move only argument on both paths``() =
        refusedOnBothPaths
            "module Main; import Bound.{Getter, Holder, Wrap}; @move_only struct Token { V: i32; } export func Main(): i32 { let holder = Wrap(Token { V: 1 }); let token = holder.Get(); return 0; }"
            "SEM105"
            "Get()"

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``forged Copy rows claims and applications are refused on load``() =
        let package = StableKey.create "gcb-forge" |> Helpers.get
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "module Forge; export interface Marker { func Mark(self): i32; } @move_only export struct Token { V: i32; } export struct Cell { V: i32; } conform Cell to Marker { func Mark(self): i32 { return self.V; } } func Echo[T](value: T): T requires T: Copy { return value; } export func Map[T](value: T): T requires T: Copy { return Echo[T](value); }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Helpers.get

        let preliminary =
            Service.projectPackageInterface package CompilationHost.projectionCohort builtins bound [] None None
            |> Helpers.get

        let input =
            { preliminary with
                Targets =
                    [ Projection.targetOverlay
                          (Target.admittedHost () |> Helpers.get).Triple
                          64
                          (Projection.publicAbiTypeKeys
                              preliminary.Declarations
                              preliminary.TypeApplications
                              preliminary.FixedArrays
                           |> Set.toList
                           |> List.map (fun key -> key, { Size = 4; Alignment = 4 })) ] }

        let root = Helpers.testArtifactRoot "gcb-forge"
        Directory.CreateDirectory root |> ignore

        let predicate = StableKey.create "buk.builtin/predicate/Copy" |> Helpers.get

        let key name =
            input.Declarations
            |> List.find (fun declaration -> declaration.Name = name)
            |> _.DeclarationKey

        let mapDeclaration =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "Map")

        let mapCapsule =
            input.Generics
            |> List.find (fun capsule -> Some capsule.Hash = mapDeclaration.GenericCapsule)

        // The honest bundle states the bound as a row naming the predicate identity.
        let mapDefinition =
            mapCapsule.Definitions
            |> List.find (fun definition -> definition.DefinitionKey = mapCapsule.DefinitionKey)

        let copyRow =
            Assert.Single(
                mapDefinition.Constraints
                |> List.filter (fun constraint' -> constraint'.InterfaceKey = predicate)
            )

        Assert.Equal<StableKey list>([ copyRow.SubjectTypeKey ], mapDefinition.GenericParameters)

        let emitted (label: string) forged =
            let path = Path.Combine(root, label + ".bki")

            Projection.emit CompilationHost.localProjectionSigner path forged
            |> Result.bind (fun _ ->
                CapsuleChains.verifyCopy path "gcb-forge"
                |> Result.bind (fun bundle ->
                    Projection.declarations bundle
                    |> List.choose _.GenericCapsule
                    |> List.distinct
                    |> List.map (fun hash -> Projection.loadGeneric hash CompilationHost.projectionCohort bundle)
                    |> List.tryPick (function
                        | Error problem -> Some problem
                        | Ok _ -> None)
                    |> function
                        | Some problem -> Error problem
                        | None -> Ok()))

        let refused (label: string) (expected: string) forged =
            match emitted label forged with
            | Error problem -> Assert.Contains(expected, sprintf "%A" problem)
            | Ok() -> failwith $"forged bundle admitted: {label}"

        // Replaces Map's capsule and repoints its declaration at the rehashed one.
        let withMapCapsule (forge: GenericCapsule -> GenericCapsule) =
            let forged = Projection.rehashGenericCapsule (forge mapCapsule)

            { input with
                Generics =
                    input.Generics
                    |> List.map (fun capsule -> if capsule.Hash = mapCapsule.Hash then forged else capsule)
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.DeclarationKey = mapDeclaration.DeclarationKey then
                            { declaration with
                                GenericCapsule = Some forged.Hash }
                        else
                            declaration) }

        let mapDefinitionWith constraints (capsule: GenericCapsule) =
            { capsule with
                Definitions =
                    capsule.Definitions
                    |> List.map (fun definition ->
                        if definition.DefinitionKey = capsule.DefinitionKey then
                            { definition with
                                Constraints = constraints }
                        else
                            definition) }

        // Map's public signature and capsule definition with the same forged constraint rows,
        // so only the rows themselves can be refused.
        let withMapConstraints constraints =
            let forged = withMapCapsule (mapDefinitionWith constraints)

            { forged with
                Declarations =
                    forged.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration contract when declaration.DeclarationKey = mapDeclaration.DeclarationKey ->
                            { declaration with
                                Shape =
                                    FunctionDeclaration
                                        { contract with
                                            Constraints = constraints } }
                        | _ -> declaration) }

        emitted "honest" input |> Helpers.get

        // A capsule whose definition drops the bound its public signature states is refused.
        refused "capsule-drops-bound" "BKI229" (withMapCapsule (mapDefinitionWith []))

        // Map's bound removed from signature and capsule alike: its body still instantiates
        // Echo's Copy bound with Map's now-unbound parameter.
        refused "bound-removed" "BKI250" (withMapConstraints [])

        // A Copy row that attaches the bound to a concrete move-only type.
        refused
            "row-on-move-only"
            "BKI201 invalid callable contract"
            (withMapConstraints
                [ { copyRow with
                      SubjectTypeKey = key "Token" } ])

        // A Copy row with interface arguments.
        refused
            "row-with-arguments"
            "BKI201 invalid callable contract"
            (withMapConstraints
                [ { copyRow with
                      ArgumentTypeKeys = [ key "Cell" ] } ])

        // Every Copy row removed, signature and capsule alike: Echo's body still copies its
        // Look parameter out, which only the bound admitted. The body is re-verified against
        // the projected bounds when a consumer admits the capsule, so the source-free
        // consumer is refused instead of instantiating the copy.
        let unbounded =
            let forged =
                withMapCapsule (fun capsule ->
                    { capsule with
                        Definitions =
                            capsule.Definitions
                            |> List.map (fun definition -> { definition with Constraints = [] })
                        PrivateDeclarations =
                            capsule.PrivateDeclarations
                            |> List.map (fun declaration ->
                                match declaration.Shape with
                                | FunctionDeclaration contract ->
                                    { declaration with
                                        Shape = FunctionDeclaration { contract with Constraints = [] } }
                                | _ -> declaration) })

            { forged with
                Declarations =
                    forged.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration contract when declaration.DeclarationKey = mapDeclaration.DeclarationKey ->
                            { declaration with
                                Shape = FunctionDeclaration { contract with Constraints = [] } }
                        | _ -> declaration) }

        let unboundedRoot = Path.Combine(root, "unbounded")
        Directory.CreateDirectory unboundedRoot |> ignore

        Projection.emit CompilationHost.localProjectionSigner (Path.Combine(unboundedRoot, "gcb-forge.bki")) unbounded
        |> Helpers.get
        |> ignore

        match
            CapsuleChains.sourceFree
                unboundedRoot
                [ "gcb-forge", true ]
                "module Main; import Forge.{Map}; export func Main(): i32 { return Map(42); }"
        with
        | Ok _ -> failwith "a capsule body that copies an unbound parameter was instantiated"
        | Error problem ->
            Assert.Contains(
                "HIR027 a non-retiring transfer copies a place of a type parameter that is not bound Copy",
                sprintf "%A" problem
            )

        let conformance = Assert.Single(input.Conformances)

        // A capsule's private conformance that claims the predicate.
        refused
            "capsule-conformance-to-predicate"
            "BKI201 conformance interface is not declared"
            (withMapCapsule (fun capsule ->
                { capsule with
                    PrivateConformances =
                        [ { conformance with
                              ConformanceKey =
                                  StableKey.create (StableKey.value conformance.ConformanceKey + "p")
                                  |> Helpers.get
                              InterfaceKey = predicate } ] }))

        // A public conformance that claims the predicate: nothing conforms to it, so it
        // has no interface declaration and its members no slot.
        refused
            "conformance-to-predicate"
            "BKI201 conformance interface is not declared"
            { input with
                Conformances =
                    [ { conformance with
                          InterfaceKey = predicate } ] }

        // A declaration that claims the predicate's reserved key.
        refused
            "declaration-claims-predicate"
            "BKI201 declaration is outside its module identity"
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        if declaration.Name = "Cell" then
                            { declaration with
                                DeclarationKey = predicate }
                        else
                            declaration) }
