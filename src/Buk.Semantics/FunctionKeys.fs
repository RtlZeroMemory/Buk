// What this file is:
// The one owner of function stable keys (decision CS-NATIVE2, PERF-IDENTITY-001 ruling R37).
// What it does:
// Spells the declaration key of a bound function (the source identity `.bki` projection
// publishes and native private symbols hash), the key of a generic instance (its template's
// key plus its argument type keys, in order), their canonical text and their SHA-256 digest,
// and keys completed ordinary headers before Body binding and every local bound function:
// a closure or defer thunk
// below the key of the declaration that holds it, and a closure environment or generative
// domain type below its origin (decision ID1, rulings R38/R55/R71).
// Why and how:
// A function's identity must not depend on dense IDs, allocation order or offsets, so that an
// edit of one body leaves every other function's key, symbol and product key unchanged.
// Body binding, projection, HIR lowering (for executables and libraries alike) and MIR read keys only from
// here; the declaration rule is the one projection always used, moved here unchanged. The
// rule reads conformance, interface and type keys through resolvers, so projection keeps its
// own prepared type keys while HIR lowering resolves them over the binder's recorded keys.
namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Security.Cryptography
open System.Text
open Buk.Base

/// A function's stable identity: its declaration key, and for a generic instance the stable
/// keys of its type arguments in order (empty for a declared function).
type FunctionKey =
    { Declaration: StableKey
      Arguments: StableKey list }

