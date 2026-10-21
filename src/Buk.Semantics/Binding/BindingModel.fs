// What this file is:
// BindingModel contains assembly-internal source declaration and draft facts.
// What it does:
// Shares headers, callback requirements, typed initializer requests/results, defaults and recipes between
// the source binding owners, with source ranges and existing diagnostic names.
// Why and how:
// These records carry one compilation's source facts, not accepted semantic IR.
// Their consumers own completion and mutation; no completion table or service
// registry lives here. BindingModel's small helpers centralize source names and
// diagnostic origins without allocating semantic identities or resolving types.
// statementMayDiverge/expressionMayDiverge are a syntactic over-approximation of
// whether a failed statement could have left its body; missing-return diagnosis
// uses them to suppress only cascades a divergent statement could explain.
// BindingImports carries the existing cross-assembly semantic input; it contains
// no source drafts or mutable completion state and confers no admission proof.
namespace Buk.Semantics

open System
open Buk.Base
open Buk.SourceSyntax

type internal FunctionHeader =
    { Syntax: FunctionSyntax
      FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      CExported: bool
      ConcurrencyPrimitive: ConcurrencyPrimitive option
      RuntimeLinkRole: RuntimeLinkRole option
      CompilerPrimitive: CompilerPrimitive option
      OwnerTypeId: TypeId option
      ConformanceId: ConformanceId option
      IsCleanup: bool
      HasReceiver: bool
      GenericParameters: SemanticGenericParameter list
      GenerativeParameter: TypeId option
      Constraints: SemanticConstraint list
      ParameterNames: string list
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NonBlocking: bool
      NoPanic: bool
      NoTrap: bool
      DeclaredEffects: DeclaredEffects
      ExecutionCeiling: ExecutionCeiling
      Relations: RelationDescriptor
      AccessSummary: AccessSummary }

// Source families supply the contract; the ordinary body recursion binds it.
// Parameter triples retain contextual closure mode separately from invocation mode.
type internal CallbackRequirements =
    { Owner: string
      Parameters: (PassingMode * PassingMode * TypeId) list
      ResultType: TypeId option
      FailureType: TypeId option
      InferFailureType: bool
      CloseEnvironment: bool
      Repeatable: bool
      AllowChangeCapture: bool
      RequireNonBlocking: bool
      RequiredEffects: EffectFacts option
      RequireSafe: bool
      // The callable type a closure literal is coerced to: its thunk carries the type's
      // noalloc/no_panic/no_trap ceilings, which the effect validation checks (SEM309).
      CallableContract: CallableContract option }

type internal BodyBindingValue =
    | FunctionBodyBinding of BoundFunction
    | ConstantInitializerBinding of BoundExpression

// The sole reverse declaration/body request always binds one prepared initializer.
// Header identities and lexical facts are the existing synthetic context, not an
// emitted function or a general body-binding request. Generated bodies remain in
// the ordinary result until ConstantBinding applies its existing rejection rule.
type internal InitializerRequest =
    { Header: FunctionHeader
      Value: ExpressionSyntax
      Expected: TypeId option
      TypeNames: Map<string, TypeId>
      Constants: Map<string, BoundExpression option> }

type internal InitializerBindingResult =
    Result<
        BodyBindingValue * (BoundFunction * SemanticGenericParameter list * FunctionHeader) list * SemanticContext,
        Diagnostic list
     >

type internal AssociatedConstantDefault =
    | NormalizedDefault of BoundExpression
    | DefaultInitializer of ExpressionSyntax

type internal FunctionApplicationDraft =
    { FunctionId: FunctionId
      BodyId: BodyId
      Template: FunctionHeader
      Arguments: TypeId list
      GenerativeDomain: TypeId option
      mutable LocalIds: (LocalId * LocalId) list }

// A dependency declaration a member module names: the identity its import resolved.
[<RequireQualifiedAccess>]
type ImportedName =
    | Type of TypeId
    | Interface of InterfaceId
    | Function of FunctionId
    | Alias of SemanticTypeAlias
    // A module constant, by its declaration key.
    | Constant of string

