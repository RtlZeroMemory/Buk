// What this file is:
// Buk token and syntax models with the Lexer and Parser front door.
// What it does:
// Retains source lexemes and produces declaration/expression trees with missing-token
// and syntax diagnostics, including a token-list entry point for bracket expressions.
// Why and how:
// Parsing preserves spelling and source ranges without resolving names or types. A member file
// is parsed file-relative (keyable by its content alone) and `Parser.rebase` is the one function
// that places a product in the package source space.
// Mutable cursors and builders belong to one parse call; consumers receive snapshots
// and can reject diagnostics before assigning semantic meaning to recovery nodes.

namespace Buk.SourceSyntax

open System
open System.Threading
open Buk.Base

type TriviaKind =
    | Whitespace
    | LineComment
    | BlockComment

type TokenKind =
    | ModuleKeyword
    | ImportKeyword
    | AsKeyword
    | ExportKeyword
    | InternalKeyword
    | FuncKeyword
    | ReturnKeyword
    | FailsKeyword
    | FailKeyword
    | CatchKeyword
    | AttemptKeyword
    | TryKeyword
    | PanicKeyword
    | TrapKeyword
    | LetKeyword
    | VarKeyword
    | IfKeyword
    | ElseKeyword
    | WhileKeyword
    | ForKeyword
    | AwaitKeyword
    | SuspendsKeyword
    | AlwaysKeyword
    | InKeyword
    | LoopKeyword
    | BreakKeyword
    | ContinueKeyword
    | DeferKeyword
    | UseKeyword
    | ScratchKeyword
    | TrueKeyword
    | FalseKeyword
    | NotKeyword
    | AndKeyword
    | OrKeyword
    | SealedKeyword
    | StructKeyword
    | ViewKeyword
    | EnumKeyword
    | FlagsKeyword
    | UnionKeyword
    | MatchKeyword
    | IsKeyword
    | ConstKeyword
    | TypeKeyword
    | RelationKeyword
    | InterfaceKeyword
    | OpaqueKeyword
    | ErasedKeyword
    | ConformKeyword
    | ToKeyword
    | RequiresKeyword
    | ChangeKeyword
    | TakeKeyword
    | UsingKeyword
    | TrustedKeyword
    | UnsafeKeyword
    | ExternKeyword
    | At
    | Identifier
    | Integer
    | Floating
    | String
    | InterpolationStart
    | InterpolationText
    | InterpolationHoleStart
    | InterpolationHoleEnd
    | InterpolationSpec
    | InterpolationEnd
    | Character
    | ByteCharacter
    | Semicolon
    | Colon
    | Comma
    | Dot
    | DotDot
    | DotDotEqual
    | LeftParen
    | RightParen
    | LeftBracket
    | RightBracket
    | LeftBrace
    | RightBrace
    | Plus
    | Minus
    | Star
    | Slash
    | Percent
    | Equal
    | EqualEqual
    | BangEqual
    | Less
    | LessEqual
    | Greater
    | GreaterEqual
    | FatArrow
    | Pipe
    | Ampersand
    | Caret
    | Tilde
    | PlusEqual
    | MinusEqual
    | StarEqual
    | SlashEqual
    | PercentEqual
    | AmpersandEqual
    | PipeEqual
    | CaretEqual
    | LessLess
    | GreaterGreater
    | LessLessEqual
    | GreaterGreaterEqual
    | Invalid
    | EndOfFile

type Token =
    { Kind: TokenKind
      Text: string
      Range: TextRange }

type Lexeme =
    | Trivia of TriviaKind * string * TextRange
    | Token of Token

type SyntaxDiagnostic =
    { Id: string
      Range: TextRange
      Message: string }

type MissingToken =
    { Expected: TokenKind
      Range: TextRange }

type ExecutionSyntax =
    | SelectableExecutionSyntax
    | SuspendingExecutionSyntax

type UnaryOperator =
    | Negate
    | Not
    | BitNot

type BinaryOperator =
    | And
    | Or
    | Add
    | Subtract
    | Multiply
    | Divide
    | Remainder
    | BitAnd
    | BitOr
    | BitXor
    | ShiftLeft
    | ShiftRight
    | EqualTo
    | NotEqualTo
    | LessThan
    | LessThanOrEqual
    | GreaterThan
    | GreaterThanOrEqual

type AssignOperator =
    | SimpleAssign
    | AddAssign
    | SubtractAssign
    | MultiplyAssign
    | DivideAssign
    | RemainderAssign
    | BitAndAssign
    | BitOrAssign
    | BitXorAssign
    | ShiftLeftAssign
    | ShiftRightAssign

/// A scalar pattern literal: an integer (optionally negated with `-`), a Rune
/// literal `'A'` or a byte literal `b'A'`. Range spans the sign and the token.
type ScalarPatternLiteral =
    { Negative: bool
      Token: Token
      Range: TextRange }

type ClosureCaptureMode =
    | CaptureLook
    | CaptureChange
    | CaptureTake
    | CaptureCopy

type BindingKind =
    | Immutable
    | Mutable

type InterfaceBoundarySyntax =
    | NamedTypeSyntax
    | TupleSyntax of TypeSyntax list
    | FailureSetSyntax of TypeSyntax list
    | OpaqueInterfaceSyntax
    | ErasedInterfaceSyntax
    | ForeignFunctionSyntax of Token option * TypeSyntax list * TypeSyntax option
    | CallableSyntax of CallableTypeSyntax

and TypeSyntax =
    { Boundary: InterfaceBoundarySyntax
      Name: Token option
      Arguments: BracketItemSyntax list
      Associated: Token option
      FixedArray: (TypeSyntax * ExpressionSyntax option) option
      Range: TextRange }

and PatternSyntax =
    | WildcardPattern of TextRange
    | BindingPattern of Token * bool
    | TypeAscribedPattern of Token * bool * TypeSyntax * TextRange
    | ScalarPattern of ScalarPatternLiteral
    | BooleanPattern of Token * bool
    /// `lower..upper` (exclusive) or `lower..=upper` (inclusive); the upper bound is
    /// absent only after a reported syntax error.
    | ScalarRangePattern of ScalarPatternLiteral * ScalarPatternLiteral option * bool * TextRange
    | CasePattern of Token option * Token option * PatternSyntax list * TextRange
    | ProductPattern of Token * (Token option * PatternSyntax) list * bool * TextRange
    | TuplePattern of PatternSyntax list * TextRange
    | AlternativePattern of PatternSyntax * PatternSyntax * TextRange

and CallableParameterSyntax =
    { Mode: PassingMode
      Type: TypeSyntax
      Name: Token option
      Range: TextRange }

and CallableTypeSyntax =
    {
        Unsafe: bool
        Scoped: bool
        Escaping: bool
        /// The `must_drop` obligation permission (CE2): the token's range when spelled.
        /// The binder rejects it on a repeatable invocation kind (SEM419).
        MustDrop: TextRange option
        NoAlloc: bool
        NonBlocking: bool
        NoPanic: bool
        NoTrap: bool
        Invocation: PassingMode
        Parameters: CallableParameterSyntax list
        Result: TypeSyntax option
        Failure: TypeSyntax option
        Execution: ExecutionSyntax option
        Effects: BracketItemSyntax list
    }

and BracketItemSyntax =
    { Tokens: Token list; Range: TextRange }

and MatchArmSyntax =
    { Pattern: PatternSyntax
      Condition: ExpressionSyntax option
      Value: ExpressionSyntax
      Range: TextRange }

and ClosureCaptureSyntax =
    { Mode: ClosureCaptureMode
      Name: Token
      Range: TextRange }

and ClosureParameterSyntax =
    { Mode: PassingMode option
      Name: Token
      Type: TypeSyntax option
      Range: TextRange }

and ExpressionSyntax =
    | IntegerExpression of Token
    | FloatExpression of Token
    /// A Rune literal (`'A'`, token kind Character) or a u8 byte literal (`b'A'`, ByteCharacter).
    | CharacterExpression of Token
    | StringExpression of Token
    | InterpolationExpression of FormatPartSyntax list * TextRange
    | BooleanExpression of Token * bool
    | NameExpression of Token
    | CaseExpression of Token option * TextRange
    | PassingExpression of PassingMode * ExpressionSyntax * TextRange
    | WithUpdateExpression of PassingMode * ExpressionSyntax * (Token option * ExpressionSyntax) list * TextRange
    | FailExpression of ExpressionSyntax * TextRange
    | CatchExpression of ExpressionSyntax * MatchArmSyntax list * TextRange
    | AttemptExpression of ExpressionSyntax * TextRange
    | TryExpression of ExpressionSyntax * TextRange
    | AwaitExpression of ExpressionSyntax * TextRange
    | UnsafeExpression of Token option * ExpressionSyntax * TextRange
    | PanicExpression of TextRange
    | TrapExpression of TextRange
    | LabeledExpression of Token * ExpressionSyntax * TextRange
    | UnaryExpression of UnaryOperator * ExpressionSyntax * TextRange
    | BinaryExpression of ExpressionSyntax * BinaryOperator * ExpressionSyntax * TextRange
    | RangeExpression of ExpressionSyntax * ExpressionSyntax * bool * TextRange
    | GroupedExpression of ExpressionSyntax * TextRange
    | CallExpression of ExpressionSyntax * ExpressionSyntax list * TextRange
    | MemberExpression of ExpressionSyntax * Token option * TextRange
    | BracketExpression of ExpressionSyntax * BracketItemSyntax list * TextRange
    | ProductExpression of ExpressionSyntax * (Token option * ExpressionSyntax) list * TextRange
    | TupleExpression of ExpressionSyntax list * TextRange
    | FixedArrayExpression of ExpressionSyntax list * TextRange
    | FixedArrayRepeatExpression of ExpressionSyntax * ExpressionSyntax * TextRange
    | MatchExpression of ExpressionSyntax * MatchArmSyntax list * TextRange
    | ArmBlockExpression of StatementSyntax list * ExpressionSyntax option * TextRange
    | IsExpression of ExpressionSyntax * bool * PatternSyntax * TextRange
    | ClosureExpression of
        ClosureCaptureSyntax list option *
        ClosureParameterSyntax list *
        ClosureBodySyntax *
        TextRange
    | InvalidExpression of TextRange

and FormatPartSyntax =
    | FormatText of Token
    | FormatHole of ExpressionSyntax * Token option * TextRange

and ClosureBodySyntax =
    | ClosureExpressionBody of ExpressionSyntax
    | ClosureBlockBody of StatementSyntax list

and StatementSyntax =
    | ConstantStatement of ConstantSyntax
    | BindingStatement of BindingKind * Token option * TypeSyntax option * ExpressionSyntax * TextRange
    | TupleBindingStatement of BindingKind * Token list * ExpressionSyntax * TextRange
    | AssignmentStatement of Token * AssignOperator * ExpressionSyntax * TextRange
    | FieldAssignmentStatement of ExpressionSyntax * AssignOperator * ExpressionSyntax * TextRange
    | ExpressionStatement of ExpressionSyntax * TextRange
    | DiscardStatement of ExpressionSyntax * TextRange
    | ReturnStatement of ExpressionSyntax option * TextRange
    | IfStatement of ExpressionSyntax * StatementSyntax list * StatementSyntax list * bool * TextRange
    | WhileStatement of ExpressionSyntax * StatementSyntax list * TextRange
    // `tryMarked`: the loop starts with `try` (`try for`, `try await for`), which marks
    // only the loop's own advancement (Next) failure edges; the range starts at `try`.
    | ForStatement of
        pattern: PatternSyntax *
        source: ExpressionSyntax *
        body: StatementSyntax list *
        tryMarked: bool *
        range: TextRange
    | AwaitForStatement of
        pattern: PatternSyntax *
        source: ExpressionSyntax *
        body: StatementSyntax list *
        tryMarked: bool *
        range: TextRange
    | LoopStatement of StatementSyntax list * TextRange
    | BreakStatement of TextRange
    | ContinueStatement of TextRange
    | DeferStatement of StatementSyntax list * TextRange
    | UseStatement of Token option * TypeSyntax option * ExpressionSyntax * TextRange
    | ScratchStatement of ExpressionSyntax * Token option * StatementSyntax list * TextRange
    | UnsafeStatement of Token option * StatementSyntax list * TextRange
    | BlockStatement of StatementSyntax list * TextRange

and ConstantSyntax =
    { Visibility: Token option
      Name: Token option
      Type: TypeSyntax option
      Value: ExpressionSyntax
      Range: TextRange }

/// One immediate structural part of a syntax node: an operand expression or a
/// nested statement (a value block's statements, a compound statement's body).
// A value `if` parses as `match true { true if condition => yes, _ => no }` whose
// subject literal keeps the `if` token: the binder checks its condition as an
// ordinary condition and words its diagnostics as an `if`.
[<RequireQualifiedAccess>]
module PatternSyntax =
    let range =
        function
        | WildcardPattern range
        | ScalarRangePattern(_, _, _, range)
        | CasePattern(_, _, _, range)
        | ProductPattern(_, _, _, range)
        | TuplePattern(_, range)
        | TypeAscribedPattern(_, _, _, range)
        | AlternativePattern(_, _, range) -> range
        | BindingPattern(token, _)
        | BooleanPattern(token, _) -> token.Range
        | ScalarPattern literal -> literal.Range

[<RequireQualifiedAccess>]
module ValueIfSyntax =
    let isValueIf (subject: ExpressionSyntax) =
        match subject with
        | BooleanExpression(token, true) -> token.Kind = IfKeyword
        | _ -> false

[<RequireQualifiedAccess>]
type SyntaxPart =
    | Expression of ExpressionSyntax
    | Statement of StatementSyntax

// The one shallow part view of expression and statement syntax. A closure body is
// a separate function scope and is not part of its enclosing expression; the match
// is exhaustive so a new form cannot be skipped by walkers that route statements.
[<RequireQualifiedAccess>]
module SyntaxParts =
    let expression (value: ExpressionSyntax) =
        let expressions = List.map SyntaxPart.Expression

        match value with
        | IntegerExpression _
        | FloatExpression _
        | CharacterExpression _
        | StringExpression _
        | BooleanExpression _
        | NameExpression _
        | CaseExpression _
        | PanicExpression _
        | TrapExpression _
        | ClosureExpression _
        | InvalidExpression _ -> []
        | PassingExpression(_, nested, _)
        | FailExpression(nested, _)
        | AttemptExpression(nested, _)
        | TryExpression(nested, _)
        | AwaitExpression(nested, _)
        | UnsafeExpression(_, nested, _)
        | LabeledExpression(_, nested, _)
        | UnaryExpression(_, nested, _)
        | GroupedExpression(nested, _)
        | MemberExpression(nested, _, _)
        | BracketExpression(nested, _, _)
        | IsExpression(nested, _, _, _) -> [ SyntaxPart.Expression nested ]
        | BinaryExpression(left, _, right, _)
        | RangeExpression(left, right, _, _)
        | FixedArrayRepeatExpression(left, right, _) -> expressions [ left; right ]
        | WithUpdateExpression(_, nested, fields, _)
        | ProductExpression(nested, fields, _) -> expressions (nested :: List.map snd fields)
        | CallExpression(callee, arguments, _) -> expressions (callee :: arguments)
        | TupleExpression(values, _)
        | FixedArrayExpression(values, _) -> expressions values
        | MatchExpression(subject, arms, _)
        | CatchExpression(subject, arms, _) ->
            expressions (
                subject
                :: (arms |> List.collect (fun arm -> Option.toList arm.Condition @ [ arm.Value ]))
            )
        | ArmBlockExpression(statements, tail, _) ->
            List.map SyntaxPart.Statement statements @ expressions (Option.toList tail)
        | InterpolationExpression(parts, _) ->
            parts
            |> List.choose (function
                | FormatHole(hole, _, _) -> Some(SyntaxPart.Expression hole)
                | FormatText _ -> None)

    let statement (value: StatementSyntax) =
        let statements = List.map SyntaxPart.Statement

        match value with
        | ConstantStatement constant -> [ SyntaxPart.Expression constant.Value ]
        | BindingStatement(_, _, _, nested, _)
        | TupleBindingStatement(_, _, nested, _)
        | AssignmentStatement(_, _, nested, _)
        | ExpressionStatement(nested, _)
        | DiscardStatement(nested, _)
        | UseStatement(_, _, nested, _) -> [ SyntaxPart.Expression nested ]
        | ReturnStatement(nested, _) -> nested |> Option.map SyntaxPart.Expression |> Option.toList
        | FieldAssignmentStatement(target, _, nested, _) ->
            [ SyntaxPart.Expression target; SyntaxPart.Expression nested ]
        | IfStatement(condition, yes, no, _, _) -> SyntaxPart.Expression condition :: statements (yes @ no)
        | WhileStatement(condition, body, _)
        | ForStatement(_, condition, body, _, _)
        | AwaitForStatement(_, condition, body, _, _)
        | ScratchStatement(condition, _, body, _) -> SyntaxPart.Expression condition :: statements body
        | LoopStatement(body, _)
        | DeferStatement(body, _)
        | UnsafeStatement(_, body, _)
        | BlockStatement(body, _) -> statements body
        | BreakStatement _
        | ContinueStatement _ -> []

type GenericParameterSyntax =
    | TypeParameterSyntax of Token
    | ConstParameterSyntax of Token * TypeSyntax
    | ConstructorParameterSyntax of Token * int

type ParameterSyntax =
    { Role: ParameterRole
      Mode: PassingMode
      Type: TypeSyntax
      Name: Token option
      Range: TextRange }

type FunctionSyntax =
    {
        Attributes: Token list
        Visibility: Token option
        Name: Token option
        GenericParameters: GenericParameterSyntax list
        Receiver: PassingMode option
        Parameters: ParameterSyntax list
        ReturnType: TypeSyntax option
        FailureType: TypeSyntax option
        /// The bare `fails` keyword (IT4): the body infers its normalized failure
        /// set. Mutually exclusive with a spelled FailureType; the binder admits it
        /// only on private body-bearing boundaries.
        InferredFailure: TextRange option
        Execution: ExecutionSyntax option
        Effects: BracketItemSyntax list
        Constraints: ConstraintSyntax list
        DeclarationOnly: bool
        Body: StatementSyntax list
        Range: TextRange
    }

and ConstraintSyntax =
    { Subject: TypeSyntax
      Interfaces: TypeSyntax list
      Range: TextRange }

type FieldSyntax =
    { Type: TypeSyntax
      Name: Token option
      Range: TextRange }

type TypeDeclarationSyntax =
    { Attributes: Token list
      Visibility: Token option
      Sealed: bool
      Kind: TypeDeclarationKindSyntax
      Name: Token option
      GenericParameters: GenericParameterSyntax list
      Constraints: ConstraintSyntax list
      Representation: TypeSyntax option
      Fields: FieldSyntax list
      Cases: CaseSyntax list
      Constants: ConstantSyntax list
      Methods: FunctionSyntax list
      Range: TextRange }

and TypeDeclarationKindSyntax =
    | StructDeclaration
    | ViewStructDeclaration
    | EnumDeclaration
    | FlagsEnumDeclaration
    | UnionDeclaration
    | OpaqueDeclaration

and CaseSyntax =
    { Name: Token option
      Payload: TypeSyntax list
      Discriminant: ExpressionSyntax option
      Range: TextRange }

type AssociatedTypeSyntax =
    { Name: Token option
      ConstructorArity: int
      Value: TypeSyntax option
      Range: TextRange }

type TypeAliasSyntax =
    { Attributes: Token list
      Visibility: Token option
      Name: Token option
      GenericParameters: GenericParameterSyntax list
      Value: TypeSyntax
      Range: TextRange }

type AssociatedConstSyntax =
    { Name: Token option
      Type: TypeSyntax
      Value: ExpressionSyntax option
      Range: TextRange }

type AssociatedRelationSyntax =
    { Name: Token option
      Descriptor: Token list
      Range: TextRange }

type InterfaceSyntax =
    { Attributes: Token list
      Visibility: Token option
      Name: Token option
      GenericParameters: GenericParameterSyntax list
      Constraints: ConstraintSyntax list
      AssociatedTypes: AssociatedTypeSyntax list
      AssociatedConsts: AssociatedConstSyntax list
      AssociatedRelations: AssociatedRelationSyntax list
      Methods: FunctionSyntax list
      Range: TextRange }

type ConformanceSyntax =
    { GenericParameters: GenericParameterSyntax list
      Target: TypeSyntax
      Interface: TypeSyntax
      Constraints: ConstraintSyntax list
      AssociatedTypes: AssociatedTypeSyntax list
      AssociatedConsts: AssociatedConstSyntax list
      AssociatedRelations: AssociatedRelationSyntax list
      Methods: FunctionSyntax list
      DeclarationOnly: bool
      Range: TextRange }

