// What this file is:
// MIR's one program type-key resolver (PERF-IDENTITY-001 ruling R37).
// What it does:
// Resolves the stable key of any type of a MIR program over the program's structural
// substitution catalog, and spells the FunctionKey of a generic instance from its template's
// key and its argument types. MIR lowering keys applications with it; the LLVM backend names
// type-keyed helpers with it.
// Why and how:
// Instance keys and native helper names must not carry dense TypeIds. The catalog's structural
// walker (SemanticTypeCatalog.stableTypeKey) derives the binder's and projection's type keys
// from declared and imported owners; materialization keys the instances it interns over its
// own catalog with the same walker. A type without a derivable key is an invariant failure,
// never a fallback. Building the catalog charges no work: keys are names, not analysis.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

[<RequireQualifiedAccess>]
module MirTypeKeys =
    /// A memoized resolver over one semantic catalog.
    let internal resolver (catalog: SemanticTypeCatalog.Catalog) =
        let keys = Dictionary<TypeId, StableKey>()

        fun typeId ->
            match keys.TryGetValue typeId with
            | true, key -> key
            | _ ->
                let key = SemanticTypeCatalog.stableTypeKey catalog typeId
                keys[typeId] <- key
                key

    /// The type-key resolver of a MIR program, over its structural substitution catalog.
    let ofProgram (builtins: BuiltinTypes) (body: UncheckedMir) : TypeId -> StableKey =
        let _, catalog =
            MirMaterialization.structuralTypeSubstitutionCatalogWithWork ignore builtins (ResizeArray()) body

        resolver catalog.SemanticCatalog

    /// The key of an instance of `template` at `arguments`.
    let instance (resolve: TypeId -> StableKey) (template: FunctionKey) (arguments: TypeId list) =
        FunctionKeys.instance template (arguments |> List.map resolve)