// Where a loaded dependency declaration is declared, for the diagnostic of a use no import names:
// its package and module, whether that module exports it, and whether the package is a direct
// dependency (only a direct dependency's exported module can be imported).
type LoadedDeclaration =
    { Package: string
      Module: string
      Exported: bool
      Direct: bool }

// The source names dependency imports bind (decision M10). A member module names a dependency
// declaration only under a name its own imports resolved (`Modules`, keyed by the importing
// module's name), or a prelude name (`Prelude`: the authenticated Option and Never, which need no
// import). Every other loaded declaration is an identity that confers no name: `Loaded` records
// each such name once per declaration with a representative identity (`Unnamed`), so a use
// resolves and is then reported as not imported (SEM373) instead of being silently bound.
type ImportedNames =
    { Modules: Map<string, Map<string, ImportedName>>
      Prelude: Map<string, ImportedName>
      Unnamed: Map<string, ImportedName>
      Loaded: Map<string, LoadedDeclaration list> }

[<RequireQualifiedAccess>]
module ImportedNames =
    let empty =
        { Modules = Map.empty
          Prelude = Map.empty
          Unnamed = Map.empty
          Loaded = Map.empty }

// An imported constant with its declaration key: module constants of two dependency modules may
// share a name, so they are identified by key.
type ImportedConstant =
    { DeclarationKey: string
      Constant: SemanticConstant }

// The owner of a named constant. Module-scope source constants belong to their declaring member
// module (by index in the package's module list), so two modules may declare the same name;
// module-scope constants imported from dependencies are identified by their declaration key;
// inherent constants belong to their type.
[<RequireQualifiedAccess>]
type internal ConstantOwner =
    | Module of int
    | Imported of string
    | Type of TypeId

[<RequireQualifiedAccess>]
module internal ConstantOwner =
    let typeId owner =
        match owner with
        | ConstantOwner.Type typeId -> Some typeId
        | ConstantOwner.Module _
        | ConstantOwner.Imported _ -> None

    // The key of an imported constant: its type, or its own declaration key.
    let ofImported (imported: ImportedConstant) =
        match imported.Constant.OwnerTypeId with
        | Some typeId -> ConstantOwner.Type typeId
        | None -> ConstantOwner.Imported imported.DeclarationKey

type internal TypeHeader =
    { Syntax: TypeDeclarationSyntax
      TypeId: TypeId
      Name: string
      Parameters: SemanticGenericParameter list }

type internal FunctionDeclaration =
    { Syntax: FunctionSyntax
      Owner: TypeHeader option
      FunctionId: FunctionId
      BodyId: BodyId
      ExplicitParameters: SemanticGenericParameter list
      Problems: Diagnostic list }

type internal TypeAliasHeader =
    { Syntax: TypeAliasSyntax
      Name: string
      Parameters: SemanticGenericParameter list }

type internal InterfaceHeader =
    { Syntax: InterfaceSyntax
      InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Parameters: SemanticGenericParameter list }

type internal InterfaceReference =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      SelfKind: SemanticGenericKind
      Name: string
      Parameters: SemanticGenericParameter list
      Origin: TextRange }

type internal ConformanceDraft =
    { ConformanceId: ConformanceId
      Syntax: ConformanceSyntax
      TargetTypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      Constraints: SemanticConstraint list
      Parameters: SemanticGenericParameter list }

type internal DischargeCandidate =
    | LocalDischargeMethod of ConformanceId * string
    | ImportedDischargeMethod of FunctionHeader

type internal OpaqueInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      FunctionId: FunctionId option
      ImplementerTypeId: TypeId option }

type internal ErasedInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list }

type internal TypeApplicationDraft =
    {
        TypeId: TypeId
        Template: TypeApplicationTemplate
        Arguments: TypeId list
        Imported: bool
        ImportedConcrete: bool option
        mutable FieldIds: (FieldId * FieldId) list
        mutable CaseIds: (CaseId * CaseId) list
        /// The source syntaxes of the current package that requested this application,
        /// written or inferred, in request order (RS2 reports there, never at the copied
        /// template origin). An application that only a materialization demanded has
        /// none; it inherits its demander's through the GR1 ledger.
        mutable Requests: TextRange list
    }