type ImportSyntax =
    { Path: Token list
      Members: Token list
      Alias: Token option
      Range: TextRange }

// Declaration visibility: absent is module-private, `internal` is package-wide and `export`
// projects through the package interface.
type DeclarationVisibility =
    | PrivateVisibility
    | InternalVisibility
    | ExportVisibility

[<RequireQualifiedAccess>]
module Visibility =
    let ofKeyword (keyword: Token option) =
        match keyword with
        | Some token when token.Kind = ExportKeyword -> ExportVisibility
        | Some token when token.Kind = InternalKeyword -> InternalVisibility
        | _ -> PrivateVisibility

    let exported keyword = ofKeyword keyword = ExportVisibility

// One member file's module header. `Extent` is the file's span in the tree's source space.
type ModuleSyntax =
    { FileId: SourceFileId
      File: string
      Extent: TextRange
      Attributes: Token list
      Path: Token list
      Imports: ImportSyntax list }

// A tree is one file, or the merged declarations of a package's member files in one package
// source space (see PackageSources). `Modules` lists the members' headers, primary first;
// `ModuleAttributes`, `ModulePath` and `FileId` are the primary member's, or the composite id.
type SyntaxTree =
    { FileId: SourceFileId
      ModuleAttributes: Token list
      ModulePath: Token list
      Modules: ModuleSyntax list
      Imports: ImportSyntax list
      Functions: FunctionSyntax list
      Constants: ConstantSyntax list
      Types: TypeDeclarationSyntax list
      TypeAliases: TypeAliasSyntax list
      Interfaces: InterfaceSyntax list
      Conformances: ConformanceSyntax list
      ConstantInitializers: TextRange list
      Lexemes: Lexeme array
      Missing: MissingToken list
      Diagnostics: SyntaxDiagnostic list }

// IntegerLiteral owns the spelling of integer tokens: decimal digits, `0x` hexadecimal or
// `0b` binary, with `_` separators between digits. It yields the unsigned magnitude; the
// binder checks it against the selected type's range, so neither the prefix nor separators
// change a literal's value or the types that admit it.
[<RequireQualifiedAccess>]
module IntegerLiteral =
    let private split (text: string) =
        if text.StartsWith("0x", StringComparison.Ordinal) then
            16, text.Substring 2
        elif text.StartsWith("0b", StringComparison.Ordinal) then
            2, text.Substring 2
        else
            10, text

    let private digitValue character =
        if character >= '0' && character <= '9' then
            int character - int '0'
        elif character >= 'a' && character <= 'f' then
            int character - int 'a' + 10
        elif character >= 'A' && character <= 'F' then
            int character - int 'A' + 10
        else
            Int32.MaxValue

    /// A well-formed spelling: at least one digit of its radix, and `_` only between
    /// digits (never first after the prefix, never last). Its value may still exceed
    /// every integer type.
    let isWellFormed (text: string) =
        let radix, body = split text

        body.Length > 0
        && not (body.EndsWith '_')
        && body[0] <> '_'
        && body |> Seq.exists (fun character -> character <> '_')
        && body
           |> Seq.forall (fun character -> character = '_' || digitValue character < radix)

    /// The value of a well-formed spelling, or None when it exceeds 64 bits.
    let tryValue (text: string) : uint64 option =
        if not (isWellFormed text) then
            None
        else
            let radix, body = split text
            let radix64 = uint64 radix

            body
            |> Seq.filter (fun character -> character <> '_')
            |> Seq.fold
                (fun state character ->
                    state
                    |> Option.bind (fun (value: uint64) ->
                        let digit = uint64 (digitValue character)

                        if value > (UInt64.MaxValue - digit) / radix64 then
                            None
                        else
                            Some(value * radix64 + digit)))
                (Some 0UL)

/// Decimal float spelling shares integer digit separators, but requires a fraction
/// or an exponent. Parsing the value at its selected width belongs to binding.
[<RequireQualifiedAccess>]
module FloatLiteral =
    let isWellFormed (text: string) =
        let mutable index = 0

        let digits () =
            let start = index

            while index < text.Length && (Char.IsAsciiDigit text[index] || text[index] = '_') do
                index <- index + 1

            index > start
            && IntegerLiteral.isWellFormed (text.Substring(start, index - start))

        let whole = digits ()
        let mutable fractional = false
        let mutable valid = whole

        if index < text.Length && text[index] = '.' then
            fractional <- true
            index <- index + 1
            valid <- digits () && valid

        let mutable exponent = false

        if index < text.Length && (text[index] = 'e' || text[index] = 'E') then
            exponent <- true
            index <- index + 1

            if index < text.Length && (text[index] = '+' || text[index] = '-') then
                index <- index + 1

            valid <- digits () && valid

        valid && (fractional || exponent) && index = text.Length

/// The origin of a declaration or node that has no source in this package: compiler-synthesized
/// declarations, imported declarations and evaluator plumbing. It is never a diagnostic
/// location; no source node starts at offset 0 with zero width, because every member begins
/// with its `module` header.
[<RequireQualifiedAccess>]
module SyntheticOrigin =
    let range = TextRange.create 0 0
    let isSynthetic (value: TextRange) = value = range

// PackageModules is the one owner of "which member module holds this source position": every
// member's module header records its extent in the tree's source space, and binding, projection
// and authority requests all ask here instead of deriving a module themselves.
[<RequireQualifiedAccess>]
module PackageModules =
    let name (value: ModuleSyntax) =
        value.Path |> List.map _.Text |> String.concat "."

    /// The member module whose extent contains `offset`; a member's zero-width end belongs to it.
    let tryAt (tree: SyntaxTree) offset =
        tree.Modules
        |> List.tryFind (fun value -> offset >= value.Extent.Start && offset <= TextRange.finish value.Extent)

    /// The name of the member module that declares a syntax node starting at `range`. A position
    /// outside every member is an invariant failure, never a guess.
    let nameAt (tree: SyntaxTree) (range: TextRange) =
        match tree.Modules with
        | [ single ] -> name single
        | _ ->
            match tryAt tree range.Start with
            | Some value -> name value
            | None -> invalidOp $"no member module contains source offset {range.Start}"

// Lexer partitions admitted text into tokens and trivia, then appends a zero-width EOF.
// Keeping every spelling permits reconstruction; scanning and cancellation use the
// same decoded-text offsets as syntax ranges, without re-encoding individual tokens.
[<RequireQualifiedAccess>]
module Lexer =
    let private keyword text =
        match text with
        | "module" -> ModuleKeyword
        | "import" -> ImportKeyword
        | "as" -> AsKeyword
        | "export" -> ExportKeyword
        | "internal" -> InternalKeyword
        | "func" -> FuncKeyword
        | "return" -> ReturnKeyword
        | "fails" -> FailsKeyword
        | "fail" -> FailKeyword
        | "catch" -> CatchKeyword
        | "attempt" -> AttemptKeyword
        | "try" -> TryKeyword
        | "panic" -> PanicKeyword
        | "trap" -> TrapKeyword
        | "let" -> LetKeyword
        | "var" -> VarKeyword
        | "if" -> IfKeyword
        | "else" -> ElseKeyword
        | "while" -> WhileKeyword
        | "for" -> ForKeyword
        | "await" -> AwaitKeyword
        | "suspends" -> SuspendsKeyword
        | "always" -> AlwaysKeyword
        | "in" -> InKeyword
        | "loop" -> LoopKeyword
        | "break" -> BreakKeyword
        | "continue" -> ContinueKeyword
        | "defer" -> DeferKeyword
        | "use" -> UseKeyword
        | "scratch" -> ScratchKeyword
        | "true" -> TrueKeyword
        | "false" -> FalseKeyword
        | "not" -> NotKeyword
        | "and" -> AndKeyword
        | "or" -> OrKeyword
        | "sealed" -> SealedKeyword
        | "struct" -> StructKeyword
        | "view" -> ViewKeyword
        | "enum" -> EnumKeyword
        | "flags" -> FlagsKeyword
        | "union" -> UnionKeyword
        | "match" -> MatchKeyword
        | "is" -> IsKeyword
        | "const" -> ConstKeyword
        | "type" -> TypeKeyword
        | "relation" -> RelationKeyword
        | "interface" -> InterfaceKeyword
        | "opaque" -> OpaqueKeyword
        | "erased" -> ErasedKeyword
        | "conform" -> ConformKeyword
        | "to" -> ToKeyword
        | "requires" -> RequiresKeyword
        | "change" -> ChangeKeyword
        | "take" -> TakeKeyword
        | "using" -> UsingKeyword
        | "trusted" -> TrustedKeyword
        | "unsafe" -> UnsafeKeyword
        | "extern" -> ExternKeyword
        | _ -> Identifier

    let lexWithCancellation (cancellation: CancellationToken) source =
        cancellation.ThrowIfCancellationRequested()
        let text = Text.content source
        let items = ResizeArray<Lexeme>()
        let diagnostics = ResizeArray<SyntaxDiagnostic>()
        let mutable index = 0
        // Each frame is text (-1) or the delimiter depth of an expression hole.
        // Nested interpolation keeps its own frame; ordinary strings/comments
        // in a hole continue through the same lexer below.
        let interpolation = ResizeArray<int>()

        let inText () =
            interpolation.Count > 0 && interpolation[interpolation.Count - 1] = -1

        let inHole () =
            interpolation.Count > 0 && interpolation[interpolation.Count - 1] >= 0

        let depth () = interpolation[interpolation.Count - 1]

        let setDepth value =
            interpolation[interpolation.Count - 1] <- value

        let addToken kind start finish =
            items.Add(
                Token
                    { Kind = kind
                      Text = text.Substring(start, finish - start)
                      Range = TextRange.create start (finish - start) }
            )

        let addSingle kind start = addToken kind start (start + 1)

        // One escape rule for string and interpolation text: a backslash takes the next
        // character, and `\u{` runs through its hex digits and closing brace, so the brace
        // of a Unicode escape never opens an interpolation hole. The binder decodes (and
        // rejects) the escape's spelling.
        let escapeEnd position =
            if
                position + 2 < text.Length
                && text[position + 1] = 'u'
                && text[position + 2] = '{'
            then
                let mutable finish = position + 3

                while finish < text.Length && Char.IsAsciiHexDigit text[finish] do
                    finish <- finish + 1

                // A malformed escape (`\u{zz}`) still runs to its closing brace when one
                // follows before the literal, a hole, another escape or the line ends, so
                // the binder rejects the escape instead of the lexer reading its brace as
                // an unmatched interpolation delimiter.
                let mutable close = finish

                while close < text.Length
                      && not (
                          text[close] = '}'
                          || text[close] = '"'
                          || text[close] = '{'
                          || text[close] = '\\'
                          || text[close] = '\r'
                          || text[close] = '\n'
                      ) do
                    close <- close + 1

                if close < text.Length && text[close] = '}' then
                    close + 1
                else
                    finish
            else
                position + 2

        // A number directly after a member dot is a positional member (`t.0.1`), never a
        // float literal; its digits end at the next dot.
        // The scan walks back over trailing trivia only, so lexing stays linear in the source.
        let afterMemberDot () =
            let mutable position = items.Count - 1
            let mutable last = None

            while last.IsNone && position >= 0 do
                match items[position] with
                | Token token -> last <- Some token.Kind
                | Trivia _ -> position <- position - 1

            last = Some Dot

        // A character literal runs from `'` to the next unescaped `'` on the same line;
        // the binder decodes its escapes, as it does for string literals. An unterminated
        // literal recovers up to the next delimiter, so the parser sees one literal.
        let lexCharacter kind start =
            index <- index + 1
            let body = index
            let mutable cursor = index
            let mutable terminated = false
            let mutable stopped = false

            while cursor < text.Length && not terminated && not stopped do
                cancellation.ThrowIfCancellationRequested()

                match text[cursor] with
                | '\'' ->
                    cursor <- cursor + 1
                    terminated <- true
                | '\r'
                | '\n' -> stopped <- true
                | '\\' when cursor + 1 < text.Length && text[cursor + 1] <> '\r' && text[cursor + 1] <> '\n' ->
                    cursor <- cursor + 2
                | _ -> cursor <- cursor + 1

            // Recovery runs to the next delimiter or whitespace on the line, taking escapes
            // as units, so an escaped quote cannot open a second literal and the statement
            // punctuation after the literal still reaches the parser.
            let onLine position =
                position < text.Length && text[position] <> '\r' && text[position] <> '\n'

            let delimiter position =
                Char.IsWhiteSpace text[position]
                || (match text[position] with
                    | ';'
                    | ','
                    | ')'
                    | ']'
                    | '}' -> true
                    | _ -> false)

            let mutable recovered = body

            if not terminated then
                while onLine recovered && not (delimiter recovered) do
                    cancellation.ThrowIfCancellationRequested()

                    recovered <-
                        if text[recovered] = '\\' && onLine (recovered + 1) then
                            recovered + 2
                        else
                            recovered + 1

            index <- if terminated then cursor else recovered

            addToken kind start index

            if not terminated then
                diagnostics.Add(
                    { Id = "LEX005"
                      Range = TextRange.create start (index - start)
                      Message = "unterminated character literal" }
                )

        while index < text.Length do
            cancellation.ThrowIfCancellationRequested()
            let start = index
            let current = text[index]

            if inText () then
                if current = '"' then
                    index <- index + 1
                    addToken InterpolationEnd start index
                    interpolation.RemoveAt(interpolation.Count - 1)
                elif current = '{' && (index + 1 = text.Length || text[index + 1] <> '{') then
                    index <- index + 1
                    addToken InterpolationHoleStart start index
                    setDepth 0
                elif current = '}' && (index + 1 = text.Length || text[index + 1] <> '}') then
                    index <- index + 1
                    addToken InterpolationText start index

                    diagnostics.Add
                        { Id = "LEX006"
                          Range = TextRange.create start 1
                          Message = "unmatched '}' in interpolation; use '}}' for text" }
                else
                    let mutable scanning = true

                    while index < text.Length && scanning do
                        cancellation.ThrowIfCancellationRequested()

                        match text[index] with
                        | '\r'
                        | '\n' -> scanning <- false
                        | '\\' when index + 1 < text.Length -> index <- escapeEnd index
                        | '{' when index + 1 < text.Length && text[index + 1] = '{' -> index <- index + 2
                        | '}' when index + 1 < text.Length && text[index + 1] = '}' -> index <- index + 2
                        | '"'
                        | '{'
                        | '}' -> scanning <- false
                        | _ -> index <- index + 1

                    if index = start then
                        index <- index + 1

                        diagnostics.Add
                            { Id = "LEX004"
                              Range = TextRange.create start 1
                              Message = "newline in interpolated string literal" }

                    addToken InterpolationText start index
            elif inHole () && depth () = 0 && current = '}' then
                index <- index + 1
                addToken InterpolationHoleEnd start index
                setDepth -1
            elif inHole () && depth () = 0 && current = ':' then
                index <- index + 1

                while index < text.Length
                      && text[index] <> '}'
                      && text[index] <> '"'
                      && text[index] <> '\r'
                      && text[index] <> '\n' do
                    cancellation.ThrowIfCancellationRequested()
                    index <- index + 1

                addToken InterpolationSpec start index
            elif current = '$' && index + 1 < text.Length && text[index + 1] = '"' then
                index <- index + 2
                addToken InterpolationStart start index
                interpolation.Add -1
            elif Char.IsWhiteSpace current then
                while index < text.Length && Char.IsWhiteSpace text[index] do
                    cancellation.ThrowIfCancellationRequested()
                    index <- index + 1

                items.Add(
                    Trivia(Whitespace, text.Substring(start, index - start), TextRange.create start (index - start))
                )
            elif current = '/' && index + 1 < text.Length && text[index + 1] = '/' then
                index <- index + 2

                while index < text.Length && text[index] <> '\n' do
                    cancellation.ThrowIfCancellationRequested()
                    index <- index + 1

                items.Add(
                    Trivia(LineComment, text.Substring(start, index - start), TextRange.create start (index - start))
                )
            elif current = '/' && index + 1 < text.Length && text[index + 1] = '*' then
                index <- index + 2

                while index + 1 < text.Length && not (text[index] = '*' && text[index + 1] = '/') do
                    cancellation.ThrowIfCancellationRequested()
                    index <- index + 1

                if index + 1 < text.Length then
                    index <- index + 2
                else
                    index <- text.Length

                    diagnostics.Add(
                        { Id = "LEX002"
                          Range = TextRange.create start (index - start)
                          Message = "unterminated block comment" }
                    )

                items.Add(
                    Trivia(BlockComment, text.Substring(start, index - start), TextRange.create start (index - start))
                )
            elif current = 'b' && index + 1 < text.Length && text[index + 1] = '\'' then
                index <- index + 1
                lexCharacter ByteCharacter start
            elif current = '\'' then
                lexCharacter Character start
            elif Char.IsLetter current || current = '_' then
                index <- index + 1

                while index < text.Length && (Char.IsLetterOrDigit text[index] || text[index] = '_') do
                    cancellation.ThrowIfCancellationRequested()
                    index <- index + 1

                addToken (keyword (text.Substring(start, index - start))) start index
            elif Char.IsDigit current && afterMemberDot () then
                index <- index + 1

                while index < text.Length && Char.IsAsciiDigit text[index] do
                    cancellation.ThrowIfCancellationRequested()
                    index <- index + 1

                addToken Integer start index
            elif Char.IsDigit current then
                index <- index + 1

                let prefixed =
                    current = '0' && index < text.Length && (text[index] = 'x' || text[index] = 'b')

                let mutable floating = false
                let mutable scanning = true

                while index < text.Length && scanning do
                    cancellation.ThrowIfCancellationRequested()
                    let character = text[index]

                    if not prefixed && (character = 'e' || character = 'E') then
                        floating <- true
                        index <- index + 1

                        if index < text.Length && (text[index] = '+' || text[index] = '-') then
                            index <- index + 1
                    elif Char.IsLetterOrDigit character || character = '_' then
                        index <- index + 1
                    elif
                        not prefixed
                        && not floating
                        && character = '.'
                        && index + 1 < text.Length
                        && Char.IsAsciiDigit text[index + 1]
                    then
                        floating <- true
                        index <- index + 1
                    else
                        scanning <- false

                // A malformed spelling still lexes as one numeric token, so the parser
                // continues without a cascade; LEX003 already rejects the source.
                addToken (if floating then Floating else Integer) start index

                let spelling = text.Substring(start, index - start)

                if
                    not (
                        if floating then
                            FloatLiteral.isWellFormed spelling
                        else
                            IntegerLiteral.isWellFormed spelling
                    )
                then
                    diagnostics.Add(
                        { Id = "LEX003"
                          Range = TextRange.create start (index - start)
                          Message =
                            (if floating then
                                 "malformed float literal"
                             else
                                 "malformed integer literal") }
                    )
            elif current = '"' then
                index <- index + 1
                let mutable terminated = false

                while index < text.Length && not terminated do
                    cancellation.ThrowIfCancellationRequested()

                    match text[index] with
                    | '"' ->
                        index <- index + 1
                        terminated <- true
                    | '\r'
                    | '\n' -> index <- text.Length
                    | '\\' when index + 1 < text.Length -> index <- escapeEnd index
                    | _ -> index <- index + 1

                addToken (if terminated then String else Invalid) start index

                if not terminated then
                    diagnostics.Add(
                        { Id = "LEX004"
                          Range = TextRange.create start (index - start)
                          Message = "unterminated string literal" }
                    )
            else
                index <- index + 1

                if inHole () then
                    match current with
                    | '('
                    | '['
                    | '{' -> setDepth (depth () + 1)
                    | ')'
                    | ']'
                    | '}' -> setDepth (depth () - 1)
                    | _ -> ()

                let pair combined single =
                    if index < text.Length && text[index] = '=' then
                        index <- index + 1
                        addToken combined start index
                    else
                        addSingle single start

                match current with
                | ';' -> addSingle Semicolon start
                | ':' -> addSingle Colon start
                | ',' -> addSingle Comma start
                | '.' when index < text.Length && text[index] = '.' ->
                    index <- index + 1

                    if index < text.Length && text[index] = '=' then
                        index <- index + 1
                        addToken DotDotEqual start index
                    else
                        addToken DotDot start index
                | '.' -> addSingle Dot start
                | '(' -> addSingle LeftParen start
                | ')' -> addSingle RightParen start
                | '[' -> addSingle LeftBracket start
                | ']' -> addSingle RightBracket start
                | '{' -> addSingle LeftBrace start
                | '}' -> addSingle RightBrace start
                | '+' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken PlusEqual start index
                | '+' -> addSingle Plus start
                | '-' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken MinusEqual start index
                | '-' -> addSingle Minus start
                | '*' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken StarEqual start index
                | '*' -> addSingle Star start
                | '/' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken SlashEqual start index
                | '/' -> addSingle Slash start
                | '%' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken PercentEqual start index
                | '%' -> addSingle Percent start
                | '&' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken AmpersandEqual start index
                | '&' -> addSingle Ampersand start
                | '^' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken CaretEqual start index
                | '^' -> addSingle Caret start
                | '~' -> addSingle Tilde start
                | '@' -> addSingle At start
                | '=' when index < text.Length && text[index] = '>' ->
                    index <- index + 1
                    addToken FatArrow start index
                | '=' -> pair EqualEqual Equal
                | '<' when index < text.Length && text[index] = '<' ->
                    index <- index + 1

                    if index < text.Length && text[index] = '=' then
                        index <- index + 1
                        addToken LessLessEqual start index
                    else
                        addToken LessLess start index
                | '<' -> pair LessEqual Less
                | '>' when index < text.Length && text[index] = '>' ->
                    index <- index + 1

                    if index < text.Length && text[index] = '=' then
                        index <- index + 1
                        addToken GreaterGreaterEqual start index
                    else
                        addToken GreaterGreater start index
                | '>' -> pair GreaterEqual Greater
                | '!' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken BangEqual start index
                | '|' when index < text.Length && text[index] = '=' ->
                    index <- index + 1
                    addToken PipeEqual start index
                | '|' -> addSingle Pipe start
                | _ ->
                    addSingle Invalid start

                    diagnostics.Add(
                        { Id = "LEX001"
                          Range = TextRange.create start 1
                          Message = $"invalid character '{current}'" }
                    )

        cancellation.ThrowIfCancellationRequested()

        if interpolation.Count > 0 then
            diagnostics.Add
                { Id = "LEX004"
                  Range = TextRange.create text.Length 0
                  Message = "unterminated interpolated string literal" }

        items.Add(
            Token
                { Kind = EndOfFile
                  Text = ""
                  Range = TextRange.create text.Length 0 }
        )

        items.ToArray(), diagnostics |> Seq.toList

    let lex source =
        lexWithCancellation CancellationToken.None source

    let reconstruct lexemes =
        lexemes
        |> Array.choose (function
            | Trivia(_, text, _) -> Some text
            | Token token when token.Kind <> EndOfFile -> Some token.Text
            | _ -> None)
        |> String.concat ""