/// The keys the declaration rule reads, supplied by its caller: the `<package>/<module>` prefix
/// recorded for a function, the stable key of an owner type, of a local conformance (computed on
/// demand, so it may fail) and of an interface, and the caller's invariant failure.
type FunctionKeyResolvers<'Error> =
    { ModulePrefix: FunctionId -> string
      TypeKey: TypeId -> Result<StableKey, 'Error>
      ConformanceKey: ConformanceId -> Result<StableKey, 'Error> option
      InterfaceKey: InterfaceId -> StableKey option
      Invariant: string -> 'Error }

[<RequireQualifiedAccess>]
module FunctionKeys =
    /// The key path of a function declared at module level or as a member of an owner type:
    /// `<package>/<module>/function/<name>`, or `<owner type key>/member/<name>`.
    let private functionPath (resolvers: FunctionKeyResolvers<'Error>) functionId (name: string) ownerTypeId =
        match ownerTypeId with
        // The entry-failure reporters the binder synthesizes for `main` (`$MainReportLook`,
        // `$MainReportTake`, `$MainFailureDischarge`): `$` keeps them apart from source names
        // but is no key character, so they live under their own `entry` kind. Only executables
        // have them; projection never keys one.
        | None when name.StartsWith('$') -> Ok $"{resolvers.ModulePrefix functionId}/entry/{name.Substring 1}"
        | None -> Ok $"{resolvers.ModulePrefix functionId}/function/{name}"
        | Some owner ->
            resolvers.TypeKey owner
            |> Result.map (fun owner -> $"{StableKey.value owner}/member/{name}")

    /// The declaration key path of a local function: a conformance member under its conformance,
    /// an interface default implementation under its interface (`.` in its name becomes `_`),
    /// anything else by `functionPath`.
    let private declarationPath
        (resolvers: FunctionKeyResolvers<'Error>)
        (interfaces: SemanticInterface<'Constant> list)
        functionId
        (name: string)
        ownerTypeId
        conformanceId
        =
        match conformanceId |> Option.bind resolvers.ConformanceKey with
        | Some(Ok conformance) -> Ok $"{StableKey.value conformance}/member/{name}"
        | Some(Error problem) -> Error problem
        | None ->
            interfaces
            |> List.tryPick (fun interface' ->
                interface'.Methods
                |> List.tryPick (fun method' ->
                    if method'.DefaultImplementation = Some functionId then
                        resolvers.InterfaceKey interface'.InterfaceId
                        |> Option.map (fun owner ->
                            let name = name.Replace('.', '_')
                            Ok $"{StableKey.value owner}/default/{name}")
                    else
                        None))
            |> Option.defaultWith (fun () -> functionPath resolvers functionId name ownerTypeId)

    /// A completed ordinary header has the same declaration identity as its bound function.
    /// Its Body product is keyed before binding; generated closures/defer thunks live inside
    /// that parent product and use their recorded origins when the bound module is keyed.
    let internal headerPath resolvers interfaces (header: FunctionHeader) =
        declarationPath resolvers interfaces header.FunctionId header.Name header.OwnerTypeId header.ConformanceId

    /// The bound functions a generated function's origin may name (decision ID1).
    let generatedDeclarations (bound: BoundModule) =
        bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
        |> List.map (fun function' -> function'.FunctionId, function')
        |> Map.ofList

    /// The key path of any local function (decision ID1): a closure or defer thunk is keyed below
    /// the key of the declaration whose body holds it (`<owner>/closure/<n>`, `/defer/<n>`, one
    /// step per nesting level), every other function by `declarationPath`.
    let rec ownerPath
        (resolvers: FunctionKeyResolvers<'Error>)
        (interfaces: SemanticInterface list)
        (modules: DeclarationModuleTable)
        (declarations: Map<FunctionId, BoundFunction>)
        (function': BoundFunction)
        =
        match Map.tryFind function'.FunctionId modules.GeneratedFunctions with
        | Some origin -> generatedPath resolvers interfaces modules declarations origin
        | None ->
            declarationPath
                resolvers
                interfaces
                function'.FunctionId
                function'.Name
                function'.OwnerTypeId
                function'.ConformanceId

    /// The key path of a generated function (or, with `StableKey.environment`, of its closure's
    /// environment type) from its origin.
    and generatedPath
        (resolvers: FunctionKeyResolvers<'Error>)
        (interfaces: SemanticInterface list)
        (modules: DeclarationModuleTable)
        (declarations: Map<FunctionId, BoundFunction>)
        (origin: GeneratedOrigin)
        =
        match Map.tryFind origin.Declaration declarations with
        | Some declaration ->
            ownerPath resolvers interfaces modules declarations declaration
            |> Result.map (fun owner -> StableKey.generated owner origin.Steps)
        | None ->
            Error(
                resolvers.Invariant
                    $"BKI216 function {FunctionId.value origin.Declaration} holds a generated function but is not bound"
            )

    /// The key path of every generative domain of a module (decision ID1): a domain is keyed below
    /// the declaration whose body allocates it (`declarationPath`), numbered by its call site's
    /// source order among that declaration's sites, never by application order or by ID.
    let generativeDomainPaths
        (invariant: string -> 'Error)
        (declarationPath: FunctionId -> Result<string, 'Error>)
        (boundModule: BoundModule)
        =
        [ for declaration, sites in
              boundModule.FunctionApplications
              |> List.choose _.GenerativeDomain
              |> List.distinct
              |> List.map (fun domain -> domain, Map.tryFind domain boundModule.Modules.GenerativeSites)
              |> List.groupBy (snd >> Option.map fst) do
              let owner =
                  match declaration with
                  | Some declaration -> declarationPath declaration
                  | None -> Error(invariant "BKI216 a generative domain has no recorded site")

              for index, (domain, _) in
                  sites
                  |> List.sortBy (snd >> Option.map (fun (_, range) -> range.Start, range.Length))
                  |> List.indexed do
                  yield owner |> Result.map (fun owner -> domain, $"{owner}/generative/{index}") ]

    /// The key path of a local extern, under its declaring module.
    let externPath (modulePrefix: string) (name: string) = $"{modulePrefix}/ffi/{name}"

    /// The key path of a local interface: `<package>/<module>/interface/<name>`.
    let interfacePath (modulePrefix: string) (name: string) = $"{modulePrefix}/interface/{name}"

    /// The key path of an interface slot.
    let interfaceMemberPath (interfaceKey: StableKey) (name: string) =
        $"{StableKey.value interfaceKey}/member/{name}"

    /// The projected key of a generic function application (`.bki` application contracts):
    /// `<template>/application/<sha256 of the argument keys joined by ','>`.
    let applicationKey (templateKey: StableKey) (argumentKeys: StableKey list) =
        let shape = argumentKeys |> List.map StableKey.value |> String.concat ","

        StableKey.create $"{StableKey.value templateKey}/application/{ContentHash.value (ContentHash.ofString shape)}"
        |> Result.defaultWith invalidOp

    /// A declared function's key.
    let declared (declaration: StableKey) =
        { Declaration = declaration
          Arguments = [] }

    /// A generic instance's key: its template's key and its argument type keys in order.
    let instance (template: FunctionKey) (arguments: StableKey list) =
        if not template.Arguments.IsEmpty then
            invalidOp $"generic template '{StableKey.value template.Declaration}' is itself an instance"

        { Declaration = template.Declaration
          Arguments = arguments }

    /// The canonical spelling: the declaration key, then `<a,b,...>` for an instance. Stable keys
    /// contain neither `<`, `>` nor `,`, so the spelling is unambiguous; compare it ordinally.
    let text (key: FunctionKey) =
        match key.Arguments with
        | [] -> StableKey.value key.Declaration
        | arguments ->
            StableKey.value key.Declaration
            + "<"
            + (arguments |> List.map StableKey.value |> String.concat ",")
            + ">"

    /// The full SHA-256 (64 lowercase hex) of the canonical spelling (ruling R5's `fn64`).
    let digest (key: FunctionKey) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text key))).ToLowerInvariant()

    /// The key of a local conformance: an imported one keeps the key its import resolved, a
    /// source one is the catalog's structural conformance head under its declaring module.
    let conformanceKey
        (catalog: SemanticTypeCatalog.Catalog)
        (modulePrefix: ConformanceId -> string)
        (conformance: SemanticConformance)
        =
        match conformance.DeclarationKey with
        | Some imported -> StableKey.create imported
        | None ->
            SemanticTypeCatalog.conformanceKey
                catalog
                (modulePrefix conformance.ConformanceId)
                conformance.InterfaceId
                conformance.TargetTypeId
                conformance.InterfaceArguments
                conformance.Parameters
            |> Ok


    /// The stable key of every interface a bound module's program names: a source interface by its
    /// module, an imported one by the key its import resolved, a builtin by its builtin key
    /// (projection's interface keys). Type keys over associated constants read them.
    let programInterfaceKeys (bound: BoundModule) =
        [ for interface' in bound.Interfaces do
              match Map.tryFind interface'.InterfaceId bound.Modules.Interfaces with
              | Some module' ->
                  yield interface'.InterfaceId, interfacePath (bound.IdentityPackage + "/" + module') interface'.Name
              | None ->
                  match Map.tryFind interface'.InterfaceId bound.ImportedKeys.Interfaces with
                  | Some key -> yield interface'.InterfaceId, key
                  | None -> ()
          for interfaceId, key in BuiltinBoundIdentity.all -> interfaceId, key ]
        |> Map.ofList


    /// The stable type keys of a bound module's nominal declarations: the binder's recorded keys
    /// and the keys of the nominal types it synthesizes without one
    /// (`<package>/<module>/type/<name>`, the binder's declaration rule). Closure environments
    /// and generative domains are keyed from their origins (decision ID1, `keyProgram`).
    let private nominalTypeKeys (bound: BoundModule) =
        let add keys (typeId, key) =
            if Map.containsKey typeId keys then
                keys
            else
                Map.add typeId key keys

        [ for definition in bound.Types @ (bound.TypeTemplates |> List.map _.Definition) do
              // Only nominal declarations: structural and builtin-shaped kinds are keyed by
              // their shape (SemanticTypeCatalog), erased interfaces by their interface.
              match definition.Kind, Map.tryFind definition.TypeId bound.Modules.Types with
              | (StructType | ViewStructType | EnumType | FlagsEnumType | UnionType), Some module' when
                  not (bound.Modules.ClosureEnvironments.ContainsKey definition.TypeId)
                  ->
                  yield
                      definition.TypeId,
                      StableKey.value (
                          StableIdentity.declarationKey bound.IdentityPackage module' "type" definition.Name
                      )
              | _ -> () ]
        |> List.fold add bound.StableTypeKeys

    /// One bound module's key program: the declaration rule's resolvers over a type catalog with
    /// every program type key registered (nominal, then closure environments and generative
    /// domains below their origins' function keys), and the program type keys.
    type private KeyProgram =
        { Resolvers: FunctionKeyResolvers<string>
          Declarations: Map<FunctionId, BoundFunction>
          InterfaceKeys: Map<InterfaceId, StableKey>
          TypeKeys: Map<TypeId, string> }

    let private keyProgram (bound: BoundModule) =
        let package = bound.IdentityPackage

        let prefix kind (table: Map<'Id, string>) (id: 'Id) =
            match Map.tryFind id table with
            | Some module' -> package + "/" + module'
            | None -> invalidOp $"BKI216 no declaring module is recorded for {kind} {id}"

        let stable path =
            StableKey.create path
            |> Result.defaultWith (fun problem -> invalidOp $"function key: {problem}")

        let interfaceKeys = programInterfaceKeys bound |> Map.map (fun _ key -> stable key)

        let templateDefinitions = bound.TypeTemplates |> List.map _.Definition
        let templateIds = templateDefinitions |> List.map _.TypeId |> Set.ofList

        let catalog =
            SemanticTypeCatalog.create
                (templateDefinitions
                 @ (bound.Types
                    |> List.filter (fun definition -> not (templateIds.Contains definition.TypeId))))
                bound.FixedArrays
                bound.TypeConstructors

        let mutable typeKeys = nominalTypeKeys bound

        for KeyValue(identity, key) in typeKeys do
            SemanticTypeCatalog.registerStableTypeKey catalog identity (stable key)

        for KeyValue(identity, key) in interfaceKeys do
            SemanticTypeCatalog.registerStableInterfaceKey catalog identity key

        for application in bound.TypeApplications do
            SemanticTypeCatalog.registerApplication
                catalog
                { TypeId = application.TypeId
                  TemplateTypeId = application.TemplateTypeId
                  Arguments = application.Arguments }

        for argument in bound.ConstantArguments do
            SemanticTypeCatalog.registerConstantArgument catalog argument

        // Conformance keys are computed on first use: only members and keys a function reads.
        let conformances =
            bound.Conformances
            |> List.map (fun conformance -> conformance.ConformanceId, conformance)
            |> Map.ofList

        let conformanceKeys = Dictionary<ConformanceId, StableKey>()

        let resolveConformance conformanceId =
            match conformanceKeys.TryGetValue conformanceId with
            | true, key -> Some(Ok key)
            | _ ->
                Map.tryFind conformanceId conformances
                |> Option.map (fun conformance ->
                    conformanceKey catalog (prefix "conformance" bound.Modules.Conformances) conformance
                    |> Result.map (fun key ->
                        conformanceKeys[conformanceId] <- key
                        key))

        let resolvers: FunctionKeyResolvers<string> =
            { ModulePrefix = prefix "function" bound.Modules.Functions
              TypeKey =
                fun typeId ->
                    match Map.tryFind typeId typeKeys with
                    | Some key -> Ok(stable key)
                    | None -> Ok(SemanticTypeCatalog.stableTypeKey catalog typeId)
              ConformanceKey = resolveConformance
              InterfaceKey = fun interfaceId -> Map.tryFind interfaceId interfaceKeys
              Invariant = id }

        let declarations = generatedDeclarations bound

        let required (result: Result<'Value, string>) =
            result
            |> Result.defaultWith (fun problem -> invalidOp $"function key: {problem}")

        let register typeId key =
            if not (Map.containsKey typeId typeKeys) then
                typeKeys <- Map.add typeId key typeKeys
                SemanticTypeCatalog.registerStableTypeKey catalog typeId (stable key)

        // Closure environments and generative domains are keyed from their origins first (as in
        // projection): an applied conformance may name one of them, while the key of the
        // declaration that holds them never does. Conformance keys read meanwhile are dropped.
        for KeyValue(typeId, origin) in bound.Modules.ClosureEnvironments do
            generatedPath resolvers bound.Interfaces bound.Modules declarations origin
            |> required
            |> StableKey.environment
            |> register typeId

        for result in
            generativeDomainPaths
                id
                (fun declaration ->
                    match Map.tryFind declaration declarations with
                    | Some function' -> ownerPath resolvers bound.Interfaces bound.Modules declarations function'
                    | None -> Error "BKI216 a generative domain has no bound allocating declaration")
                bound do
            required result ||> register

        conformanceKeys.Clear()

        { Resolvers = resolvers
          Declarations = declarations
          InterfaceKeys = interfaceKeys
          TypeKeys = typeKeys }

    /// The stable type keys of a bound module's program: the nominal keys and the keys of closure
    /// environments and generative domains below their origins' function keys (decision ID1).
    /// Instance keys and conformance keys read them.
    let programTypeKeys (bound: BoundModule) = (keyProgram bound).TypeKeys

    /// Adds already-owned keys to one snapshot's function map. Repeated identical claims are
    /// one identity; conflicting claims cannot choose a key by declaration or import order.
    let withFunctionKeys (additions: seq<FunctionId * FunctionKey>) (keys: Map<FunctionId, FunctionKey>) =
        additions
        |> Seq.fold
            (fun keys (functionId, key) ->
                match Map.tryFind functionId keys with
                | None -> Map.add functionId key keys
                | Some previous when previous = key -> keys
                | Some _ -> invalidOp "BKI216 one function identity has conflicting stable keys")
            keys

    /// The key of every local function of a bound module (functions, templates, closure and
    /// defer thunks, and interface slots, which generic interface applications instantiate),
    /// with projection's rule over the binder's recorded type keys: HIR lowering records them on
    /// each body for MIR and native symbols, in libraries and executables alike.
    let localKeys (bound: BoundModule) =
        let program = keyProgram bound

        let stable path =
            StableKey.create path
            |> Result.defaultWith (fun problem -> invalidOp $"function key: {problem}")

        let slots =
            [ for interface' in bound.Interfaces do
                  match Map.tryFind interface'.InterfaceId program.InterfaceKeys with
                  | Some key ->
                      for method' in interface'.Methods ->
                          method'.FunctionId, declared (stable (interfaceMemberPath key method'.Name))
                  | None -> () ]

        bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
        |> List.map (fun function' ->
            function'.FunctionId,
            ownerPath program.Resolvers bound.Interfaces bound.Modules program.Declarations function'
            |> Result.map (stable >> declared)
            |> Result.defaultWith (fun problem -> invalidOp $"function key: {problem}"))
        |> List.append slots
        |> fun keys -> withFunctionKeys keys Map.empty

    /// The complete declaration map transported through HIR to MIR. Imported declarations
    /// already carry projection-owned keys; neither their link symbols nor local dense IDs
    /// are a source of identity. Instances extend this map with their existing FunctionKeys.
    let programFunctionKeys (bound: BoundModule) =
        let imported =
            bound.ImportedFunctions @ bound.ImportedFunctionTemplates
            |> Seq.map (fun function' ->
                let key = StableKey.create function'.DeclarationKey |> Result.defaultWith invalidOp
                function'.FunctionId, declared key)

        withFunctionKeys imported (localKeys bound)