type BindingImports =
    { TypeLayer: SemanticTypeCatalog.ImportLayer option
      Types: SemanticTypeDefinition list
      TypeTemplates: SemanticTypeTemplate list
      TypeApplications: SemanticTypeApplication list
      TypeConstructors: SemanticTypeConstructor list
      TypeAliases: SemanticTypeAlias list
      Constants: ImportedConstant list
      ConstantArguments: SemanticConstantArgument list
      FixedArrays: SemanticFixedArray list
      Functions: ImportedFunction list
      FunctionTemplates: ImportedGenericFunction list
      ExecutionBodies: Map<FunctionId, ExecutionBodyDependencies>
      FunctionApplications: SemanticFunctionApplication list
      Interfaces: SemanticInterface list
      Conformances: SemanticConformance list
      AuthenticatedTypes: Map<AuthenticatedTypeIdentity, TypeId>
      AuthenticatedProtocols: Map<AuthenticatedProtocolIdentity, InterfaceId>
      ClosureEnvironmentTemplates: Set<TypeId>
      DeclarationKeys: ImportedDeclarationKeys
      Names: ImportedNames }

// BindingImports supplies the actual no-import input used by standalone binding.
// Package callers provide the same finite semantic fields after their own checks;
// authority and SemanticContext remain explicit inputs to the binding operation.
[<RequireQualifiedAccess>]
module BindingImports =
    let empty =
        { TypeLayer = None
          Types = []
          TypeTemplates = []
          TypeApplications = []
          TypeConstructors = []
          TypeAliases = []
          Constants = []
          ConstantArguments = []
          FixedArrays = []
          Functions = []
          FunctionTemplates = []
          ExecutionBodies = Map.empty
          FunctionApplications = []
          Interfaces = []
          Conformances = []
          AuthenticatedTypes = Map.empty
          AuthenticatedProtocols = Map.empty
          ClosureEnvironmentTemplates = Set.empty
          DeclarationKeys = ImportedDeclarationKeys.empty
          Names = ImportedNames.empty }

