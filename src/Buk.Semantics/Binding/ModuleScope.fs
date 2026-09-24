// What this file is:
// ModuleScope owns module membership, intra-package imports and module visibility for one package.
// What it does:
// Reads the member modules of a (possibly merged) package tree, admits their imports between
// modules, and answers whether a top-level name resolved at a source range is visible there:
// declared by the same module, imported by it, or a name no module declares or imports.
// Why and how:
// A package is one declaration namespace bound as one unit, so resolution itself stays
// package-wide; module privacy, `internal` and per-module imports are enforced here, keyed by the
// package-space range of each use. A one-module package has nothing to check and pays nothing.
namespace Buk.Semantics

open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

[<RequireQualifiedAccess>]
module internal ModuleScope =
    open BindingModel

    type private Declared =
        { Module: int
          Visibility: DeclarationVisibility
          Range: TextRange }

    type Scope =
        private
            { Tree: SyntaxTree
              Modules: ModuleSyntax array
              Names: string array
              Declared: Map<string, Declared list>
              // Per module: the names it imports from other modules of this package, and the
              // names it imports from dependencies. Only the first can make a package
              // declaration visible; a dependency import never unlocks a package module's name.
              ImportedBy: Set<string> array
              DependencyImportedBy: Set<string> array
              Reported: Dictionary<int * string, Diagnostic> }

    let private moduleName = PackageModules.name

    let private describe (value: ModuleSyntax) =
        if value.File = "" then
            $"module {moduleName value}"
        else
            $"module {moduleName value} ({value.File})"

    let private topLevel (tree: SyntaxTree) =
        [ for function' in tree.Functions do
              match function'.Name with
              | Some name -> yield name.Text, Visibility.ofKeyword function'.Visibility, name.Range
              | None -> ()
          for type' in tree.Types do
              match type'.Name with
              | Some name -> yield name.Text, Visibility.ofKeyword type'.Visibility, name.Range
              | None -> ()
          for alias in tree.TypeAliases do
              match alias.Name with
              | Some name -> yield name.Text, Visibility.ofKeyword alias.Visibility, name.Range
              | None -> ()
          for interface' in tree.Interfaces do
              match interface'.Name with
              | Some name -> yield name.Text, Visibility.ofKeyword interface'.Visibility, name.Range
              | None -> ()
          for constant in tree.Constants do
              match constant.Name with
              | Some name -> yield name.Text, Visibility.ofKeyword constant.Visibility, name.Range
              | None -> () ]

    let private indexAt (modules: ModuleSyntax array) offset =
        modules
        |> Array.tryFindIndex (fun value -> offset >= value.Extent.Start && offset <= TextRange.finish value.Extent)

    let isComposite scope = scope.Modules.Length > 1

    /// True when both ranges lie in the same member module (always true in a one-module package).
    let sameModule scope (left: TextRange) (right: TextRange) =
        not (isComposite scope)
        || indexAt scope.Modules left.Start = indexAt scope.Modules right.Start

    /// Builds the scope and reports module-graph problems: duplicate module names, top-level
    /// names shared by two modules, invalid intra-package imports and FFI shapes that a
    /// multi-module package does not yet admit.
    let create (tree: SyntaxTree) =
        let modules = tree.Modules |> List.toArray
        let names = modules |> Array.map moduleName
        let problems = ResizeArray<Diagnostic>()

        let declared =
            if modules.Length > 1 then
                topLevel tree
                |> List.choose (fun (name, visibility, range) ->
                    indexAt modules range.Start
                    |> Option.map (fun index ->
                        name,
                        { Module = index
                          Visibility = visibility
                          Range = range }))
                |> List.groupBy fst
                |> List.map (fun (name, values) -> name, values |> List.map snd)
                |> Map.ofList
            else
                Map.empty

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

            for KeyValue(name, values) in declared do
                match values |> List.distinctBy _.Module |> List.sortBy _.Range.Start with
                | earlier :: later :: _ ->

                    problems.Add(
                        diagnostic
                            "SEM366"
                            tree
                            later.Range
                            $"top-level name '{name}' is declared by {describe modules[earlier.Module]} and {describe modules[later.Module]}; a package has one top-level namespace"
                    )
                | _ -> ()

            for value in modules do
                for attribute in value.Attributes do
                    problems.Add(
                        diagnostic
                            "SEM365"
                            tree
                            attribute.Range
                            $"module attributes are admitted only in a single-module package ({describe value})"
                    )

            for function' in tree.Functions do
                match
                    function'.Attributes
                    |> List.tryFind (fun attribute -> attribute.Text = "extern")
                with
                | Some token ->
                    problems.Add(
                        diagnostic
                            "SEM365"
                            tree
                            token.Range
                            "extern declarations are admitted only in a single-module package"
                    )
                | None -> ()

        let importedBy = Array.create modules.Length Set.empty
        let dependencyImportedBy = Array.create modules.Length Set.empty

        for index, value in Array.indexed modules do
            for import' in value.Imports do
                let path = import'.Path |> List.map _.Text |> String.concat "."
                let members = import'.Members |> List.map _.Text

                if path = names[index] then
                    problems.Add(diagnostic "SEM361" tree import'.Range $"{describe value} imports itself")
                else
                    match Map.tryFind path packageModules with
                    | None -> dependencyImportedBy[index] <- Set.union dependencyImportedBy[index] (Set.ofList members)
                    | Some target ->
                        importedBy[index] <- Set.union importedBy[index] (Set.ofList members)

                        if members.IsEmpty || import'.Alias.IsSome then
                            problems.Add(
                                diagnostic
                                    "SEM361"
                                    tree
                                    import'.Range
                                    $"an import of package module {path} lists the imported names: import {path}.{{Name}};"
                            )

                        for member' in import'.Members do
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

        { Tree = tree
          Modules = modules
          Names = names
          Declared = declared
          ImportedBy = importedBy
          DependencyImportedBy = dependencyImportedBy
          Reported = Dictionary() },
        problems |> Seq.toList

    // A name resolved at `range` to a top-level declaration or dependency import must be visible
    // in the using module. Each (position, name) is reported once, however often it is resolved.
    let private visibility scope (name: string) (range: TextRange) =
        match indexAt scope.Modules range.Start with
        | None -> None
        | Some using ->
            let current = scope.Modules[using]

            match Map.tryFind name scope.Declared with
            | Some declared when declared |> List.exists (fun value -> value.Module = using) -> None
            | Some(_ :: _) when scope.ImportedBy[using].Contains name -> None
            | Some(owner :: _) when owner.Visibility = PrivateVisibility ->
                Some(
                    diagnostic
                        "SEM363"
                        scope.Tree
                        range
                        $"'{name}' is private to {describe scope.Modules[owner.Module]} and is not visible in {describe current}"
                )
            | Some(owner :: _) ->
                let path = scope.Names[owner.Module]

                Some(
                    diagnostic
                        "SEM363"
                        scope.Tree
                        range
                        $"'{name}' is declared by {describe scope.Modules[owner.Module]}; {describe current} must import it: import {path}.{{{name}}};"
                )
            | _ when
                scope.DependencyImportedBy |> Array.exists (fun names -> names.Contains name)
                && not (scope.DependencyImportedBy[using].Contains name)
                ->
                Some(
                    diagnostic
                        "SEM364"
                        scope.Tree
                        range
                        (let importers =
                            scope.DependencyImportedBy
                            |> Array.indexed
                            |> Array.filter (fun (_, names) -> names.Contains name)
                            |> Array.map (fun (index, _) -> describe scope.Modules[index])
                            |> String.concat ", "

                         $"'{name}' is imported by {importers} but not by {describe current}; each module imports what it uses")
                )
            | _ -> None

    // Problems accumulate here rather than in the binder's error list: speculative resolution
    // may discard binder errors, but a visibility violation must never be dropped.
    let private report scope key (problem: Diagnostic option) =
        problem
        |> Option.iter (fun problem ->
            lock scope.Reported (fun () ->
                if not (scope.Reported.ContainsKey key) then
                    scope.Reported.Add(key, problem)))

    /// Records the visibility problem, if any, for `name` resolved at `range`.
    let check scope (name: string) (range: TextRange) =
        if isComposite scope then
            report scope (range.Start, name) (visibility scope name range)

    /// The visibility problem already recorded at `offset`, if any; a later problem at the same
    /// use (such as the hidden representation of a type whose name is not visible) reuses it.
    let reportedAt scope offset =
        lock scope.Reported (fun () ->
            scope.Reported
            |> Seq.tryFind (fun pair -> fst pair.Key = offset)
            |> Option.map _.Value)

    /// Every recorded visibility problem, once per use site, in source order.
    let reported scope =
        lock scope.Reported (fun () ->
            scope.Reported
            |> Seq.sortBy (fun pair -> pair.Key)
            |> Seq.map _.Value
            |> Seq.toList)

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

    /// A member declared inside a type of another module is visible only when it is `internal`
    /// or `export`; its owner's visibility is checked where the owner is named.
    let checkMember
        scope
        (owner: TextRange)
        (memberVisibility: DeclarationVisibility)
        (name: string)
        (range: TextRange)
        =
        if
            isComposite scope
            && memberVisibility = PrivateVisibility
            && not (sameModule scope owner range)
        then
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
