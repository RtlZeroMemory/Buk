// What this file is:
// DependencyImports, the one owner of which dependency declarations a package's imports name.
// What it does:
// Resolves every import path of a package's member modules exactly once, among the package's own
// modules and its direct dependencies' exported modules (SEM211 for none, SEM367 for several; a
// dependency module that exports nothing is still found when nothing else has its path). Each
// member of an import that a dependency owns selects the exported, non-member declaration of
// exactly that module (SEM212 otherwise). The result is the declarations each dependency must
// supply and, per importing member module, the declaration key each imported name resolved to.
// It also computes the package's member demand (memberDemand, decision MR6): the member names
// its source writes after a dot, which admit dependency conformances through their index.
// Why and how:
// Source builds (PackageCompilation) and the published source-free host both select here, from
// the consumer's own `import` statements; no caller lists names out of band (decision MD6). The
// per-module keys are the only route by which a dependency declaration becomes a source name
// (decision M10): the binder gives a module the identity its own import resolved, so two modules
// may import different declarations under one name, and a declaration loaded only because a
// signature, contract or capsule reaches it stays nameless. Two imports of one name into one module
// are the binder's SEM370.
namespace Buk.Compiler

open System
open Buk.Base
open Buk.Semantics
open Buk.SourceSyntax

module internal DependencyImports =
    /// One direct dependency as import resolution sees it.
    type Dependency =
        { Package: string
          // Its projected public declarations.
          Contracts: DeclarationContract list
          // Every module path it has, from its projected module list (decision MN9), so a build and
          // a source-free consumer resolve the same paths. A module without exports resolves an
          // import path only as a last resort.
          Modules: string list
          // Declarations it supplies whatever the imports name (compilerKnownKeys).
          CompilerKnown: StableKey list
          // Why a module of it does not export a member, for SEM212.
          Unexported: string -> Token -> string }

    /// What a package's imports select: the declarations each dependency supplies, and the names
    /// they bind per importing member module.
    type Selection =
        { Required: Map<string, StableKey list>
          Names: ImportedNameSelection }

    /// The compiler-known declarations a dependency supplies whatever the imports name: the prelude
    /// every module names without an import, the authenticated Option, Result and Never.
    let compilerKnown =
        [ BuiltinProtocolIdentity.Option
          BuiltinProtocolIdentity.Result
          BuiltinProtocolIdentity.Never ]

    /// The authenticated types whose values the compiler produces from syntax that names no
    /// type: a range expression's Range or RangeInclusive and a range iteration's RangeIter
    /// (decision MN8). The dependency that owns one supplies it whatever the imports name; it
    /// stays nameless (decision M10).
    let producedTypes = [ RangeType; RangeInclusiveType; RangeIterType ]

    /// Interpolation constructs source-owned products without adding names to
    /// the module's import scope. Both source and published consumers request
    /// these same exact keys, authenticated through their existing route.
    let interpolationTypes (tree: SyntaxTree) =
        let has kind =
            tree.Lexemes
            |> Array.exists (function
                | Token token -> token.Kind = kind
                | Trivia _ -> false)

        if has InterpolationStart then
            [ FormatValueType
              FormatPairType
              if has InterpolationSpec then
                  FormatSpecValueType ]
        else
            []

    /// A dependency's compiler-known declarations: the prelude, each authenticated by the caller's
    /// route, and each produced type it declares under an authenticated key: the range types
    /// always, and the formatting products when the package's own source interpolates.
    let compilerKnownKeys
        (authenticate: BuiltinProtocolIdentity -> StableKey option)
        (authenticatedTypeKeys: Set<StableKey>)
        (contracts: DeclarationContract list)
        (tree: SyntaxTree)
        =
        let produced identity =
            let key = AuthenticatedTypeIdentity.stableKey identity

            contracts
            |> List.tryPick (fun contract ->
                if
                    StableKey.value contract.DeclarationKey = key
                    && authenticatedTypeKeys.Contains contract.DeclarationKey
                then
                    Some contract.DeclarationKey
                else
                    None)

        (compilerKnown |> List.choose authenticate)
        @ (producedTypes @ interpolationTypes tree |> List.choose produced)

    /// The module paths of a dependency's projected module list (`<package>/<module>` keys).
    let projectedModules (package: string) (modules: StableKey list) =
        let prefix = package + "/"

        modules
        |> List.choose (fun key ->
            let value = StableKey.value key

            if value.StartsWith(prefix, StringComparison.Ordinal) then
                Some(value.Substring prefix.Length)
            else
                None)

    let pathText (import': ImportSyntax) =
        import'.Path |> List.map _.Text |> String.concat "."

    let modulePathText (module': ModuleSyntax) =
        module'.Path |> List.map _.Text |> String.concat "."

    let private problem fileId id (range: TextRange) message =
        { Id = id
          Category = Semantic
          Stage = "import"
          FileId = fileId
          Range = Some range
          Message = message
          Related = []
          Fixes = []
          Notes = [] }

    /// The member demand of a package (decision MR6): every name its tokens write after a dot
    /// (`value.M`, `Type.M`, `I.M`, and `Type.C` for an associated constant), plus the members a
    /// `for` loop's expansion calls (ForLoopMembers) when the package has a `for`. Together they
    /// bound every member lookup the binder makes by name. A static call on a builtin type
    /// (`i32.M`, the builtin name not itself after a dot) names its head too. It is read from
    /// the syntax tree's tokens, so comments and string contents never widen it; field names
    /// and path segments only widen it harmlessly.
    let private hasFallibleMain (tree: SyntaxTree) =
        tree.Functions
        |> List.exists (fun function' ->
            (function'.Name |> Option.exists (fun name -> name.Text = "Main"))
            && function'.FailureType.IsSome)

    let startupKeys (tree: SyntaxTree) (authenticatedKeys: Set<StableKey>) (declarations: DeclarationContract list) =
        if hasFallibleMain tree then
            [ AuthenticatedProtocolIdentity.stableKey DisplayFormatProtocol
              AuthenticatedProtocolIdentity.stableKey TextWriterProtocol
              AuthenticatedTypeIdentity.stableKey ErrorOutputType ]
            |> List.choose (StableKey.create >> Result.toOption)
            |> List.filter (fun key ->
                authenticatedKeys.Contains key
                && declarations
                   |> List.exists (fun declaration -> declaration.DeclarationKey = key))
        else
            []

    let memberDemand (tree: SyntaxTree) =
        let tokens =
            tree.Lexemes
            |> Array.choose (function
                | Token token -> Some token
                | Trivia _ -> None)

        let builtinHead index =
            if index < 1 || tokens[index - 1].Kind <> Identifier then
                None
            elif index >= 2 && tokens[index - 2].Kind = Dot then
                None
            else
                BuiltinTypeIdentity.tryParse tokens[index - 1].Text

        let names = System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)

        let builtinStatic =
            System.Collections.Generic.HashSet<BuiltinTypeIdentity * string>()

        for index in 1 .. tokens.Length - 1 do
            if tokens[index - 1].Kind = Dot && tokens[index].Kind = Identifier then
                match builtinHead (index - 1) with
                | Some head -> builtinStatic.Add((head, tokens[index].Text)) |> ignore
                | None -> names.Add tokens[index].Text |> ignore

        // Startup calls ordinary canonical formatting members without source imports.
        if hasFallibleMain tree then
            names.Add "Display" |> ignore
            names.Add "Write" |> ignore

        // A `for` loop's expansion calls members the source never writes.
        if tokens |> Array.exists (fun token -> token.Kind = ForKeyword) then
            for name in ForLoopMembers.all do
                names.Add name |> ignore

        if tokens |> Array.exists (fun token -> token.Kind = InterpolationStart) then
            names.Add "Display" |> ignore

        { Names = Set.ofSeq names
          BuiltinStatic = Set.ofSeq builtinStatic }

    /// Resolves the imports of `tree`, the package `localPackage`, against its direct
    /// `dependencies`; every problem is reported at its import or import member.
    let select fileId (tree: SyntaxTree) (localPackage: string) (dependencies: Dependency list) =
        let candidates entries =
            entries
            |> List.distinct
            |> List.groupBy fst
            |> Map.ofList
            |> Map.map (fun _ values -> values |> List.map snd)

        let exportedModules (dependency: Dependency) =
            let prefix = dependency.Package + "/"

            dependency.Contracts
            |> List.choose (fun contract ->
                let key = StableKey.value contract.ModuleKey

                if key.StartsWith(prefix, StringComparison.Ordinal) then
                    Some(key.Substring prefix.Length, dependency.Package)
                else
                    None)

        let visible =
            (dependencies |> List.collect exportedModules)
            @ (tree.Modules |> List.map (fun module' -> modulePathText module', localPackage))
            |> candidates

        // A dependency module without exports is still a module: an import of it that nothing
        // else claims is served by that dependency, which reports what it does not export.
        let unexported =
            dependencies
            |> List.collect (fun dependency -> dependency.Modules |> List.map (fun path -> path, dependency.Package))
            |> candidates

        let owning path =
            match Map.tryFind path visible with
            | Some owners -> owners
            | None -> Map.tryFind path unexported |> Option.defaultValue []

        let pathProblems =
            tree.Imports
            |> List.choose (fun import' ->
                let path = pathText import'

                match owning path with
                | [] ->
                    Some(
                        problem
                            fileId
                            "SEM211"
                            import'.Range
                            "import path does not name a module of this package or a declared dependency"
                    )
                | [ _ ] -> None
                | packages ->
                    let names = packages |> List.map (sprintf "'%s'") |> String.concat ", "

                    Some(
                        problem
                            fileId
                            "SEM367"
                            import'.Range
                            $"import path '{path}' is ambiguous: it names a module of packages {names}"
                    ))

        let byPackage =
            dependencies
            |> List.map (fun dependency -> dependency.Package, dependency)
            |> Map.ofList

        // Each import member of each module that a dependency owns, with the key it selects.
        let selections =
            tree.Modules
            |> List.collect (fun module' ->
                module'.Imports
                |> List.collect (fun import' ->
                    let path = pathText import'

                    match owning path with
                    | [ owner ] when owner <> localPackage ->
                        let dependency = byPackage[owner]
                        let moduleKey = $"{owner}/{path}"

                        import'.Members
                        |> List.map (fun member' ->
                            dependency.Contracts
                            |> List.tryFind (fun contract ->
                                contract.Name = member'.Text
                                && StableKey.value contract.ModuleKey = moduleKey
                                && not (StableKey.isMember contract.DeclarationKey))
                            |> Option.map (fun contract ->
                                Ok(modulePathText module', member'.Text, owner, contract.DeclarationKey))
                            |> Option.defaultWith (fun () ->
                                Error(problem fileId "SEM212" member'.Range (dependency.Unexported path member'))))
                    | _ -> []))

        match
            pathProblems
            @ (selections
               |> List.choose (function
                   | Error problem -> Some problem
                   | Ok _ -> None))
        with
        | _ :: _ as problems -> Error problems
        | [] ->
            let selected =
                selections
                |> List.choose (function
                    | Ok selection -> Some selection
                    | Error _ -> None)

            Ok
                { Required =
                    dependencies
                    |> List.map (fun dependency ->
                        dependency.Package,
                        (selected
                         |> List.filter (fun (_, _, owner, _) -> owner = dependency.Package)
                         |> List.map (fun (_, _, _, key) -> key))
                        @ dependency.CompilerKnown
                        |> List.distinct)
                    |> Map.ofList
                  Names =
                    { Modules =
                        selected
                        |> List.groupBy (fun (module', _, _, _) -> module')
                        |> List.map (fun (module', values) ->
                            module', values |> List.map (fun (_, name, _, key) -> name, key))
                        |> Map.ofList
                      DirectPackages = dependencies |> List.map _.Package |> Set.ofList
                      Importable =
                        dependencies
                        |> List.collect (fun dependency -> dependency.Contracts |> List.map _.DeclarationKey)
                        |> Set.ofList
                      MemberDemand = memberDemand tree } }
