// What this file is:
// ModuleScope owns module membership, imports, per-module top-level namespaces and module
// visibility for one package.
// What it does:
// Reads the member modules of a (possibly merged) package tree, admits their imports between
// modules, decides what each top-level name means in each member module (its own declaration, a
// package-module import, a dependency import resolved by identity, or the prelude), builds the
// per-module views of the binder's name tables, and reports a use of a name its module does not
// bind (SEM363, SEM364, SEM373) and a name bound twice in one module (SEM370).
// Why and how:
// Every member module has its own top-level namespace (decision M8). A source name resolves
// through the module's own declarations, then the names its imports bind (package modules, then
// dependency modules), then the prelude (decision M10). A dependency declaration enters a
// module's view only as the identity one of that module's own imports resolved (ImportedNames,
// built by the one import owner); a declaration loaded only because a signature, contract,
// conformance or capsule reaches it confers no name and conflicts with nothing. Resolution is
// keyed by (module, name), with the using module taken from the package-space range of each use.
// A name the using module does not bind still resolves to a representative declaration, so the
// use is reported once at its own range as not visible, instead of cascading as unknown.
// Each name table shares one persistent unbound view; modules override only the names their
// declarations, imports or prelude claim. Synthesized uses retain the distinct raw first row.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ModuleScope =
    open BindingModel

    type private Declared =
        { Module: int
          // What the declaration is (function, type, alias, interface, constant), for messages.
          Kind: string
          Visibility: DeclarationVisibility
          Range: TextRange }

    type Scope =
        private
            { Tree: SyntaxTree
              Modules: ModuleSyntax array
              Names: string array
              // Every top-level declaration of every member module, in source order.
              Declared: Map<string, Declared list>
              // Per module: the names it imports from other modules of this package (with the
              // declaring module), and the names it imports from dependencies (with the identity
              // each import resolved, when the binder was given it).
              PackageImports: Map<string, int> array
              DependencyImports: Map<string, ImportedName option> array
              ClaimedNames: Set<string> array
              Imported: ImportedNames
              // Keyed by the use position (an empty range, so a kept body product's replay moves
              // it with the body) and the name.
              Reported: LayerMap<TextRange * string, Diagnostic> }

    /// One binder name table seen from each member module. `Fallback` serves a use outside every
    /// member (a compiler-synthesized declaration): the first declaration of each name.
    type View<'T> =
        private
            { PerModule: Map<string, 'T> array
              Fallback: Map<string, 'T> }

    let private moduleName = PackageModules.name

    let private describe (value: ModuleSyntax) =
        if value.File = "" then
            $"module {moduleName value}"
        else
            $"module {moduleName value} ({value.File})"

    let private topLevel (tree: SyntaxTree) =
        [ for function' in tree.Functions do
              match function'.Name with
              | Some name -> yield name.Text, "function", Visibility.ofKeyword function'.Visibility, name.Range
              | None -> ()
          for type' in tree.Types do
              match type'.Name with
              | Some name -> yield name.Text, "type", Visibility.ofKeyword type'.Visibility, name.Range
              | None -> ()
          for alias in tree.TypeAliases do
              match alias.Name with
              | Some name -> yield name.Text, "type alias", Visibility.ofKeyword alias.Visibility, name.Range
              | None -> ()
          for interface' in tree.Interfaces do
              match interface'.Name with
              | Some name -> yield name.Text, "interface", Visibility.ofKeyword interface'.Visibility, name.Range
              | None -> ()
          for constant in tree.Constants do
              match constant.Name with
              | Some name -> yield name.Text, "constant", Visibility.ofKeyword constant.Visibility, name.Range
              | None -> () ]

    let private importedKind =
        function
        | ImportedName.Type _ -> "type"
        | ImportedName.Interface _ -> "interface"
        | ImportedName.Function _ -> "function"
        | ImportedName.Alias _ -> "type alias"
        | ImportedName.Constant _ -> "constant"

    let private indexAt (modules: ModuleSyntax array) offset =
        if modules.Length = 1 then
            Some 0
        else
            modules
            |> Array.tryFindIndex (fun value -> offset >= value.Extent.Start && offset <= TextRange.finish value.Extent)

    let isComposite scope = scope.Modules.Length > 1

    /// The member module containing `range`, with its file, for messages.
    let describeAt scope (range: TextRange) =
        match indexAt scope.Modules range.Start with
        | Some index -> describe scope.Modules[index]
        | None -> "the package"

    /// The index of the member module containing `range` (always 0 in a one-module package), or
    /// None for a range outside every member.
    let moduleAt scope (range: TextRange) = indexAt scope.Modules range.Start

    /// The index of the member module that declares a syntax node at `range`; a declaration
    /// outside every member is an invariant failure, never a guess.
    let declaringModule scope (range: TextRange) =
        match indexAt scope.Modules range.Start with
        | Some index -> index
        | None -> invalidOp $"no member module contains source offset {range.Start}"

    /// True when both ranges lie in the same member module (always true in a one-module package).
    let sameModule scope (left: TextRange) (right: TextRange) =
        not (isComposite scope)
        || indexAt scope.Modules left.Start = indexAt scope.Modules right.Start

    // The binding of `name` in module `using`, decided once across every table: its own
    // declaration (of any kind), else the package module it imports the name from, else the
    // dependency declaration its import resolved, else the prelude. A table in which that binding
    // has no entry has no entry for the use: another declaration never stands in for the using
    // module's own binding.
    type private Binding =
        | Own
        | FromModule of int
        | FromDependency of ImportedName option
        | Prelude of ImportedName
        | Unbound

    let private binding scope (using: int) (name: string) =
        match Map.tryFind name scope.Declared with
        | Some declared when declared |> List.exists (fun value -> value.Module = using) -> Own
        | _ ->
            match Map.tryFind name scope.PackageImports[using] with
            | Some target -> FromModule target
            | None ->
                match Map.tryFind name scope.DependencyImports[using] with
                | Some imported -> FromDependency imported
                | None ->
                    match Map.tryFind name scope.Imported.Prelude with
                    | Some imported -> Prelude imported
                    | None -> Unbound

    /// Whether `name` is bound in the module at `range` by an import from a dependency that
    /// resolved to the type `typeId`. A loaded identity no import names (a non-exported type
    /// reached through an exported function) never counts, however it appears in a view's
    /// representatives.
    let importsType scope (range: TextRange) (name: string) typeId =
        match moduleAt scope range with
        | Some using ->
            match binding scope using name with
            | FromDependency(Some(ImportedName.Type imported)) -> imported = typeId
            | _ -> false
        | None -> false

    let private selectUnbound scope name candidates =
        let visible =
            Map.tryFind name scope.Declared
            |> Option.defaultValue []
            |> List.filter (fun value -> value.Visibility <> PrivateVisibility)
            |> List.map _.Module

        candidates
        |> List.tryFind (fun candidate -> visible |> List.contains candidate)
        |> Option.orElse (List.tryHead candidates)

    // Among the member modules that declare `name` in one table (`candidates`, in source order),
    // the one a use in module `using` names. A name `using` does not bind at all is not visible
    // there; a candidate (a non-private one first) is returned so resolution proceeds and the
    // visibility check reports the use once.
    let private select scope (using: int) (name: string) (candidates: int list) =
        match binding scope using name with
        | Own ->
            if candidates |> List.contains using then
                Some using
            else
                None
        | FromModule target ->
            if candidates |> List.contains target then
                Some target
            else
                None
        | FromDependency _
        | Prelude _ -> None
        | Unbound -> selectUnbound scope name candidates

    /// Builds the per-module view of one name table from its entries (name, declaration range,
    /// value), each belonging to the member module that contains its range.
    let view scope (entries: (string * TextRange * 'T) seq) : View<'T> =
        let grouped =
            entries
            |> Seq.choose (fun (name, range, value) ->
                indexAt scope.Modules range.Start
                |> Option.map (fun index -> name, (index, value)))
            |> Seq.groupBy fst
            |> Seq.map (fun (name, values) ->
                // One value per module: a duplicate within a module is diagnosed by its owner.
                name, values |> Seq.map snd |> Seq.distinctBy fst |> Seq.toList)
            |> Seq.toList

        let byName = Map.ofList grouped

        let unbound =
            grouped
            |> List.choose (fun (name, values) ->
                selectUnbound scope name (values |> List.map fst)
                |> Option.map (fun index -> name, values |> List.find (fst >> (=) index) |> snd))
            |> Map.ofList

        // All unclaimed names have the same representative in every module.
        // Persistent updates preserve that shared base instead of rebuilding the
        // whole catalog per module. Every kind claims its name: a wrong-kind own
        // declaration or unresolved import must remove the representative.
        let perModule =
            scope.ClaimedNames
            |> Array.mapi (fun using names ->
                names
                |> Set.fold
                    (fun table name ->
                        match Map.tryFind name byName with
                        | None -> table
                        | Some values ->
                            match select scope using name (values |> List.map fst) with
                            | Some index -> Map.add name (values |> List.find (fst >> (=) index) |> snd) table
                            | None -> Map.remove name table)
                    unbound)

        { PerModule = perModule
          Fallback = grouped |> List.map (fun (name, values) -> name, snd values.Head) |> Map.ofList }

    /// Adds the dependency declarations of one table to a local view; `pick` maps a dependency
    /// identity to this table's entry (None for another kind). A module sees the identity its own
    /// import of the name resolved, or a prelude name it does not bind otherwise. A name the
    /// module does not bind at all keeps a representative loaded declaration so resolution proceeds
    /// and the visibility check reports the use (SEM364 or SEM373).
    let withImported scope (pick: ImportedName -> 'T option) (table: View<'T>) : View<'T> =
        let add name value state =
            if Map.containsKey name state then
                state
            else
                match value with
                | Some value -> Map.add name value state
                | None -> state

        // A dependency name no module-local binding claims: an identity some module imports, else
        // an unnamed loaded identity.
        let representatives =
            scope.DependencyImports
            |> Seq.collect Map.toSeq
            |> Seq.choose (fun (name, imported) -> imported |> Option.map (fun imported -> name, imported))
            |> Seq.append (Map.toSeq scope.Imported.Unnamed)
            |> Seq.choose (fun (name, imported) -> pick imported |> Option.map (fun value -> name, value))
            |> Seq.distinctBy fst
            |> Seq.toList

        let under using (local: Map<string, 'T>) =
            let bound =
                scope.DependencyImports[using]
                |> Map.fold
                    (fun state name imported ->
                        match binding scope using name with
                        | FromDependency _ -> add name (imported |> Option.bind pick) state
                        | _ -> state)
                    local

            let preluded =
                scope.Imported.Prelude
                |> Map.fold
                    (fun state name imported ->
                        match binding scope using name with
                        | Prelude _ -> add name (pick imported) state
                        | _ -> state)
                    bound

            representatives
            |> List.fold
                (fun state (name, value) ->
                    match binding scope using name with
                    | Unbound -> add name (Some value) state
                    | _ -> state)
                preluded

        { PerModule = table.PerModule |> Array.mapi under
          Fallback =
            Seq.append
                (scope.Imported.Prelude
                 |> Map.toSeq
                 |> Seq.choose (fun (name, imported) -> pick imported |> Option.map (fun value -> name, value)))
                representatives
            |> Seq.fold (fun state (name, value) -> add name (Some value) state) table.Fallback }

    /// The table as seen by a use at `range`; a synthesized use (no source) sees the fallback.
    let at scope (table: View<'T>) (range: TextRange) =
        if SyntheticOrigin.isSynthetic range then
            table.Fallback
        else
            match indexAt scope.Modules range.Start with
            | Some index -> table.PerModule[index]
            | None -> table.Fallback

    // Prepare after all imports finish. Traverse declarations once across every
    // kind; each module then retains only its actual claims plus the shared prelude.
    let private claimedNames
        (declared: Map<string, Declared list>)
        (packages: Map<string, int> array)
        (dependencies: Map<string, ImportedName option> array)
        (imported: ImportedNames)
        =
        let prelude = imported.Prelude |> Map.keys |> Set.ofSeq

        let names =
            Array.init packages.Length (fun index ->
                Seq.append (Map.keys packages[index]) (Map.keys dependencies[index])
                |> Set.ofSeq
                |> Set.union prelude)

        for KeyValue(name, values) in declared do
            for value in values do
                names[value.Module] <- Set.add name names[value.Module]

        names

    /// Builds the scope and reports module-graph problems: duplicate module names, invalid
    /// intra-package imports and names bound twice in one module (SEM370).
    let create (layers: LayerScope) (tree: SyntaxTree) (imported: ImportedNames) =
        let modules = tree.Modules |> List.toArray
        let names = modules |> Array.map moduleName
        let problems = ResizeArray<Diagnostic>()

        let declared =
            topLevel tree
            |> List.choose (fun (name, kind, visibility, range) ->
                indexAt modules range.Start
                |> Option.map (fun index ->
                    name,
                    { Module = index
                      Kind = kind
                      Visibility = visibility
                      Range = range }))
            |> List.groupBy fst
            |> List.map (fun (name, values) -> name, values |> List.map snd |> List.sortBy _.Range.Start)
            |> Map.ofList

        let ownDeclaration index name =
            Map.tryFind name declared
            |> Option.bind (List.tryFind (fun value -> value.Module = index))

        let packageModules =
            names
            |> Array.indexed
            |> Array.map (fun (index, name) -> name, index)
            |> Map.ofArray

        if modules.Length > 1 then
            let seen = Dictionary<string, int>()

            for index, value in Array.indexed modules do
                match value.Path with
                | [] -> ()
                | first :: _ ->
                    let last = List.last value.Path

                    let range =
                        TextRange.create first.Range.Start (TextRange.finish last.Range - first.Range.Start)

                    match seen.TryGetValue names[index] with
                    | true, previous ->
                        problems.Add(
                            diagnostic
                                "SEM360"
                                tree
                                range
                                $"{describe value} repeats the module name of {describe modules[previous]}; module names are unique within a package"
                        )
                    | _ -> seen.Add(names[index], index)

        // Two own declarations of one name in one module, of any kinds: the module name view is
        // the one owner of every top-level name bound twice in a module (decision MN7).
        for KeyValue(name, values) in declared do
            for _, inModule in values |> List.groupBy _.Module do
                match inModule |> List.sortBy _.Range.Start with
                | first :: rest ->
                    for later in rest do
                        problems.Add(
                            { diagnostic
                                  "SEM370"
                                  tree
                                  later.Range
                                  $"{describe modules[later.Module]} binds '{name}' twice: {first.Kind} '{name}' and {later.Kind} '{name}'; a module binds each top-level name once" with
                                Related =
                                    [ { Span = first.Range
                                        Label = "the other binding of this name is here" } ] }
                        )
                | [] -> ()

        let packageImports = Array.create modules.Length Map.empty
        let dependencyImports = Array.create modules.Length Map.empty

        let twice (member': Token) (declaration: TextRange option) message =
            problems.Add(
                { diagnostic "SEM370" tree member'.Range message with
                    Related =
                        declaration
                        |> Option.map (fun range ->
                            { Span = range
                              Label = "the other binding of this name is here" })
                        |> Option.toList }
            )

        for index, value in Array.indexed modules do
            let resolved =
                Map.tryFind names[index] imported.Modules |> Option.defaultValue Map.empty

            // Each name this module binds through an import: the import member that binds it and
            // what it names, for the second import of the same name.
            let bound = Dictionary<string, Token * string>()

            for import' in value.Imports do
                let path = import'.Path |> List.map _.Text |> String.concat "."
                let members = import'.Members

                if path = names[index] then
                    problems.Add(diagnostic "SEM361" tree import'.Range $"{describe value} imports itself")
                else
                    let target = Map.tryFind path packageModules

                    match target with
                    | None -> ()
                    | Some target ->
                        if members.IsEmpty || import'.Alias.IsSome then
                            problems.Add(
                                diagnostic
                                    "SEM361"
                                    tree
                                    import'.Range
                                    $"an import of package module {path} lists the imported names: import {path}.{{Name}};"
                            )

                        for member' in members do
                            let owned =
                                Map.tryFind member'.Text declared
                                |> Option.defaultValue []
                                |> List.tryFind (fun candidate -> candidate.Module = target)

                            match owned with
                            | None ->
                                problems.Add(
                                    diagnostic
                                        "SEM361"
                                        tree
                                        member'.Range
                                        $"{describe modules[target]} does not declare '{member'.Text}'"
                                )
                            | Some owned when owned.Visibility = PrivateVisibility ->
                                problems.Add(
                                    diagnostic
                                        "SEM362"
                                        tree
                                        member'.Range
                                        $"'{member'.Text}' is private to {describe modules[target]}; {describe value} cannot import it (declare it `internal` or `export`)"
                                )
                            | Some _ -> ()

                    // What this import member binds: the kind of declaration it names (when known)
                    // and where it comes from.
                    let binding name =
                        match target with
                        | Some target ->
                            let kind =
                                Map.tryFind name declared
                                |> Option.bind (List.tryFind (fun candidate -> candidate.Module = target))
                                |> Option.map _.Kind
                                |> Option.defaultValue "declaration"

                            $"{kind} '{name}' imported from {describe modules[target]}"
                        | None ->
                            let kind =
                                Map.tryFind name resolved
                                |> Option.map importedKind
                                |> Option.defaultValue "declaration"

                            $"{kind} '{name}' imported from dependency module {path}"

                    // One module binds each top-level name once: its own declaration, or one import.
                    for member' in members do
                        let name = member'.Text

                        match bound.TryGetValue name, ownDeclaration index name with
                        | (true, (previous, previousBinding)), _ ->
                            twice
                                member'
                                (Some previous.Range)
                                $"{describe value} binds '{name}' twice: {previousBinding} and {binding name}; a module binds each top-level name once"
                        | _, Some own ->
                            twice
                                member'
                                (Some own.Range)
                                $"{describe value} binds '{name}' twice: {own.Kind} '{name}' declared in {describe value} and {binding name}; a module binds each top-level name once"
                        | _ ->
                            bound.Add(name, (member', binding name))

                            match target with
                            | Some target -> packageImports[index] <- Map.add name target packageImports[index]
                            | None ->
                                dependencyImports[index] <-
                                    Map.add name (Map.tryFind name resolved) dependencyImports[index]

        { Tree = tree
          Modules = modules
          Names = names
          Declared = declared
          PackageImports = packageImports
          DependencyImports = dependencyImports
          ClaimedNames = claimedNames declared packageImports dependencyImports imported
          Imported = imported
          Reported = LayerMap<TextRange * string, Diagnostic>(layers).Unjournaled() },
        problems |> Seq.toList

    // The module namespace has one top-level binding per spelling. When the sole
    // explicit claim is exactly its authenticated prelude identity, deleting that
    // claim leaves the same identity beneath every local scope. User declarations
    // and package imports do not satisfy this proof.
    let redundantPreludeImports scope =
        scope.Modules
        |> Array.mapi (fun index module' ->
            module'.Imports
            |> List.choose (fun import' ->
                let redundant (member': Token) =
                    (member'.Text = "Option" || member'.Text = "Result")
                    && (match binding scope index member'.Text, Map.tryFind member'.Text scope.Imported.Prelude with
                        | FromDependency(Some actual), Some expected -> actual = expected
                        | _ -> false)

                let remaining = import'.Members |> List.filter (redundant >> not)

                if remaining.Length = import'.Members.Length then
                    None
                else
                    let replacement =
                        if remaining.IsEmpty then
                            ""
                        else
                            let path = import'.Path |> List.map _.Text |> String.concat "."
                            let members = remaining |> List.map _.Text |> String.concat ", "
                            $"import {path}.{{{members}}};"

                    Some
                        { Id = "CAN011"
                          Range = import'.Range
                          Applicability = MachineApplicable
                          Replacement = replacement
                          Message = "omit redundant authenticated prelude imports"
                          Facts = [ "proof", "identical-module-resolution" ] }))
        |> Array.toList
        |> List.concat

    // Why a loaded dependency declaration is not nameable in `current`, with what would make it so.
    let private notImported scope (current: ModuleSyntax) (name: string) =
        let loaded = Map.tryFind name scope.Imported.Loaded |> Option.defaultValue []

        let remedy =
            match loaded |> List.tryFind (fun value -> value.Direct && value.Exported) with
            | Some value -> $"import it: import {value.Module}.{{{name}}};"
            | None ->
                match loaded |> List.tryFind _.Direct with
                | Some value ->
                    $"it is private or internal to package '{value.Package}' (module {value.Module}), so no import can name it"
                | None ->
                    match loaded with
                    | value :: _ ->
                        $"it is declared by package '{value.Package}', which is not a dependency of this package; add that package to [dependencies] and import it"
                    | [] -> "import it from the dependency module that exports it"

        $"'{name}' is not imported by {describe current}; {remedy}"

    // A name resolved at `range` to a top-level declaration or dependency declaration must be
    // bound in the using module. Each (position, name) is reported once, however often it is
    // resolved.
    let private visibility scope (name: string) (range: TextRange) =
        match indexAt scope.Modules range.Start with
        | None -> None
        | Some using ->
            let current = scope.Modules[using]

            // A non-private declaration is the one to suggest importing.
            let owner =
                Map.tryFind name scope.Declared
                |> Option.map (fun declared ->
                    declared
                    |> List.tryFind (fun value -> value.Visibility <> PrivateVisibility)
                    |> Option.defaultValue declared.Head)

            match binding scope using name, owner with
            | (Own | FromModule _ | FromDependency _ | Prelude _), _ -> None
            | Unbound, Some owner when owner.Visibility = PrivateVisibility ->
                Some(
                    diagnostic
                        "SEM363"
                        scope.Tree
                        range
                        $"'{name}' is private to {describe scope.Modules[owner.Module]} and is not visible in {describe current}"
                )
            | Unbound, Some owner ->
                let path = scope.Names[owner.Module]

                Some(
                    diagnostic
                        "SEM363"
                        scope.Tree
                        range
                        $"'{name}' is declared by {describe scope.Modules[owner.Module]}; {describe current} must import it: import {path}.{{{name}}};"
                )
            | Unbound, None when scope.DependencyImports |> Array.exists (fun names -> names.ContainsKey name) ->
                Some(
                    diagnostic
                        "SEM364"
                        scope.Tree
                        range
                        (let importers =
                            scope.DependencyImports
                            |> Array.indexed
                            |> Array.filter (fun (_, names) -> names.ContainsKey name)
                            |> Array.map (fun (index, _) -> describe scope.Modules[index])
                            |> String.concat ", "

                         $"'{name}' is imported by {importers} but not by {describe current}; each module imports what it uses")
                )
            | Unbound, None when scope.Imported.Unnamed.ContainsKey name ->
                Some(diagnostic "SEM373" scope.Tree range (notImported scope current name))
            | Unbound, None -> None

    // Problems accumulate here rather than in the binder's error list: speculative resolution
    // may discard binder errors, but a visibility violation must never be dropped.
    // The store is unjournaled for that reason, and logged, so a replayed body reports again.
    let private report scope (position: int, name: string) (problem: Diagnostic option) =
        problem
        |> Option.iter (fun problem ->
            lock scope.Reported (fun () -> scope.Reported.Offer(({ Start = position; Length = 0 }, name), problem)))

    /// True when the module of a use at `range` binds `name` itself: its own declaration of any
    /// kind, or an import. The prelude and an unbound name do not count, so a builtin prelude
    /// name (a bound predicate) applies exactly where no module binding shadows it.
    let bindsName scope (name: string) (range: TextRange) =
        let bound using =
            match binding scope using name with
            | Own
            | FromModule _
            | FromDependency _ -> true
            | Prelude _
            | Unbound -> false

        if SyntheticOrigin.isSynthetic range then
            false
        else
            match indexAt scope.Modules range.Start with
            | Some using -> bound using
            | None -> false

    /// Records the visibility problem, if any, for `name` resolved at `range`.
    let check scope (name: string) (range: TextRange) =
        if not (SyntheticOrigin.isSynthetic range) then
            report scope (range.Start, name) (visibility scope name range)

    /// The visibility problem already recorded at `offset`, if any; a later problem at the same
    /// use (such as the hidden representation of a type whose name is not visible) reuses it.
    let reportedAt scope offset =
        lock scope.Reported (fun () ->
            scope.Reported
            |> Seq.tryFind (fun pair -> (fst pair.Key).Start = offset)
            |> Option.map _.Value)

    /// Every recorded visibility problem, once per use site, in source order.
    let reported scope =
        lock scope.Reported (fun () ->
            scope.Reported
            |> Seq.sortBy (fun pair -> pair.Key)
            |> Seq.map _.Value
            |> Seq.toList)

    /// The worker-private scope (T5.2): the membership and name views are immutable and
    /// shared; only the reported-problems store is replaced by its fork counterpart, so a
    /// private binding records its visibility problems as logged writes the merge replays.
    /// Both routes into the store (the declaration state and `DeclarationIndex.Names`)
    /// must name this one forked scope.
    let fork (layers: LayerScope) (scope: Scope) : Scope =
        { scope with
            Reported = layers.Forked scope.Reported }

    /// The representation (fields, cases, construction, patterns) of a module-private type used
    /// from another module; names both files.
    let representationDiagnostic scope (typeName: string) (owner: TextRange) (range: TextRange) =
        let describeAt (offset: int) fallback =
            indexAt scope.Modules offset
            |> Option.map (fun index -> describe scope.Modules[index])
            |> Option.defaultValue fallback

        let declaring = describeAt owner.Start "its module"
        let using = describeAt range.Start "this module"

        diagnostic
            "SEM369"
            scope.Tree
            range
            $"the representation of '{typeName}' is private to {declaring} and is not visible in {using}"

    /// Whether a member declared at `owner` with `memberVisibility` is visible to a use at
    /// `range`: a private member only in its own module.
    let memberVisible scope (owner: TextRange) (memberVisibility: DeclarationVisibility) (range: TextRange) =
        not (
            isComposite scope
            && memberVisibility = PrivateVisibility
            && not (sameModule scope owner range)
        )

    /// A member declared inside a type of another module is visible only when it is `internal`
    /// or `export`; its owner's visibility is checked where the owner is named.
    let checkMember
        scope
        (owner: TextRange)
        (memberVisibility: DeclarationVisibility)
        (name: string)
        (range: TextRange)
        =
        if not (memberVisible scope owner memberVisibility range) then
            let describeAt (offset: int) fallback =
                indexAt scope.Modules offset
                |> Option.map (fun index -> describe scope.Modules[index])
                |> Option.defaultValue fallback

            let declaring = describeAt owner.Start "its module"
            let using = describeAt range.Start "this module"

            diagnostic
                "SEM363"
                scope.Tree
                range
                $"member '{name}' is private to {declaring} and is not visible in {using}"
            |> Some
            |> report scope (range.Start, name)