module internal BindingModel =
    let capabilityWitnessPrefix = "__buk_using_"

    let reservedCapabilityWitnessName (name: string) =
        name.StartsWith(capabilityWitnessPrefix, StringComparison.Ordinal)

    let reservedTypeName name =
        BuiltinTypeIdentity.tryParse name |> Option.isSome

    // Module-scope declarations (types, aliases, interfaces, functions, constants and the
    // module path) may not take a builtin qualifier: `C.Size.From(x)` must mean the
    // compiler-owned C ABI conversion, never a member of a user `enum C`. Lexical binders
    // (locals and generic parameters such as Std.Runtime's `Runtime[C]`) are not declarations
    // in this sense; a local `C` shadows the qualifier exactly as a local `u8` shadows `u8`.
    let reservedQualifierName name = BuiltinTypeIdentity.isQualifier name

    let reservedDeclarationName name =
        reservedTypeName name || reservedQualifierName name

    // A problem with no source location belongs to the package: it carries no file or range,
    // and presentation reports it against the package manifest (decision MD3).
    let packageDiagnostic id message =
        { Id = id
          Category = Semantic
          Stage = "binding"
          FileId = None
          Range = None
          Message = message
          Related = []
          Fixes = []
          Notes = [] }

    // A located binder problem. The synthetic origin of a declaration without source is not a
    // location: a problem that reaches it anyway is package-level rather than pinned on the
    // first member (no source node starts there, since every member opens with its header).
    let diagnostic id (tree: SyntaxTree) range message =
        if SyntheticOrigin.isSynthetic range then
            packageDiagnostic id message
        else
            { Id = id
              Category = Semantic
              Stage = "binding"
              FileId = Some tree.FileId
              Range = Some range
              Message = message
              Related = []
              Fixes = []
              Notes = [] }

    /// A compiler invariant the binder detects (a generated function or environment without
    /// its own origin, PERF-IDENTITY-001 R86): category `Invariant`, which the driver reports
    /// as a compiler invariant failure, never as a user diagnostic.
    let invariantDiagnostic (tree: SyntaxTree) range message =
        { Id = "BND004"
          Category = Invariant
          Stage = "binding"
          FileId = Some tree.FileId
          Range = Some range
          Message = message
          Related = []
          Fixes = []
          Notes = [] }

    /// A problem at `range` when the producer has one, otherwise package-level.
    let diagnosticAt id tree (range: TextRange option) message =
        match range with
        | Some range -> diagnostic id tree range message
        | None -> packageDiagnostic id message

    // An import-related problem is anchored at the import member naming `name` (the first in
    // module order), with `related` as its related spans. A name no import names (a type reached
    // through an imported signature) is anchored at the first related declaration instead.
    let importDiagnostic id (tree: SyntaxTree) name related message =
        let anchor =
            tree.Modules
            |> List.tryPick (fun module' ->
                module'.Imports
                |> List.tryPick (fun import' ->
                    import'.Members
                    |> List.tryFind (fun member' -> member'.Text = name)
                    |> Option.map (fun member' -> member'.Range)))

        match anchor, related with
        | Some range, _ ->
            { diagnostic id tree range message with
                Related = related }
        | None, local :: rest ->
            { diagnostic id tree local.Span message with
                Related = rest }
        | None, [] -> packageDiagnostic id message

    // The `import` of `importer` that names `name`, for problems that belong to that import.
    let importStatementDiagnostic id (tree: SyntaxTree) (importer: ModuleSyntax) name message =
        importer.Imports
        |> List.tryFind (fun import' -> import'.Members |> List.exists (fun member' -> member'.Text = name))
        |> Option.map (fun import' -> diagnostic id tree import'.Range message)
        |> Option.defaultWith (fun () -> packageDiagnostic id message)

    // Function, constant and module declarations have no type-declaration diagnostic of
    // their own, so a builtin qualifier they take is reported under one shared ID.
    let reservedQualifierDiagnostic tree (name: Token) declaration =
        diagnostic
            "SEM348"
            tree
            name.Range
            $"reserved {declaration} name '{name.Text}': '{name.Text}.*' names compiler-owned builtin types"

    // Const parameters name an exact scalar domain, never a runtime type slot.
    // Header admission resolves only primitive annotations; initializer and argument
    // evaluation remain with the ordinary declaration/body demand owners.
    let constantParameterKind (builtins: BuiltinTypes) (syntax: TypeSyntax) =
        match syntax.Boundary, syntax.Name, syntax.Arguments, syntax.Associated, syntax.FixedArray with
        | NamedTypeSyntax, Some name, [], None, None ->
            match name.Text with
            | "usize" -> Some(ConstKind builtins.USize)
            | _ -> None
        | _ -> None

    // Semantics after syntax errors (DIAG-003 item 1). A declaration is broken when a syntax
    // diagnostic or a missing token lies within its range; the others parsed cleanly and are
    // bound. A broken module header or import leaves no reliable scope, so then nothing is.
    // The names a broken declaration would have declared (and the targets of a broken
    // conformance) are returned so that diagnostics depending on them can be suppressed.
    let recoverableTree (tree: SyntaxTree) =
        let problems =
            (tree.Diagnostics |> List.map _.Range) @ (tree.Missing |> List.map _.Range)

        let broken (range: TextRange) =
            problems
            |> List.exists (fun problem -> range.Start <= problem.Start && problem.Start <= TextRange.finish range)

        let headerBroken =
            (tree.Imports |> List.exists (_.Range >> broken))
            || (tree.Modules
                |> List.exists (fun header -> header.Imports |> List.exists (_.Range >> broken)))
            || tree.ModulePath.IsEmpty
            || problems
               |> List.exists (fun problem ->
                   tree.ModulePath
                   |> List.exists (fun token -> problem.Start <= TextRange.finish token.Range))

        if headerBroken then
            None
        else
            let split (range: 'declaration -> TextRange) (names: 'declaration -> Token list) values =
                let dropped, kept = values |> List.partition (range >> broken)
                kept, dropped |> List.collect names

            let functions, functionNames =
                tree.Functions |> split _.Range (fun value -> Option.toList value.Name)

            let constants, constantNames =
                tree.Constants |> split _.Range (fun value -> Option.toList value.Name)

            let types, typeNames =
                tree.Types |> split _.Range (fun value -> Option.toList value.Name)

            let aliases, aliasNames =
                tree.TypeAliases |> split _.Range (fun value -> Option.toList value.Name)

            let interfaces, interfaceNames =
                tree.Interfaces |> split _.Range (fun value -> Option.toList value.Name)

            let conformances, conformanceNames =
                tree.Conformances
                |> split _.Range (fun value -> Option.toList value.Target.Name @ Option.toList value.Interface.Name)

            let names =
                functionNames
                @ constantNames
                @ typeNames
                @ aliasNames
                @ interfaceNames
                @ conformanceNames
                |> List.map _.Text
                |> Set.ofList

            Some(
                { tree with
                    Functions = functions
                    Constants = constants
                    Types = types
                    TypeAliases = aliases
                    Interfaces = interfaces
                    Conformances = conformances
                    ConstantInitializers = tree.ConstantInitializers |> List.filter (broken >> not)
                    Missing = []
                    Diagnostics = [] },
                names
            )

    // A semantic diagnostic of a recovered tree depends on a broken region when it has no
    // location (it may be about the whole package, such as a missing entry point) or when an
    // identifier inside its range names a declaration the recovery dropped.
    let dependsOnBrokenRegion (tree: SyntaxTree) (droppedNames: Set<string>) (diagnostic: Diagnostic) =
        match diagnostic.Range with
        | None -> true
        | Some range ->
            tree.Lexemes
            |> Array.exists (function
                | Token token ->
                    token.Kind = Identifier
                    && droppedNames.Contains token.Text
                    && token.Range.Start >= range.Start
                    && TextRange.finish token.Range <= TextRange.finish range
                | Trivia _ -> false)

    let syntaxDiagnostics (tree: SyntaxTree) =
        tree.Diagnostics
        |> List.map (fun problem ->
            { Id = problem.Id
              Category = Syntax
              Stage = "syntax"
              FileId = Some tree.FileId
              Range = Some problem.Range
              Message = problem.Message
              Related = []
              Fixes = []
              Notes = [] })

    // Grouping parentheses are transparent: `(s)` names the same place as `s`.
    // Ownership decisions that classify a place syntactically (a named local, a
    // field or element of one) read this form, so parentheses cannot hide a
    // transfer source or its authority. Other nodes keep their own structure.
    let rec ungroupPlace (expression: ExpressionSyntax) =
        match expression with
        | GroupedExpression(inner, _) -> ungroupPlace inner
        | MemberExpression(receiver, name, range) -> MemberExpression(ungroupPlace receiver, name, range)
        | BracketExpression(receiver, items, range) -> BracketExpression(ungroupPlace receiver, items, range)
        | _ -> expression

    let expressionRange (expression: ExpressionSyntax) =
        match expression with
        | IntegerExpression token
        | FloatExpression token
        | CharacterExpression token
        | StringExpression token
        | BooleanExpression(token, _)
        | NameExpression token -> token.Range
        | CaseExpression(_, range)
        | InterpolationExpression(_, range)
        | PassingExpression(_, _, range)
        | WithUpdateExpression(_, _, _, range)
        | FailExpression(_, range)
        | CatchExpression(_, _, range)
        | AttemptExpression(_, range)
        | TryExpression(_, range)
        | AwaitExpression(_, range)
        | UnsafeExpression(_, _, range)
        | PanicExpression range
        | TrapExpression range
        | LabeledExpression(_, _, range)
        | UnaryExpression(_, _, range)
        | BinaryExpression(_, _, _, range)
        | RangeExpression(_, _, _, range)
        | GroupedExpression(_, range)
        | BracketExpression(_, _, range)
        | CallExpression(_, _, range)
        | MemberExpression(_, _, range)
        | TupleExpression(_, range)
        | ProductExpression(_, _, range)
        | FixedArrayExpression(_, range)
        | FixedArrayRepeatExpression(_, _, range)
        | MatchExpression(_, _, range)
        | ArmBlockExpression(_, _, range)
        | IsExpression(_, _, _, range)
        | ClosureExpression(_, _, _, range)
        | InvalidExpression range -> range

    // Whether a statement that failed to bind could have diverged had it bound. Return
    // analysis cannot see a dropped statement, so only such a statement makes the body's
    // flow facts partial: `return Missing();` or `let x = Missing();` (the unknown callee
    // may return Never) owns the missing return, while `let x: i32 = true;` cannot leave
    // the function and a genuine missing return is still reported beside it. The walk is
    // syntactic and conservative: every return/break/continue, `loop`/`while true`, fail,
    // panic, trap, call or await counts. Closure bodies do not, because creating a closure
    // runs none of its statements, and defer actions never diverge the enclosing flow.
    let rec statementMayDiverge statement =
        match statement with
        | ReturnStatement _
        | BreakStatement _
        | ContinueStatement _
        | LoopStatement _
        | WhileStatement(BooleanExpression(_, true), _, _) -> true
        | ConstantStatement _
        | DeferStatement _ -> false
        | BindingStatement(_, _, _, value, _)
        | TupleBindingStatement(_, _, value, _)
        | AssignmentStatement(_, _, value, _)
        | ExpressionStatement(value, _)
        | DiscardStatement(value, _)
        | UseStatement(_, _, value, _) -> expressionMayDiverge value
        | FieldAssignmentStatement(target, _, value, _) -> expressionMayDiverge target || expressionMayDiverge value
        | IfStatement(condition, whenTrue, whenFalse, _, _) ->
            expressionMayDiverge condition
            || List.exists statementMayDiverge whenTrue
            || List.exists statementMayDiverge whenFalse
        // A `try for` loop's own Next failure edge may leave the function.
        | ForStatement(_, _, _, true, _)
        | AwaitForStatement(_, _, _, true, _) -> true
        | WhileStatement(condition, body, _)
        | ForStatement(_, condition, body, false, _)
        | AwaitForStatement(_, condition, body, false, _)
        | ScratchStatement(condition, _, body, _) ->
            expressionMayDiverge condition || List.exists statementMayDiverge body
        | UnsafeStatement(_, body, _)
        | BlockStatement(body, _) -> List.exists statementMayDiverge body

    and expressionMayDiverge expression =
        match expression with
        | ArmBlockExpression(statements, tail, _) ->
            List.exists statementMayDiverge statements
            || Option.exists expressionMayDiverge tail
        | FailExpression _
        | PanicExpression _
        | TrapExpression _
        | CallExpression _
        | AwaitExpression _ -> true
        | InterpolationExpression(parts, _) ->
            parts
            |> List.exists (function
                | FormatText _ -> false
                | FormatHole(value, _, _) -> expressionMayDiverge value)
        | IntegerExpression _
        | FloatExpression _
        | CharacterExpression _
        | StringExpression _
        | BooleanExpression _
        | NameExpression _
        | CaseExpression _
        | ClosureExpression _
        | InvalidExpression _ -> false
        | PassingExpression(_, value, _)
        | AttemptExpression(value, _)
        | TryExpression(value, _)
        | UnsafeExpression(_, value, _)
        | LabeledExpression(_, value, _)
        | UnaryExpression(_, value, _)
        | GroupedExpression(value, _)
        | MemberExpression(value, _, _)
        | BracketExpression(value, _, _)
        | IsExpression(value, _, _, _) -> expressionMayDiverge value
        | BinaryExpression(left, _, right, _)
        | RangeExpression(left, right, _, _)
        | FixedArrayRepeatExpression(left, right, _) -> expressionMayDiverge left || expressionMayDiverge right
        | WithUpdateExpression(_, value, fields, _)
        | ProductExpression(value, fields, _) ->
            expressionMayDiverge value || List.exists (snd >> expressionMayDiverge) fields
        | TupleExpression(values, _)
        | FixedArrayExpression(values, _) -> List.exists expressionMayDiverge values
        | MatchExpression(value, arms, _)
        | CatchExpression(value, arms, _) ->
            expressionMayDiverge value
            || arms
               |> List.exists (fun arm ->
                   (arm.Condition |> Option.exists expressionMayDiverge)
                   || expressionMayDiverge arm.Value)