// Parser builds syntax from lexer output or an expression token list and records
// recovery diagnostics. One parseCore owns cursor/depth state so nested productions
// share bounds while separate files and expression requests cannot leak parse state.
[<RequireQualifiedAccess>]
module Parser =
    type private ParseMode =
        | File
        | Expression
        | Type

    let private expressionStart expression =
        match expression with
        | IntegerExpression token
        | FloatExpression token
        | CharacterExpression token
        | StringExpression token
        | BooleanExpression(token, _)
        | NameExpression token -> token.Range.Start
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
        | CallExpression(_, _, range)
        | MemberExpression(_, _, range)
        | BracketExpression(_, _, range)
        | TupleExpression(_, range)
        | ProductExpression(_, _, range)
        | FixedArrayExpression(_, range)
        | FixedArrayRepeatExpression(_, _, range)
        | MatchExpression(_, _, range)
        | ArmBlockExpression(_, _, range)
        | IsExpression(_, _, _, range)
        | ClosureExpression(_, _, _, range)
        | InvalidExpression range -> range.Start

    let private parseCore
        (cancellation: CancellationToken)
        fileId
        (lexemes: Lexeme array)
        (lexicalDiagnostics: SyntaxDiagnostic list)
        mode
        =
        let tokens =
            lexemes
            |> Array.choose (fun lexeme ->
                cancellation.ThrowIfCancellationRequested()

                match lexeme with
                | Token token -> Some token
                | Trivia _ -> None)

        let diagnostics = ResizeArray<SyntaxDiagnostic>(lexicalDiagnostics)
        let missing = ResizeArray<MissingToken>()
        let functions = ResizeArray<FunctionSyntax>()
        let constants = ResizeArray<ConstantSyntax>()
        let types = ResizeArray<TypeDeclarationSyntax>()
        let typeAliases = ResizeArray<TypeAliasSyntax>()
        let interfaces = ResizeArray<InterfaceSyntax>()
        let conformances = ResizeArray<ConformanceSyntax>()
        let constantInitializers = ResizeArray<TextRange>()
        let mutable position = 0
        let maxNestingDepth = 128
        let mutable nestingDepth = 0
        let mutable nestingReported = false
        let mutable blockTailAllowed = false
        let mutable blockTail: ExpressionSyntax option = None
        let mutable emptyProductAllowed = true

        let withEmptyProductContext allowEmptyProduct (parse: unit -> 'T) : 'T =
            let previous = emptyProductAllowed
            emptyProductAllowed <- allowEmptyProduct

            try
                parse ()
            finally
                emptyProductAllowed <- previous

        // Both entry points provide an EOF sentinel. advance leaves it in place;
        // expect records a zero-width missing token without consuming unrelated input.
        // Productions and their enclosing recovery loops must therefore ensure progress.
        let current () =
            cancellation.ThrowIfCancellationRequested()
            tokens[Math.Min(position, tokens.Length - 1)]

        let previous () = tokens[Math.Max(0, position - 1)]
        let at kind = (current ()).Kind = kind

        let atNext kind =
            position + 1 < tokens.Length && tokens[position + 1].Kind = kind

        let advance () =
            let token = current ()

            if token.Kind <> EndOfFile then
                position <- position + 1

            token

        let expect id kind message =
            if at kind then
                Some(advance ())
            else
                let range = TextRange.create (current ()).Range.Start 0
                missing.Add({ Expected = kind; Range = range })

                diagnostics.Add(
                    { Id = id
                      Range = range
                      Message = message }
                )

                None

        let rangeFrom start =
            TextRange.create start (Math.Max(0, TextRange.finish (previous ()).Range - start))

        let reportNesting () =
            if not nestingReported then
                diagnostics.Add
                    { Id = "SYN188"
                      Range = (current ()).Range
                      Message = $"syntax nesting exceeds the admitted depth of {maxNestingDepth}" }

                nestingReported <- true

        // Recursive type/unary/pattern/block entries balance depth with finally.
        // Iteratively built operator/postfix chains use separate constructed-depth
        // counters: a shallow parser stack can still construct a deeply nested tree.
        // Report SYN188 once per call and recover to the production's delimiters.
        let enterNesting () =
            if nestingDepth >= maxNestingDepth then
                reportNesting ()
                false
            else
                nestingDepth <- nestingDepth + 1
                true

        let leaveNesting () = nestingDepth <- nestingDepth - 1

        let admitConstructedDepth depth =
            if depth >= maxNestingDepth then
                reportNesting ()
                false
            else
                true

        let recoverUntil boundaries =
            while not (at EndOfFile) && not (boundaries |> Set.contains (current ()).Kind) do
                advance () |> ignore

        let recoverBlock () =
            let mutable depth = 0
            let mutable finished = false

            while not finished && not (at EndOfFile) do
                match (current ()).Kind with
                | LeftBrace ->
                    depth <- depth + 1
                    advance () |> ignore
                | RightBrace ->
                    advance () |> ignore

                    if depth <= 1 then finished <- true else depth <- depth - 1
                | _ -> advance () |> ignore

        // Bracket items remain token slices for later type/constant/contract parsing.
        // Only top-level commas split items; nested delimiters must stay in the slice.
        let parseBracketItems () =
            let items = ResizeArray<BracketItemSyntax>()
            expect "SYN051" LeftBracket "expected '['" |> ignore
            let currentTokens = ResizeArray<Token>()
            let mutable parentheses = 0
            let mutable brackets = 0
            let mutable braces = 0

            let finishItem () =
                if currentTokens.Count > 0 then
                    let values = currentTokens |> Seq.toList
                    let first, last = values.Head, values |> List.last

                    items.Add(
                        { Tokens = values
                          Range = TextRange.create first.Range.Start (TextRange.finish last.Range - first.Range.Start) }
                    )

                    currentTokens.Clear()

            while not (at EndOfFile)
                  && not (at RightBracket && parentheses = 0 && brackets = 0 && braces = 0) do
                if at Comma && parentheses = 0 && brackets = 0 && braces = 0 then
                    finishItem ()
                    advance () |> ignore
                else
                    let token = advance ()
                    currentTokens.Add token

                    match token.Kind with
                    | LeftParen -> parentheses <- parentheses + 1
                    | RightParen -> parentheses <- Math.Max(0, parentheses - 1)
                    | LeftBracket -> brackets <- brackets + 1
                    | RightBracket -> brackets <- Math.Max(0, brackets - 1)
                    | LeftBrace -> braces <- braces + 1
                    | RightBrace -> braces <- Math.Max(0, braces - 1)
                    | _ -> ()

            finishItem ()
            expect "SYN052" RightBracket "expected ']' after bracket items" |> ignore
            items |> Seq.toList

        let identifier text =
            at Identifier && (current ()).Text = text

        // A callable type starts with `func`, possibly after `unsafe` and the contextual prefix
        // words (`scoped`, `escaping`, `must_drop`, `noalloc`, `nonblocking`, `no_panic`,
        // `no_trap`), in any order: the signature parser reports a misordered or repeated prefix
        // (SYN179). The prefix words stay ordinary identifiers elsewhere, so a run of them is a
        // callable start only when `func` follows it.
        let callableStart () =
            let prefix (token: Token) =
                token.Kind = UnsafeKeyword
                || (token.Kind = Identifier
                    && (match token.Text with
                        | "scoped"
                        | "escaping"
                        | "must_drop"
                        | "noalloc"
                        | "nonblocking"
                        | "no_panic"
                        | "no_trap" -> true
                        | _ -> false))

            let rec scan offset =
                position + offset < tokens.Length
                && (tokens[position + offset].Kind = FuncKeyword
                    || (prefix tokens[position + offset] && scan (offset + 1)))

            scan 0

        let parseInvocation () =
            if at ChangeKeyword then
                advance () |> ignore
                Change
            elif at TakeKeyword then
                advance () |> ignore
                Take
            else
                Look

        let peekKind offset =
            if position + offset < tokens.Length then
                Some tokens[position + offset].Kind
            else
                None

        let namedSlotStart () =
            (at Identifier || at InKeyword) && peekKind 1 = Some Colon

        let parseSlotName diagnostic message =
            if at Identifier || at InKeyword then
                Some(advance ())
            else
                expect diagnostic Identifier message

        let parseCallableSignature parseType =
            expect "SYN180" LeftParen "expected '(' before callable parameters" |> ignore
            let parameters = ResizeArray<CallableParameterSyntax>()
            let mutable more = not (at RightParen)

            while more && not (at EndOfFile) do
                let parameterStart = (current ()).Range.Start
                let mode = parseInvocation ()

                let name, type' =
                    if namedSlotStart () then
                        let name = parseSlotName "SYN016" "expected callable parameter name"

                        expect "SYN195" Colon "expected ':' after callable parameter name" |> ignore

                        name, parseType ()
                    else
                        let type' = parseType ()

                        if at Identifier then
                            diagnostics.Add
                                { Id = "SYN197"
                                  Range = (current ()).Range
                                  Message = "typed parameters use 'name: Type'" }

                            advance () |> ignore

                        None, type'

                parameters.Add
                    { Mode = mode
                      Type = type'
                      Name = name
                      Range = rangeFrom parameterStart }

                if at Comma then
                    advance () |> ignore
                    more <- not (at RightParen)
                else
                    more <- false

            expect "SYN181" RightParen "expected ')' after callable parameters" |> ignore

            let result =
                if at Colon then
                    advance () |> ignore
                    Some(parseType ())
                else
                    None

            let failure =
                if at FailsKeyword then
                    advance () |> ignore
                    Some(parseType ())
                else
                    None

            let execution =
                if at SuspendsKeyword then
                    advance () |> ignore

                    if at AlwaysKeyword then
                        advance () |> ignore
                        Some SuspendingExecutionSyntax
                    else
                        Some SelectableExecutionSyntax
                else
                    None

            parameters |> Seq.toList, result, failure, execution

        // A trailing effect list after a failure set (`fails A | B [noalloc]`) parses as the type
        // arguments of the set's last member; it is the declaration's effect list, as after a
        // single failure type, so it is split off that member (SEM075 otherwise, rev-residuals r2 P3-1).
        let liftFailureSetEffects split parsed =
            match parsed with
            | Some({ Boundary = FailureSetSyntax members } as set) when not members.IsEmpty ->
                match split (Some(List.last members)) with
                | Some stripped, effects when not (List.isEmpty effects) ->
                    Some
                        { set with
                            Boundary = FailureSetSyntax(List.take (members.Length - 1) members @ [ stripped ]) },
                    effects
                | _ -> parsed, []
            | _ -> split parsed

        let splitCallableEffectsOf parsed =
            match parsed with
            | Some type' when
                not type'.Arguments.IsEmpty
                && (type'.Arguments
                    |> List.forall (fun item ->
                        match item.Tokens with
                        | [ token ] ->
                            token.Text = "noalloc"
                            || token.Text = "nonblocking"
                            || token.Text = "no_panic"
                            || token.Text = "no_trap"
                            || token.Text = "Blocking"
                        | { Kind = Identifier; Text = "uses" } :: { Kind = LeftParen } :: rest ->
                            not rest.IsEmpty && (List.last rest).Kind = RightParen
                        | _ -> false))
                ->
                Some { type' with Arguments = [] }, type'.Arguments
            | value -> value, []

        let splitCallableEffects parsed =
            liftFailureSetEffects splitCallableEffectsOf parsed

        let rec parseType () = parseTypeAt true

        and parseTypeAt allowSets =
            if enterNesting () then
                try
                    let first = parseTypeCore ()

                    if allowSets && at Pipe then
                        let members = ResizeArray<TypeSyntax>()
                        members.Add first

                        while at Pipe do
                            advance () |> ignore
                            members.Add(parseTypeCore ())

                        { first with
                            Boundary = FailureSetSyntax(members |> Seq.toList)
                            Name = None
                            Arguments = []
                            Associated = None
                            FixedArray = None
                            Range = rangeFrom first.Range.Start }
                    else
                        first
                finally
                    leaveNesting ()
            else
                let range = (current ()).Range

                recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])

                { Boundary = NamedTypeSyntax
                  Name = None
                  Arguments = []
                  Associated = None
                  FixedArray = None
                  Range = range }

        and parseTypeCore () =
            let start = (current ()).Range.Start

            if at LeftBracket then
                advance () |> ignore
                let element = parseType ()

                expect "SYN078" Semicolon "expected ';' between fixed-array element type and length"
                |> ignore

                let length =
                    if at RightBracket then
                        diagnostics.Add
                            { Id = "SYN079"
                              Range = (current ()).Range
                              Message = "expected fixed-array length" }

                        None
                    else
                        Some(parseExpression ())

                expect "SYN052" RightBracket "expected ']' after fixed-array type" |> ignore

                { Boundary = NamedTypeSyntax
                  Name = None
                  Arguments = []
                  Associated = None
                  FixedArray = Some(element, length)
                  Range = rangeFrom start }
            elif at LeftParen then
                advance () |> ignore
                let first = parseType ()

                if at Comma then
                    let values = ResizeArray<TypeSyntax>()
                    values.Add first

                    while at Comma do
                        advance () |> ignore

                        if not (at RightParen) then
                            values.Add(parseType ())

                    if values.Count < 2 then
                        diagnostics.Add
                            { Id = "SYN186"
                              Range = rangeFrom start
                              Message = "tuple type requires at least two elements" }

                    expect "SYN182" RightParen "expected ')' after tuple type" |> ignore

                    { Boundary = TupleSyntax(values |> Seq.toList)
                      Name = None
                      Arguments = []
                      Associated = None
                      FixedArray = None
                      Range = rangeFrom start }
                else
                    expect "SYN182" RightParen "expected ')' after grouped type" |> ignore
                    { first with Range = rangeFrom start }
            elif callableStart () then
                let unsafe =
                    if at UnsafeKeyword then
                        advance () |> ignore
                        true
                    else
                        false

                let takeFlag text =
                    if identifier text then
                        advance () |> ignore
                        true
                    else
                        false

                let scoped = takeFlag "scoped"
                let escaping = takeFlag "escaping"

                let mustDrop =
                    if identifier "must_drop" then
                        Some((advance ()).Range)
                    else
                        None

                let noAlloc = takeFlag "noalloc"
                let nonblocking = takeFlag "nonblocking"
                let noPanic = takeFlag "no_panic"
                let noTrap = takeFlag "no_trap"

                expect "SYN179" FuncKeyword "expected 'func' in callable type" |> ignore
                let invocation = parseInvocation ()

                let parameters, parsedResult, parsedFailure, execution =
                    parseCallableSignature parseType

                let result, resultEffects = splitCallableEffects parsedResult
                let failure, failureEffects = splitCallableEffects parsedFailure

                let effects =
                    resultEffects
                    @ failureEffects
                    @ (if at LeftBracket then parseBracketItems () else [])

                { Boundary =
                    CallableSyntax
                        { Unsafe = unsafe
                          Scoped = scoped
                          Escaping = escaping
                          MustDrop = mustDrop
                          NoAlloc = noAlloc
                          NonBlocking = nonblocking
                          NoPanic = noPanic
                          NoTrap = noTrap
                          Invocation = invocation
                          Parameters = parameters
                          Result = result
                          Failure = failure
                          Execution = execution
                          Effects = effects }
                  Name = None
                  Arguments = []
                  Associated = None
                  FixedArray = None
                  Range = rangeFrom start }
            elif at ExternKeyword then
                advance () |> ignore

                expect "SYN102" LeftParen "expected '(' after 'extern' in function-pointer type"
                |> ignore

                let convention = expect "SYN103" String "expected calling convention string"
                expect "SYN104" RightParen "expected ')' after calling convention" |> ignore

                expect "SYN105" UnsafeKeyword "foreign function-pointer type must be unsafe"
                |> ignore

                expect "SYN106" FuncKeyword "expected 'func' in foreign function-pointer type"
                |> ignore

                expect "SYN107" LeftParen "expected '(' before foreign function-pointer parameters"
                |> ignore

                let parameters = ResizeArray<TypeSyntax>()
                let mutable more = not (at RightParen)

                while more && not (at EndOfFile) do
                    if namedSlotStart () then
                        parseSlotName "SYN016" "expected foreign parameter name" |> ignore

                        expect "SYN195" Colon "expected ':' after foreign parameter name" |> ignore

                    parameters.Add(parseType ())

                    if at Identifier then
                        diagnostics.Add
                            { Id = "SYN197"
                              Range = (current ()).Range
                              Message = "typed parameters use 'name: Type'" }

                        advance () |> ignore

                    if at Comma then advance () |> ignore else more <- false

                expect "SYN108" RightParen "expected ')' after foreign function-pointer parameters"
                |> ignore

                expect "SYN109" Colon "expected ':' before foreign function-pointer result"
                |> ignore

                let result = parseType ()

                { Boundary = ForeignFunctionSyntax(convention, parameters |> Seq.toList, Some result)
                  Name = None
                  Arguments = []
                  Associated = None
                  FixedArray = None
                  Range = rangeFrom start }
            else
                let boundary =
                    if at OpaqueKeyword then
                        advance () |> ignore
                        OpaqueInterfaceSyntax
                    elif at ErasedKeyword then
                        advance () |> ignore
                        ErasedInterfaceSyntax
                    else
                        NamedTypeSyntax

                let name = expect "SYN009" Identifier "expected type"
                let ownerArguments = if at LeftBracket then parseBracketItems () else []

                let associated =
                    if at Dot then
                        advance () |> ignore
                        expect "SYN077" Identifier "expected associated type name"
                    else
                        None

                let arguments =
                    if associated.IsSome && at LeftBracket then
                        parseBracketItems ()
                    else
                        ownerArguments

                { Boundary = boundary
                  Name = name
                  Arguments = arguments
                  Associated = associated
                  FixedArray = None
                  Range = rangeFrom start }

        and parseGenericParameters () =
            let parameters = ResizeArray<GenericParameterSyntax>()

            let parseConstructorArity () =
                if not (at LeftBracket) then
                    0
                else
                    advance () |> ignore
                    let mutable arity = 0
                    let mutable more = not (at RightBracket)

                    while more && not (at EndOfFile) do
                        match expect "SYN088" Identifier "expected '_' constructor hole" with
                        | Some hole when hole.Text = "_" -> arity <- arity + 1
                        | Some hole ->
                            diagnostics.Add
                                { Id = "SYN088"
                                  Range = hole.Range
                                  Message = "constructor parameters contain only '_' holes" }
                        | None -> ()

                        if at Comma then advance () |> ignore else more <- false

                    expect "SYN089" RightBracket "expected ']' after constructor holes" |> ignore
                    arity

            if at LeftBracket then
                advance () |> ignore
                let mutable more = not (at RightBracket)

                while more && not (at EndOfFile) do
                    if at ConstKeyword then
                        advance () |> ignore
                        let name = expect "SYN053" Identifier "expected const parameter name"
                        expect "SYN054" Colon "expected ':' after const parameter name" |> ignore
                        let type' = parseType ()

                        name
                        |> Option.iter (fun name -> parameters.Add(ConstParameterSyntax(name, type')))
                    else
                        expect "SYN053" Identifier "expected type parameter"
                        |> Option.iter (fun name ->
                            let arity = parseConstructorArity ()

                            if arity = 0 then
                                parameters.Add(TypeParameterSyntax name)
                            else
                                parameters.Add(ConstructorParameterSyntax(name, arity)))

                    if at Comma then advance () |> ignore else more <- false

                expect "SYN052" RightBracket "expected ']' after generic parameters" |> ignore

            parameters |> Seq.toList

        and parseExpression () = parseCatch ()

        // The grammar context of an empty product `Name {}` (D15, FR1 S6) has one owner:
        // an expression at the outer level of a control header leaves empty braces to the
        // control body (parseHeaderExpression); an expression inside delimiters (call
        // arguments, parentheses and tuples, array and repeat literals, field values,
        // interpolation holes, an unsafe body) admits them again (parseDelimitedExpression).
        and parseHeaderExpression () =
            withEmptyProductContext false parseExpression

        and parseDelimitedExpression () =
            withEmptyProductContext true parseExpression

        // A brace-delimited arm list or block ends any control-header context: an
        // empty product `Name {}` is admitted again inside it.
        and parseMatchArms closingId closingMessage =
            withEmptyProductContext true (fun () -> parseMatchArmsCore closingId closingMessage)

        and parseMatchArmsCore closingId closingMessage =
            let arms = ResizeArray<MatchArmSyntax>()

            while not (at RightBrace) && not (at EndOfFile) do
                let armStart = (current ()).Range.Start
                let pattern = parsePattern ()

                let condition =
                    if at IfKeyword then
                        advance () |> ignore
                        Some(parseExpression ())
                    else
                        None

                expect "SYN037" FatArrow "expected '=>' after match pattern" |> ignore

                let value =
                    if at LeftBrace then
                        parseArmBlock ()
                    else
                        parseExpression ()

                expect "SYN038" Comma "expected ',' after match arm" |> ignore

                arms.Add
                    { Pattern = pattern
                      Condition = condition
                      Value = value
                      Range = rangeFrom armStart }

            expect closingId RightBrace closingMessage |> ignore
            arms |> Seq.toList

        and parseCatch () =
            let left = parseLogicalOr ()

            if at CatchKeyword then
                advance () |> ignore
                expect "SYN080" LeftBrace "expected '{' after catch" |> ignore
                let arms = parseMatchArms "SYN081" "expected '}' after catch"
                // A leading try covers the complete catch value, including a
                // handler's fresh failure. Keep all other unary binding unchanged.
                let rec attachCatch expression =
                    match expression with
                    | TryExpression(operand, prefix) -> TryExpression(attachCatch operand, rangeFrom prefix.Start)
                    | _ -> CatchExpression(expression, arms, rangeFrom (expressionStart expression))

                attachCatch left
            else
                left

        and parseLogicalOr () =
            parseLogical parseLogicalAnd OrKeyword Or

        and parseLogicalAnd () =
            parseLogical parseEquality AndKeyword And

        and parseLogical next token operator =
            let mutable left = next ()
            let mutable depth = 0

            while at token do
                if admitConstructedDepth depth then
                    depth <- depth + 1
                    let start = expressionStart left
                    advance () |> ignore
                    left <- BinaryExpression(left, operator, next (), rangeFrom start)
                else
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])

            left

        and ungroupedRange expression =
            match expression with
            | RangeExpression _ -> true
            | _ -> false

        and rejectMixedRangeComparison range left right =
            if ungroupedRange left || ungroupedRange right then
                diagnostics.Add
                    { Id = "SYN200"
                      Range = range
                      Message = "range and comparison operators require parentheses when mixed" }

        and parseEquality () =
            let mutable left = parseComparison ()
            let mutable depth = 0

            while at EqualEqual || at BangEqual do
                if admitConstructedDepth depth then
                    depth <- depth + 1
                    let start = expressionStart left
                    let operator = if at EqualEqual then EqualTo else NotEqualTo
                    advance () |> ignore
                    let right = parseComparison ()
                    rejectMixedRangeComparison (rangeFrom start) left right
                    left <- BinaryExpression(left, operator, right, rangeFrom start)
                else
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])

            left

        and parseComparison () =
            let mutable left = parseRange ()
            let mutable running = true
            let mutable depth = 0

            while running do
                if at IsKeyword then
                    if admitConstructedDepth depth then
                        depth <- depth + 1
                        let start = expressionStart left in
                        advance () |> ignore

                        let negated =
                            if at NotKeyword then
                                advance () |> ignore
                                true
                            else
                                false

                        left <- IsExpression(left, negated, parsePattern (), rangeFrom start)
                    else
                        recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                        running <- false
                else
                    let operator =
                        match (current ()).Kind with
                        | Less -> Some LessThan
                        | LessEqual -> Some LessThanOrEqual
                        | Greater -> Some GreaterThan
                        | GreaterEqual -> Some GreaterThanOrEqual
                        | _ -> None

                    match operator with
                    | Some operator when admitConstructedDepth depth ->
                        depth <- depth + 1
                        let start = expressionStart left in
                        advance () |> ignore
                        let right = parseRange ()
                        rejectMixedRangeComparison (rangeFrom start) left right
                        left <- BinaryExpression(left, operator, right, rangeFrom start)
                    | Some _ ->
                        recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                        running <- false
                    | None -> running <- false

            left

        and parseRange () =
            let left = parseBitOr ()

            if at DotDot || at DotDotEqual then
                let start = expressionStart left
                let inclusive = at DotDotEqual
                advance () |> ignore
                let right = parseBitOr ()
                let value = RangeExpression(left, right, inclusive, rangeFrom start)

                if at DotDot || at DotDotEqual then
                    diagnostics.Add
                        { Id = "SYN201"
                          Range = (current ()).Range
                          Message = "range operators are nonassociative" }

                    advance () |> ignore
                    parseBitOr () |> ignore

                value
            else
                left

        and isUngroupedArithmetic expression =
            match expression with
            | BinaryExpression(_, (Add | Subtract | Multiply | Divide | Remainder), _, _) -> true
            | _ -> false

        and isUngroupedBit expression =
            match expression with
            | BinaryExpression(_, (BitAnd | BitOr | BitXor | ShiftLeft | ShiftRight), _, _)
            | UnaryExpression(BitNot, _, _) -> true
            | _ -> false

        and rejectMixedFamilies operator range left right =
            let operatorIsBit =
                match operator with
                | BitAnd
                | BitOr
                | BitXor
                | ShiftLeft
                | ShiftRight -> true
                | _ -> false

            let operatorIsArithmetic =
                match operator with
                | Add
                | Subtract
                | Multiply
                | Divide
                | Remainder -> true
                | _ -> false

            if
                (operatorIsBit && (isUngroupedArithmetic left || isUngroupedArithmetic right))
                || (operatorIsArithmetic && (isUngroupedBit left || isUngroupedBit right))
            then
                diagnostics.Add
                    { Id = "SYN199"
                      Range = range
                      Message = "unparenthesized arithmetic and bitwise operators cannot mix" }

        and parseBitOr () =
            let mutable left = parseBitXor ()
            let mutable running = true
            let mutable depth = 0

            while running do
                match (current ()).Kind with
                | Pipe when admitConstructedDepth depth ->
                    depth <- depth + 1
                    let start = expressionStart left
                    advance () |> ignore
                    let right = parseBitXor ()
                    rejectMixedFamilies BitOr (rangeFrom start) left right
                    left <- BinaryExpression(left, BitOr, right, rangeFrom start)
                | Pipe ->
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                    running <- false
                | _ -> running <- false

            left

        and parseBitXor () =
            let mutable left = parseBitAnd ()
            let mutable running = true
            let mutable depth = 0

            while running do
                match (current ()).Kind with
                | Caret when admitConstructedDepth depth ->
                    depth <- depth + 1
                    let start = expressionStart left
                    advance () |> ignore
                    let right = parseBitAnd ()
                    rejectMixedFamilies BitXor (rangeFrom start) left right
                    left <- BinaryExpression(left, BitXor, right, rangeFrom start)
                | Caret ->
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                    running <- false
                | _ -> running <- false

            left

        and parseBitAnd () =
            let mutable left = parseShift ()
            let mutable running = true
            let mutable depth = 0

            while running do
                match (current ()).Kind with
                | Ampersand when admitConstructedDepth depth ->
                    depth <- depth + 1
                    let start = expressionStart left
                    advance () |> ignore
                    let right = parseShift ()
                    rejectMixedFamilies BitAnd (rangeFrom start) left right
                    left <- BinaryExpression(left, BitAnd, right, rangeFrom start)
                | Ampersand ->
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                    running <- false
                | _ -> running <- false

            left

        and parseShift () =
            let mutable left = parseSum ()
            let mutable running = true
            let mutable depth = 0

            while running do
                let operator =
                    match (current ()).Kind with
                    | LessLess -> Some ShiftLeft
                    | GreaterGreater -> Some ShiftRight
                    | _ -> None

                match operator with
                | Some operator when admitConstructedDepth depth ->
                    depth <- depth + 1
                    let start = expressionStart left
                    advance () |> ignore
                    let right = parseSum ()
                    rejectMixedFamilies operator (rangeFrom start) left right
                    left <- BinaryExpression(left, operator, right, rangeFrom start)
                | Some _ ->
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                    running <- false
                | None -> running <- false

            left

        and parseSum () =
            let mutable left = parseProduct ()
            let mutable running = true
            let mutable depth = 0

            while running do
                match (current ()).Kind with
                | (Plus | Minus) as kind when admitConstructedDepth depth ->
                    depth <- depth + 1
                    let start = expressionStart left
                    advance () |> ignore
                    let right = parseProduct ()
                    rejectMixedFamilies (if kind = Plus then Add else Subtract) (rangeFrom start) left right

                    left <- BinaryExpression(left, (if kind = Plus then Add else Subtract), right, rangeFrom start)
                | Plus
                | Minus ->
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                    running <- false
                | _ -> running <- false

            left

        and parseProduct () =
            let mutable left = parseUnary ()
            let mutable running = true
            let mutable depth = 0

            while running do
                let operator =
                    match (current ()).Kind with
                    | Star -> Some Multiply
                    | Slash -> Some Divide
                    | Percent -> Some Remainder
                    | _ -> None

                match operator with
                | Some operator when admitConstructedDepth depth ->
                    depth <- depth + 1
                    let start = expressionStart left in
                    advance () |> ignore
                    let right = parseUnary ()
                    rejectMixedFamilies operator (rangeFrom start) left right
                    left <- BinaryExpression(left, operator, right, rangeFrom start)
                | Some _ ->
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                    running <- false
                | None -> running <- false

            left

        and parseUnary () =
            if enterNesting () then
                try
                    parseUnaryCore ()
                finally
                    leaveNesting ()
            else
                let range = (current ()).Range

                recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                InvalidExpression range

        and parseUnaryCore () =
            if at FailKeyword || at AttemptKeyword || at TryKeyword || at AwaitKeyword then
                let token = advance ()

                if token.Kind = TryKeyword && at TakeKeyword then
                    diagnostics.Add
                        { Id = "SYN185"
                          Range = (current ()).Range
                          Message = "try consumes Result data; remove 'take'" }

                let operand = parseUnary ()

                match token.Kind with
                | FailKeyword -> FailExpression(operand, rangeFrom token.Range.Start)
                | AttemptKeyword -> AttemptExpression(operand, rangeFrom token.Range.Start)
                | AwaitKeyword -> AwaitExpression(operand, rangeFrom token.Range.Start)
                | _ -> TryExpression(operand, rangeFrom token.Range.Start)
            elif at ChangeKeyword || at TakeKeyword then
                let token = advance ()
                let mode = if token.Kind = ChangeKeyword then Change else Take
                let operand = parseUnary ()

                if mode = Take && at Identifier && (current ()).Text = "with" then
                    advance () |> ignore
                    expect "SYN027" LeftBrace "expected '{' after 'with'" |> ignore
                    let fields = ResizeArray<Token option * ExpressionSyntax>()

                    while not (at RightBrace) && not (at EndOfFile) do
                        let name = expect "SYN023" Identifier "expected field name"
                        expect "SYN024" Colon "expected ':' after field name" |> ignore
                        fields.Add(name, parseDelimitedExpression ())

                        if at Comma then
                            advance () |> ignore
                        elif not (at RightBrace) then
                            diagnostics.Add(
                                { Id = "SYN025"
                                  Range = (current ()).Range
                                  Message = "expected ',' between fields" }
                            )

                    expect "SYN026" RightBrace "expected '}' after with-update" |> ignore
                    WithUpdateExpression(mode, operand, fields |> Seq.toList, rangeFrom token.Range.Start)
                else
                    PassingExpression(mode, operand, rangeFrom token.Range.Start)
            elif at Minus then
                let start = (advance ()).Range.Start in UnaryExpression(Negate, parseUnary (), rangeFrom start)
            elif at NotKeyword then
                let start = (advance ()).Range.Start in UnaryExpression(Not, parseUnary (), rangeFrom start)
            elif at Tilde then
                let start = (advance ()).Range.Start
                UnaryExpression(BitNot, parseUnary (), rangeFrom start)
            else
                parsePrimary ()

        and parsePattern () =
            if enterNesting () then
                try
                    let start = (current ()).Range.Start
                    let mutable pattern = parsePatternCore ()
                    let mutable depth = 0

                    while at Pipe && admitConstructedDepth depth do
                        depth <- depth + 1
                        advance () |> ignore
                        pattern <- AlternativePattern(pattern, parsePatternCore (), rangeFrom start)

                    pattern
                finally
                    leaveNesting ()
            else
                let range = (current ()).Range

                recoverUntil (Set.ofList [ FatArrow; Comma; RightParen; RightBrace ])
                WildcardPattern range

        and parsePatternCore () =
            let start = (current ()).Range.Start

            let explicitTake =
                if at TakeKeyword then
                    advance () |> ignore
                    true
                else
                    false

            let payload () =
                let values = ResizeArray<PatternSyntax>()

                if at LeftParen then
                    advance () |> ignore

                    if not (at RightParen) then
                        values.Add(parsePattern ())

                        while at Comma do
                            advance () |> ignore

                            if not (at RightParen) then
                                values.Add(parsePattern ())

                    expect "SYN033" RightParen "expected ')' after case pattern" |> ignore

                values |> Seq.toList

            let product name =
                advance () |> ignore
                let fields = ResizeArray<Token option * PatternSyntax>()
                let mutable rest = false

                while not (at RightBrace) && not (at EndOfFile) do
                    let before = position

                    if at DotDot then
                        advance () |> ignore
                        rest <- true
                    else
                        let fieldName = expect "SYN047" Identifier "expected product-pattern field"

                        let pattern =
                            if at Colon then
                                advance () |> ignore
                                parsePattern ()
                            else
                                match fieldName with
                                | Some name -> BindingPattern(name, false)
                                | None -> WildcardPattern((current ()).Range)

                        fields.Add(fieldName, pattern)

                    if at Comma then
                        advance () |> ignore
                    elif not (at RightBrace) then
                        diagnostics.Add(
                            { Id = "SYN048"
                              Range = (current ()).Range
                              Message = "expected ',' between product-pattern fields" }
                        )

                    if position = before then
                        advance () |> ignore

                expect "SYN049" RightBrace "expected '}' after product pattern" |> ignore
                ProductPattern(name, fields |> Seq.toList, rest, rangeFrom start)

            // `-` applies only to an integer literal; Rune and byte literals take no sign.
            let scalarLiteral () =
                let literalStart = (current ()).Range.Start
                let negative = at Minus

                if negative then
                    advance () |> ignore

                if at Integer || (not negative && (at Character || at ByteCharacter)) then
                    let token = advance ()

                    Some
                        { Negative = negative
                          Token = token
                          Range = rangeFrom literalStart }
                else
                    diagnostics.Add(
                        { Id = "SYN202"
                          Range = (current ()).Range
                          Message = "expected an integer literal after '-' in a pattern" }
                    )

                    // A signed character literal is still one pattern operand; skip it so
                    // the arm recovers at its '=>'.
                    if at Character || at ByteCharacter then
                        advance () |> ignore

                    None

            let parsed =
                match (current ()).Kind with
                | Dot ->
                    advance () |> ignore
                    let caseName = expect "SYN034" Identifier "expected case name"
                    CasePattern(None, caseName, payload (), rangeFrom start)
                | Identifier ->
                    let name = advance ()

                    if name.Text = "_" then
                        WildcardPattern name.Range
                    elif at Colon then
                        advance () |> ignore
                        TypeAscribedPattern(name, explicitTake, parseTypeAt false, rangeFrom start)
                    elif at Dot then
                        advance () |> ignore
                        let caseName = expect "SYN034" Identifier "expected case name"
                        CasePattern(Some name, caseName, payload (), rangeFrom start)
                    elif at LeftBrace then
                        product name
                    else
                        BindingPattern(name, explicitTake)
                | Integer
                | Character
                | ByteCharacter
                | Minus ->
                    let lower = scalarLiteral ()

                    match lower with
                    | None -> WildcardPattern(rangeFrom start)
                    | Some lower when at DotDot || at DotDotEqual ->
                        let inclusive = at DotDotEqual
                        advance () |> ignore

                        let upper =
                            if at Integer || at Character || at ByteCharacter || at Minus then
                                scalarLiteral ()
                            else
                                diagnostics.Add(
                                    { Id = "SYN050"
                                      Range = (current ()).Range
                                      Message = "expected a literal after range operator" }
                                )

                                // A non-literal bound is still one pattern operand; skip it
                                // so the arm recovers at its '=>'.
                                if
                                    not (
                                        at FatArrow
                                        || at Comma
                                        || at RightBrace
                                        || at RightParen
                                        || at IfKeyword
                                        || at EndOfFile
                                    )
                                then
                                    advance () |> ignore

                                None

                        ScalarRangePattern(lower, upper, inclusive, rangeFrom start)
                    | Some lower -> ScalarPattern lower
                | TrueKeyword
                | FalseKeyword ->
                    let token = advance ()
                    BooleanPattern(token, token.Kind = TrueKeyword)
                | LeftParen ->
                    advance () |> ignore
                    let values = ResizeArray<PatternSyntax>()
                    values.Add(parsePattern ())

                    while at Comma do
                        advance () |> ignore

                        if not (at RightParen) then
                            values.Add(parsePattern ())

                    if values.Count < 2 then
                        diagnostics.Add
                            { Id = "SYN186"
                              Range = rangeFrom start
                              Message = "tuple pattern requires at least two elements" }

                    expect "SYN033" RightParen "expected ')' after tuple pattern" |> ignore
                    TuplePattern(values |> Seq.toList, rangeFrom start)
                | _ ->
                    let range = (current ()).Range

                    diagnostics.Add(
                        { Id = "SYN035"
                          Range = range
                          Message = "expected pattern" }
                    )

                    if not (at EndOfFile) then
                        advance () |> ignore

                    WildcardPattern range

            if explicitTake then
                match parsed with
                | BindingPattern(_, true)
                | TypeAscribedPattern(_, true, _, _) -> parsed
                | _ ->
                    diagnostics.Add(
                        { Id = "SYN198"
                          Range = rangeFrom start
                          Message = "'take' is only valid on a binding pattern" }
                    )

                    parsed
            else
                parsed

        and parsePrimary () =
            let mutable value = parseAtom ()
            let mutable running = true
            let mutable depth = 0

            while running do
                if
                    (at LeftBracket || at LeftParen || at Dot || at LeftBrace)
                    && not (admitConstructedDepth depth)
                then
                    recoverUntil (Set.ofList [ Semicolon; Comma; RightParen; RightBracket; RightBrace ])
                    running <- false
                elif at LeftBracket then
                    depth <- depth + 1
                    let start = expressionStart value
                    value <- BracketExpression(value, parseBracketItems (), rangeFrom start)
                elif at LeftParen then
                    depth <- depth + 1
                    let start = expressionStart value
                    advance () |> ignore
                    let arguments = ResizeArray<ExpressionSyntax>()

                    let parseArgument () =
                        if
                            (at Identifier || at InKeyword)
                            && position + 1 < tokens.Length
                            && tokens[position + 1].Kind = Colon
                        then
                            let argumentStart = (current ()).Range.Start
                            let label = advance ()
                            advance () |> ignore
                            LabeledExpression(label, parseDelimitedExpression (), rangeFrom argumentStart)
                        else
                            parseDelimitedExpression ()

                    if not (at RightParen) then
                        arguments.Add(parseArgument ())

                        while at Comma do
                            advance () |> ignore

                            if not (at RightParen) then
                                arguments.Add(parseArgument ())

                    expect "SYN017" RightParen "expected ')' after arguments" |> ignore
                    value <- CallExpression(value, arguments |> Seq.toList, rangeFrom start)
                elif at Dot then
                    depth <- depth + 1
                    let start = expressionStart value
                    advance () |> ignore

                    let name =
                        if at Identifier || at Integer then
                            Some(advance ())
                        else
                            expect "SYN022" Identifier "expected member name"

                    value <- MemberExpression(value, name, rangeFrom start)
                elif
                    at LeftBrace
                    && position + 2 < tokens.Length
                    && ((tokens[position + 1].Kind = Identifier && tokens[position + 2].Kind = Colon)
                        || (emptyProductAllowed && tokens[position + 1].Kind = RightBrace))
                then
                    match value with
                    | NameExpression _
                    | BracketExpression(NameExpression _, _, _) ->
                        depth <- depth + 1
                        let start = expressionStart value
                        advance () |> ignore
                        let fields = ResizeArray<Token option * ExpressionSyntax>()

                        while not (at RightBrace) && not (at EndOfFile) do
                            let name = expect "SYN023" Identifier "expected field name"
                            expect "SYN024" Colon "expected ':' after field name" |> ignore
                            fields.Add(name, parseDelimitedExpression ())

                            if at Comma then
                                advance () |> ignore
                            elif not (at RightBrace) then
                                diagnostics.Add(
                                    { Id = "SYN025"
                                      Range = (current ()).Range
                                      Message = "expected ',' between fields" }
                                )

                        expect "SYN026" RightBrace "expected '}' after product literal" |> ignore
                        value <- ProductExpression(value, fields |> Seq.toList, rangeFrom start)
                    | _ -> running <- false
                else
                    running <- false

            value

        and parseAtom () =
            let token = current ()

            let parseClosure captures start =
                expect "SYN174" Pipe "expected '|' before closure parameters" |> ignore
                let parameters = ResizeArray<ClosureParameterSyntax>()

                while not (at Pipe) && not (at EndOfFile) do
                    let before = position
                    let parameterStart = (current ()).Range.Start

                    let mode =
                        if at ChangeKeyword then
                            advance () |> ignore
                            Some Change
                        elif at TakeKeyword then
                            advance () |> ignore
                            Some Take
                        else
                            None

                    expect "SYN175" Identifier "expected closure parameter"
                    |> Option.iter (fun name ->
                        let type' =
                            if at Colon then
                                advance () |> ignore
                                // The outer pipe closes the parameter list. A
                                // grouped annotation retains the full type grammar.
                                Some(parseTypeAt false)
                            else
                                None

                        parameters.Add
                            { Mode = mode
                              Name = name
                              Type = type'
                              Range = rangeFrom parameterStart })

                    if at Comma then
                        advance () |> ignore

                    if position = before then
                        advance () |> ignore

                expect "SYN176" Pipe "expected '|' after closure parameters" |> ignore

                let body =
                    if at LeftBrace then
                        ClosureBlockBody(parseBlock ())
                    else
                        ClosureExpressionBody(parseExpression ())

                ClosureExpression(captures, parameters |> Seq.toList, body, rangeFrom start)

            match token.Kind with
            | Integer ->
                advance () |> ignore
                IntegerExpression token
            | Floating ->
                advance () |> ignore
                FloatExpression token
            | Character
            | ByteCharacter ->
                advance () |> ignore
                CharacterExpression token
            | String ->
                advance () |> ignore
                StringExpression token
            | InterpolationStart ->
                let start = (advance ()).Range.Start
                let parts = ResizeArray<FormatPartSyntax>()

                while not (at InterpolationEnd) && not (at EndOfFile) do
                    let before = position

                    if at InterpolationText then
                        let text = advance ()
                        parts.Add(FormatText text)
                    elif at InterpolationHoleStart then
                        let holeStart = (advance ()).Range.Start

                        let value =
                            if at InterpolationHoleEnd || at InterpolationSpec then
                                let range = (current ()).Range

                                diagnostics.Add
                                    { Id = "SYN019"
                                      Range = range
                                      Message = "expected expression" }

                                InvalidExpression range
                            else
                                parseDelimitedExpression ()

                        let spec = if at InterpolationSpec then Some(advance ()) else None

                        spec
                        |> Option.iter (fun spec ->
                            let spelling = spec.Text.Substring 1
                            let decimal = "[0-9](?:_?[0-9])*"
                            let pattern = $"^(?:[<>^]{decimal})?(?:\\.{decimal})?(?:[A-Za-z_][A-Za-z0-9_]*)?$"

                            if
                                spelling.Length = 0
                                || not (
                                    System.Text.RegularExpressions.Regex.IsMatch(
                                        spelling,
                                        pattern,
                                        System.Text.RegularExpressions.RegexOptions.NonBacktracking
                                    )
                                )
                            then
                                diagnostics.Add
                                    { Id = "SYN202"
                                      Range = spec.Range
                                      Message = "malformed static format specifier" })

                        expect "SYN203" InterpolationHoleEnd "expected '}' after interpolation hole"
                        |> ignore

                        parts.Add(FormatHole(value, spec, rangeFrom holeStart))
                    else
                        diagnostics.Add
                            { Id = "SYN204"
                              Range = (current ()).Range
                              Message = "expected interpolation text or hole" }

                    if position = before then
                        advance () |> ignore

                expect "SYN205" InterpolationEnd "expected closing quote after interpolation"
                |> ignore

                InterpolationExpression(parts |> Seq.toList, rangeFrom start)
            | TrueKeyword
            | FalseKeyword ->
                advance () |> ignore
                BooleanExpression(token, token.Kind = TrueKeyword)
            | Identifier ->
                advance () |> ignore
                NameExpression token
            | Dot ->
                let start = (advance ()).Range.Start
                let name = expect "SYN020" Identifier "expected case name after '.'"
                CaseExpression(name, rangeFrom start)
            | PanicKeyword ->
                advance () |> ignore
                PanicExpression token.Range
            | TrapKeyword ->
                advance () |> ignore
                TrapExpression token.Range
            | UnsafeKeyword ->
                let start = (advance ()).Range.Start
                let reason = expect "SYN094" String "expected unsafe reason string"
                expect "SYN095" LeftBrace "expected '{' after unsafe reason" |> ignore
                let value = parseDelimitedExpression ()
                expect "SYN096" RightBrace "expected '}' after unsafe expression" |> ignore
                UnsafeExpression(reason, value, rangeFrom start)
            | MatchKeyword ->
                let start = (advance ()).Range.Start
                let subject = parseHeaderExpression ()
                expect "SYN036" LeftBrace "expected '{' after match subject" |> ignore
                MatchExpression(subject, parseMatchArms "SYN039" "expected '}' after match", rangeFrom start)
            | IfKeyword -> parseValueIf ()
            | LeftParen ->
                let start = (advance ()).Range.Start
                let first = parseDelimitedExpression ()

                if at Comma then
                    let values = ResizeArray<ExpressionSyntax>()
                    values.Add first

                    while at Comma do
                        advance () |> ignore

                        if not (at RightParen) then
                            values.Add(parseDelimitedExpression ())

                    if values.Count < 2 then
                        diagnostics.Add
                            { Id = "SYN186"
                              Range = rangeFrom start
                              Message = "tuple expression requires at least two elements" }

                    expect "SYN018" RightParen "expected ')' after tuple expression" |> ignore
                    TupleExpression(values |> Seq.toList, rangeFrom start)
                else
                    expect "SYN018" RightParen "expected ')'" |> ignore
                    GroupedExpression(first, rangeFrom start)
            | LeftBracket ->
                let start = (advance ()).Range.Start

                // This syntactic lookahead recognizes a bracket list followed by |.
                // Preserve None for an omitted capture list and Some [] for explicit
                // empty captures; binding uses that distinction for capture inference.
                let isCaptureList =
                    let mutable probe = position

                    while probe < tokens.Length && tokens[probe].Kind <> RightBracket do
                        cancellation.ThrowIfCancellationRequested()
                        probe <- probe + 1

                    probe + 1 < tokens.Length
                    && tokens[probe].Kind = RightBracket
                    && tokens[probe + 1].Kind = Pipe

                if isCaptureList then
                    let captures = ResizeArray<ClosureCaptureSyntax>()

                    while not (at RightBracket) && not (at EndOfFile) do
                        let before = position
                        let captureStart = (current ()).Range.Start

                        let mode =
                            if at ChangeKeyword then
                                advance () |> ignore
                                CaptureChange
                            elif at TakeKeyword then
                                advance () |> ignore
                                CaptureTake
                            elif
                                at Identifier
                                && (current ()).Text = "copy"
                                && tokens[position + 1].Kind = Identifier
                            then
                                advance () |> ignore
                                CaptureCopy
                            else
                                CaptureLook

                        expect "SYN177" Identifier "expected closure capture"
                        |> Option.iter (fun name ->
                            captures.Add
                                { Mode = mode
                                  Name = name
                                  Range = rangeFrom captureStart })

                        if at Comma then
                            advance () |> ignore

                        if position = before then
                            advance () |> ignore

                    expect "SYN178" RightBracket "expected ']' after closure captures" |> ignore
                    parseClosure (Some(captures |> Seq.toList)) start
                elif at RightBracket then
                    advance () |> ignore
                    FixedArrayExpression([], rangeFrom start)
                else
                    let first = parseDelimitedExpression ()

                    if at Semicolon then
                        advance () |> ignore
                        let length = parseDelimitedExpression ()

                        expect "SYN080" RightBracket "expected ']' after fixed-array repeat literal"
                        |> ignore

                        FixedArrayRepeatExpression(first, length, rangeFrom start)
                    else
                        let values = ResizeArray<ExpressionSyntax>()
                        values.Add first

                        while at Comma do
                            advance () |> ignore

                            if not (at RightBracket) then
                                values.Add(parseDelimitedExpression ())

                        expect "SYN081" RightBracket "expected ']' after fixed-array literal" |> ignore
                        FixedArrayExpression(values |> Seq.toList, rangeFrom start)
            | Pipe -> parseClosure None token.Range.Start
            | _ ->
                diagnostics.Add(
                    { Id = "SYN019"
                      Range = token.Range
                      Message = "expected expression" }
                )

                if token.Kind <> EndOfFile then
                    advance () |> ignore

                InvalidExpression token.Range

        and parseValueIf () =
            let token = advance ()
            let start = token.Range.Start
            let condition = parseHeaderExpression ()
            let yes = parseArmBlock ()

            let no =
                if at ElseKeyword then
                    advance () |> ignore

                    if at IfKeyword then
                        parseValueIf ()
                    elif at LeftBrace then
                        parseArmBlock ()
                    else
                        let range = (current ()).Range
                        expect "SYN010" LeftBrace "expected '{' after else" |> ignore

                        while not (at Semicolon) && not (at EndOfFile) do
                            advance () |> ignore

                        InvalidExpression range
                else
                    expect "SYN204" ElseKeyword "a value if requires else" |> ignore
                    InvalidExpression (current ()).Range

            let truth =
                { Kind = TrueKeyword
                  Text = "true"
                  Range = token.Range }

            let range = rangeFrom start
            // Guards use the ordinary condition owner, including is-binding dominance;
            // both values use the existing match inference and ownership join. The
            // subject literal keeps the `if` token, which tells the binder that the
            // guard is a value-if condition (ValueIfSyntax.isValueIf).
            MatchExpression(
                BooleanExpression(token, true),
                [ { Pattern = BooleanPattern(truth, true)
                    Condition = Some condition
                    Value = yes
                    Range = range }
                  { Pattern = WildcardPattern range
                    Condition = None
                    Value = no
                    Range = range } ],
                range
            )

        // In a block that may end with a tail, an `if … else …` whose branches yield a
        // value and that closes the block is the block's value `if` tail. It is parsed
        // speculatively; anything else (no else, no branch value, more statements after
        // it, a syntax error) is the ordinary `if` statement.
        // A speculative parse: a failed attempt leaves no trace (position, diagnostics,
        // missing tokens, constant initializer candidates and the nesting report).
        and valueIfTail () =
            let start = position
            let diagnosticCount = diagnostics.Count
            let missingCount = missing.Count
            let initializerCount = constantInitializers.Count
            let reported = nestingReported

            let rec yieldsValue expression =
                match expression with
                | ArmBlockExpression(_, tail, _) -> tail.IsSome
                | MatchExpression(_, arms, _) -> arms |> List.exists (_.Value >> yieldsValue)
                | _ -> false

            let candidate = parseValueIf ()

            if diagnostics.Count = diagnosticCount && at RightBrace && yieldsValue candidate then
                blockTail <- Some candidate
                true
            else
                position <- start
                diagnostics.RemoveRange(diagnosticCount, diagnostics.Count - diagnosticCount)
                missing.RemoveRange(missingCount, missing.Count - missingCount)

                constantInitializers.RemoveRange(initializerCount, constantInitializers.Count - initializerCount)

                nestingReported <- reported
                false

        and parseArmBlock () =
            let start = (current ()).Range.Start
            let statements, tail = parseBlockContents true
            ArmBlockExpression(statements, tail, rangeFrom start)

        and parseBlock () = parseBlockContents false |> fst

        and parseBlockContents allowTail =
            if enterNesting () then
                try
                    parseBlockCore allowTail
                finally
                    leaveNesting ()
            else
                recoverBlock ()
                [], None

        and parseBlockCore allowTail =
            let statements = ResizeArray<StatementSyntax>()
            let outerAllowed, outerTail = blockTailAllowed, blockTail
            let outerEmptyProduct = emptyProductAllowed
            blockTailAllowed <- allowTail
            blockTail <- None
            emptyProductAllowed <- true

            try
                expect "SYN010" LeftBrace "expected '{'" |> ignore

                while not (at RightBrace) && not (at EndOfFile) do
                    let before = position
                    let statement = parseStatement ()

                    if blockTail.IsNone then
                        statements.Add statement

                    if position = before then
                        advance () |> ignore

                expect "SYN014" RightBrace "expected '}'" |> ignore
                statements |> Seq.toList, blockTail
            finally
                blockTailAllowed <- outerAllowed
                blockTail <- outerTail
                emptyProductAllowed <- outerEmptyProduct

        // Initializer extents are candidates for NumericPolicy, not semantic approval.
        // Record only locally diagnostic-free declarations with required delimiters;
        // the policy's caller still requires successful ordinary compilation.
        and parseConstant exportKeyword start =
            let initialDiagnostics = diagnostics.Count
            advance () |> ignore
            let name = expect "SYN189" Identifier "expected constant name"

            let type' =
                if at Colon then
                    advance () |> ignore
                    Some(parseType ())
                else
                    None

            let equal = expect "SYN190" Equal "expected '=' in constant declaration"
            let valueStart = (current ()).Range.Start
            let value = parseExpression ()
            let valueEnd = (current ()).Range.Start
            let terminator = expect "SYN191" Semicolon "expected ';' after constant declaration"

            if
                name.IsSome
                && equal.IsSome
                && terminator.IsSome
                && diagnostics.Count = initialDiagnostics
            then
                constantInitializers.Add(TextRange.create valueStart (valueEnd - valueStart))

            { Visibility = exportKeyword
              Name = name
              Type = type'
              Value = value
              Range = rangeFrom start }

        and parseInherentConstant (attributes: Token list) exportKeyword start =
            let constant = parseConstant exportKeyword start

            if not attributes.IsEmpty then
                diagnostics.Add
                    { Id = "SYN192"
                      Range = constant.Range
                      Message = "inherent constants do not admit attributes or function modifiers" }

            constant

        and kindAt index =
            if index < tokens.Length then
                Some tokens[index].Kind
            else
                None

        and parseFor tryMarked start =
            advance () |> ignore
            let pattern = parsePattern ()
            expect "SYN082" InKeyword "expected 'in' after for pattern" |> ignore
            let source = parseHeaderExpression ()
            ForStatement(pattern, source, parseBlock (), tryMarked, rangeFrom start)

        and parseAwaitFor tryMarked start =
            advance () |> ignore
            advance () |> ignore
            let pattern = parsePattern ()
            expect "SYN042" InKeyword "expected 'in' after await-for pattern" |> ignore
            let source = parseHeaderExpression ()
            AwaitForStatement(pattern, source, parseBlock (), tryMarked, rangeFrom start)

        and parseStatement () =
            let start = (current ()).Range.Start

            match (current ()).Kind with
            | ConstKeyword -> ConstantStatement(parseConstant None start)
            | LetKeyword
            | VarKeyword ->
                let kind =
                    if (advance ()).Kind = LetKeyword then
                        Immutable
                    else
                        Mutable

                // A binding admits a name or a tuple of names. Any other pattern (a
                // literal, a case, a nested tuple, a product) is still parsed as one
                // pattern, so the statement always advances, and it is one located
                // SYN203 at that pattern, never a loop over the same token.
                let unsupportedPattern () =
                    let patternStart = (current ()).Range.Start
                    let reported = diagnostics.Count

                    // A pattern that already reported its own syntax error needs no second
                    // diagnostic; a well-formed pattern that is not a plain name gets SYN203.
                    match parsePattern () with
                    | BindingPattern(_, false) -> ()
                    | _ when diagnostics.Count > reported -> ()
                    | _ ->
                        diagnostics.Add
                            { Id = "SYN203"
                              Range = rangeFrom patternStart
                              Message = "a binding pattern is a name or a tuple of names" }

                // A name heads a case (`Name.Case`) or product (`Name { ... }`) pattern
                // only when those tokens follow; `let f(x)` stays a name with a missing '='.
                let namedPattern () =
                    at Identifier
                    && (position + 1 >= tokens.Length
                        || (match tokens[position + 1].Kind with
                            | Dot
                            | LeftBrace -> false
                            | _ -> true))

                let bindingEnd () =
                    at RightParen || at EndOfFile || at Semicolon || at Equal || at RightBrace

                if at LeftParen then
                    advance () |> ignore
                    let names = ResizeArray<Token>()

                    while not (bindingEnd ()) do
                        if namedPattern () then
                            names.Add(advance ())
                        elif at Comma then
                            expect "SYN020" Identifier "expected tuple binding name" |> ignore
                        else
                            unsupportedPattern ()

                        if at Comma then
                            advance () |> ignore
                        elif not (bindingEnd ()) then
                            diagnostics.Add
                                { Id = "SYN187"
                                  Range = (current ()).Range
                                  Message = "expected ',' in tuple binding" }

                            if not (namedPattern ()) then
                                advance () |> ignore

                    expect "SYN018" RightParen "expected ')' after tuple binding" |> ignore
                    expect "SYN021" Equal "expected '=' in binding" |> ignore
                    let value = parseExpression ()
                    expect "SYN013" Semicolon "expected ';' after binding" |> ignore
                    TupleBindingStatement(kind, names |> Seq.toList, value, rangeFrom start)
                else
                    let name =
                        if namedPattern () || at Colon || at Equal then
                            expect "SYN020" Identifier "expected binding name"
                        else
                            unsupportedPattern ()
                            None

                    let annotation =
                        if at Colon then
                            advance () |> ignore
                            Some(parseType ())
                        else
                            None

                    expect "SYN021" Equal "expected '=' in binding" |> ignore
                    let value = parseExpression ()
                    expect "SYN013" Semicolon "expected ';' after binding" |> ignore
                    BindingStatement(kind, name, annotation, value, rangeFrom start)
            | ReturnKeyword ->
                advance () |> ignore
                let value = if at Semicolon then None else Some(parseExpression ())
                expect "SYN013" Semicolon "expected ';' after return value" |> ignore
                ReturnStatement(value, rangeFrom start)
            | IfKeyword when blockTailAllowed && valueIfTail () -> ExpressionStatement(blockTail.Value, rangeFrom start)
            | IfKeyword ->
                advance () |> ignore
                let condition = parseHeaderExpression ()
                let whenTrue = parseBlock ()

                let hasElse, whenFalse =
                    if at ElseKeyword then
                        advance () |> ignore

                        if at IfKeyword then
                            true, [ parseStatement () ]
                        else
                            true, parseBlock ()
                    else
                        false, []

                IfStatement(condition, whenTrue, whenFalse, hasElse, rangeFrom start)
            | WhileKeyword ->
                advance () |> ignore
                let condition = parseHeaderExpression ()
                WhileStatement(condition, parseBlock (), rangeFrom start)
            | ForKeyword -> parseFor false start
            | AwaitKeyword when kindAt (position + 1) = Some ForKeyword -> parseAwaitFor false start
            // `try for` / `try await for` mark the loop's own Next failure edges; a
            // `try` before any other form stays the expression prefix.
            | TryKeyword when kindAt (position + 1) = Some ForKeyword ->
                advance () |> ignore
                parseFor true start
            | TryKeyword when
                kindAt (position + 1) = Some AwaitKeyword
                && kindAt (position + 2) = Some ForKeyword
                ->
                advance () |> ignore
                parseAwaitFor true start
            | LoopKeyword ->
                advance () |> ignore
                LoopStatement(parseBlock (), rangeFrom start)
            | BreakKeyword ->
                advance () |> ignore
                expect "SYN013" Semicolon "expected ';' after break" |> ignore
                BreakStatement(rangeFrom start)
            | ContinueKeyword ->
                advance () |> ignore
                expect "SYN013" Semicolon "expected ';' after continue" |> ignore
                ContinueStatement(rangeFrom start)
            | DeferKeyword ->
                advance () |> ignore
                DeferStatement(parseBlock (), rangeFrom start)
            | UseKeyword ->
                advance () |> ignore
                let name = expect "SYN077" Identifier "expected resource binding name"

                // `use name: Type = expression;` gives the initializer its expected type,
                // as `let` does (CE6).
                let annotation =
                    if at Colon then
                        advance () |> ignore
                        Some(parseType ())
                    else
                        None

                expect "SYN078" Equal "expected '=' in resource binding" |> ignore
                let value = parseExpression ()
                expect "SYN079" Semicolon "expected ';' after resource binding" |> ignore
                UseStatement(name, annotation, value, rangeFrom start)
            | ScratchKeyword ->
                advance () |> ignore
                let capacity = parseExpression ()
                expect "SYN193" AsKeyword "expected 'as' after scratch capacity" |> ignore
                let name = expect "SYN194" Identifier "expected scratch allocator name"
                ScratchStatement(capacity, name, parseBlock (), rangeFrom start)
            | UnsafeKeyword ->
                advance () |> ignore
                let reason = expect "SYN094" String "expected unsafe reason string"
                UnsafeStatement(reason, parseBlock (), rangeFrom start)
            | LeftBrace -> BlockStatement(parseBlock (), rangeFrom start)
            | Identifier when
                position + 1 < tokens.Length
                && (match tokens[position + 1].Kind with
                    | Equal
                    | PlusEqual
                    | MinusEqual
                    | StarEqual
                    | SlashEqual
                    | PercentEqual
                    | AmpersandEqual
                    | PipeEqual
                    | CaretEqual
                    | LessLessEqual
                    | GreaterGreaterEqual -> true
                    | _ -> false)
                ->
                let name = advance ()

                let operator =
                    match (advance ()).Kind with
                    | PlusEqual -> AddAssign
                    | MinusEqual -> SubtractAssign
                    | StarEqual -> MultiplyAssign
                    | SlashEqual -> DivideAssign
                    | PercentEqual -> RemainderAssign
                    | AmpersandEqual -> BitAndAssign
                    | PipeEqual -> BitOrAssign
                    | CaretEqual -> BitXorAssign
                    | LessLessEqual -> ShiftLeftAssign
                    | GreaterGreaterEqual -> ShiftRightAssign
                    | _ -> SimpleAssign

                let value = parseExpression ()
                expect "SYN013" Semicolon "expected ';' after assignment" |> ignore

                if name.Text = "_" && operator = SimpleAssign then
                    DiscardStatement(value, rangeFrom start)
                else
                    AssignmentStatement(name, operator, value, rangeFrom start)
            | _ ->
                let expression = parseExpression ()

                let operator =
                    match (current ()).Kind with
                    | Equal -> Some SimpleAssign
                    | PlusEqual -> Some AddAssign
                    | MinusEqual -> Some SubtractAssign
                    | StarEqual -> Some MultiplyAssign
                    | SlashEqual -> Some DivideAssign
                    | PercentEqual -> Some RemainderAssign
                    | AmpersandEqual -> Some BitAndAssign
                    | PipeEqual -> Some BitOrAssign
                    | CaretEqual -> Some BitXorAssign
                    | LessLessEqual -> Some ShiftLeftAssign
                    | GreaterGreaterEqual -> Some ShiftRightAssign
                    | _ -> None

                match operator with
                | Some operator ->
                    advance () |> ignore
                    let value = parseExpression ()
                    expect "SYN013" Semicolon "expected ';' after assignment" |> ignore
                    FieldAssignmentStatement(expression, operator, value, rangeFrom start)
                | None ->
                    if blockTailAllowed && at RightBrace then
                        blockTail <- Some expression
                    else
                        expect "SYN013" Semicolon "expected ';' after expression" |> ignore

                    ExpressionStatement(expression, rangeFrom start)

        let parseConstraints () =
            let constraints = ResizeArray<ConstraintSyntax>()

            if at RequiresKeyword then
                advance () |> ignore
                let mutable more = true

                while more && not (at EndOfFile) do
                    let start = (current ()).Range.Start
                    let subject = parseType ()
                    expect "SYN058" Colon "expected ':' in constraint" |> ignore
                    let required = ResizeArray<TypeSyntax>()
                    required.Add(parseType ())

                    while at Plus do
                        advance () |> ignore
                        required.Add(parseType ())

                    constraints.Add
                        { Subject = subject
                          Interfaces = required |> Seq.toList
                          Range = rangeFrom start }

                    if at Comma then advance () |> ignore else more <- false

            constraints |> Seq.toList

        // Declaration visibility is `export` (projected), `internal` (package-wide) or
        // absent (module-private); the one keyword token is retained losslessly.
        let parseVisibility () =
            if at ExportKeyword || at InternalKeyword then
                Some(advance ())
            else
                None

        let parseAttributes () =
            let attributes = ResizeArray<Token>()

            while at At do
                advance () |> ignore

                let attributeName =
                    if at Identifier || at ExportKeyword || at UnsafeKeyword || at TrustedKeyword then
                        Some(advance ())
                    else
                        diagnostics.Add(
                            { Id = "SYN080"
                              Range = (current ()).Range
                              Message = "expected attribute name after '@'" }
                        )

                        None

                match attributeName with
                | Some name when at LeftParen ->
                    let parts = ResizeArray<Token>()
                    let mutable depth = 0

                    while not (at EndOfFile) && (depth > 0 || at LeftParen) do
                        let token = advance ()
                        parts.Add token

                        match token.Kind with
                        | LeftParen -> depth <- depth + 1
                        | RightParen -> depth <- depth - 1
                        | _ -> ()

                    let finish =
                        parts
                        |> Seq.tryLast
                        |> Option.map (fun token -> TextRange.finish token.Range)
                        |> Option.defaultValue (TextRange.finish name.Range)

                    attributes.Add
                        { name with
                            Text = name.Text + (parts |> Seq.map _.Text |> String.concat "")
                            Range = TextRange.create name.Range.Start (finish - name.Range.Start) }
                | Some name -> attributes.Add name
                | None -> ()

            attributes |> Seq.toList

        let parseFunction attributes exportKeyword start =
            expect "SYN059" FuncKeyword "expected 'func'" |> ignore
            let name = expect "SYN005" Identifier "expected function name"
            let genericParameters = parseGenericParameters ()
            expect "SYN006" LeftParen "expected '('" |> ignore
            let parameters = ResizeArray<ParameterSyntax>()

            // A declaration-shaped callback starts with `func`, or with the `must_drop`
            // obligation permission before it (CE2).
            let declarationCallableStart () =
                let funcOffset =
                    if
                        identifier "must_drop"
                        && position + 1 < tokens.Length
                        && tokens[position + 1].Kind = FuncKeyword
                    then
                        1
                    else
                        0

                if funcOffset = 0 && not (at FuncKeyword) then
                    false
                else
                    let nameOffset =
                        if
                            position + funcOffset + 1 < tokens.Length
                            && (tokens[position + funcOffset + 1].Kind = ChangeKeyword
                                || tokens[position + funcOffset + 1].Kind = TakeKeyword)
                        then
                            funcOffset + 2
                        else
                            funcOffset + 1

                    position + nameOffset + 1 < tokens.Length
                    && tokens[position + nameOffset].Kind = Identifier
                    && tokens[position + nameOffset + 1].Kind = LeftParen

            let receiver =
                let explicitMode = at ChangeKeyword || at TakeKeyword
                let selfOffset = if explicitMode then 1 else 0

                if
                    position + selfOffset < tokens.Length
                    && tokens[position + selfOffset].Kind = Identifier
                    && tokens[position + selfOffset].Text = "self"
                then
                    let mode =
                        if at ChangeKeyword then
                            advance () |> ignore
                            Change
                        elif at TakeKeyword then
                            advance () |> ignore
                            Take
                        else
                            Look

                    advance () |> ignore

                    if not (at RightParen) then
                        expect "SYN173" Comma "expected ',' after receiver" |> ignore

                    Some mode
                else
                    None

            if not (at RightParen) then
                let mutable more = true

                while more && not (at EndOfFile) do
                    let parameterStart = (current ()).Range.Start

                    if declarationCallableStart () then
                        let mustDrop =
                            if identifier "must_drop" then
                                Some((advance ()).Range)
                            else
                                None

                        advance () |> ignore
                        let invocation = parseInvocation ()
                        let parameterName = expect "SYN016" Identifier "expected callback parameter name"

                        let callableParameters, parsedResult, parsedFailure, execution =
                            parseCallableSignature parseType

                        let result, resultEffects = splitCallableEffects parsedResult
                        let failure, failureEffects = splitCallableEffects parsedFailure

                        let effects =
                            resultEffects
                            @ failureEffects
                            @ (if at LeftBracket then parseBracketItems () else [])

                        let effectNames =
                            effects
                            |> List.choose (fun item ->
                                match item.Tokens with
                                | [ token ] when
                                    token.Text = "noalloc"
                                    || token.Text = "nonblocking"
                                    || token.Text = "no_panic"
                                    || token.Text = "no_trap"
                                    ->
                                    Some token.Text
                                | [ token ] when token.Text = "Blocking" -> None
                                | { Kind = Identifier; Text = "uses" } :: { Kind = LeftParen } :: rest when
                                    not rest.IsEmpty && (List.last rest).Kind = RightParen
                                    ->
                                    None
                                | _ ->
                                    diagnostics.Add
                                        { Id = "SYN183"
                                          Range = item.Range
                                          Message = "unsupported callback contract fact" }

                                    None)
                            |> Set.ofList

                        let parameterType =
                            { Boundary =
                                CallableSyntax
                                    { Unsafe = false
                                      Scoped = true
                                      Escaping = false
                                      MustDrop = mustDrop
                                      NoAlloc = effectNames.Contains "noalloc"
                                      NonBlocking = effectNames.Contains "nonblocking"
                                      NoPanic = effectNames.Contains "no_panic"
                                      NoTrap = effectNames.Contains "no_trap"
                                      Invocation = invocation
                                      Parameters = callableParameters
                                      Result = result
                                      Failure = failure
                                      Execution = execution
                                      Effects = effects }
                              Name = None
                              Arguments = []
                              Associated = None
                              FixedArray = None
                              Range = rangeFrom parameterStart }

                        parameters.Add
                            { Role = Ordinary
                              Mode = invocation
                              Type = parameterType
                              Name = parameterName
                              Range = rangeFrom parameterStart }
                    else
                        let role =
                            if at UsingKeyword then
                                advance () |> ignore
                                UsingCapability
                            elif at InKeyword && peekKind 1 = Some Identifier then
                                advance () |> ignore
                                StorageDestination
                            else
                                Ordinary

                        let mode =
                            if role = StorageDestination then
                                Look
                            else
                                parseInvocation ()

                        if callableStart () then
                            diagnostics.Add
                                { Id = "SYN184"
                                  Range = (current ()).Range
                                  Message =
                                    "ordinary callbacks use declaration-shaped parameters; group a first-class callable type" }

                        let parameterName = parseSlotName "SYN016" "expected parameter name"

                        expect "SYN195" Colon "expected ':' after parameter name" |> ignore

                        let parameterType = parseType ()

                        parameters.Add
                            { Role = role
                              Mode = mode
                              Type = parameterType
                              Name = parameterName
                              Range = rangeFrom parameterStart }

                    if at Comma then
                        advance () |> ignore
                        more <- not (at RightParen)
                    else
                        more <- false

            expect "SYN007" RightParen "expected ')'" |> ignore

            let parsedReturnType =
                if at Colon then
                    advance () |> ignore
                    Some(parseType ())
                else
                    None

            let splitEffectsOf parsed =
                match parsed with
                | Some type' when
                    not type'.Arguments.IsEmpty
                    && (type'.Arguments
                        |> List.forall (fun item ->
                            item.Tokens
                            |> List.tryHead
                            |> Option.exists (fun token ->
                                token.Text = "pure"
                                || token.Text = "noalloc"
                                || token.Text = "nonblocking"
                                || token.Text = "no_panic"
                                || token.Text = "no_trap"
                                || token.Text = "uses"
                                || token.Text = "Blocking"
                                || token.Text = "backing"
                                || token.Text = "applies"
                                || token.Text = "relation"
                                || token.Text = "borrows"
                                || token.Text = "backed_by"
                                || token.Text = "invalidated_by"
                                || token.Text = "retained_until"
                                || token.Text = "generation_bound"
                                || token.Text = "prior_backed_by"
                                || token.Text = "no_suspend_while_live"
                                || token.Text = "crossing_requirement"
                                || token.Text = "disjoint"
                                || token.Text = "access")))
                    ->
                    Some { type' with Arguments = [] }, type'.Arguments
                | value -> value, []

            let splitEffects parsed =
                liftFailureSetEffects splitEffectsOf parsed

            let returnType, inlineEffects = splitEffects parsedReturnType

            // A bare `fails` ends at the body, the declaration end, the execution
            // marker or the constraints; anything else starts a spelled type.
            let parsedFailureType, inferredFailure =
                if at FailsKeyword then
                    let keyword = advance ()

                    if at LeftBrace || at Semicolon || at SuspendsKeyword || at RequiresKeyword then
                        None, Some keyword.Range
                    else
                        Some(parseType ()), None
                else
                    None, None

            let execution =
                if at SuspendsKeyword then
                    advance () |> ignore

                    if at AlwaysKeyword then
                        advance () |> ignore
                        Some SuspendingExecutionSyntax
                    else
                        Some SelectableExecutionSyntax
                else
                    None

            let failureType, trailingEffects = splitEffects parsedFailureType

            let effects =
                if not inlineEffects.IsEmpty then inlineEffects
                elif not trailingEffects.IsEmpty then trailingEffects
                elif at LeftBracket then parseBracketItems ()
                else []

            let constraints = parseConstraints ()
            let declarationOnly = at Semicolon

            let body =
                if declarationOnly then
                    advance () |> ignore
                    []
                else
                    parseBlock ()

            { Attributes = attributes
              Visibility = exportKeyword
              Name = name
              GenericParameters = genericParameters
              Receiver = receiver
              Parameters = parameters |> Seq.toList
              ReturnType = returnType
              FailureType = failureType
              InferredFailure = inferredFailure
              Execution = execution
              Effects = effects
              Constraints = constraints
              DeclarationOnly = declarationOnly
              Body = body
              Range = rangeFrom start }

        let parseFunctionModifiers attributes =
            let modifiers = ResizeArray<Token>()

            while at TrustedKeyword || at ExternKeyword || at UnsafeKeyword do
                modifiers.Add(advance ())

            attributes @ (modifiers |> Seq.toList)

        let parseAssociatedType () =
            let start = (current ()).Range.Start
            advance () |> ignore
            let name = expect "SYN060" Identifier "expected associated type name"

            let constructorArity =
                if not (at LeftBracket) then
                    0
                else
                    advance () |> ignore
                    let mutable arity = 0
                    let mutable more = not (at RightBracket)

                    while more && not (at EndOfFile) do
                        match expect "SYN088" Identifier "expected '_' constructor hole" with
                        | Some hole when hole.Text = "_" -> arity <- arity + 1
                        | Some hole ->
                            diagnostics.Add
                                { Id = "SYN088"
                                  Range = hole.Range
                                  Message = "associated constructor items contain only '_' holes" }
                        | None -> ()

                        if at Comma then advance () |> ignore else more <- false

                    expect "SYN089" RightBracket "expected ']' after constructor holes" |> ignore
                    arity

            let value =
                if at Equal then
                    advance () |> ignore
                    Some(parseType ())
                else
                    None

            expect "SYN061" Semicolon "expected ';' after associated type" |> ignore

            { Name = name
              ConstructorArity = constructorArity
              Value = value
              Range = rangeFrom start }

        let parseAssociatedConst () =
            let initialDiagnostics = diagnostics.Count
            let start = (current ()).Range.Start
            advance () |> ignore
            let name = expect "SYN062" Identifier "expected associated const name"
            expect "SYN063" Colon "expected ':' after associated const name" |> ignore
            let type' = parseType ()

            let value, valueRange =
                if at Equal then
                    advance () |> ignore
                    let valueStart = (current ()).Range.Start
                    let value = parseExpression ()
                    Some value, Some(TextRange.create valueStart ((current ()).Range.Start - valueStart))
                else
                    None, None

            let terminator = expect "SYN064" Semicolon "expected ';' after associated const"

            if name.IsSome && terminator.IsSome && diagnostics.Count = initialDiagnostics then
                valueRange |> Option.iter constantInitializers.Add

            { Name = name
              Type = type'
              Value = value
              Range = rangeFrom start }

        let parseAssociatedRelation () =
            let start = (current ()).Range.Start
            advance () |> ignore
            let name = expect "SYN084" Identifier "expected associated relation name"
            expect "SYN085" Equal "expected '=' after associated relation name" |> ignore
            let descriptor = ResizeArray<Token>()

            expect "SYN087" Dot "expected '.' before associated relation descriptor"
            |> Option.iter descriptor.Add

            expect "SYN088" Identifier "expected associated relation descriptor"
            |> Option.iter descriptor.Add

            expect "SYN086" Semicolon "expected ';' after associated relation" |> ignore

            { Name = name
              Descriptor = descriptor |> Seq.toList
              Range = rangeFrom start }

        let expression =
            if mode = Expression then
                let value = parseExpression ()

                if not (at EndOfFile) then
                    diagnostics.Add
                        { Id = "SYN019"
                          Range = (current ()).Range
                          Message = "unexpected token after expression" }

                    recoverUntil (Set.singleton EndOfFile)

                Some value
            else
                None

        let typeSyntax =
            if mode = Type then
                let value = parseType ()

                if not (at EndOfFile) then
                    diagnostics.Add
                        { Id = "SYN019"
                          Range = (current ()).Range
                          Message = "unexpected token after type" }

                    recoverUntil (Set.singleton EndOfFile)

                Some value
            else
                None

        let moduleAttributes = parseAttributes ()

        let modulePath =
            if mode <> File then
                []
            elif at ModuleKeyword then
                advance () |> ignore
                let names = ResizeArray<Token>()

                match expect "SYN002" Identifier "expected module name" with
                | Some name -> names.Add name
                | None -> ()

                while at Dot do
                    advance () |> ignore

                    match expect "SYN002" Identifier "expected module path segment" with
                    | Some name -> names.Add name
                    | None -> ()

                expect "SYN003" Semicolon "expected ';' after module declaration" |> ignore
                names |> Seq.toList
            else
                diagnostics.Add(
                    { Id = "SYN001"
                      Range = (current ()).Range
                      Message = "expected module declaration" }
                )

                []

        let imports = ResizeArray<ImportSyntax>()

        while at ImportKeyword do
            let start = (advance ()).Range.Start
            let path = ResizeArray<Token>()
            let members = ResizeArray<Token>()

            expect "SYN089" Identifier "expected import path" |> Option.iter path.Add

            let mutable readingPath = true

            while readingPath && at Dot do
                advance () |> ignore

                if at LeftBrace then
                    readingPath <- false
                    advance () |> ignore

                    if not (at RightBrace) then
                        expect "SYN090" Identifier "expected imported name" |> Option.iter members.Add

                        while at Comma do
                            advance () |> ignore

                            if not (at RightBrace) then
                                expect "SYN090" Identifier "expected imported name" |> Option.iter members.Add

                    expect "SYN091" RightBrace "expected '}' after imported names" |> ignore
                else
                    expect "SYN089" Identifier "expected import path segment"
                    |> Option.iter path.Add

            let alias =
                if at AsKeyword then
                    advance () |> ignore
                    expect "SYN092" Identifier "expected import alias"
                else
                    None

            expect "SYN093" Semicolon "expected ';' after import" |> ignore

            imports.Add
                { Path = path |> Seq.toList
                  Members = members |> Seq.toList
                  Alias = alias
                  Range = rangeFrom start }

        while not (at EndOfFile) do
            let start = (current ()).Range.Start
            let parsedAttributes = parseAttributes ()
            let exportKeyword = parseVisibility ()
            let modifiers = ResizeArray<Token>()

            while at TrustedKeyword || at ExternKeyword || at UnsafeKeyword do
                modifiers.Add(advance ())

            let attributes = parsedAttributes @ (modifiers |> Seq.toList)

            let view =
                if at ViewKeyword then
                    advance () |> ignore
                    true
                else
                    false

            if not view && at ConstKeyword then
                let constant = parseConstant exportKeyword start

                if not attributes.IsEmpty then
                    diagnostics.Add
                        { Id = "SYN192"
                          Range = rangeFrom start
                          Message = "module constants do not admit attributes or function modifiers" }

                constants.Add constant
            elif not view && at InterfaceKeyword then
                advance () |> ignore
                let name = expect "SYN065" Identifier "expected interface name"
                let genericParameters = parseGenericParameters ()
                let constraints = parseConstraints ()
                expect "SYN066" LeftBrace "expected '{' after interface" |> ignore
                let associatedTypes = ResizeArray<AssociatedTypeSyntax>()
                let associatedConsts = ResizeArray<AssociatedConstSyntax>()
                let associatedRelations = ResizeArray<AssociatedRelationSyntax>()
                let methods = ResizeArray<FunctionSyntax>()

                while not (at RightBrace) && not (at EndOfFile) do
                    let memberStart = (current ()).Range.Start
                    let memberAttributes = parseAttributes ()
                    let memberExport = parseVisibility ()
                    let memberAttributes = parseFunctionModifiers memberAttributes

                    if at FuncKeyword then
                        methods.Add(parseFunction memberAttributes memberExport memberStart)
                    elif memberExport.IsSome || not memberAttributes.IsEmpty then
                        diagnostics.Add
                            { Id = "SYN067"
                              Range = (current ()).Range
                              Message = "only interface functions may be exported" }
                    elif at TypeKeyword then
                        associatedTypes.Add(parseAssociatedType ())
                    elif at ConstKeyword then
                        associatedConsts.Add(parseAssociatedConst ())
                    elif at RelationKeyword then
                        associatedRelations.Add(parseAssociatedRelation ())
                    else
                        diagnostics.Add
                            { Id = "SYN068"
                              Range = (current ()).Range
                              Message = "expected interface member" }

                        advance () |> ignore

                expect "SYN069" RightBrace "expected '}' after interface" |> ignore

                interfaces.Add
                    { Attributes = attributes
                      Visibility = exportKeyword
                      Name = name
                      GenericParameters = genericParameters
                      Constraints = constraints
                      AssociatedTypes = associatedTypes |> Seq.toList
                      AssociatedConsts = associatedConsts |> Seq.toList
                      AssociatedRelations = associatedRelations |> Seq.toList
                      Methods = methods |> Seq.toList
                      Range = rangeFrom start }
            elif not view && at ConformKeyword then
                if not attributes.IsEmpty then
                    diagnostics.Add
                        { Id = "SYN082"
                          Range = attributes.Head.Range
                          Message = "attributes are only valid on types and functions" }

                if exportKeyword.IsSome then
                    diagnostics.Add
                        { Id = "SYN070"
                          Range = exportKeyword.Value.Range
                          Message = "conformance visibility follows its owners" }

                advance () |> ignore
                let genericParameters = parseGenericParameters ()
                let target = parseType ()
                expect "SYN071" ToKeyword "expected 'to' in conformance" |> ignore
                let interface' = parseType ()
                let constraints = parseConstraints ()
                let associatedTypes = ResizeArray<AssociatedTypeSyntax>()
                let associatedConsts = ResizeArray<AssociatedConstSyntax>()
                let associatedRelations = ResizeArray<AssociatedRelationSyntax>()
                let methods = ResizeArray<FunctionSyntax>()
                let declarationOnly = at Semicolon

                if declarationOnly then
                    advance () |> ignore
                else
                    expect "SYN072" LeftBrace "expected '{' in conformance" |> ignore

                    while not (at RightBrace) && not (at EndOfFile) do
                        let memberStart = (current ()).Range.Start
                        let memberAttributes = parseAttributes ()
                        let memberAttributes = parseFunctionModifiers memberAttributes

                        if at FuncKeyword then
                            methods.Add(parseFunction memberAttributes None memberStart)
                        elif not memberAttributes.IsEmpty then
                            diagnostics.Add
                                { Id = "SYN082"
                                  Range = memberAttributes.Head.Range
                                  Message = "attributes are only valid on functions" }
                        elif at TypeKeyword then
                            associatedTypes.Add(parseAssociatedType ())
                        elif at ConstKeyword then
                            associatedConsts.Add(parseAssociatedConst ())
                        elif at RelationKeyword then
                            associatedRelations.Add(parseAssociatedRelation ())
                        else
                            diagnostics.Add
                                { Id = "SYN073"
                                  Range = (current ()).Range
                                  Message = "expected conformance member" }

                            advance () |> ignore

                    expect "SYN074" RightBrace "expected '}' after conformance" |> ignore

                conformances.Add
                    { GenericParameters = genericParameters
                      Target = target
                      Interface = interface'
                      Constraints = constraints
                      AssociatedTypes = associatedTypes |> Seq.toList
                      AssociatedConsts = associatedConsts |> Seq.toList
                      AssociatedRelations = associatedRelations |> Seq.toList
                      Methods = methods |> Seq.toList
                      DeclarationOnly = declarationOnly
                      Range = rangeFrom start }
            elif not view && at TypeKeyword then
                advance () |> ignore
                let name = expect "SYN095" Identifier "expected type alias name"
                let genericParameters = parseGenericParameters ()
                expect "SYN096" Equal "expected '=' after type alias name" |> ignore
                let value = parseType ()
                expect "SYN097" Semicolon "expected ';' after type alias" |> ignore

                typeAliases.Add
                    { Attributes = attributes
                      Visibility = exportKeyword
                      Name = name
                      GenericParameters = genericParameters
                      Value = value
                      Range = rangeFrom start }
            elif at StructKeyword || (at SealedKeyword && atNext StructKeyword) then
                let sealed' =
                    if at SealedKeyword then
                        advance () |> ignore
                        true
                    else
                        false

                advance () |> ignore
                let name = expect "SYN027" Identifier "expected struct name"
                let genericParameters = parseGenericParameters ()
                let constraints = parseConstraints ()
                expect "SYN028" LeftBrace "expected '{' after struct name" |> ignore
                let fields = ResizeArray<FieldSyntax>()
                let methods = ResizeArray<FunctionSyntax>()
                let memberConstants = ResizeArray<ConstantSyntax>()

                while not (at RightBrace) && not (at EndOfFile) do
                    let before = position
                    let fieldStart = (current ()).Range.Start
                    let memberAttributes = parseAttributes ()
                    let memberExport = parseVisibility ()
                    let memberAttributes = parseFunctionModifiers memberAttributes

                    if at FuncKeyword then
                        methods.Add(parseFunction memberAttributes memberExport fieldStart)
                    elif at ConstKeyword then
                        memberConstants.Add(parseInherentConstant memberAttributes memberExport fieldStart)
                    else
                        if not memberAttributes.IsEmpty then
                            diagnostics.Add
                                { Id = "SYN082"
                                  Range = memberAttributes.Head.Range
                                  Message = "attributes are only valid on functions" }

                        if memberExport.IsSome then
                            diagnostics.Add
                                { Id = "SYN075"
                                  Range = memberExport.Value.Range
                                  Message = "fields inherit type visibility" }

                        let fieldName = expect "SYN029" Identifier "expected field name"

                        expect "SYN196" Colon "expected ':' after field name" |> ignore

                        let fieldType = parseType ()
                        expect "SYN030" Semicolon "expected ';' after field" |> ignore

                        fields.Add
                            { Type = fieldType
                              Name = fieldName
                              Range = rangeFrom fieldStart }

                    if position = before then
                        advance () |> ignore

                expect "SYN031" RightBrace "expected '}' after struct" |> ignore

                types.Add(
                    { Attributes = attributes
                      Visibility = exportKeyword
                      Sealed = sealed'
                      Kind = if view then ViewStructDeclaration else StructDeclaration
                      Name = name
                      GenericParameters = genericParameters
                      Constraints = constraints
                      Representation = None
                      Fields = fields |> Seq.toList
                      Cases = []
                      Constants = memberConstants |> Seq.toList
                      Methods = methods |> Seq.toList
                      Range = rangeFrom start }
                )
            elif
                not view
                && (at EnumKeyword
                    || at UnionKeyword
                    || at FlagsKeyword
                    || (at SealedKeyword && atNext UnionKeyword))
            then
                let sealed' =
                    if at SealedKeyword then
                        advance () |> ignore
                        true
                    else
                        false

                let kind =
                    if at UnionKeyword then
                        advance () |> ignore
                        UnionDeclaration
                    elif at FlagsKeyword then
                        advance () |> ignore
                        expect "SYN040" EnumKeyword "expected 'enum' after 'flags'" |> ignore
                        FlagsEnumDeclaration
                    else
                        advance () |> ignore
                        EnumDeclaration

                let name = expect "SYN041" Identifier "expected sum type name"
                let genericParameters = parseGenericParameters ()

                let representation =
                    if kind <> UnionDeclaration && at Colon then
                        advance () |> ignore
                        Some(parseType ())
                    else
                        None

                let constraints = parseConstraints ()
                expect "SYN042" LeftBrace "expected '{' after sum type name" |> ignore
                let cases = ResizeArray<CaseSyntax>()
                let methods = ResizeArray<FunctionSyntax>()
                let memberConstants = ResizeArray<ConstantSyntax>()

                while not (at RightBrace) && not (at EndOfFile) do
                    let before = position
                    let caseStart = (current ()).Range.Start
                    let memberAttributes = parseAttributes ()
                    let memberExport = parseVisibility ()
                    let memberAttributes = parseFunctionModifiers memberAttributes

                    if at FuncKeyword then
                        methods.Add(parseFunction memberAttributes memberExport caseStart)
                    elif at ConstKeyword then
                        memberConstants.Add(parseInherentConstant memberAttributes memberExport caseStart)
                    else
                        if not memberAttributes.IsEmpty then
                            diagnostics.Add
                                { Id = "SYN082"
                                  Range = memberAttributes.Head.Range
                                  Message = "attributes are only valid on functions" }

                        if memberExport.IsSome then
                            diagnostics.Add
                                { Id = "SYN076"
                                  Range = memberExport.Value.Range
                                  Message = "cases inherit type visibility" }

                        let caseName = expect "SYN043" Identifier "expected case name"
                        let payload = ResizeArray<TypeSyntax>()
                        let mutable discriminant = None

                        if at Equal then
                            advance () |> ignore
                            discriminant <- Some(parseExpression ())
                        elif at LeftParen then
                            advance () |> ignore

                            if not (at RightParen) then
                                payload.Add(parseType ())

                                while at Comma do
                                    advance () |> ignore

                                    if not (at RightParen) then
                                        payload.Add(parseType ())

                            expect "SYN044" RightParen "expected ')' after case payload" |> ignore

                        cases.Add
                            { Name = caseName
                              Payload = payload |> Seq.toList
                              Discriminant = discriminant
                              Range = rangeFrom caseStart }

                        if at Comma then
                            advance () |> ignore
                        elif
                            not (at RightBrace)
                            && not (at FuncKeyword)
                            && not (at ExportKeyword)
                            && not (at InternalKeyword)
                            && not (at ConstKeyword)
                        then
                            diagnostics.Add
                                { Id = "SYN045"
                                  Range = (current ()).Range
                                  Message = "expected ',' between cases" }

                    if position = before then
                        advance () |> ignore

                expect "SYN046" RightBrace "expected '}' after sum type" |> ignore

                types.Add(
                    { Attributes = attributes
                      Visibility = exportKeyword
                      Sealed = sealed'
                      Kind = kind
                      Name = name
                      GenericParameters = genericParameters
                      Constraints = constraints
                      Representation = representation
                      Fields = []
                      Cases = cases |> Seq.toList
                      Constants = memberConstants |> Seq.toList
                      Methods = methods |> Seq.toList
                      Range = rangeFrom start }
                )
            elif not view && at OpaqueKeyword then
                advance () |> ignore
                let name = expect "SYN083" Identifier "expected opaque type name"
                let genericParameters = parseGenericParameters ()
                let constraints = parseConstraints ()

                let representation =
                    if at Colon then
                        advance () |> ignore
                        Some(parseType ())
                    else
                        None

                let methods = ResizeArray<FunctionSyntax>()
                let memberConstants = ResizeArray<ConstantSyntax>()
                let fields = ResizeArray<FieldSyntax>()

                if at LeftBrace then
                    advance () |> ignore

                    while not (at RightBrace) && not (at EndOfFile) do
                        let before = position
                        let methodStart = (current ()).Range.Start
                        let methodAttributes = parseAttributes ()
                        let methodExport = parseVisibility ()
                        let methodAttributes = parseFunctionModifiers methodAttributes

                        if at FuncKeyword then
                            methods.Add(parseFunction methodAttributes methodExport methodStart)
                        elif at ConstKeyword then
                            memberConstants.Add(parseInherentConstant methodAttributes methodExport methodStart)
                        elif at Identifier && atNext Colon then
                            if not methodAttributes.IsEmpty then
                                diagnostics.Add
                                    { Id = "SYN082"
                                      Range = methodAttributes.Head.Range
                                      Message = "attributes are only valid on functions" }

                            if methodExport.IsSome then
                                diagnostics.Add
                                    { Id = "SYN075"
                                      Range = methodExport.Value.Range
                                      Message = "opaque fields inherit type visibility" }

                            let fieldName = expect "SYN029" Identifier "expected field name"
                            expect "SYN196" Colon "expected ':' after field name" |> ignore
                            let fieldType = parseType ()
                            expect "SYN030" Semicolon "expected ';' after field" |> ignore

                            fields.Add
                                { Type = fieldType
                                  Name = fieldName
                                  Range = rangeFrom methodStart }
                        else
                            diagnostics.Add
                                { Id = "SYN084"
                                  Range = (current ()).Range
                                  Message = "expected function in opaque type body" }

                        if position = before then
                            advance () |> ignore

                    expect "SYN084" RightBrace "expected '}' after opaque declaration" |> ignore
                else
                    expect "SYN084" Semicolon "expected ';' after opaque declaration" |> ignore

                types.Add(
                    { Attributes = attributes
                      Visibility = exportKeyword
                      Sealed = false
                      Kind = OpaqueDeclaration
                      Name = name
                      GenericParameters = genericParameters
                      Constraints = constraints
                      Representation = representation
                      Fields = fields |> Seq.toList
                      Cases = []
                      Constants = memberConstants |> Seq.toList
                      Methods = methods |> Seq.toList
                      Range = rangeFrom start }
                )
            elif view then
                diagnostics.Add(
                    { Id = "SYN032"
                      Range = (current ()).Range
                      Message = "expected 'struct' after 'view'" }
                )
            elif not (at FuncKeyword) then
                diagnostics.Add(
                    { Id = "SYN004"
                      Range = (current ()).Range
                      Message = "expected declaration" }
                )

                advance () |> ignore
            else
                functions.Add(parseFunction attributes exportKeyword start)

        { FileId = fileId
          ModuleAttributes = moduleAttributes
          ModulePath = modulePath
          Imports = imports |> Seq.toList
          Functions = functions |> Seq.toList
          Constants = constants |> Seq.toList
          Types = types |> Seq.toList
          TypeAliases = typeAliases |> Seq.toList
          Interfaces = interfaces |> Seq.toList
          Conformances = conformances |> Seq.toList
          ConstantInitializers = constantInitializers |> Seq.toList
          Modules =
            if mode = File then
                let finish =
                    lexemes
                    |> Array.tryLast
                    |> Option.map (function
                        | Trivia(_, _, range) -> TextRange.finish range
                        | Token token -> TextRange.finish token.Range)
                    |> Option.defaultValue 0

                let start =
                    lexemes
                    |> Array.tryHead
                    |> Option.map (function
                        | Trivia(_, _, range) -> range.Start
                        | Token token -> token.Range.Start)
                    |> Option.defaultValue finish

                [ { FileId = fileId
                    File = ""
                    Extent = TextRange.create start (finish - start)
                    Attributes = moduleAttributes
                    Path = modulePath
                    Imports = imports |> Seq.toList } ]
            else
                []
          Lexemes = lexemes
          Missing = missing |> Seq.toList
          Diagnostics = diagnostics |> Seq.toList },
        expression,
        typeSyntax

    let parseWithCancellation (cancellation: CancellationToken) source =
        let lexemes, diagnostics = Lexer.lexWithCancellation cancellation source

        let tree, _, _ =
            parseCore cancellation (Text.fileId source) lexemes diagnostics File

        tree

    // Rebase maps a file-relative syntax product into the package source space: every syntax
    // range moves by the member's base. Each record is rebuilt in full and every union is matched
    // without a wildcard, so a new syntax field or form does not compile until it is rebased.
    module private Rebase =
        let range offset (value: TextRange) =
            TextRange.create (value.Start + offset) value.Length

        let token offset (value: Token) =
            { Kind = value.Kind
              Text = value.Text
              Range = range offset value.Range }

        let tokens offset values = List.map (token offset) values
        let tokenOption offset value = Option.map (token offset) value

        let lexeme offset value =
            match value with
            | Trivia(kind, text, at) -> Trivia(kind, text, range offset at)
            | Token value -> Token(token offset value)

        let diagnostic offset (value: SyntaxDiagnostic) =
            { Id = value.Id
              Range = range offset value.Range
              Message = value.Message }

        let missing offset (value: MissingToken) =
            { Expected = value.Expected
              Range = range offset value.Range }

        let scalarLiteral offset (value: ScalarPatternLiteral) =
            { Negative = value.Negative
              Token = token offset value.Token
              Range = range offset value.Range }

        let rec boundary offset value =
            match value with
            | NamedTypeSyntax -> NamedTypeSyntax
            | TupleSyntax values -> TupleSyntax(List.map (typeSyntax offset) values)
            | FailureSetSyntax values -> FailureSetSyntax(List.map (typeSyntax offset) values)
            | OpaqueInterfaceSyntax -> OpaqueInterfaceSyntax
            | ErasedInterfaceSyntax -> ErasedInterfaceSyntax
            | ForeignFunctionSyntax(convention, parameters, result) ->
                ForeignFunctionSyntax(
                    tokenOption offset convention,
                    List.map (typeSyntax offset) parameters,
                    Option.map (typeSyntax offset) result
                )
            | CallableSyntax value -> CallableSyntax(callable offset value)

        and typeSyntax offset (value: TypeSyntax) : TypeSyntax =
            { Boundary = boundary offset value.Boundary
              Name = tokenOption offset value.Name
              Arguments = List.map (bracketItem offset) value.Arguments
              Associated = tokenOption offset value.Associated
              FixedArray =
                value.FixedArray
                |> Option.map (fun (element, length) ->
                    typeSyntax offset element, Option.map (expression offset) length)
              Range = range offset value.Range }

        and pattern offset value =
            match value with
            | WildcardPattern at -> WildcardPattern(range offset at)
            | BindingPattern(name, isMutable) -> BindingPattern(token offset name, isMutable)
            | TypeAscribedPattern(name, isMutable, annotation, at) ->
                TypeAscribedPattern(token offset name, isMutable, typeSyntax offset annotation, range offset at)
            | ScalarPattern literal -> ScalarPattern(scalarLiteral offset literal)
            | BooleanPattern(value, truth) -> BooleanPattern(token offset value, truth)
            | ScalarRangePattern(lower, upper, inclusive, at) ->
                ScalarRangePattern(
                    scalarLiteral offset lower,
                    Option.map (scalarLiteral offset) upper,
                    inclusive,
                    range offset at
                )
            | CasePattern(owner, case, payload, at) ->
                CasePattern(
                    tokenOption offset owner,
                    tokenOption offset case,
                    List.map (pattern offset) payload,
                    range offset at
                )
            | ProductPattern(name, fields, rest, at) ->
                ProductPattern(
                    token offset name,
                    fields
                    |> List.map (fun (field, value) -> tokenOption offset field, pattern offset value),
                    rest,
                    range offset at
                )
            | TuplePattern(values, at) -> TuplePattern(List.map (pattern offset) values, range offset at)
            | AlternativePattern(left, right, at) ->
                AlternativePattern(pattern offset left, pattern offset right, range offset at)

        and callableParameter offset (value: CallableParameterSyntax) : CallableParameterSyntax =
            { Mode = value.Mode
              Type = typeSyntax offset value.Type
              Name = tokenOption offset value.Name
              Range = range offset value.Range }

        and callable offset (value: CallableTypeSyntax) : CallableTypeSyntax =
            { Unsafe = value.Unsafe
              Scoped = value.Scoped
              Escaping = value.Escaping
              MustDrop = Option.map (range offset) value.MustDrop
              NoAlloc = value.NoAlloc
              NonBlocking = value.NonBlocking
              NoPanic = value.NoPanic
              NoTrap = value.NoTrap
              Invocation = value.Invocation
              Parameters = List.map (callableParameter offset) value.Parameters
              Result = Option.map (typeSyntax offset) value.Result
              Failure = Option.map (typeSyntax offset) value.Failure
              Execution = value.Execution
              Effects = List.map (bracketItem offset) value.Effects }

        and bracketItem offset (value: BracketItemSyntax) : BracketItemSyntax =
            { Tokens = tokens offset value.Tokens
              Range = range offset value.Range }

        and matchArm offset (value: MatchArmSyntax) : MatchArmSyntax =
            { Pattern = pattern offset value.Pattern
              Condition = Option.map (expression offset) value.Condition
              Value = expression offset value.Value
              Range = range offset value.Range }

        and capture offset (value: ClosureCaptureSyntax) : ClosureCaptureSyntax =
            { Mode = value.Mode
              Name = token offset value.Name
              Range = range offset value.Range }

        and closureParameter offset (value: ClosureParameterSyntax) : ClosureParameterSyntax =
            { Mode = value.Mode
              Name = token offset value.Name
              Type = Option.map (typeSyntax offset) value.Type
              Range = range offset value.Range }

        and fields offset values =
            values
            |> List.map (fun (name, value) -> tokenOption offset name, expression offset value)

        and expression offset value =
            let expressions = List.map (expression offset)
            let at = range offset

            match value with
            | IntegerExpression value -> IntegerExpression(token offset value)
            | FloatExpression value -> FloatExpression(token offset value)
            | CharacterExpression value -> CharacterExpression(token offset value)
            | StringExpression value -> StringExpression(token offset value)
            | InterpolationExpression(parts, span) ->
                InterpolationExpression(List.map (formatPart offset) parts, at span)
            | BooleanExpression(value, truth) -> BooleanExpression(token offset value, truth)
            | NameExpression value -> NameExpression(token offset value)
            | CaseExpression(name, span) -> CaseExpression(tokenOption offset name, at span)
            | PassingExpression(mode, value, span) -> PassingExpression(mode, expression offset value, at span)
            | WithUpdateExpression(mode, value, updates, span) ->
                WithUpdateExpression(mode, expression offset value, fields offset updates, at span)
            | FailExpression(value, span) -> FailExpression(expression offset value, at span)
            | CatchExpression(value, arms, span) ->
                CatchExpression(expression offset value, List.map (matchArm offset) arms, at span)
            | AttemptExpression(value, span) -> AttemptExpression(expression offset value, at span)
            | TryExpression(value, span) -> TryExpression(expression offset value, at span)
            | AwaitExpression(value, span) -> AwaitExpression(expression offset value, at span)
            | UnsafeExpression(reason, value, span) ->
                UnsafeExpression(tokenOption offset reason, expression offset value, at span)
            | PanicExpression span -> PanicExpression(at span)
            | TrapExpression span -> TrapExpression(at span)
            | LabeledExpression(label, value, span) ->
                LabeledExpression(token offset label, expression offset value, at span)
            | UnaryExpression(operator, value, span) -> UnaryExpression(operator, expression offset value, at span)
            | BinaryExpression(left, operator, right, span) ->
                BinaryExpression(expression offset left, operator, expression offset right, at span)
            | RangeExpression(left, right, inclusive, span) ->
                RangeExpression(expression offset left, expression offset right, inclusive, at span)
            | GroupedExpression(value, span) -> GroupedExpression(expression offset value, at span)
            | CallExpression(callee, arguments, span) ->
                CallExpression(expression offset callee, expressions arguments, at span)
            | MemberExpression(value, name, span) ->
                MemberExpression(expression offset value, tokenOption offset name, at span)
            | BracketExpression(value, items, span) ->
                BracketExpression(expression offset value, List.map (bracketItem offset) items, at span)
            | ProductExpression(value, values, span) ->
                ProductExpression(expression offset value, fields offset values, at span)
            | TupleExpression(values, span) -> TupleExpression(expressions values, at span)
            | FixedArrayExpression(values, span) -> FixedArrayExpression(expressions values, at span)
            | FixedArrayRepeatExpression(value, count, span) ->
                FixedArrayRepeatExpression(expression offset value, expression offset count, at span)
            | MatchExpression(value, arms, span) ->
                MatchExpression(expression offset value, List.map (matchArm offset) arms, at span)
            | ArmBlockExpression(body, tail, span) ->
                ArmBlockExpression(statements offset body, Option.map (expression offset) tail, at span)
            | IsExpression(value, negated, subject, span) ->
                IsExpression(expression offset value, negated, pattern offset subject, at span)
            | ClosureExpression(captures, parameters, body, span) ->
                ClosureExpression(
                    Option.map (List.map (capture offset)) captures,
                    List.map (closureParameter offset) parameters,
                    closureBody offset body,
                    at span
                )
            | InvalidExpression span -> InvalidExpression(at span)

        and formatPart offset value =
            match value with
            | FormatText value -> FormatText(token offset value)
            | FormatHole(value, format, span) ->
                FormatHole(expression offset value, tokenOption offset format, range offset span)

        and closureBody offset value =
            match value with
            | ClosureExpressionBody value -> ClosureExpressionBody(expression offset value)
            | ClosureBlockBody body -> ClosureBlockBody(statements offset body)

        and statements offset values = List.map (statement offset) values

        and statement offset value =
            let at = range offset

            match value with
            | ConstantStatement value -> ConstantStatement(constant offset value)
            | BindingStatement(kind, name, annotation, value, span) ->
                BindingStatement(
                    kind,
                    tokenOption offset name,
                    Option.map (typeSyntax offset) annotation,
                    expression offset value,
                    at span
                )
            | TupleBindingStatement(kind, names, value, span) ->
                TupleBindingStatement(kind, tokens offset names, expression offset value, at span)
            | AssignmentStatement(name, operator, value, span) ->
                AssignmentStatement(token offset name, operator, expression offset value, at span)
            | FieldAssignmentStatement(target, operator, value, span) ->
                FieldAssignmentStatement(expression offset target, operator, expression offset value, at span)
            | ExpressionStatement(value, span) -> ExpressionStatement(expression offset value, at span)
            | DiscardStatement(value, span) -> DiscardStatement(expression offset value, at span)
            | ReturnStatement(value, span) -> ReturnStatement(Option.map (expression offset) value, at span)
            | IfStatement(condition, yes, no, valueIf, span) ->
                IfStatement(expression offset condition, statements offset yes, statements offset no, valueIf, at span)
            | WhileStatement(condition, body, span) ->
                WhileStatement(expression offset condition, statements offset body, at span)
            | ForStatement(binding, source, body, tryMarked, span) ->
                ForStatement(
                    pattern offset binding,
                    expression offset source,
                    statements offset body,
                    tryMarked,
                    at span
                )
            | AwaitForStatement(binding, source, body, tryMarked, span) ->
                AwaitForStatement(
                    pattern offset binding,
                    expression offset source,
                    statements offset body,
                    tryMarked,
                    at span
                )
            | LoopStatement(body, span) -> LoopStatement(statements offset body, at span)
            | BreakStatement span -> BreakStatement(at span)
            | ContinueStatement span -> ContinueStatement(at span)
            | DeferStatement(body, span) -> DeferStatement(statements offset body, at span)
            | UseStatement(name, annotation, value, span) ->
                UseStatement(
                    tokenOption offset name,
                    Option.map (typeSyntax offset) annotation,
                    expression offset value,
                    at span
                )
            | ScratchStatement(storage, name, body, span) ->
                ScratchStatement(expression offset storage, tokenOption offset name, statements offset body, at span)
            | UnsafeStatement(reason, body, span) ->
                UnsafeStatement(tokenOption offset reason, statements offset body, at span)
            | BlockStatement(body, span) -> BlockStatement(statements offset body, at span)

        and constant offset (value: ConstantSyntax) : ConstantSyntax =
            { Visibility = tokenOption offset value.Visibility
              Name = tokenOption offset value.Name
              Type = Option.map (typeSyntax offset) value.Type
              Value = expression offset value.Value
              Range = range offset value.Range }

        let genericParameter offset value =
            match value with
            | TypeParameterSyntax name -> TypeParameterSyntax(token offset name)
            | ConstParameterSyntax(name, valueType) ->
                ConstParameterSyntax(token offset name, typeSyntax offset valueType)
            | ConstructorParameterSyntax(name, arity) -> ConstructorParameterSyntax(token offset name, arity)

        let parameter offset (value: ParameterSyntax) : ParameterSyntax =
            { Role = value.Role
              Mode = value.Mode
              Type = typeSyntax offset value.Type
              Name = tokenOption offset value.Name
              Range = range offset value.Range }

        let constraintSyntax offset (value: ConstraintSyntax) : ConstraintSyntax =
            { Subject = typeSyntax offset value.Subject
              Interfaces = List.map (typeSyntax offset) value.Interfaces
              Range = range offset value.Range }

        let functionSyntax offset (value: FunctionSyntax) : FunctionSyntax =
            { Attributes = tokens offset value.Attributes
              Visibility = tokenOption offset value.Visibility
              Name = tokenOption offset value.Name
              GenericParameters = List.map (genericParameter offset) value.GenericParameters
              Receiver = value.Receiver
              Parameters = List.map (parameter offset) value.Parameters
              ReturnType = Option.map (typeSyntax offset) value.ReturnType
              FailureType = Option.map (typeSyntax offset) value.FailureType
              InferredFailure = Option.map (range offset) value.InferredFailure
              Execution = value.Execution
              Effects = List.map (bracketItem offset) value.Effects
              Constraints = List.map (constraintSyntax offset) value.Constraints
              DeclarationOnly = value.DeclarationOnly
              Body = statements offset value.Body
              Range = range offset value.Range }

        let field offset (value: FieldSyntax) : FieldSyntax =
            { Type = typeSyntax offset value.Type
              Name = tokenOption offset value.Name
              Range = range offset value.Range }

        let case offset (value: CaseSyntax) : CaseSyntax =
            { Name = tokenOption offset value.Name
              Payload = List.map (typeSyntax offset) value.Payload
              Discriminant = Option.map (expression offset) value.Discriminant
              Range = range offset value.Range }

        let typeDeclaration offset (value: TypeDeclarationSyntax) : TypeDeclarationSyntax =
            { Attributes = tokens offset value.Attributes
              Visibility = tokenOption offset value.Visibility
              Sealed = value.Sealed
              Kind = value.Kind
              Name = tokenOption offset value.Name
              GenericParameters = List.map (genericParameter offset) value.GenericParameters
              Constraints = List.map (constraintSyntax offset) value.Constraints
              Representation = Option.map (typeSyntax offset) value.Representation
              Fields = List.map (field offset) value.Fields
              Cases = List.map (case offset) value.Cases
              Constants = List.map (constant offset) value.Constants
              Methods = List.map (functionSyntax offset) value.Methods
              Range = range offset value.Range }

        let associatedType offset (value: AssociatedTypeSyntax) : AssociatedTypeSyntax =
            { Name = tokenOption offset value.Name
              ConstructorArity = value.ConstructorArity
              Value = Option.map (typeSyntax offset) value.Value
              Range = range offset value.Range }

        let typeAlias offset (value: TypeAliasSyntax) : TypeAliasSyntax =
            { Attributes = tokens offset value.Attributes
              Visibility = tokenOption offset value.Visibility
              Name = tokenOption offset value.Name
              GenericParameters = List.map (genericParameter offset) value.GenericParameters
              Value = typeSyntax offset value.Value
              Range = range offset value.Range }

        let associatedConst offset (value: AssociatedConstSyntax) : AssociatedConstSyntax =
            { Name = tokenOption offset value.Name
              Type = typeSyntax offset value.Type
              Value = Option.map (expression offset) value.Value
              Range = range offset value.Range }

        let associatedRelation offset (value: AssociatedRelationSyntax) : AssociatedRelationSyntax =
            { Name = tokenOption offset value.Name
              Descriptor = tokens offset value.Descriptor
              Range = range offset value.Range }

        let interfaceSyntax offset (value: InterfaceSyntax) : InterfaceSyntax =
            { Attributes = tokens offset value.Attributes
              Visibility = tokenOption offset value.Visibility
              Name = tokenOption offset value.Name
              GenericParameters = List.map (genericParameter offset) value.GenericParameters
              Constraints = List.map (constraintSyntax offset) value.Constraints
              AssociatedTypes = List.map (associatedType offset) value.AssociatedTypes
              AssociatedConsts = List.map (associatedConst offset) value.AssociatedConsts
              AssociatedRelations = List.map (associatedRelation offset) value.AssociatedRelations
              Methods = List.map (functionSyntax offset) value.Methods
              Range = range offset value.Range }

        let conformance offset (value: ConformanceSyntax) : ConformanceSyntax =
            { GenericParameters = List.map (genericParameter offset) value.GenericParameters
              Target = typeSyntax offset value.Target
              Interface = typeSyntax offset value.Interface
              Constraints = List.map (constraintSyntax offset) value.Constraints
              AssociatedTypes = List.map (associatedType offset) value.AssociatedTypes
              AssociatedConsts = List.map (associatedConst offset) value.AssociatedConsts
              AssociatedRelations = List.map (associatedRelation offset) value.AssociatedRelations
              Methods = List.map (functionSyntax offset) value.Methods
              DeclarationOnly = value.DeclarationOnly
              Range = range offset value.Range }

        let import offset (value: ImportSyntax) : ImportSyntax =
            { Path = tokens offset value.Path
              Members = tokens offset value.Members
              Alias = tokenOption offset value.Alias
              Range = range offset value.Range }

        let moduleSyntax offset fileId file (value: ModuleSyntax) : ModuleSyntax =
            { FileId = fileId
              File = file
              Extent = range offset value.Extent
              Attributes = tokens offset value.Attributes
              Path = tokens offset value.Path
              Imports = List.map (import offset) value.Imports }

        // Base zero (a one-member package, or a package's first member) keeps every node; only the
        // member's file identity is applied.
        let tree offset fileId file (value: SyntaxTree) : SyntaxTree =
            if offset = 0 then
                { value with
                    FileId = fileId
                    Modules =
                        value.Modules
                        |> List.map (fun module' ->
                            { module' with
                                FileId = fileId
                                File = file }) }
            else
                { FileId = fileId
                  ModuleAttributes = tokens offset value.ModuleAttributes
                  ModulePath = tokens offset value.ModulePath
                  Modules = List.map (moduleSyntax offset fileId file) value.Modules
                  Imports = List.map (import offset) value.Imports
                  Functions = List.map (functionSyntax offset) value.Functions
                  Constants = List.map (constant offset) value.Constants
                  Types = List.map (typeDeclaration offset) value.Types
                  TypeAliases = List.map (typeAlias offset) value.TypeAliases
                  Interfaces = List.map (interfaceSyntax offset) value.Interfaces
                  Conformances = List.map (conformance offset) value.Conformances
                  ConstantInitializers = List.map (range offset) value.ConstantInitializers
                  Lexemes = Array.map (lexeme offset) value.Lexemes
                  Missing = List.map (missing offset) value.Missing
                  Diagnostics = List.map (diagnostic offset) value.Diagnostics }

    /// The file-relative parse product of one source file: lexed and parsed at offset zero. It is
    /// a pure function of the file's text and the parser (`identity`), so a product computed for
    /// one member position is valid at every other once `rebase` places it.
    let parseFile (cancellation: CancellationToken) (source: SourceText) =
        parseWithCancellation cancellation source

    /// Places a file-relative product at its member's position in the package source space: every
    /// syntax range moves by the member's base, and the tree and its module headers take the
    /// member's file id and relative path. This is the one route from a parse product to package
    /// space; the parser is translation-equivariant (every range is a token range or a sum or
    /// difference of token ranges), so the result equals lexing the member at its base.
    let rebase (value: SourceMember) (tree: SyntaxTree) =
        Rebase.tree value.Base (Text.fileId value.Source) value.RelativePath tree

    /// The identity of the code that computes a parse product: the module version ids of the
    /// lexer/parser assembly and of the base primitives it builds ranges and literals with. It
    /// changes whenever parser output can change and never needs a manual bump.
    let identity =
        [ typeof<Token>.Assembly; typeof<TextRange>.Assembly ]
        |> List.map (fun assembly -> assembly.ManifestModule.ModuleVersionId.ToString("N"))
        |> String.concat "."

    let parseMember (cancellation: CancellationToken) (value: SourceMember) =
        parseFile cancellation value.Source |> rebase value

    /// The exact fingerprint of a package's merged tree: its members' paths and contents in member
    /// order, its primary member and the parser identity, of which the tree is a pure function.
    let packageFingerprint (sources: PackageSources) =
        let primary = (PackageSources.primary sources).RelativePath

        ContentHash.ofString
            $"{ContentHash.value (PackageSources.identity sources)}:{primary.Length}:{primary}:{identity}"

    /// Merges member trees, in member order, into one tree in the package source space. A
    /// one-member package's tree is its member's tree.
    let mergeMembers (sources: PackageSources) (trees: SyntaxTree list) =
        match trees with
        | [ single ] -> single
        | _ ->
            let primaryFile = Text.fileId (PackageSources.primary sources).Source
            let primaryTree = trees |> List.find (fun tree -> tree.FileId = primaryFile)
            let collect selector = trees |> List.collect selector

            { FileId = PackageSources.fileId sources
              ModuleAttributes = primaryTree.ModuleAttributes
              ModulePath = primaryTree.ModulePath
              Modules =
                primaryTree.Modules
                @ (trees
                   |> List.filter (fun tree -> tree.FileId <> primaryFile)
                   |> List.collect _.Modules)
              Imports = collect _.Imports
              Functions = collect _.Functions
              Constants = collect _.Constants
              Types = collect _.Types
              TypeAliases = collect _.TypeAliases
              Interfaces = collect _.Interfaces
              Conformances = collect _.Conformances
              ConstantInitializers = collect _.ConstantInitializers
              Lexemes = trees |> Seq.collect _.Lexemes |> Seq.toArray
              Missing = collect _.Missing
              Diagnostics = collect _.Diagnostics }

    /// Parses every member of a package and merges their declarations into one tree in the
    /// package source space. A one-member package parses exactly like its single file.
    let parsePackageWithCancellation (cancellation: CancellationToken) (sources: PackageSources) =
        PackageSources.members sources
        |> List.map (parseMember cancellation)
        |> mergeMembers sources

    let parsePackage sources =
        parsePackageWithCancellation CancellationToken.None sources

    // Reuse the expression grammar for retained bracket tokens without a module header.
    // Replace any supplied EOF with exactly one sentinel at the original final extent,
    // preserving token ranges so binding can report failures in the containing file.
    let private fragmentLexemes (tokens: Token list) =
        let finish =
            tokens
            |> List.tryLast
            |> Option.map (fun token -> TextRange.finish token.Range)
            |> Option.defaultValue 0

        [ yield! tokens |> List.filter (fun token -> token.Kind <> EndOfFile) |> List.map Token
          yield
              Token
                  { Kind = EndOfFile
                    Text = ""
                    Range = TextRange.create finish 0 } ]
        |> List.toArray

    let parseExpressionTokens fileId tokens =
        let tree, expression, _ =
            parseCore CancellationToken.None fileId (fragmentLexemes tokens) [] Expression

        match expression with
        | Some expression -> tree, expression
        | None -> invalidOp "expression parser returned a module"

    // Generic type arguments use the same type production and nesting limits as
    // declarations. Original token ranges remain diagnostic locations in the caller.
    let parseTypeTokens fileId tokens =
        let tree, _, typeSyntax =
            parseCore CancellationToken.None fileId (fragmentLexemes tokens) [] Type

        match typeSyntax with
        | Some typeSyntax -> tree, typeSyntax
        | None -> invalidOp "type parser returned a module"

    let parse source =
        parseWithCancellation CancellationToken.None source

    let dump tree =
        let moduleName =
            match tree.ModulePath with
            | [] -> "<missing>"
            | names -> names |> List.map _.Text |> String.concat "."

        let functions =
            tree.Functions
            |> List.map (fun value -> value.Name |> Option.map _.Text |> Option.defaultValue "<missing>")
            |> String.concat ","

        let types =
            tree.Types
            |> List.map (fun value -> value.Name |> Option.map _.Text |> Option.defaultValue "<missing>")
            |> String.concat ","

        let imports =
            tree.Imports
            |> List.map (fun value -> value.Path |> List.map _.Text |> String.concat ".")
            |> String.concat ","

        $"File(Module={moduleName};Imports=[{imports}];Types=[{types}];Functions=[{functions}];Diagnostics={tree.Diagnostics.Length})"
