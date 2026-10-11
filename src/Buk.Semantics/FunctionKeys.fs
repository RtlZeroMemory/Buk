// What this file is:
// The one owner of function stable keys (decision CS-NATIVE2, PERF-IDENTITY-001 ruling R37).
// What it does:
// Spells the declaration key of a bound function (the source identity `.bki` projection
// publishes and native private symbols hash), the key of a generic instance (its template's
// key plus its argument type keys, in order), their canonical text and their SHA-256 digest,
// and computes the keys of every local function of a bound module.
// Why and how:
// A function's identity must not depend on dense IDs, allocation order or offsets, so that an
// edit of one body leaves every other function's key, symbol and product key unchanged.
// Projection, HIR lowering (for executables and libraries alike) and MIR read keys only from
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
/// recorded for a function, the stable key of an owner type, of a local conformance and of an
/// interface.
type FunctionKeyResolvers<'Error> =
    { ModulePrefix: FunctionId -> string
      TypeKey: TypeId -> Result<StableKey, 'Error>
      ConformanceKey: ConformanceId -> StableKey option
      InterfaceKey: InterfaceId -> StableKey option }

[<RequireQualifiedAccess>]
module FunctionKeys =
    /// The key path of a function declared at module level or as a member of an owner type:
    /// `<package>/<module>/function/<name>`, or `<owner type key>/member/<name>`.
    let functionPath (resolvers: FunctionKeyResolvers<'Error>) (function': BoundFunction) =
        match function'.OwnerTypeId with
        // The entry-failure reporters the binder synthesizes for `main` (`$MainReportLook`,
        // `$MainReportTake`, `$MainFailureDischarge`): `$` keeps them apart from source names
        // but is no key character, so they live under their own `entry` kind. Only executables
        // have them; projection never keys one.
        | None when function'.Name.StartsWith('$') ->
            Ok $"{resolvers.ModulePrefix function'.FunctionId}/entry/{function'.Name.Substring 1}"
        | None -> Ok $"{resolvers.ModulePrefix function'.FunctionId}/function/{function'.Name}"
        | Some owner ->
            resolvers.TypeKey owner
            |> Result.map (fun owner -> $"{StableKey.value owner}/member/{function'.Name}")

    /// The declaration key path of a local function: a conformance member under its conformance,
    /// an interface default implementation under its interface (`.` in its name becomes `_`),
    /// anything else by `functionPath`.
    let declarationPath
        (resolvers: FunctionKeyResolvers<'Error>)
        (interfaces: SemanticInterface list)
        (function': BoundFunction)
        =
        match function'.ConformanceId |> Option.bind resolvers.ConformanceKey with
        | Some conformance -> Ok $"{StableKey.value conformance}/member/{function'.Name}"
        | None ->
            interfaces
            |> List.tryPick (fun interface' ->
                interface'.Methods
                |> List.tryPick (fun method' ->
                    if method'.DefaultImplementation = Some function'.FunctionId then
                        resolvers.InterfaceKey interface'.InterfaceId
                        |> Option.map (fun owner ->
                            let name = function'.Name.Replace('.', '_')
                            Ok $"{StableKey.value owner}/default/{name}")
                    else
                        None))
            |> Option.defaultWith (fun () -> functionPath resolvers function')

    /// The key path of a local extern, under its declaring module.
    let externPath (modulePrefix: string) (name: string) = $"{modulePrefix}/ffi/{name}"

    /// The key path of a local interface: `<package>/<module>/interface/<name>`.
    let interfacePath (modulePrefix: string) (name: string) = $"{modulePrefix}/interface/{name}"

    /// The key path of an interface slot.
    let interfaceMemberPath (interfaceKey: StableKey) (name: string) =
        $"{StableKey.value interfaceKey}/member/{name}"

    /// The key path of every generative domain the function applications of a module allocate,
    /// `<package>/<module>/generative/<index>` (the module of the function whose body allocated
    /// it; index over the distinct domains in application order). Projection publishes these
    /// keys and conformance keys over a domain read them.
    let generativeDomainPaths (modulePrefix: TypeId -> string) (applications: SemanticFunctionApplication list) =
        applications
        |> List.choose _.GenerativeDomain
        |> List.distinct
        |> List.mapi (fun index domain -> domain, $"{modulePrefix domain}/generative/{index}")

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

    /// The stable type keys of a bound module's program: the binder's recorded keys, the keys of
    /// the types the binder synthesizes without one (closure environments and their templates:
    /// `<package>/<module>/type/<name>`, the binder's declaration rule) and of the generative
    /// domains its function applications allocate. Instance keys and conformance keys read them.
    let programTypeKeys (bound: BoundModule) =
        let modulePrefix domain =
            match Map.tryFind domain bound.Modules.GenerativeDomains with
            | Some module' -> bound.IdentityPackage + "/" + module'
            | None -> invalidOp $"BKI216 no declaring module is recorded for generative domain {domain}"

        let add keys (typeId, key) =
            if Map.containsKey typeId keys then
                keys
            else
                Map.add typeId key keys

        let synthesized =
            [ for definition in bound.Types @ (bound.TypeTemplates |> List.map _.Definition) do
                  // Only nominal declarations: structural and builtin-shaped kinds are keyed by
                  // their shape (SemanticTypeCatalog), erased interfaces by their interface.
                  match definition.Kind, Map.tryFind definition.TypeId bound.Modules.Types with
                  | (StructType | ViewStructType | EnumType | FlagsEnumType | UnionType), Some module' ->
                      yield
                          definition.TypeId,
                          StableKey.value (
                              StableIdentity.declarationKey bound.IdentityPackage module' "type" definition.Name
                          )
                  | _ -> () ]

        let keys = synthesized |> List.fold add bound.StableTypeKeys

        generativeDomainPaths modulePrefix bound.FunctionApplications
        |> List.fold add keys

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

    /// The key of every local function of a bound module (functions, templates and interface
    /// slots, which generic interface applications instantiate), computed
    /// over the binder's recorded type keys with projection's rule: HIR lowering records them on
    /// each body for MIR and native symbols, in libraries and executables alike.
    let localKeys (bound: BoundModule) =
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

        let typeKeys = programTypeKeys bound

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
            | true, key -> Some key
            | _ ->
                Map.tryFind conformanceId conformances
                |> Option.map (fun conformance ->
                    let key =
                        conformanceKey catalog (prefix "conformance" bound.Modules.Conformances) conformance
                        |> Result.defaultWith (fun problem -> invalidOp $"function key: {problem}")

                    conformanceKeys[conformanceId] <- key
                    key)

        let resolvers: FunctionKeyResolvers<string> =
            { ModulePrefix = prefix "function" bound.Modules.Functions
              TypeKey =
                fun typeId ->
                    match Map.tryFind typeId typeKeys with
                    | Some key -> Ok(stable key)
                    | None -> Ok(SemanticTypeCatalog.stableTypeKey catalog typeId)
              ConformanceKey = resolveConformance
              InterfaceKey = fun interfaceId -> Map.tryFind interfaceId interfaceKeys }

        let slots =
            [ for interface' in bound.Interfaces do
                  match Map.tryFind interface'.InterfaceId interfaceKeys with
                  | Some key ->
                      for method' in interface'.Methods ->
                          method'.FunctionId, declared (stable (interfaceMemberPath key method'.Name))
                  | None -> () ]

        bound.Functions @ (bound.FunctionTemplates |> List.map _.Function)
        |> List.distinctBy _.FunctionId
        |> List.map (fun function' ->
            function'.FunctionId,
            declarationPath resolvers bound.Interfaces function'
            |> Result.map (stable >> declared)
            |> Result.defaultWith (fun problem -> invalidOp $"function key: {problem}"))
        |> List.append slots
        |> Map.ofList
