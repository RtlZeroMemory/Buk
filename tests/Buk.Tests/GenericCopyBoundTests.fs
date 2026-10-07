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
        // 2 + 20 + 10 + 10 = 42, with `take` Wrap instantiated for bool, i32 and a Token.
        let consumer =
            "module Main; import Bound.{Getter, Larger, Pair, Peek, Cell, Holder, Wrap}; @move_only struct Token { V: i32; } export func Main(): i32 { let pair = Pair { A: 20 }; let cell = Cell { Value: 10 }; let holder = Holder { Value: 10 }; let flag = Wrap(true); let number = Wrap(0); let token = Wrap(Token { V: 0 }); if not flag.Value { return 1; } return Larger(1, 2) + Peek(pair) + cell.Read() + holder.Get() + number.Value + token.Value.V; }"

        CapsuleChains.assertBothPaths [ boundedLibrary ] consumer [ "gcb-lib" ] [ "gcb-lib", true ]
        |> ignore

    // A nominal interface and the structural predicate combine (`requires T: Ord + Copy`);
    // the Std.Kernel Ord conformance of i32 satisfies the first, its shape the second.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an Ord plus Copy bound instantiates on both paths``() =
        let libraries =
            [ CapsuleChains.library
                  "gcb-ord"
                  [ "Std.Kernel" ]
                  "module Ranked; import Std.Kernel.{Ord, Ordering}; export func Larger[T](left: T, right: T): T requires T: Ord + Copy { if left.Compare(right) is .Less { return right; } return left; }" ]

        CapsuleChains.assertBothPathsWith
            libraries
            "module Main; import Ranked.{Larger}; export func Main(): i32 { return Larger(40, 42); }"
            [ "gcb-ord"; "Std.Kernel" ]
            [ "Buk.Std.Kernel" ]
            [ "Buk.Std.Kernel", false; "gcb-ord", true ]
        |> ignore

    // A capability or a storage owner never reaches the Copy bound: an Allocator is not an
    // admitted generic argument (SEM148) and a Box is not admitted in a user value (SEM150), so
    // the spec's capability-field cell cannot occur; both are rejected before instantiation.
    [<Fact; Trait("Category", "Native")>]
    member _.``capabilities and storage owners never reach the Copy bound``() =
        let rejected (source: string) (code: string) =
            match Helpers.bind source with
            | Ok _ -> failwith "a capability or storage owner satisfied the Copy bound"
            | Error diagnostics -> Assert.Contains(diagnostics, fun (diagnostic: Diagnostic) -> diagnostic.Id = code)

        rejected
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(in storage: Allocator): i32 { let duplicate = Identity[Allocator](storage); return 42; }"
            "SEM148"

        rejected
            "module Main; func Identity[T](value: T): T requires T: Copy { return value; } func Run(in storage: Allocator): i32 fails AllocError { let box = Box[i32].Create(42); let duplicate = Identity[Box[i32]](box); return 42; } export func Main(in storage: Allocator): i32 { return 42; }"
            "SEM150"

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

    // Across packages a member no candidate provides is SEM363 at the member name (decision
    // MR7); IMPORTED-MEMBER-PREREQ-DIAG-001 owns naming the unmet conformance prerequisite.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``an imported Copy bound conformance does not match a move only argument on both paths``() =
        refusedOnBothPaths
            "module Main; import Bound.{Getter, Holder, Wrap}; @move_only struct Token { V: i32; } export func Main(): i32 { let holder = Wrap(Token { V: 1 }); let token = holder.Get(); return 0; }"
            "SEM363"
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

        // A capsule application that instantiates Echo's Copy bound with the move-only Token,
        // with the body's reference to the application rewritten to match.
        refused
            "application-with-move-only-argument"
            "BKI250"
            (withMapCapsule (fun capsule ->
                let application = Assert.Single(capsule.Applications)
                let arguments = [ key "Token" ]

                let forgedKey =
                    Projection.genericFunctionApplicationKey application.TemplateKey arguments

                let rec rewrite (node: GenericHirNode) =
                    { node with
                        Keys =
                            node.Keys
                            |> List.map (fun candidate ->
                                if candidate = application.ApplicationKey then
                                    forgedKey
                                else
                                    candidate)
                        Children = node.Children |> List.map rewrite }

                { capsule with
                    PrivateClosure =
                        capsule.PrivateClosure
                        |> List.map (fun candidate ->
                            if candidate = application.ApplicationKey then
                                forgedKey
                            else
                                candidate)
                    Applications =
                        [ { application with
                              ArgumentKeys = arguments
                              ApplicationKey = forgedKey } ]
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition ->
                            { definition with
                                Body = definition.Body |> List.map rewrite }) }))

        // An interface that requires the predicate of its implementers (GC6).
        refused
            "interface-requires-predicate"
            "invalid typed interface contract"
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | InterfaceDeclaration shape ->
                            { declaration with
                                Shape =
                                    InterfaceDeclaration
                                        { shape with
                                            Constraints =
                                                [ { SubjectTypeKey = shape.SelfTypeKey
                                                    InterfaceKey = predicate
                                                    ArgumentTypeKeys = [] } ] } }
                        | _ -> declaration) }

        // A type's own Copy row on a concrete move-only type.
        refused
            "type-row-on-move-only"
            "invalid typed declaration shape"
            { input with
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | TypeDeclaration shape when declaration.Name = "Cell" ->
                            { declaration with
                                Shape =
                                    TypeDeclaration
                                        { shape with
                                            Constraints =
                                                [ { SubjectTypeKey = key "Token"
                                                    InterfaceKey = predicate
                                                    ArgumentTypeKeys = [] } ] } }
                        | _ -> declaration) }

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

    // A conformance whose Copy prerequisite was removed from every row of the bundle while
    // its member still copies `self.Value` out: the consumer re-verifies the member body
    // against the projected (now missing) bound and refuses it instead of instantiating a
    // duplicate of a move-only value.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a conformance body whose Copy prerequisite was removed is refused by the consumer``() =
        let package = StableKey.create "gcb-strip" |> Helpers.get
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "module Strip; export interface Getter { type Item; func Get(self): Self.Item; } export struct Holder[T] { Value: T; } conform[T] Holder[T] to Getter requires T: Copy { type Item = T; func Get(self): T { return self.Value; } }"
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

        let isCopyRow (constraint': ConstraintContract) =
            StableKey.value constraint'.InterfaceKey = "buk.builtin/predicate/Copy"

        let strip (constraints: ConstraintContract list) =
            constraints |> List.filter (isCopyRow >> not)

        Assert.Contains(input.Conformances |> List.collect _.Constraints, isCopyRow)

        let stripDeclaration (declaration: DeclarationContract) =
            match declaration.Shape with
            | FunctionDeclaration contract ->
                { declaration with
                    Shape =
                        FunctionDeclaration
                            { contract with
                                Constraints = strip contract.Constraints } }
            | _ -> declaration

        let stripConformance (conformance: ConformanceContract) =
            { conformance with
                Constraints = strip conformance.Constraints }

        let capsules =
            input.Generics
            |> List.map (fun capsule ->
                let forged =
                    Projection.rehashGenericCapsule
                        { capsule with
                            Definitions =
                                capsule.Definitions
                                |> List.map (fun definition ->
                                    { definition with
                                        Constraints = strip definition.Constraints })
                            PrivateDeclarations = capsule.PrivateDeclarations |> List.map stripDeclaration
                            PrivateConformances = capsule.PrivateConformances |> List.map stripConformance }

                capsule.Hash, forged)

        let rehashed = capsules |> Map.ofList

        let stripped =
            { input with
                Generics = capsules |> List.map snd
                Conformances = input.Conformances |> List.map stripConformance
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        { stripDeclaration declaration with
                            GenericCapsule =
                                declaration.GenericCapsule
                                |> Option.map (fun hash -> (Map.find hash rehashed).Hash) }) }

        let root = Helpers.testArtifactRoot "gcb-strip"
        Directory.CreateDirectory root |> ignore

        Projection.emit CompilationHost.localProjectionSigner (Path.Combine(root, "gcb-strip.bki")) stripped
        |> Helpers.get
        |> ignore

        match
            CapsuleChains.sourceFree
                root
                [ "gcb-strip", true ]
                "module Main; import Strip.{Getter, Holder}; @move_only struct Token { V: i32; } export func Main(): i32 { let holder = Holder { Value: Token { V: 1 } }; let token = holder.Get(); return token.V; }"
        with
        | Ok _ -> failwith "a conformance body that copies an unbound parameter was instantiated"
        | Error problem ->
            Assert.Contains("HIR027 a non-retiring transfer copies a place of a type parameter", sprintf "%A" problem)

    // BORROW-OWNERS-005: the one Copy definition gives the same answers across the trust
    // boundary: a Span and a Copy-payload SmallList are Copy, a Copy-bounded Take accepts
    // a Copy value, and a MutableSpan (a write token) is refused, on both paths.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``spans small lists and takes answer Copy alike on both paths``() =
        let libraries =
            [ CapsuleChains.library
                  "gcb-dup"
                  [ "Std.Kernel" ]
                  "module Dups; import Std.Kernel.{CapacityError, Rejected}; export func Dup[T](x: T): T requires T: Copy { return x; } export func Keep[T](take x: T): T requires T: Copy { return x; } export func Filled(): SmallList[i32, 4] { var list = SmallList[i32, 4].Create(); list.Add(42) catch { _ => panic, }; return list; } export func First(list: SmallList[i32, 4]): i32 { return match list.GetChecked(0) { .None => 1, .Some(v) => v, }; }" ]

        let dependencies = [ "gcb-dup"; "Std.Kernel" ]
        let bundles = [ "Buk.Std.Kernel", false; "gcb-dup", true ]

        let runs consumer =
            CapsuleChains.assertBothPathsWith libraries consumer dependencies [ "Buk.Std.Kernel" ] bundles

        runs
            "module Main; import Dups.{Dup}; func Head(s: Span[i32]): i32 { return match s.GetChecked(0) { .None => 9, .Some(v) => v, }; } export func Main(): i32 { let a: [i32; 2] = [21; 2]; let s = a.AsSpan(); let d = Dup(s); return Head(d) + Head(s); }"
        |> ignore

        runs
            "module Main; import Dups.{Dup, Filled, First}; export func Main(): i32 { let list = Filled(); let copy = Dup(list); return First(copy) + First(list) - 42; }"
        |> ignore

        let _, output =
            runs "module Main; import Dups.{Keep}; export func Main(): i32 { return Keep(42); }"

        let refused =
            "module Main; import Dups.{Dup}; export func Main(): i32 { var a: [u8; 4] = [42; 4]; var m = a.AsMutableSpan(); let d = Dup(m); return 0; }"

        let _, _, built =
            CapsuleChains.build libraries refused dependencies [ "Buk.Std.Kernel" ]

        match built with
        | Ok _ -> failwith "a MutableSpan satisfied a Copy bound from source"
        | Error failure -> Assert.Contains("SEM095", sprintf "%A" failure)

        match CapsuleChains.sourceFree output bundles refused with
        | Ok _ -> failwith "a MutableSpan satisfied a Copy bound source-free"
        | Error failure -> Assert.Contains("SEM095", sprintf "%A" failure)

    // COPY-BOUND-VIEW-READ-001: under `requires T: Copy` a generic copies a T out of a
    // view (a `for` element, a GetChecked View), on the source path and source-free.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a Copy bound reads through a view on both paths``() =
        let libraries =
            [ CapsuleChains.library
                  "gcb-view"
                  [ "Std.Kernel" ]
                  "module Views; export func Last[T](values: Span[T], floor: T): T requires T: Copy { var best = floor; for value in values { best = value; } return best; } export func First[T](s: Span[T], fallback: T): T requires T: Copy { return match s.GetChecked(0) { .None => fallback, .Some(v) => v, }; }" ]

        CapsuleChains.assertBothPathsWith
            libraries
            "module Main; import Views.{Last, First}; export func Main(): i32 { let a: [i32; 2] = [40; 2]; let b: [i32; 2] = [2; 2]; return Last(a.AsSpan(), 0) + First(b.AsSpan(), 9); }"
            [ "gcb-view"; "Std.Kernel" ]
            [ "Buk.Std.Kernel" ]
            [ "Buk.Std.Kernel", false; "gcb-view", true ]
        |> ignore

    // A capsule whose Copy row is removed, signature and capsule alike, still copies its T
    // out of a View: the consumer's HIR verifier refuses the body (HIR054) instead of
    // instantiating a copy that only the bound admitted.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``a view read capsule whose Copy row was removed is refused by the consumer``() =
        let package = StableKey.create "gcb-view-forge" |> Helpers.get
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "module ViewForge; export func First[T](item: View[T]): T requires T: Copy { return item; }"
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

        let first =
            input.Declarations |> List.find (fun declaration -> declaration.Name = "First")

        let capsule =
            input.Generics
            |> List.find (fun capsule -> Some capsule.Hash = first.GenericCapsule)

        let forged =
            Projection.rehashGenericCapsule
                { capsule with
                    Definitions =
                        capsule.Definitions
                        |> List.map (fun definition -> { definition with Constraints = [] }) }

        let unbounded =
            { input with
                Generics =
                    input.Generics
                    |> List.map (fun candidate -> if candidate.Hash = capsule.Hash then forged else candidate)
                Declarations =
                    input.Declarations
                    |> List.map (fun declaration ->
                        match declaration.Shape with
                        | FunctionDeclaration contract when declaration.DeclarationKey = first.DeclarationKey ->
                            { declaration with
                                GenericCapsule = Some forged.Hash
                                Shape = FunctionDeclaration { contract with Constraints = [] } }
                        | _ -> declaration) }

        let root = Helpers.testArtifactRoot "gcb-view-forge"
        Directory.CreateDirectory root |> ignore

        Projection.emit CompilationHost.localProjectionSigner (Path.Combine(root, "gcb-view-forge.bki")) unbounded
        |> Helpers.get
        |> ignore

        match
            CapsuleChains.sourceFree
                root
                [ "gcb-view-forge", true ]
                "module Main; import ViewForge.{First}; func Read(item: View[i32]): i32 { return First(item); } export func Main(): i32 { return 42; }"
        with
        | Ok _ -> failwith "a capsule body that copies an unbound parameter out of a view was instantiated"
        | Error problem -> Assert.Contains("HIR054 invalid Copy read through View", sprintf "%A" problem)

    // BORROW-FIX-SMALL1 (BF-G5C follow-up): each declaration's Take-failure rows are checked
    // under its own Copy rows (and its member conformance's), never under a bound another
    // declaration states for a shared generic parameter key. Forged rows on a Copy-bounded
    // parameter, dropped rows of an unbounded one, and a key shared between a bounded and an
    // unbounded declaration are refused on load; the shared key with honest rows is admitted.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``forged Take failure rows are checked under each declaration's own Copy bound``() =
        let package = StableKey.create "gcb-rows" |> Helpers.get
        let context = Helpers.semanticContext ()
        let builtins = SemanticContext.builtins context

        let bound =
            "module Rows; export union E { Bad } export union Back[V] { Value(V) } export func Keep[T](take value: T): i32 fails E requires T: Copy { fail E.Bad; } export func Hold[U](take value: U): i32 fails Back[U] { fail Back[U].Value(take value); } export func Pair[T, U](take first: T, take second: U): i32 fails Back[U] requires T: Copy { fail Back[U].Value(take second); }"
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

        let root = Helpers.testArtifactRoot "gcb-rows"
        Directory.CreateDirectory root |> ignore

        let loaded (label: string) forged =
            let path = Path.Combine(root, label + ".bki")

            Projection.emit CompilationHost.localProjectionSigner path forged
            |> Result.bind (fun _ ->
                CapsuleChains.verifyCopy path "gcb-rows"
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

        let admitted (label: string) forged =
            match loaded label forged with
            | Ok() -> ()
            | Error problem -> failwith $"bundle refused: {label}: %A{problem}"

        let refused (label: string) (expected: string) forged =
            match loaded label forged with
            | Error problem -> Assert.Contains(expected, sprintf "%A" problem)
            | Ok() -> failwith $"forged bundle admitted: {label}"

        let declaration name =
            input.Declarations |> List.find (fun declaration -> declaration.Name = name)

        let functionOf (declaration: DeclarationContract) =
            match declaration.Shape with
            | FunctionDeclaration contract -> contract
            | _ -> failwith $"expected a function contract: {declaration.Name}"

        let keyOf name =
            (declaration name |> functionOf).GenericParameters |> List.map snd

        let rowsOf name =
            (declaration name |> functionOf).TakeFailureDispositions

        // The honest rows: the Copy-bounded parameters have none, the unbounded ones have one.
        Assert.Empty(rowsOf "Keep")
        Assert.Equal<int list>([ 0 ], rowsOf "Hold" |> List.map fst)
        Assert.Equal<int list>([ 1 ], rowsOf "Pair" |> List.map fst)

        // Rewrites one function's public contract and its capsule definition alike (or the
        // capsule definition only, `publicToo` false): its generic parameter keys by `rename`
        // and its rows by `rows` (None keeps them), rehashing the capsule and repointing the
        // declaration.
        let forgeWith (source: ProjectionInput) name (publicToo: bool) (rename: StableKey -> StableKey) rows =
            let target =
                source.Declarations |> List.find (fun declaration -> declaration.Name = name)

            let capsule =
                source.Generics
                |> List.find (fun capsule -> Some capsule.Hash = target.GenericCapsule)

            let renameConstraints (constraints: ConstraintContract list) =
                constraints
                |> List.map (fun constraint' ->
                    { constraint' with
                        SubjectTypeKey = rename constraint'.SubjectTypeKey })

            let rec renameNode (node: GenericHirNode) =
                { node with
                    NodeTypeKey = rename node.NodeTypeKey
                    Keys = node.Keys |> List.map rename
                    Children = node.Children |> List.map renameNode }

            let renameParameters (parameters: ParameterContract list) =
                parameters
                |> List.map (fun parameter ->
                    { parameter with
                        TypeKey = rename parameter.TypeKey })

            let forged =
                Projection.rehashGenericCapsule
                    { capsule with
                        PrivateClosure = capsule.PrivateClosure |> List.map rename
                        Definitions =
                            capsule.Definitions
                            |> List.map (fun definition ->
                                if definition.DefinitionKey = capsule.DefinitionKey then
                                    { definition with
                                        GenericParameters = definition.GenericParameters |> List.map rename
                                        Constraints = renameConstraints definition.Constraints
                                        Parameters = renameParameters definition.Parameters
                                        TakeFailureDispositions =
                                            rows |> Option.defaultValue definition.TakeFailureDispositions
                                        Body = definition.Body |> List.map renameNode }
                                else
                                    definition) }

            { source with
                Generics =
                    source.Generics
                    |> List.map (fun candidate -> if candidate.Hash = capsule.Hash then forged else candidate)
                Declarations =
                    source.Declarations
                    |> List.map (fun candidate ->
                        if candidate.DeclarationKey = target.DeclarationKey then
                            let contract = functionOf candidate

                            { candidate with
                                GenericCapsule = Some forged.Hash
                                Shape =
                                    FunctionDeclaration
                                        { contract with
                                            GenericParameters =
                                                contract.GenericParameters
                                                |> List.map (fun (parameterName, key) -> parameterName, rename key)
                                            Constraints = renameConstraints contract.Constraints
                                            Parameters = renameParameters contract.Parameters
                                            TakeFailureDispositions =
                                                match rows with
                                                | Some rows when publicToo -> rows
                                                | _ -> contract.TakeFailureDispositions } }
                        else
                            candidate) }

        let forge name rows =
            forgeWith input name true id (Some rows)

        admitted "honest" input

        // A row on the Copy-bounded parameter, and a dropped row of an unbounded one.
        refused "row-on-copy-bound" "BKI201" (forge "Keep" [ 0, [ ReturnedContract ] ])
        refused "unbounded-row-dropped" "BKI201" (forge "Hold" [])
        refused "mixed-unbounded-row-dropped" "BKI201" (forge "Pair" [])

        // Keep's Copy-bounded parameter key replaced by Hold's unbounded one, so the two
        // declarations share it. Keep's bound does not reach Hold: Hold keeps its row and
        // the bundle is admitted, and without the row it is refused (before, the index-wide
        // union of Copy rows made the row unexpected and admitted its loss).
        let keepKey = keyOf "Keep" |> List.exactlyOne
        let holdKey = keyOf "Hold" |> List.exactlyOne

        let shared =
            forgeWith input "Keep" true (fun key -> if key = keepKey then holdKey else key) None

        admitted "shared-key-rows-kept" shared
        refused "shared-key-row-dropped" "BKI201" (forgeWith shared "Hold" true id (Some []))

        // The capsule verifier re-derives the rows per definition as well: the public rows
        // stay honest and only Hold's capsule definition drops its row.
        refused "shared-key-capsule-row-dropped" "dispositions" (forgeWith shared "Hold" false id (Some []))

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``generic interface method retains its conformance prerequisites on both paths``() =
        let library =
            CapsuleChains.library
                "gcb-method"
                []
                "module BoundedMethod; export interface Value { func Read(self): i32; } export interface Sink { func Offset(self): i32; } export interface Emit { func Emit[S](self, sink: S): i32 requires S: Sink; } export struct Holder[T] requires T: Copy, T: Value { Value: T; } conform[T] Holder[T] to Emit requires T: Copy, T: Value { func Emit[S](self, sink: S): i32 requires S: Sink { return self.Value.Read() + sink.Offset(); } }"

        let consumer =
            "module Main; import BoundedMethod.{Value, Sink, Emit, Holder}; struct Number { Value: i32; } conform Number to Value { func Read(self): i32 { return self.Value; } } struct Zero { Value: i32; } conform Zero to Sink { func Offset(self): i32 { return self.Value; } } export func Main(): i32 { let holder = Holder { Value: Number { Value: 42 } }; return holder.Emit(Zero { Value: 0 }); }"

        CapsuleChains.assertBothPaths [ library ] consumer [ "gcb-method" ] [ "gcb-method", true ]
        |> ignore

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``float constants arithmetic and closures preserve bits with sources deleted``() =
        let library =
            CapsuleChains.library
                "float-bits"
                []
                "module Floats; export const SignedZero: f32 = -0.0; export func Twice(value: f64): f64 { return value * 2.0; } export func Apply[T](value: T, transform: func(T): T): T requires T: Copy { return transform(value); }"

        let consumer =
            "module Main; import Floats.{SignedZero, Twice, Apply}; export func Main(): i32 { if SignedZero.ToBits() != 0x80000000 { return 1; } if Twice(1.25) != 2.5 { return 2; } let value: f32 = Apply(1.25, |value| value + 0.5); if value.ToBits() != 0x3fe00000 { return 3; } return 42; }"

        CapsuleChains.assertBothPaths [ library ] consumer [ "float-bits" ] [ "float-bits", true ]
        |> ignore

    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``interpolation generic readonly capture and precision survive deleted sources``() =
        let library =
            CapsuleChains.library
                "format-capture"
                [ "Std.Kernel" ]
                "module Captures; import Std.Kernel.Format.{DisplayFormat, TextWriter}; export func Report[W,T](change writer: W, value: T) fails W.Error requires W: TextWriter, T: DisplayFormat { $\"{value}:{1.25:.2}\".Display(change writer); }"

        let consumer =
            "module Main; import Captures.{Report}; import Std.Kernel.{Never}; import Std.Kernel.Format.{TextWriter, DisplayFormat}; struct Sink { Bytes: [u8; 8]; Count: usize; } conform Sink to TextWriter { type Error = Never; func Write(change self, text: StringView) fails Never { for value in text.AsBytes() { self.Bytes[self.Count] = value; self.Count = self.Count + 1; } } } @move_only struct Token { Value: i32; } conform Token to DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter { self.Value.Display(change writer); } } export func Main(): i32 { var sink = Sink { Bytes: [0; 8], Count: 0 }; let token = Token { Value: 42 }; Report(change sink, token); if sink.Count != 7 { return 1; } let expected: [u8; 7] = [52, 50, 58, 49, 46, 50, 53]; var index: usize = 0; while index < 7 { if sink.Bytes[index] != expected[index] { return 2; } index = index + 1; } return 42; }"

        CapsuleChains.assertBothPathsWith
            [ library ]
            consumer
            [ "format-capture"; "Std.Kernel" ]
            [ "Buk.Std.Kernel" ]
            [ "format-capture", true; "Buk.Std.Kernel", true ]
        |> ignore

    // A generic function returning a capture of its Look parameter carries the ordinary
    // result relation from source and after its library and Kernel sources are deleted.
    [<Fact; Trait("Category", "Native"); Trait("Category", "Projection")>]
    member _.``returned generic interpolation capture borrows its parameter with sources deleted``() =
        let library =
            CapsuleChains.library
                "format-return"
                [ "Std.Kernel" ]
                "module Returns; import Std.Kernel.Format.{DisplayFormat, FormatPair, FormatValue}; export func Capture[T](value: T): FormatPair[FormatValue[StringView], FormatValue[View[T]]] requires T: DisplayFormat { return $\"{value}\"; }"

        let consumer =
            "module Main; import Returns.{Capture}; import Std.Kernel.{Never}; import Std.Kernel.Format.{TextWriter, DisplayFormat}; struct Sink { Bytes: [u8; 4]; Count: usize; } conform Sink to TextWriter { type Error = Never; func Write(change self, text: StringView) fails Never { for value in text.AsBytes() { self.Bytes[self.Count] = value; self.Count = self.Count + 1; } } } @move_only struct Token { Value: i32; } conform Token to DisplayFormat { func Display[W](self, change writer: W) fails W.Error requires W: TextWriter { self.Value.Display(change writer); } } export func Main(): i32 { var sink = Sink { Bytes: [0; 4], Count: 0 }; let token = Token { Value: 42 }; let pack = Capture(token); pack.Display(change sink); if sink.Count != 2 or sink.Bytes[0] != 52 or sink.Bytes[1] != 50 { return 1; } return 42; }"

        CapsuleChains.assertBothPathsWith
            [ library ]
            consumer
            [ "format-return"; "Std.Kernel" ]
            [ "Buk.Std.Kernel" ]
            [ "format-return", true; "Buk.Std.Kernel", true ]
        |> ignore
