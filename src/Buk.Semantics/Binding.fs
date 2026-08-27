namespace Buk.Semantics

open System
open System.Collections.Generic
open System.Globalization
open Buk.Base
open Buk.SourceSyntax

type BoundUnaryOperator =
    | BoundNegate
    | BoundUSizeFromU8
    | BoundBoxGet
    | BoundBoxGetMut
    | BoundSpanCount
    | BoundMutableSpanCount
    | BoundMutableSpanAsSpan
    | BoundSpanIter
    | BoundMutableSpanIter
    | BoundMutableSpanMut
    | BoundSpanNext
    | BoundMutableSpanNext
    | BoundListCount
    | BoundListCapacity
    | BoundListIsEmpty
    | BoundListAsSpan
    | BoundListAsMutableSpan
    | BoundListIntoIter
    | BoundListNext

type BoundFailureConversion =
    | BoundFailureIdentity
    | BoundFailureFrom of FunctionId

type BoundCallFailure =
    | BoundPropagate of BoundFailureConversion
    | BoundCapture

type TakeFailureDisposition =
    | Returned
    | Transferred of TypeId
    | Discharged of FunctionId
    | Committed of FunctionId

type BoundBinaryOperator =
    | BoundAdd
    | BoundSubtract
    | BoundMultiply
    | BoundDivide
    | BoundRemainder
    | BoundEqual
    | BoundNotEqual
    | BoundLess
    | BoundLessEqual
    | BoundGreater
    | BoundGreaterEqual
    | BoundSpanGetChecked
    | BoundMutableSpanGetChecked
    | BoundMutableSpanGetMutChecked
    | BoundListGetChecked
    | BoundListAddReserved

type BoundPattern =
    | BoundWildcard
    | BoundBinding of LocalId
    | BoundInt32Pattern of int32
    | BoundInt32RangePattern of int32 * int32 * bool
    | BoundBooleanPattern of bool
    | BoundCasePattern of TypeId * CaseId * BoundPattern list
    | BoundProductPattern of TypeId * (FieldId * BoundPattern) list

type BoundMatchArm =
    { Pattern: BoundPattern
      Condition: BoundExpression option
      Value: BoundExpression
      Origin: TextRange }

and BoundExpressionKind =
    | BoundInt32Constant of int32
    | BoundUnsignedConstant of uint64
    | BoundBooleanConstant of bool
    | BoundUnitConstant
    | BoundLocal of LocalId
    | BoundTransfer of bool * CleanupId option * BoundExpression
    | BoundPass of int * PassingMode * bool * CleanupId option * BoundExpression
    | BoundCall of FunctionId * TypeId option * BoundCallFailure option * BoundExpression list
    | BoundBoxCreate of TypeId * BoundCallFailure * BoundExpression list
    | BoundInterfaceCall of
        TypeId *
        InterfaceId *
        FunctionId *
        TypeId option *
        BoundCallFailure option *
        BoundExpression list
    | BoundOpaquePack of TypeId * BoundExpression
    | BoundErasedPack of TypeId * InterfaceId * BoundExpression
    | BoundUnary of BoundUnaryOperator * BoundExpression
    | BoundBinary of BoundExpression * BoundBinaryOperator * BoundExpression
    | BoundProduct of TypeId * (FieldId * BoundExpression) list
    | BoundField of BoundExpression * FieldId
    | BoundSumCase of TypeId * CaseId * BoundExpression list
    | BoundMatch of BoundExpression * LocalId * BoundMatchArm list * LocalId
    | BoundIs of BoundExpression * LocalId * BoundPattern * LocalId
    | BoundFail of LocalId * BoundExpression * TypeId * BoundCallFailure
    | BoundCatch of BoundExpression * LocalId * BoundExpression * LocalId
    | BoundAttempt of BoundExpression * CaseId * CaseId * LocalId * LocalId
    | BoundTryResult of BoundExpression * CaseId * FieldId * CaseId * FieldId * LocalId * TypeId * BoundCallFailure
    | BoundPanic
    | BoundTrap

and BoundExpression =
    { Kind: BoundExpressionKind
      Type: TypeId
      Origin: TextRange }

type BoundStatement =
    | BoundLocalDeclaration of LocalId * bool * BoundExpression * TextRange
    | BoundAssignment of LocalId * BoundExpression * TextRange
    | BoundFieldAssignment of BoundExpression * BoundExpression * TextRange
    | BoundExpressionStatement of BoundExpression * TextRange
    | BoundReturn of LocalId * BoundExpression * TextRange
    | BoundIf of BoundExpression * BoundStatement list * BoundStatement list * TextRange
    | BoundWhile of BoundExpression * BoundStatement list * TextRange
    | BoundLoop of BoundStatement list * TextRange
    | BoundBreak of TextRange
    | BoundContinue of TextRange
    | BoundDefer of CleanupId * FunctionId * (LocalId * PassingMode * TypeId * CleanupId option) list * TextRange
    | BoundUse of CleanupId * LocalId * FunctionId * BoundExpression * TextRange
    | BoundBlock of BoundStatement list * TextRange

type BoundParameter =
    { LocalId: LocalId
      Name: string
      IsUsing: bool
      Mode: PassingMode
      Type: TypeId
      Origin: TextRange }

type BoundBody =
    { ResultType: TypeId
      FailureType: TypeId option
      Parameters: BoundParameter list
      Statements: BoundStatement list }

type BoundFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      OwnerTypeId: TypeId option
      ConformanceId: ConformanceId option
      IsCleanup: bool
      HasReceiver: bool
      Pure: bool
      NoAlloc: bool
      Relations: RelationDescriptor
      Parameters: BoundParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Body: BoundBody
      Origin: TextRange }

type ImportedFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      LinkName: string
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      ParameterNames: string list
      ParameterUsings: bool list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      NoAlloc: bool
      MayPanic: bool
      MayTrap: bool
      Relations: RelationDescriptor }

type SemanticTypeKind =
    | StructType
    | ViewStructType
    | EnumType
    | FlagsEnumType
    | UnionType
    | OpaqueType of TypeId
    | ErasedInterfaceType of InterfaceId
    | BoxType of TypeId
    | ViewType of TypeId
    | MutViewType of TypeId
    | SpanType of TypeId
    | MutableSpanType of TypeId
    | ListType of TypeId

type SemanticField =
    { FieldId: FieldId
      Name: string
      Type: TypeId
      Origin: TextRange }

type SemanticTypeDefinition =
    { TypeId: TypeId
      Name: string
      Exported: bool
      Kind: SemanticTypeKind
      MoveOnlyRoot: bool
      MustDropRoot: bool
      Fields: SemanticField list
      Cases: SemanticCase list
      Origin: TextRange }

and SemanticCase =
    { CaseId: CaseId
      Name: string
      Fields: SemanticField list
      Origin: TextRange }

type SemanticGenericParameter = { TypeId: TypeId; Name: string }

type SemanticTypeTemplate =
    { Definition: SemanticTypeDefinition
      Parameters: SemanticGenericParameter list }

type SemanticTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type SemanticFixedArray =
    { TypeId: TypeId
      ElementTypeId: TypeId
      Length: uint64 }

type SemanticConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

type ImportedGenericFunction =
    { Function: ImportedFunction
      GenericParameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      Pure: bool
      NoAlloc: bool }

type SemanticFunctionTemplate =
    { Function: BoundFunction
      Parameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list }

type SemanticFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      Arguments: TypeId list
      LocalIds: (LocalId * LocalId) list
      Concrete: bool }

type SemanticInterfaceMethod =
    { FunctionId: FunctionId
      Name: string
      HasReceiver: bool
      GenericParameters: SemanticGenericParameter list
      ParameterNames: string list
      ParameterUsings: bool list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      NoPanic: bool
      NoTrap: bool
      Relations: RelationDescriptor
      RelationApplications: AssociatedRelationApplication list
      HasDefault: bool }

type SemanticInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      Name: string
      Exported: bool
      Parameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      AssociatedTypes: (string * TypeId * TypeId option) list
      AssociatedConsts: (string * TypeId * BoundExpression option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: SemanticInterfaceMethod list }

type SemanticConformance =
    { ConformanceId: ConformanceId
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: (string * TypeId) list
      AssociatedConsts: (string * BoundExpression) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      MethodBindings: (FunctionId * FunctionId) list }

type SemanticOpaqueInterface =
    { TypeId: TypeId
      FunctionId: FunctionId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      ImplementerTypeId: TypeId }

type SemanticErasedInterface =
    { TypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list }

type BoundModule =
    { ModuleId: ModuleId
      Context: SemanticContext
      Name: string
      FileId: SourceFileId
      Types: SemanticTypeDefinition list
      TypeTemplates: SemanticTypeTemplate list
      TypeApplications: SemanticTypeApplication list
      FixedArrays: SemanticFixedArray list
      Functions: BoundFunction list
      FunctionTemplates: SemanticFunctionTemplate list
      FunctionApplications: SemanticFunctionApplication list
      ImportedFunctions: ImportedFunction list
      Interfaces: SemanticInterface list
      Conformances: SemanticConformance list
      OpaqueInterfaces: SemanticOpaqueInterface list
      ErasedInterfaces: SemanticErasedInterface list }

type ExecutableProgram =
    { Module: BoundModule
      Main: BoundFunction }

type private FunctionHeader =
    { Syntax: FunctionSyntax
      FunctionId: FunctionId
      BodyId: BodyId
      Name: string
      Exported: bool
      OwnerTypeId: TypeId option
      ConformanceId: ConformanceId option
      IsCleanup: bool
      HasReceiver: bool
      GenericParameters: SemanticGenericParameter list
      Constraints: SemanticConstraint list
      ParameterNames: string list
      ParameterUsings: bool list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      ResultType: TypeId
      FailureType: TypeId option
      Pure: bool
      NoAlloc: bool
      Relations: RelationDescriptor }

type private FunctionApplicationDraft =
    { FunctionId: FunctionId
      BodyId: BodyId
      Template: FunctionHeader
      Arguments: TypeId list
      mutable LocalIds: (LocalId * LocalId) list }

type private TypeHeader =
    { Syntax: TypeDeclarationSyntax
      TypeId: TypeId
      Name: string
      Parameters: SemanticGenericParameter list }

type private InterfaceHeader =
    { Syntax: InterfaceSyntax
      InterfaceId: InterfaceId
      SelfTypeId: TypeId
      Name: string
      Parameters: SemanticGenericParameter list }

type private InterfaceReference =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      Name: string
      Parameters: SemanticGenericParameter list
      Origin: TextRange }

type private ConformanceDraft =
    { ConformanceId: ConformanceId
      Syntax: ConformanceSyntax
      TargetTypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      Parameters: SemanticGenericParameter list }

type private OpaqueInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list
      mutable FunctionId: FunctionId option
      mutable ImplementerTypeId: TypeId option }

type private ErasedInterfaceDraft =
    { TypeId: TypeId
      Interface: InterfaceReference
      InterfaceArguments: TypeId list }

type private TypeApplicationDraft =
    { TypeId: TypeId
      Template: TypeApplicationTemplate
      Arguments: TypeId list
      Imported: bool
      ImportedConcrete: bool option
      mutable FieldIds: (FieldId * FieldId) list
      mutable CaseIds: (CaseId * CaseId) list }

and private TypeApplicationTemplate =
    | DeclaredTemplate of TypeHeader
    | BuiltinTemplate of BuiltinTypeTemplate

and private BuiltinTypeTemplate =
    | BuiltinBox
    | BuiltinView
    | BuiltinMutView
    | BuiltinSpan
    | BuiltinMutableSpan
    | BuiltinList

type private LocalBinding =
    { Id: LocalId
      Type: TypeId
      Mutable: bool
      mutable Available: bool
      mutable Retirements: int }

[<RequireQualifiedAccess>]
module Binding =
    let private bindRelationDescriptor (tokens: Token list) =
        match tokens with
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "Independent" } ] -> Ok(ExactRelation RelationDescriptor.independent)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "StableShared" } ] -> Ok(ExactRelation RelationDescriptor.stableShared)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "SharedLend" } ] -> Ok(ExactRelation RelationDescriptor.sharedLend)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "ExclusiveLend" } ] -> Ok(ExactRelation RelationDescriptor.exclusiveLend)
        | [ { Kind = Dot }
            { Kind = Identifier
              Text = "Forwarded" } ] -> Ok ForwardedRelation
        | _ ->
            Error "associated relation must be .Independent, .StableShared, .SharedLend, .ExclusiveLend, or .Forwarded"

    let private relationNames =
        set
            [ "borrows"
              "backed_by"
              "invalidated_by"
              "retained_until"
              "generation_bound"
              "no_suspend_while_live"
              "crossing_requirement" ]

    let private effectNames = set [ "pure"; "noalloc"; "no_panic"; "no_trap" ]

    let private bindEffectNames (items: BracketItemSyntax list) =
        items
        |> List.choose (fun item ->
            match item.Tokens with
            | [ { Kind = Identifier; Text = name } ] when effectNames.Contains name -> Some name
            | _ -> None)
        |> Set.ofList

    let private splitRelationArguments (tokens: Token list) =
        let rec split depth (current: Token list) arguments (remaining: Token list) =
            match remaining with
            | [] -> List.rev (List.rev current :: arguments)
            | (token: Token) :: rest when token.Kind = TokenKind.Comma && depth = 0 ->
                split depth [] (List.rev current :: arguments) rest
            | (token: Token) :: rest ->
                let nextDepth =
                    match token.Kind with
                    | TokenKind.LeftParen -> depth + 1
                    | TokenKind.RightParen -> depth - 1
                    | _ -> depth

                split nextDepth (token :: current) arguments rest

        split 0 [] [] tokens

    let private bindFunctionRelations
        (receiverMode: PassingMode option)
        (parameters: ParameterSyntax list)
        (validatePath: BoundaryRoot -> string list -> bool)
        (resolveApplied: string -> AssociatedRelationValue option)
        (items: BracketItemSyntax list)
        =
        let map2 mapping left right =
            match left, right with
            | Ok left, Ok right -> Ok(mapping left right)
            | Error message, _
            | _, Error message -> Error message

        let sequenceResults values =
            List.foldBack (map2 (fun value rest -> value :: rest)) values (Ok [])

        let parameterNames =
            parameters
            |> List.mapi (fun index parameter ->
                parameter.Name |> Option.map (fun name -> name.Text, index, parameter.Mode))
            |> List.choose id

        let bindPlace (tokens: Token list) =
            let rec bindPath path (remaining: Token list) =
                match remaining with
                | [] -> Ok(List.rev path)
                | (dot: Token) :: (name: Token) :: rest when
                    dot.Kind = TokenKind.Dot && name.Kind = TokenKind.Identifier
                    ->
                    bindPath (name.Text :: path) rest
                | _ -> Error "boundary place must be receiver, parameter, result, or a dotted field"

            match tokens with
            | (token: Token) :: rest when token.Kind = TokenKind.Identifier ->
                let root = token.Text
                let rendered = tokens |> List.map _.Text |> String.concat ""

                let boundaryRoot =
                    if root = "self" && receiverMode.IsSome then
                        Some ReceiverRoot
                    elif root = "result" then
                        Some ResultRoot
                    else
                        parameterNames
                        |> List.tryPick (fun (name, index, _) ->
                            if name = root then Some(ParameterRoot index) else None)

                match boundaryRoot, bindPath [] rest with
                | Some root, Ok path when validatePath root path -> Ok { Root = root; Path = path }
                | Some _, Ok _ -> Error $"unknown boundary path '{rendered}'"
                | None, _ -> Error $"unknown boundary place '{root}'"
                | _, Error message -> Error message
            | _ -> Error "boundary place is missing"

        let sourceMode place =
            match place.Root with
            | ReceiverRoot -> receiverMode
            | ParameterRoot index -> parameters |> List.tryItem index |> Option.map _.Mode
            | ResultRoot -> None

        let bindEvent (tokens: Token list) =
            match tokens with
            | { Kind = Identifier; Text = name } :: { Kind = LeftParen } :: rest when rest.Length >= 2 ->
                match List.last rest with
                | { Kind = RightParen } ->
                    bindPlace (rest |> List.take (rest.Length - 1))
                    |> Result.bind (fun place ->
                        match name with
                        | "next_change" -> Ok(NextChange place)
                        | "reset" -> Ok(Reset place)
                        | "rewind" -> Ok(Rewind place)
                        | "release" -> Ok(Release place)
                        | _ -> Error $"unknown boundary event '{name}'")
                | _ -> Error "boundary event is missing ')'"
            | _ -> Error "boundary event must be next_change, reset, rewind, or release"

        let bindRelation (item: BracketItemSyntax) =
            match item.Tokens with
            | { Kind = Identifier; Text = name } :: { Kind = LeftParen } :: rest when
                relationNames.Contains name && rest.Length >= 1
                ->
                match List.last rest with
                | { Kind = RightParen } ->
                    let arguments = rest |> List.take (rest.Length - 1) |> splitRelationArguments

                    let place index =
                        match arguments |> List.tryItem index with
                        | Some value -> bindPlace value
                        | None -> Error "relation argument is missing"

                    let exact count =
                        if arguments.Length = count then
                            Ok()
                        else
                            Error $"'{name}' expects {count} arguments"

                    match name with
                    | "borrows" when arguments.Length >= 2 ->
                        map2
                            (fun target sources -> target, sources)
                            (place 0)
                            (arguments.Tail |> List.map bindPlace |> sequenceResults)
                        |> Result.bind (fun (target, sources) ->
                            match sources |> List.filter (sourceMode >> (=) (Some Change)) with
                            | [ source ] when sources.Length = 1 -> Ok(ExclusiveBorrow(target, source))
                            | [] when sources |> List.forall (sourceMode >> (=) (Some Look)) ->
                                Ok(SharedBorrow(target, sources))
                            | _ -> Error "borrows sources must be Look, or one Change source for an exclusive borrow")
                    | "backed_by" when arguments.Length >= 2 ->
                        map2
                            (fun target sources -> BackedBy(target, sources))
                            (place 0)
                            (arguments.Tail |> List.map bindPlace |> sequenceResults)
                    | "invalidated_by" ->
                        exact 2
                        |> Result.bind (fun () ->
                            map2 (fun target event -> InvalidatedBy(target, event)) (place 0) (bindEvent arguments[1]))
                    | "retained_until" ->
                        exact 2
                        |> Result.bind (fun () ->
                            map2 (fun target event -> RetainedUntil(target, event)) (place 0) (bindEvent arguments[1]))
                    | "generation_bound" ->
                        exact 2
                        |> Result.bind (fun () ->
                            map2 (fun target source -> GenerationBound(target, source)) (place 0) (place 1))
                    | "no_suspend_while_live" ->
                        exact 1 |> Result.bind (fun () -> place 0 |> Result.map NoSuspendWhileLive)
                    | "crossing_requirement" ->
                        exact 2
                        |> Result.bind (fun () ->
                            let fact =
                                match arguments[1] with
                                | [ { Kind = Identifier; Text = "share" } ] -> Ok ShareRequired
                                | [ { Kind = Identifier; Text = "send" } ] -> Ok SendRequired
                                | [ { Kind = Identifier
                                      Text = "stable_address" } ] -> Ok StableAddressRequired
                                | _ -> Error "crossing requirement must be share, send, or stable_address"

                            map2 (fun target value -> CrossingRequirement(target, value)) (place 0) fact)
                    | _ -> Error $"malformed '{name}' relation"
                | _ -> Error $"'{name}' relation is missing ')'"
            | _ -> Error "malformed boundary relation"

        let bindApplied (item: BracketItemSyntax) =
            match item.Tokens with
            | { Kind = Identifier; Text = "applies" } :: { Kind = LeftParen } :: rest when rest.Length >= 1 ->
                match List.last rest with
                | { Kind = RightParen } ->
                    let arguments = rest |> List.take (rest.Length - 1) |> splitRelationArguments

                    if arguments.Length < 2 then
                        Error "'applies' expects a relation and at least one boundary place"
                    else
                        let relationName =
                            match arguments.Head with
                            | [ { Kind = Identifier; Text = "Self" }; { Kind = Dot }; { Kind = Identifier; Text = name } ] ->
                                Some name
                            | _ -> None

                        arguments.Tail
                        |> List.map bindPlace
                        |> sequenceResults
                        |> Result.bind (fun places ->
                            match relationName |> Option.bind resolveApplied with
                            | Some(ExactRelation descriptor) when places.Length = 2 ->
                                RelationDescriptor.apply places[0] places[1] descriptor
                                |> Result.map (fun _ ->
                                    { Name = relationName.Value
                                      Target = places[0]
                                      Source = places[1] })
                                |> Result.mapError (sprintf "%A")
                            | Some(ExactRelation _) -> Error "'applies' expects exactly target and source places"
                            | Some ForwardedRelation when places.Length = 2 ->
                                Ok
                                    { Name = relationName.Value
                                      Target = places[0]
                                      Source = places[1] }
                            | Some ForwardedRelation -> Error "'applies' expects exactly target and source places"
                            | None -> Error "unknown associated relation in 'applies'")
                | _ -> Error "'applies' contract is missing ')'"
            | _ -> Error "malformed 'applies' contract"

        items
        |> List.map (fun item ->
            match item.Tokens with
            | [ { Kind = Identifier; Text = name } ] when effectNames.Contains name -> Ok([], [])
            | { Kind = Identifier; Text = name } :: _ when relationNames.Contains name ->
                bindRelation item |> Result.map (fun relation -> [ relation ], [])
            | { Kind = Identifier; Text = "applies" } :: _ ->
                bindApplied item |> Result.map (fun application -> [], [ application ])
            | { Text = name } :: _ -> Error $"unsupported function contract '{name}'"
            | [] -> Error "empty function contract")
        |> sequenceResults
        |> Result.bind (fun values ->
            values
            |> List.collect fst
            |> RelationDescriptor.create
            |> Result.mapError (sprintf "%A")
            |> Result.map (fun descriptor -> descriptor, (values |> List.collect snd)))

    let private reservedTypeName name =
        name = "i32"
        || name = "u8"
        || name = "usize"
        || name = "bool"
        || name = "Unit"
        || name = "Allocator"
        || name = "Box"
        || name = "View"
        || name = "MutView"
        || name = "Span"
        || name = "MutableSpan"
        || name = "List"
        || name = "AllocError"

    let private diagnostic id (tree: SyntaxTree) range message =
        { Id = id
          Category = Semantic
          Stage = "binding"
          FileId = Some tree.FileId
          Range = Some range
          Message = message
          Related = []
          Notes = [] }

    let private syntaxDiagnostics (tree: SyntaxTree) =
        tree.Diagnostics
        |> List.map (fun problem ->
            { Id = problem.Id
              Category = Syntax
              Stage = "syntax"
              FileId = Some tree.FileId
              Range = Some problem.Range
              Message = problem.Message
              Related = []
              Notes = [] })

    let private typeRange (syntax: TypeSyntax option) =
        syntax |> Option.map _.Range |> Option.defaultValue (TextRange.create 0 0)

    let private expressionRange (expression: ExpressionSyntax) =
        match expression with
        | IntegerExpression token
        | BooleanExpression(token, _)
        | NameExpression token -> token.Range
        | PassingExpression(_, _, range)
        | FailExpression(_, range)
        | CatchExpression(_, _, range)
        | AttemptExpression(_, range)
        | TryExpression(_, range)
        | PanicExpression range
        | TrapExpression range
        | LabeledExpression(_, _, range)
        | UnaryExpression(_, _, range)
        | BinaryExpression(_, _, _, range)
        | BracketExpression(_, _, range)
        | CallExpression(_, _, range)
        | MemberExpression(_, _, range)
        | ProductExpression(_, _, range)
        | MatchExpression(_, _, range)
        | IsExpression(_, _, range)
        | InvalidExpression range -> range

    let private bindHeader
        (tree: SyntaxTree)
        (ownerTypeId: TypeId option)
        (conformanceId: ConformanceId option)
        (genericParameters: SemanticGenericParameter list)
        (constraints: SemanticConstraint list)
        (resolveType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (resolveResultType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (validateBoundaryPath: TypeId -> string list -> bool)
        (allocate: unit -> FunctionId * BodyId)
        (syntax: FunctionSyntax)
        =
        match syntax.Name with
        | None -> Error(diagnostic "SEM008" tree syntax.Range "function name is missing")
        | Some name ->
            let receiverType =
                match syntax.Receiver, ownerTypeId with
                | None, _ -> Ok []
                | Some _, Some owner -> Ok [ owner ]
                | Some _, None -> Error(diagnostic "SEM154" tree syntax.Range "receiver requires an owning type")

            let parameterTypes =
                syntax.Parameters
                |> List.map (fun (parameter: ParameterSyntax) -> resolveType (Some parameter.Type))

            let resultType = resolveResultType syntax.ReturnType
            let failureType = syntax.FailureType |> Option.map (Some >> resolveType)

            let errors =
                (parameterTypes
                 |> List.choose (function
                     | Error problem -> Some problem
                     | Ok _ -> None))
                @ (syntax.Parameters
                   |> List.choose (fun parameter ->
                       if parameter.IsUsing && parameter.Mode <> Look then
                           Some(diagnostic "SEM146" tree parameter.Range "using parameter must use Look authority")
                       else
                           None))

            match errors, receiverType, resultType, failureType with
            | problem :: _, _, _, _ -> Error problem
            | [], Error problem, _, _ -> Error problem
            | [], _, Error problem, _ -> Error problem
            | [], _, _, Some(Error problem) -> Error problem
            | [], Ok receiverTypes, Ok resultType, failureType ->
                let functionId, bodyId = allocate ()

                let effects = bindEffectNames syntax.Effects

                let pureEffect, noAlloc = effects.Contains "pure", effects.Contains "noalloc"
                let noPanic, noTrap = effects.Contains "no_panic", effects.Contains "no_trap"

                if (pureEffect && not noAlloc) || noPanic <> noTrap || (noPanic && not noAlloc) then
                    Error(
                        diagnostic
                            "SEM196"
                            tree
                            syntax.Range
                            "pure requires noalloc; no_panic/no_trap require noalloc and must be paired"
                    )
                else
                    let explicitTypes = parameterTypes |> List.choose Result.toOption

                    let validatePath root path =
                        let typeId =
                            match root with
                            | ReceiverRoot -> receiverTypes |> List.tryHead
                            | ParameterRoot index -> explicitTypes |> List.tryItem index
                            | ResultRoot -> Some resultType

                        typeId |> Option.exists (fun typeId -> validateBoundaryPath typeId path)

                    bindFunctionRelations syntax.Receiver syntax.Parameters validatePath (fun _ -> None) syntax.Effects
                    |> Result.mapError (fun message -> diagnostic "SEM201" tree syntax.Range message)
                    |> Result.map (fun (relations, _) ->
                        { Syntax = syntax
                          FunctionId = functionId
                          BodyId = bodyId
                          Name = name.Text
                          Exported = syntax.ExportKeyword.IsSome
                          OwnerTypeId = ownerTypeId
                          ConformanceId = conformanceId
                          HasReceiver = syntax.Receiver.IsSome
                          IsCleanup = syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "cleanup")
                          GenericParameters = genericParameters
                          Constraints = constraints
                          ParameterNames =
                            (syntax.Receiver |> Option.map (fun _ -> [ "self" ]) |> Option.defaultValue [])
                            @ (syntax.Parameters
                               |> List.map (fun parameter ->
                                   parameter.Name |> Option.map _.Text |> Option.defaultValue ""))
                          ParameterUsings =
                            (syntax.Receiver |> Option.map (fun _ -> [ false ]) |> Option.defaultValue [])
                            @ (syntax.Parameters |> List.map _.IsUsing)
                          ParameterModes =
                            (syntax.Receiver |> Option.map List.singleton |> Option.defaultValue [])
                            @ (syntax.Parameters |> List.map _.Mode)
                          ParameterTypes =
                            receiverTypes
                            @ (parameterTypes
                               |> List.choose (function
                                   | Ok value -> Some value
                                   | Error _ -> None))
                          ResultType = resultType
                          FailureType = failureType |> Option.bind Result.toOption
                          Pure = pureEffect
                          NoAlloc = noAlloc
                          Relations = relations })

    let private bindBody
        (tree: SyntaxTree)
        (knownTypes: Map<string, TypeId>)
        (typeDefinitions: Map<TypeId, SemanticTypeDefinition>)
        (headers: Map<string, FunctionHeader>)
        (methods: Map<TypeId * string, FunctionHeader>)
        (cleanupByType: Map<TypeId, FunctionHeader>)
        (resolveType: TypeSyntax option -> Result<TypeId, Diagnostic>)
        (resolveTypeExpression: ExpressionSyntax -> Result<TypeId, Diagnostic>)
        (resolveFunctionExpression: ExpressionSyntax -> Result<FunctionHeader, Diagnostic>)
        (resolveInferredFunction: FunctionHeader -> TypeId list -> Result<FunctionHeader, Diagnostic>)
        (containsInferenceType: Set<TypeId> -> TypeId -> bool)
        (isResultApplication: TypeId -> bool)
        (resolveInterfaceMethod:
            TypeId
                -> Token
                -> Result<
                    InterfaceId *
                    FunctionId *
                    string list *
                    bool list *
                    PassingMode list *
                    TypeId list *
                    TypeId *
                    TypeId option,
                    Diagnostic
                 >)
        (resolveFailureConversion: TypeId -> TypeId -> TextRange -> Result<BoundFailureConversion, Diagnostic>)
        (isOpaqueReturn: TypeId -> bool)
        (bindOpaqueReturn: TypeId -> BoundExpression -> Result<BoundExpression, Diagnostic>)
        (bindErasedArgument: TypeId -> BoundExpression -> Result<BoundExpression, Diagnostic>)
        (requestBuiltinApplication: BuiltinTypeTemplate -> TypeId -> TypeId)
        (requestNamedApplication: string -> TypeId -> TypeId option)
        (resolveBuiltinApplication: TypeId -> (SemanticTypeKind * bool) option)
        (initialContext: SemanticContext)
        (header: FunctionHeader)
        =
        let builtins = SemanticContext.builtins initialContext
        let locals = Dictionary<string, LocalBinding>(StringComparer.Ordinal)
        let errors = ResizeArray<Diagnostic>()
        let mutable context = initialContext
        let mutable captureFailure = false
        let mutable expectedType = None
        let mutable inferenceTypes = Set.empty<TypeId>
        let mutable deferredLocals = Set.empty<LocalId>
        let mutable armedUses = Map.empty<LocalId, CleanupId>
        let mutable ownerScopeDepth = 0

        let deferredThunks =
            ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>()

        let tryDefinition typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.orElseWith (fun () ->
                resolveBuiltinApplication typeId
                |> Option.map (fun (kind, moveOnly) ->
                    { TypeId = typeId
                      Name = ""
                      Exported = true
                      Kind = kind
                      MoveOnlyRoot = moveOnly
                      MustDropRoot = false
                      Fields = []
                      Cases = []
                      Origin = TextRange.create 0 0 }))

        let bindCaptured bind syntax =
            let previous = captureFailure
            captureFailure <- true
            let result = bind syntax
            captureFailure <- previous
            result

        let bindExpected expected bind syntax =
            let previous = expectedType
            expectedType <- Some expected
            let result = bind syntax
            expectedType <- previous
            result

        let bindWithoutExpected bind syntax =
            let previous = expectedType
            expectedType <- None
            let result = bind syntax
            expectedType <- previous
            result

        let rec isCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.U8
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match tryDefinition typeId with
                | None -> false
                | Some definition ->
                    match definition.Kind with
                    | BoxType _
                    | ListType _ -> false
                    | ErasedInterfaceType _ -> false
                    | OpaqueType representation -> isCopy (Set.add typeId visiting) representation
                    | _ when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | _ ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)

        let rec isMustDrop visiting typeId =
            if Set.contains typeId visiting then
                false
            else
                match tryDefinition typeId with
                | None -> false
                | Some definition ->
                    definition.MustDropRoot
                    || ((definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> isMustDrop (Set.add typeId visiting) field.Type))

        let rec isViewField (expression: BoundExpression) =
            match expression.Kind with
            | BoundField(receiver, _) ->
                (tryDefinition receiver.Type
                 |> Option.exists (fun definition ->
                     match definition.Kind with
                     | ViewType _
                     | MutViewType _ -> true
                     | _ -> false))
                || isViewField receiver
            | BoundMatch(subject, _, arms, _) ->
                isViewField subject
                || (arms
                    |> List.exists (fun arm -> (arm.Condition |> Option.exists isViewField) || isViewField arm.Value))
            | BoundCatch(value, _, handler, _) -> isViewField value || isViewField handler
            | _ -> false

        let isNonCopyViewField (expression: BoundExpression) =
            not (isCopy Set.empty expression.Type) && isViewField expression

        let rec expressionLocals (expression: BoundExpression) =
            let many values = values |> List.collect expressionLocals

            match expression.Kind with
            | BoundLocal local -> [ local ]
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values)
            | BoundSumCase(_, _, values) -> many values
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _) -> expressionLocals value
            | BoundBinary(left, _, right) -> expressionLocals left @ expressionLocals right
            | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionLocals)
            | BoundMatch(subject, _, arms, _) ->
                expressionLocals subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map expressionLocals |> Option.defaultValue [])
                       @ expressionLocals arm.Value))
            | BoundFail(_, value, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _)
            | BoundAttempt(value, _, _, _, _) -> expressionLocals value
            | BoundCatch(value, _, handler, _) -> expressionLocals value @ expressionLocals handler
            | _ -> []

        let armedLocals expression =
            expressionLocals expression |> List.filter armedUses.ContainsKey |> Set.ofList

        let isBox typeId =
            tryDefinition typeId
            |> Option.exists (fun definition ->
                match definition.Kind with
                | BoxType _
                | ListType _ -> true
                | _ -> false)

        let addLocal name type' mutable' range =
            if locals.ContainsKey name then
                errors.Add(diagnostic "SEM011" tree range $"duplicate local binding '{name}'")
                None
            else
                let localId, next = SemanticContext.addLocal context
                context <- next

                locals.Add(
                    name,
                    { Id = localId
                      Type = type'
                      Mutable = mutable'
                      Available = true
                      Retirements = 0 }
                )

                Some localId

        let localNames () = locals.Keys |> Seq.toList |> Set.ofList

        let availability (names: Set<string>) =
            names |> Seq.map (fun name -> name, locals[name].Available) |> Map.ofSeq

        let retirements (names: Set<string>) =
            names |> Seq.map (fun name -> name, locals[name].Retirements) |> Map.ofSeq

        let restoreAvailability (state: Map<string, bool>) =
            state |> Map.iter (fun name available -> locals[name].Available <- available)

        let restoreLocals (before: Set<string>) =
            locals.Keys
            |> Seq.filter (before.Contains >> not)
            |> Seq.toList
            |> List.iter (locals.Remove >> ignore)

        let parameters =
            let origins =
                (header.Syntax.Receiver
                 |> Option.map (fun _ -> [ header.Syntax.Range ])
                 |> Option.defaultValue [])
                @ (header.Syntax.Parameters |> List.map _.Range)

            List.zip
                (List.zip
                    (List.zip3 header.ParameterNames header.ParameterUsings header.ParameterModes)
                    header.ParameterTypes)
                origins
            |> List.choose (fun (((name, isUsing, mode), type'), origin) ->
                if String.IsNullOrEmpty name then
                    errors.Add(diagnostic "SEM012" tree header.Syntax.Range "parameter name is missing")
                    None
                else
                    addLocal name type' (mode = Change) origin
                    |> Option.map (fun localId ->
                        { LocalId = localId
                          Name = name
                          IsUsing = isUsing
                          Mode = mode
                          Type = type'
                          Origin = origin }))

        let validateMustDropExit failureEdge range =
            if not header.IsCleanup then
                parameters
                |> List.filter (fun parameter ->
                    parameter.Mode = Take
                    && (isMustDrop Set.empty parameter.Type
                        || (failureEdge
                            && header.FailureType.IsSome
                            && not (isCopy Set.empty parameter.Type)))
                    && not (deferredLocals.Contains parameter.LocalId)
                    && (locals.Values
                        |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available)))
                |> List.iter (fun parameter ->
                    errors.Add(
                        diagnostic
                            (if header.FailureType.IsSome then "SEM174" else "SEM170")
                            tree
                            range
                            (if header.FailureType.IsSome then
                                 $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, or Committed disposition on this failure edge"
                             else
                                 $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
                    ))

        let rec bindPattern subjectType allowBindings syntax =
            match syntax with
            | WildcardPattern _ -> Ok BoundWildcard
            | BindingPattern token when allowBindings ->
                match addLocal token.Text subjectType false token.Range with
                | Some local -> Ok(BoundBinding local)
                | None -> Error(diagnostic "SEM047" tree token.Range $"duplicate pattern binding '{token.Text}'")
            | BindingPattern token ->
                Error(diagnostic "SEM048" tree token.Range "'is' patterns cannot introduce bindings")
            | IntegerRangePattern(lower, Some upper, inclusive, range) when subjectType = builtins.I32 ->
                match
                    Int32.TryParse(lower.Text, NumberStyles.None, CultureInfo.InvariantCulture),
                    Int32.TryParse(upper.Text, NumberStyles.None, CultureInfo.InvariantCulture)
                with
                | (true, lower), (true, upper) when lower < upper || (inclusive && lower = upper) ->
                    Ok(BoundInt32RangePattern(lower, upper, inclusive))
                | (true, _), (true, _) -> Error(diagnostic "SEM074" tree range "integer pattern range is empty")
                | _ -> Error(diagnostic "SEM006" tree range "integer literal is outside i32 range")
            | IntegerRangePattern(lower, _, _, range) ->
                Error(
                    diagnostic
                        "SEM049"
                        tree
                        (if subjectType = builtins.I32 then range else lower.Range)
                        "pattern range has the wrong type or missing bound"
                )
            | IntegerPattern token when subjectType = builtins.I32 ->
                match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, value -> Ok(BoundInt32Pattern value)
                | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
            | BooleanPattern(_, value) when subjectType = builtins.Bool -> Ok(BoundBooleanPattern value)
            | IntegerPattern token
            | BooleanPattern(token, _) ->
                Error(diagnostic "SEM049" tree token.Range "pattern literal has the wrong type")
            | ProductPattern(typeName, syntaxFields, hasRest, range) ->
                match tryDefinition subjectType with
                | None -> Error(diagnostic "SEM069" tree range "product pattern requires a product type")
                | Some definition when definition.Kind <> StructType && definition.Kind <> ViewStructType ->
                    Error(diagnostic "SEM069" tree range "product pattern requires a product type")
                | Some definition when definition.Name <> typeName.Text ->
                    Error(
                        diagnostic
                            "SEM070"
                            tree
                            typeName.Range
                            $"pattern type '{typeName.Text}' does not match '{definition.Name}'"
                    )
                | Some definition ->
                    let syntaxFields =
                        syntaxFields
                        |> List.choose (fun (name, pattern) -> name |> Option.map (fun name -> name, pattern))

                    let duplicate =
                        syntaxFields
                        |> List.groupBy (fst >> _.Text)
                        |> List.tryFind (fun (_, values) -> values.Length > 1)

                    match duplicate with
                    | Some(name, values) ->
                        Error(diagnostic "SEM071" tree (values[1] |> fst).Range $"duplicate field '{name}'")
                    | None ->
                        let byName =
                            syntaxFields
                            |> List.map (fun (name, pattern) -> name.Text, (name, pattern))
                            |> Map.ofList

                        match
                            byName
                            |> Map.toList
                            |> List.tryFind (fun (name, _) ->
                                definition.Fields |> List.exists (fun field -> field.Name = name) |> not)
                        with
                        | Some(name, (token, _)) ->
                            Error(diagnostic "SEM072" tree token.Range $"unknown field '{name}' on '{definition.Name}'")
                        | None ->
                            let missing =
                                definition.Fields
                                |> List.filter (fun field -> not (byName.ContainsKey field.Name))

                            if not hasRest && not missing.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM073"
                                        tree
                                        range
                                        $"product pattern is missing field '{missing.Head.Name}' or '..'"
                                )
                            else
                                let values =
                                    definition.Fields
                                    |> List.map (fun field ->
                                        match Map.tryFind field.Name byName with
                                        | Some(_, pattern) -> field, bindPattern field.Type allowBindings pattern
                                        | None -> field, Ok BoundWildcard)

                                match
                                    values
                                    |> List.tryPick (fun (_, value) ->
                                        match value with
                                        | Error problem -> Some problem
                                        | Ok _ -> None)
                                with
                                | Some problem -> Error problem
                                | None ->
                                    Ok(
                                        BoundProductPattern(
                                            definition.TypeId,
                                            values
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok pattern -> Some(field.FieldId, pattern)
                                                | Error _ -> None)
                                        )
                                    )
            | CasePattern(typeName, caseName, payload, range) ->
                match tryDefinition subjectType, caseName with
                | None, _ -> Error(diagnostic "SEM050" tree range "case pattern requires a sum type")
                | _, None -> Error(diagnostic "SEM051" tree range "case name is missing")
                | Some definition, Some caseName ->
                    match typeName with
                    | Some name when name.Text <> definition.Name ->
                        Error(
                            diagnostic
                                "SEM052"
                                tree
                                name.Range
                                $"pattern type '{name.Text}' does not match '{definition.Name}'"
                        )
                    | _ ->
                        match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM053"
                                    tree
                                    caseName.Range
                                    $"unknown case '{caseName.Text}' on '{definition.Name}'"
                            )
                        | Some case when case.Fields.Length <> payload.Length ->
                            Error(
                                diagnostic
                                    "SEM054"
                                    tree
                                    range
                                    $"case '{case.Name}' expects {case.Fields.Length} payload patterns, found {payload.Length}"
                            )
                        | Some case ->
                            let values =
                                List.zip case.Fields payload
                                |> List.map (fun (field, pattern) -> bindPattern field.Type allowBindings pattern)

                            match
                                values
                                |> List.tryPick (function
                                    | Error problem -> Some problem
                                    | Ok _ -> None)
                            with
                            | Some problem -> Error problem
                            | None ->
                                Ok(
                                    BoundCasePattern(
                                        definition.TypeId,
                                        case.CaseId,
                                        values
                                        |> List.choose (function
                                            | Ok value -> Some value
                                            | Error _ -> None)
                                    )
                                )

        let resultShape typeId =
            tryDefinition typeId
            |> Option.bind (fun (definition: SemanticTypeDefinition) ->
                if
                    not (isResultApplication typeId)
                    || definition.Name <> "Result"
                    || definition.Kind <> UnionType
                    || not definition.Fields.IsEmpty
                    || definition.Cases.Length <> 2
                then
                    None
                else
                    match
                        definition.Cases |> List.tryFind (fun case -> case.Name = "Ok"),
                        definition.Cases |> List.tryFind (fun case -> case.Name = "Err")
                    with
                    | Some ok, Some error when ok.Fields.Length = 1 && error.Fields.Length = 1 ->
                        Some(ok, ok.Fields.Head, error, error.Fields.Head)
                    | _ -> None)

        let rec capturedFailures (expression: BoundExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | BoundCall(_, Some failureType, Some BoundCapture, arguments) -> failureType :: many arguments
            | BoundInterfaceCall(_, _, _, Some failureType, Some BoundCapture, arguments) ->
                failureType :: many arguments
            | BoundFail(_, value, failureType, BoundCapture) -> failureType :: capturedFailures value
            | BoundTryResult(value, _, _, _, _, _, failureType, BoundCapture) -> failureType :: capturedFailures value
            | BoundCall(_, _, _, arguments)
            | BoundInterfaceCall(_, _, _, _, _, arguments)
            | BoundSumCase(_, _, arguments) -> many arguments
            | BoundTransfer(_, _, operand)
            | BoundOpaquePack(_, operand)
            | BoundErasedPack(_, _, operand)
            | BoundPass(_, _, _, _, operand)
            | BoundUnary(_, operand)
            | BoundField(operand, _)
            | BoundIs(operand, _, _, _) -> capturedFailures operand
            | BoundBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | BoundProduct(_, fields) -> fields |> List.collect (snd >> capturedFailures)
            | BoundMatch(subject, _, arms, _) ->
                capturedFailures subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map capturedFailures |> Option.defaultValue [])
                       @ capturedFailures arm.Value))
            | BoundCatch(_, _, handler, _) -> capturedFailures handler
            | BoundAttempt _ -> []
            | _ -> []

        let capturedFailure expression =
            match capturedFailures expression |> List.distinct with
            | [ failureType ] -> Some failureType
            | _ -> None

        let rec containsTransfer (expression: BoundExpression) =
            let any values = values |> List.exists containsTransfer

            match expression.Kind with
            | BoundTransfer _
            | BoundPass(_, Take, true, _, _) -> true
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _) -> containsTransfer value
            | BoundCall(_, _, _, values)
            | BoundBoxCreate(_, _, values)
            | BoundInterfaceCall(_, _, _, _, _, values)
            | BoundSumCase(_, _, values) -> any values
            | BoundBinary(left, _, right) -> containsTransfer left || containsTransfer right
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
            | BoundMatch(subject, _, arms, _) ->
                containsTransfer subject
                || (arms
                    |> List.exists (fun arm ->
                        arm.Condition |> Option.exists containsTransfer || containsTransfer arm.Value))
            | BoundFail(_, value, _, _)
            | BoundAttempt(value, _, _, _, _)
            | BoundTryResult(value, _, _, _, _, _, _, _) -> containsTransfer value
            | BoundCatch(value, _, handler, _) -> containsTransfer value || containsTransfer handler
            | _ -> false

        let rec mayExitBeforeStorage (expression: BoundExpression) =
            let any values =
                values |> List.exists mayExitBeforeStorage

            match expression.Kind with
            | BoundPanic
            | BoundTrap
            | BoundFail _
            | BoundCall _
            | BoundBoxCreate _
            | BoundInterfaceCall _ -> true
            | BoundBinary(_, (BoundDivide | BoundRemainder), _) -> true
            | BoundTransfer(_, _, value)
            | BoundOpaquePack(_, value)
            | BoundErasedPack(_, _, value)
            | BoundPass(_, _, _, _, value)
            | BoundUnary(_, value)
            | BoundField(value, _)
            | BoundIs(value, _, _, _) -> mayExitBeforeStorage value
            | BoundBinary(left, _, right) -> mayExitBeforeStorage left || mayExitBeforeStorage right
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> mayExitBeforeStorage)
            | BoundSumCase(_, _, values) -> any values
            | BoundMatch _
            | BoundCatch _
            | BoundAttempt _
            | BoundTryResult _ -> true
            | _ -> false

        let transferPrecedesExit values =
            values
            |> List.mapi (fun index value ->
                containsTransfer value
                && (values
                    |> List.mapi (fun otherIndex other -> otherIndex, other)
                    |> List.exists (fun (otherIndex, other) -> otherIndex <> index && mayExitBeforeStorage other)))
            |> List.exists id

        let rec bindExpression (syntax: ExpressionSyntax) : Result<BoundExpression, Diagnostic> =
            let range = expressionRange syntax

            let binary (leftSyntax: ExpressionSyntax) operator (rightSyntax: ExpressionSyntax) =
                let isInteger typeId =
                    typeId = builtins.I32 || typeId = builtins.U8 || typeId = builtins.USize

                let left, right =
                    match expectedType with
                    | Some expected when isInteger expected ->
                        bindExpected expected bindExpression leftSyntax,
                        bindExpected expected bindExpression rightSyntax
                    | _ ->
                        match leftSyntax with
                        | IntegerExpression _ ->
                            let right = bindWithoutExpected bindExpression rightSyntax

                            match right with
                            | Ok value when isInteger value.Type ->
                                bindExpected value.Type bindExpression leftSyntax, right
                            | _ -> bindWithoutExpected bindExpression leftSyntax, right
                        | _ ->
                            let left = bindWithoutExpected bindExpression leftSyntax

                            match left with
                            | Ok value when isInteger value.Type ->
                                left, bindExpected value.Type bindExpression rightSyntax
                            | _ -> left, bindWithoutExpected bindExpression rightSyntax

                let left, right =
                    match left, right with
                    | Ok left, Ok right when left.Type <> right.Type ->
                        match left.Kind, right.Kind with
                        | (BoundFail _ | BoundPanic | BoundTrap), _ -> Ok { left with Type = right.Type }, Ok right
                        | _, (BoundFail _ | BoundPanic | BoundTrap) -> Ok left, Ok { right with Type = left.Type }
                        | _ -> Ok left, Ok right
                    | _ -> left, right

                match left, right with
                | Ok left, Ok right when left.Type = right.Type ->
                    let arithmetic =
                        match operator with
                        | Add -> Some BoundAdd
                        | Subtract -> Some BoundSubtract
                        | Multiply -> Some BoundMultiply
                        | Divide -> Some BoundDivide
                        | Remainder -> Some BoundRemainder
                        | _ -> None

                    let comparison =
                        match operator with
                        | EqualTo -> Some BoundEqual
                        | NotEqualTo -> Some BoundNotEqual
                        | LessThan -> Some BoundLess
                        | LessThanOrEqual -> Some BoundLessEqual
                        | GreaterThan -> Some BoundGreater
                        | GreaterThanOrEqual -> Some BoundGreaterEqual
                        | _ -> None

                    match arithmetic, comparison with
                    | Some operation, _ when isInteger left.Type ->
                        Ok
                            { Kind = BoundBinary(left, operation, right)
                              Type = left.Type
                              Origin = range }
                    | _, Some operation when isInteger left.Type || left.Type = builtins.Bool ->
                        Ok
                            { Kind = BoundBinary(left, operation, right)
                              Type = builtins.Bool
                              Origin = range }
                    | _ -> Error(diagnostic "SEM013" tree range "operator is not defined for these operands")
                | Ok _, Ok _ -> Error(diagnostic "SEM014" tree range "operator operands must have the same type")
                | Error problem, _
                | _, Error problem -> Error problem

            let bindSumCase (definition: SemanticTypeDefinition) (caseName: Token) (arguments: ExpressionSyntax list) =
                match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                | None ->
                    Error(
                        diagnostic "SEM056" tree caseName.Range $"unknown case '{caseName.Text}' on '{definition.Name}'"
                    )
                | Some case when case.Fields.Length <> arguments.Length ->
                    Error(
                        diagnostic
                            "SEM057"
                            tree
                            range
                            $"case '{case.Name}' expects {case.Fields.Length} arguments, found {arguments.Length}"
                    )
                | Some case ->
                    let values =
                        List.zip case.Fields arguments
                        |> List.map (fun (field, argument) -> bindTransfer field.Type argument)

                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        let values =
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)

                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    tree
                                    range
                                    "owning aggregate transfer must follow every operation that can exit"
                            )
                        else
                            match
                                List.zip case.Fields values
                                |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                            with
                            | Some(field, _) ->
                                Error(diagnostic "SEM058" tree range $"payload '{field.Name}' has the wrong type")
                            | None ->
                                Ok
                                    { Kind = BoundSumCase(definition.TypeId, case.CaseId, values)
                                      Type = definition.TypeId
                                      Origin = range }

            let bindEmptyCase typeExpression (caseName: Token) =
                match resolveTypeExpression typeExpression with
                | Error problem -> Error problem
                | Ok typeId ->
                    match tryDefinition typeId with
                    | None -> Error(diagnostic "SEM055" tree range "case selection requires a sum type")
                    | Some definition ->
                        match definition.Cases |> List.tryFind (fun case -> case.Name = caseName.Text) with
                        | Some case when case.Fields.IsEmpty ->
                            Ok
                                { Kind = BoundSumCase(definition.TypeId, case.CaseId, [])
                                  Type = definition.TypeId
                                  Origin = range }
                        | Some case ->
                            Error(diagnostic "SEM060" tree range $"case '{case.Name}' requires payload arguments")
                        | None ->
                            Error(
                                diagnostic
                                    "SEM056"
                                    tree
                                    caseName.Range
                                    $"unknown case '{caseName.Text}' on '{definition.Name}'"
                            )

            let bindArguments
                (name: Token)
                (parameterNames: string list)
                (parameterUsings: bool list)
                (parameterModes: PassingMode list)
                (parameterTypes: TypeId list)
                (arguments: ExpressionSyntax list)
                =
                let slots = Array.create parameterTypes.Length None
                let resolved = ResizeArray<int * ExpressionSyntax>()
                let mutable positional = 0
                let mutable labeled = false
                let mutable argumentProblem: Diagnostic option = None

                let setSlot index value labelRange =
                    if slots[index].IsSome then
                        argumentProblem <- Some(diagnostic "SEM142" tree labelRange "duplicate call argument")
                    else
                        slots[index] <- Some value
                        resolved.Add(index, value)

                for argument in arguments do
                    if argumentProblem.IsNone then
                        match argument with
                        | LabeledExpression(label, value, _) ->
                            labeled <- true

                            let matchesLabel index =
                                if label.Text = "in" then
                                    parameterUsings[index] && parameterTypes[index] = builtins.Allocator
                                elif label.Text = "into" then
                                    parameterModes[index] = Change
                                else
                                    parameterNames[index] = label.Text
                                    && not (parameterUsings[index] && parameterTypes[index] = builtins.Allocator)

                            let candidates =
                                [ 0 .. parameterTypes.Length - 1 ]
                                |> List.filter (fun index -> slots[index].IsNone && matchesLabel index)

                            match candidates with
                            | [ index ] -> setSlot index value label.Range
                            | [] ->
                                argumentProblem <-
                                    Some(diagnostic "SEM141" tree label.Range $"unknown argument label '{label.Text}:'")
                            | _ ->
                                argumentProblem <-
                                    Some(
                                        diagnostic "SEM143" tree label.Range $"ambiguous argument label '{label.Text}:'"
                                    )
                        | value when labeled ->
                            argumentProblem <-
                                Some(
                                    diagnostic
                                        "SEM141"
                                        tree
                                        (expressionRange value)
                                        "positional argument follows a label"
                                )
                        | value ->
                            while positional < slots.Length
                                  && (slots[positional].IsSome || parameterUsings[positional]) do
                                positional <- positional + 1

                            if positional = slots.Length then
                                argumentProblem <-
                                    Some(diagnostic "SEM018" tree range $"too many arguments to '{name.Text}'")
                            else
                                setSlot positional value (expressionRange value)
                                positional <- positional + 1

                match argumentProblem with
                | Some problem -> Error problem
                | None when
                    slots
                    |> Array.mapi (fun index value -> value.IsNone && not parameterUsings[index])
                    |> Array.exists id
                    ->
                    Error(
                        diagnostic
                            "SEM018"
                            tree
                            range
                            $"function '{name.Text}' expects {parameterTypes.Length} arguments, found {resolved.Count}"
                    )
                | None ->
                    let seen = Dictionary<string, PassingMode * bool * bool>(StringComparer.Ordinal)

                    let passing syntax =
                        match syntax with
                        | PassingExpression(mode, operand, _) -> Some mode, operand
                        | _ -> None, syntax

                    let rec rootLocal syntax =
                        match syntax with
                        | NameExpression token -> Some token
                        | MemberExpression(receiver, _, _) -> rootLocal receiver
                        | _ -> None

                    let bindArgument index expectedMode expectedType syntax =
                        let suppliedMode, operand = passing syntax

                        let bind mode retires =
                            (match tryDefinition expectedType with
                             | Some { Kind = ErasedInterfaceType _ } ->
                                 match operand with
                                 | NameExpression _ ->
                                     bindExpression operand
                                     |> Result.bind (fun value ->
                                         if value.Type = expectedType then
                                             Ok value
                                         else
                                             bindErasedArgument expectedType value)
                                 | _ ->
                                     Error(
                                         diagnostic
                                             "SEM194"
                                             tree
                                             (expressionRange operand)
                                             "scoped erased dispatch requires a stable local value"
                                     )
                             | _ when containsInferenceType inferenceTypes expectedType ->
                                 bindWithoutExpected bindExpression operand
                             | _ -> bindExpected expectedType bindExpression operand)
                            |> Result.bind (fun value ->
                                if
                                    value.Type <> expectedType
                                    && not (containsInferenceType inferenceTypes expectedType)
                                then
                                    Error(
                                        diagnostic
                                            "SEM019"
                                            tree
                                            range
                                            $"argument {index + 1} to '{name.Text}' has the wrong type"
                                    )
                                elif mode = Look && isNonCopyViewField value then
                                    Error(
                                        diagnostic
                                            "SEM207"
                                            tree
                                            (expressionRange operand)
                                            "non-Copy View field cannot cross a Look call boundary"
                                    )
                                else
                                    let disarm =
                                        if retires then
                                            match operand with
                                            | NameExpression token when locals.ContainsKey token.Text ->
                                                Map.tryFind locals[token.Text].Id armedUses
                                            | _ -> None
                                        else
                                            None

                                    Ok
                                        { Kind = BoundPass(index, mode, retires, disarm, value)
                                          Type = value.Type
                                          Origin = expressionRange syntax })

                        match expectedMode, suppliedMode with
                        | Look, None -> bind Look false
                        | Look, Some _ ->
                            Error(
                                diagnostic "SEM121" tree (expressionRange syntax) "Look argument has a passing marker"
                            )
                        | Change, Some Change ->
                            match operand with
                            | NameExpression token ->
                                match locals.TryGetValue token.Text with
                                | true, local when local.Available && local.Mutable -> bind Change false
                                | true, local when not local.Available ->
                                    Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                                | true, _ ->
                                    Error(
                                        diagnostic
                                            "SEM122"
                                            tree
                                            token.Range
                                            $"change requires mutable binding '{token.Text}'"
                                    )
                                | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM122"
                                        tree
                                        (expressionRange operand)
                                        "change requires a mutable local binding"
                                )
                        | Change, _ ->
                            Error(
                                diagnostic
                                    "SEM119"
                                    tree
                                    (expressionRange syntax)
                                    $"argument {index + 1} to '{name.Text}' requires 'change'"
                            )
                        | Take, Some Change ->
                            Error(diagnostic "SEM121" tree (expressionRange syntax) "Take argument uses 'change'")
                        | Take, Some Take ->
                            match operand with
                            | NameExpression token when
                                locals.TryGetValue token.Text
                                |> function
                                    | true, local -> deferredLocals.Contains local.Id
                                    | _ -> false
                                ->
                                Error(
                                    diagnostic
                                        "SEM155"
                                        tree
                                        token.Range
                                        $"binding '{token.Text}' is required by an active defer"
                                )
                            | MemberExpression _ ->
                                Error(
                                    diagnostic
                                        "SEM124"
                                        tree
                                        (expressionRange operand)
                                        "field transfer requires Phase 3 place analysis"
                                )
                            | _ ->
                                bind
                                    Take
                                    (match operand with
                                     | NameExpression _ -> true
                                     | _ -> false)
                            |> Result.map (fun value ->
                                match operand with
                                | NameExpression token ->
                                    let local = locals[token.Text]
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    armedUses <- Map.remove local.Id armedUses
                                | _ -> ()

                                value)
                        | Take, None ->
                            match operand with
                            | MemberExpression _ ->
                                Error(
                                    diagnostic
                                        "SEM124"
                                        tree
                                        (expressionRange operand)
                                        "field transfer requires Phase 3 place analysis"
                                )
                            | NameExpression token ->
                                match locals.TryGetValue token.Text with
                                | true, local when not local.Available ->
                                    Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                                | true, local when not (isCopy Set.empty local.Type) ->
                                    Error(
                                        diagnostic
                                            "SEM120"
                                            tree
                                            token.Range
                                            $"Take argument '{token.Text}' requires explicit 'take'"
                                    )
                                | _ -> bind Take false
                            | _ -> bind Take false
                        | _, Some Look -> Error(diagnostic "SEM121" tree (expressionRange syntax) "invalid Look marker")

                    let boundValues = ResizeArray<BoundExpression>()

                    let rec bindImplicit index =
                        if index = slots.Length then
                            Ok(boundValues |> Seq.toList)
                        elif slots[index].IsSome then
                            bindImplicit (index + 1)
                        else
                            let typed =
                                parameters
                                |> List.filter (fun parameter ->
                                    parameter.IsUsing && parameter.Type = parameterTypes[index])

                            let candidates =
                                typed
                                |> List.filter (fun parameter ->
                                    locals[parameter.Name].Available
                                    && (match seen.TryGetValue parameter.Name with
                                        | true, (Change, _, _)
                                        | true, (_, true, _) -> false
                                        | _ -> true))

                            match typed, candidates with
                            | [], _ ->
                                Error(
                                    diagnostic
                                        "SEM144"
                                        tree
                                        range
                                        $"missing lexical using argument '{parameterNames[index]}'"
                                )
                            | _, [] ->
                                Error(
                                    diagnostic
                                        "SEM147"
                                        tree
                                        range
                                        $"lexical using argument '{parameterNames[index]}' is not passable"
                                )
                            | _, [ candidate ] ->
                                let token =
                                    { Kind = Identifier
                                      Text = candidate.Name
                                      Range = candidate.Origin }

                                bindArgument index parameterModes[index] parameterTypes[index] (NameExpression token)
                                |> Result.bind (fun bound ->
                                    boundValues.Add bound
                                    bindImplicit (index + 1))
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM145"
                                        tree
                                        range
                                        $"ambiguous lexical using argument '{parameterNames[index]}'"
                                )

                    let rec bindAll values =
                        match values with
                        | [] -> bindImplicit 0
                        | (index, value) :: remaining ->
                            let mode = parameterModes[index]
                            let type' = parameterTypes[index]
                            let suppliedMode, operand = passing value
                            let retires = mode = Take && suppliedMode = Some Take

                            let conflict =
                                match rootLocal operand with
                                | Some token ->
                                    match seen.TryGetValue token.Text with
                                    | true, (previousMode, previousRetires, previousCopy) when
                                        previousMode = Change
                                        || previousRetires
                                        || ((mode = Change || retires) && not previousCopy)
                                        ->
                                        Some token
                                    | _ -> None
                                | _ -> None

                            match conflict with
                            | Some token ->
                                Error(
                                    diagnostic
                                        "SEM125"
                                        tree
                                        token.Range
                                        $"conflicting call authority for binding '{token.Text}'"
                                )
                            | None ->
                                bindArgument index mode type' value
                                |> Result.bind (fun bound ->
                                    boundValues.Add bound

                                    match rootLocal operand with
                                    | Some token ->
                                        let copy = isCopy Set.empty type'

                                        seen[token.Text] <-
                                            match seen.TryGetValue token.Text with
                                            | true, (previousMode, previousRetires, previousCopy) ->
                                                (if mode = Change then Change else previousMode),
                                                previousRetires || retires,
                                                previousCopy && copy
                                            | _ -> mode, retires, copy
                                    | _ -> ()

                                    bindAll remaining)

                    bindAll (resolved |> Seq.toList)
                    |> Result.bind (fun values ->
                        if transferPrecedesExit values then
                            Error(
                                diagnostic
                                    "SEM173"
                                    tree
                                    range
                                    "owning call transfer must follow every argument that can exit"
                            )
                        else
                            Ok values)

            let bindCallValues (name: Token) (target: FunctionHeader) values =
                match target.FailureType with
                | None ->
                    Ok
                        { Kind = BoundCall(target.FunctionId, None, None, values)
                          Type = target.ResultType
                          Origin = range }
                | Some failureType when captureFailure ->
                    Ok
                        { Kind = BoundCall(target.FunctionId, Some failureType, Some BoundCapture, values)
                          Type = target.ResultType
                          Origin = range }
                | Some failureType ->
                    match header.FailureType with
                    | None ->
                        Error(
                            diagnostic
                                "SEM127"
                                tree
                                range
                                $"call to failing function '{name.Text}' requires catch or attempt"
                        )
                    | Some ambient ->
                        resolveFailureConversion failureType ambient range
                        |> Result.map (fun conversion ->
                            validateMustDropExit true range

                            { Kind =
                                BoundCall(target.FunctionId, Some failureType, Some(BoundPropagate conversion), values)
                              Type = target.ResultType
                              Origin = range })

            let bindCall (name: Token) (target: FunctionHeader) arguments =
                bindArguments
                    name
                    target.ParameterNames
                    target.ParameterUsings
                    target.ParameterModes
                    target.ParameterTypes
                    arguments
                |> Result.bind (bindCallValues name target)

            let bindInferredCall (name: Token) (target: FunctionHeader) arguments =
                let previous = inferenceTypes
                inferenceTypes <- target.GenericParameters |> List.map _.TypeId |> Set.ofList

                let values =
                    bindArguments
                        name
                        target.ParameterNames
                        target.ParameterUsings
                        target.ParameterModes
                        target.ParameterTypes
                        arguments

                inferenceTypes <- previous

                values
                |> Result.bind (fun values ->
                    let actualTypes =
                        values
                        |> List.choose (fun value ->
                            match value.Kind with
                            | BoundPass(index, _, _, _, _) -> Some(index, value.Type)
                            | _ -> None)
                        |> Map.ofList
                        |> fun byIndex ->
                            [ 0 .. target.ParameterTypes.Length - 1 ]
                            |> List.map (fun index ->
                                Map.tryFind index byIndex |> Option.defaultValue target.ParameterTypes[index])

                    resolveInferredFunction target actualTypes
                    |> Result.bind (fun application -> bindCallValues name application values))

            let bindInterfaceCall
                (name: Token)
                subjectType
                interfaceId
                functionId
                parameterNames
                parameterUsings
                parameterModes
                parameterTypes
                resultType
                failureType
                arguments
                =
                bindArguments name parameterNames parameterUsings parameterModes parameterTypes arguments
                |> Result.bind (fun values ->
                    match failureType with
                    | None ->
                        Ok
                            { Kind = BoundInterfaceCall(subjectType, interfaceId, functionId, None, None, values)
                              Type = resultType
                              Origin = range }
                    | Some source when captureFailure ->
                        Ok
                            { Kind =
                                BoundInterfaceCall(
                                    subjectType,
                                    interfaceId,
                                    functionId,
                                    Some source,
                                    Some BoundCapture,
                                    values
                                )
                              Type = resultType
                              Origin = range }
                    | Some source ->
                        match header.FailureType with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM127"
                                    tree
                                    range
                                    $"call to failing interface function '{name.Text}' requires catch or attempt"
                            )
                        | Some ambient ->
                            resolveFailureConversion source ambient range
                            |> Result.map (fun conversion ->
                                validateMustDropExit true range

                                { Kind =
                                    BoundInterfaceCall(
                                        subjectType,
                                        interfaceId,
                                        functionId,
                                        Some source,
                                        Some(BoundPropagate conversion),
                                        values
                                    )
                                  Type = resultType
                                  Origin = range }))

            let bindStorageCreate (name: Token) ownerType payloadType names modes types arguments =
                bindArguments name names [ false; true ] modes types arguments
                |> Result.bind (fun values ->
                    if captureFailure then
                        Ok
                            { Kind = BoundBoxCreate(payloadType, BoundCapture, values)
                              Type = ownerType
                              Origin = range }
                    else
                        match header.FailureType with
                        | None ->
                            Error(
                                diagnostic
                                    "SEM127"
                                    tree
                                    range
                                    "call to failing function 'Create' requires catch or attempt"
                            )
                        | Some ambient ->
                            resolveFailureConversion builtins.AllocError ambient range
                            |> Result.map (fun conversion ->
                                validateMustDropExit true range

                                { Kind = BoundBoxCreate(payloadType, BoundPropagate conversion, values)
                                  Type = ownerType
                                  Origin = range }))

            let bindBoxCreate name boxType payloadType arguments =
                bindStorageCreate
                    name
                    boxType
                    payloadType
                    [ "value"; "storage" ]
                    [ Take; Look ]
                    [ payloadType; builtins.Allocator ]
                    arguments

            let bindListCreate name listType payloadType arguments =
                bindStorageCreate
                    name
                    listType
                    payloadType
                    [ "capacity"; "storage" ]
                    [ Look; Look ]
                    [ builtins.USize; builtins.Allocator ]
                    arguments

            match syntax with
            | IntegerExpression token ->
                let typeId = expectedType |> Option.defaultValue builtins.I32

                if typeId = builtins.U8 || typeId = builtins.USize then
                    match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value when typeId = builtins.USize || value <= uint64 Byte.MaxValue ->
                        Ok
                            { Kind = BoundUnsignedConstant value
                              Type = typeId
                              Origin = token.Range }
                    | _ ->
                        let name = if typeId = builtins.U8 then "u8" else "usize"

                        Error(diagnostic "SEM006" tree token.Range $"integer literal is outside {name} range")
                else
                    match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, value ->
                        Ok
                            { Kind = BoundInt32Constant value
                              Type = builtins.I32
                              Origin = token.Range }
                    | false, _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
            | BooleanExpression(token, value) ->
                Ok
                    { Kind = BoundBooleanConstant value
                      Type = builtins.Bool
                      Origin = token.Range }
            | NameExpression token ->
                match locals.TryGetValue token.Text with
                | true, local when local.Available ->
                    Ok
                        { Kind = BoundLocal local.Id
                          Type = local.Type
                          Origin = token.Range }
                | true, _ -> Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
            | PassingExpression(Take,
                                (CallExpression(MemberExpression(NameExpression receiver, Some methodName, _), [], _) as call),
                                _) when
                methodName.Text = "IntoIter"
                && (match locals.TryGetValue receiver.Text with
                    | true, local ->
                        tryDefinition local.Type
                        |> Option.exists (fun value ->
                            match value.Kind with
                            | ListType _ -> true
                            | _ -> false)
                    | _ -> false)
                ->
                bindExpression call
            | PassingExpression _ ->
                Error(diagnostic "SEM118" tree range "change/take is only valid on a call argument")
            | LabeledExpression _ -> Error(diagnostic "SEM141" tree range "argument label is only valid in a call")
            | PanicExpression _ ->
                validateMustDropExit false range

                Ok
                    { Kind = BoundPanic
                      Type = expectedType |> Option.defaultValue header.ResultType
                      Origin = range }
            | TrapExpression _ ->
                Ok
                    { Kind = BoundTrap
                      Type = expectedType |> Option.defaultValue header.ResultType
                      Origin = range }
            | FailExpression(valueSyntax, _) ->
                bindExpression valueSyntax
                |> Result.bind (fun value ->
                    let successType = expectedType |> Option.defaultValue header.ResultType

                    let failureLocal, next = SemanticContext.addLocal context
                    context <- next

                    if captureFailure then
                        Ok
                            { Kind = BoundFail(failureLocal, value, value.Type, BoundCapture)
                              Type = successType
                              Origin = range }
                    else
                        validateMustDropExit true range

                        match header.FailureType with
                        | None -> Error(diagnostic "SEM128" tree range "fail requires a function with 'fails E'")
                        | Some ambient ->
                            resolveFailureConversion value.Type ambient range
                            |> Result.map (fun conversion ->
                                { Kind = BoundFail(failureLocal, value, ambient, BoundPropagate conversion)
                                  Type = successType
                                  Origin = range }))
            | CatchExpression(operandSyntax, arms, _) ->
                let outer = localNames ()
                let operand = bindCaptured bindExpression operandSyntax

                operand
                |> Result.bind (fun (operand: BoundExpression) ->
                    match capturedFailure operand with
                    | None -> Error(diagnostic "SEM129" tree range "catch requires one stable native failure type")
                    | Some failureType when not (isCopy Set.empty failureType) ->
                        Error(
                            diagnostic
                                "SEM175"
                                tree
                                range
                                "catch of a non-Copy failure requires Phase 3 projected-owner disposition"
                        )
                    | Some failureType ->
                        let errorLocal, next = SemanticContext.addLocal context
                        context <- next
                        let internalName = $"$catch{LocalId.value errorLocal}"

                        locals.Add(
                            internalName,
                            { Id = errorLocal
                              Type = failureType
                              Mutable = false
                              Available = true
                              Retirements = 0 }
                        )

                        let token =
                            { Kind = Identifier
                              Text = internalName
                              Range = range }

                        let afterOperand = availability outer
                        let afterOperandUses = armedUses

                        let handler =
                            match expectedType with
                            | Some expected ->
                                bindExpected
                                    expected
                                    bindExpression
                                    (MatchExpression(NameExpression token, arms, range))
                            | None -> bindExpression (MatchExpression(NameExpression token, arms, range))

                        locals.Remove internalName |> ignore

                        let afterHandler = availability outer

                        if
                            afterOperand
                            |> Map.exists (fun name _ ->
                                isMustDrop Set.empty locals[name].Type
                                && afterOperand[name] <> afterHandler[name])
                        then
                            errors.Add(
                                diagnostic "SEM169" tree range "catch cannot conditionally consume MustDrop ownership"
                            )

                            restoreAvailability afterOperand

                        if armedUses <> afterOperandUses then
                            errors.Add(diagnostic "SEM169" tree range "catch cannot conditionally consume a resource")

                            armedUses <- afterOperandUses

                        handler
                        |> Result.bind (fun handler ->
                            let operand =
                                match expectedType, operand.Kind with
                                | None, BoundFail _ -> { operand with Type = handler.Type }
                                | _ -> operand

                            if handler.Type <> operand.Type then
                                Error(diagnostic "SEM130" tree range "catch handler has the wrong success type")
                            elif isBox operand.Type then
                                Error(diagnostic "SEM152" tree range "Box-valued catch requires owner provenance")
                            else
                                let resultLocal, next = SemanticContext.addLocal context
                                context <- next

                                Ok
                                    { Kind = BoundCatch(operand, errorLocal, handler, resultLocal)
                                      Type = operand.Type
                                      Origin = range }))
            | AttemptExpression(operandSyntax, _) ->
                let operand =
                    match expectedType |> Option.bind resultShape with
                    | Some(_, okField, _, _) -> bindCaptured (bindExpected okField.Type bindExpression) operandSyntax
                    | None -> bindCaptured bindExpression operandSyntax

                operand
                |> Result.bind (fun (operand: BoundExpression) ->
                    match capturedFailure operand with
                    | None -> Error(diagnostic "SEM131" tree range "attempt requires one stable native failure type")
                    | Some failureType when not (isCopy Set.empty failureType) ->
                        Error(
                            diagnostic
                                "SEM175"
                                tree
                                range
                                "attempt of a non-Copy failure requires Phase 3 projected-owner disposition"
                        )
                    | Some failureType ->
                        typeDefinitions
                        |> Map.toSeq
                        |> Seq.map snd
                        |> Seq.tryPick (fun (definition: SemanticTypeDefinition) ->
                            match resultShape definition.TypeId with
                            | Some(ok, okField, error, errorField) when
                                okField.Type = operand.Type && errorField.Type = failureType
                                ->
                                Some(definition.TypeId, ok.CaseId, error.CaseId)
                            | _ -> None)
                        |> function
                            | Some(resultType, okCase, errorCase) ->
                                let resultLocal, next = SemanticContext.addLocal context
                                context <- next
                                let errorLocal, next = SemanticContext.addLocal context
                                context <- next

                                Ok
                                    { Kind = BoundAttempt(operand, okCase, errorCase, resultLocal, errorLocal)
                                      Type = resultType
                                      Origin = range }
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM132"
                                        tree
                                        range
                                        "attempt requires an ordinary Result[success,failure] union application"
                                ))
            | TryExpression(operandSyntax, _) ->
                let explicitTake, operandSyntax =
                    match operandSyntax with
                    | PassingExpression(Take, operand, _) -> true, operand
                    | _ -> false, operandSyntax

                bindExpression operandSyntax
                |> Result.bind (fun operand ->
                    match resultShape operand.Type with
                    | None -> Error(diagnostic "SEM133" tree range "try requires Result data")
                    | Some(ok, okField, error, errorField) ->
                        let retirement =
                            match explicitTake, operandSyntax with
                            | true, NameExpression token ->
                                match locals.TryGetValue token.Text with
                                | true, local when deferredLocals.Contains local.Id ->
                                    Error(
                                        diagnostic
                                            "SEM155"
                                            tree
                                            token.Range
                                            $"binding '{token.Text}' is required by an active defer"
                                    )
                                | true, local when local.Available ->
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    Ok()
                                | true, _ ->
                                    Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                                | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
                            | true, _ ->
                                Error(diagnostic "SEM135" tree range "try take requires a local Result binding")
                            | false, NameExpression _ when isCopy Set.empty operand.Type -> Ok()
                            | false, NameExpression _ ->
                                Error(diagnostic "SEM136" tree range "non-Copy Result requires 'try take'")
                            | false, _ -> Ok()

                        retirement
                        |> Result.bind (fun () ->
                            let failure =
                                if captureFailure then
                                    Ok BoundCapture
                                else
                                    match header.FailureType with
                                    | None ->
                                        Error(diagnostic "SEM134" tree range "try requires a function with 'fails E'")
                                    | Some ambient ->
                                        resolveFailureConversion errorField.Type ambient range
                                        |> Result.map (fun conversion ->
                                            validateMustDropExit true range
                                            BoundPropagate conversion)

                            failure
                            |> Result.map (fun failure ->
                                let resultLocal, next = SemanticContext.addLocal context
                                context <- next

                                { Kind =
                                    BoundTryResult(
                                        operand,
                                        ok.CaseId,
                                        okField.FieldId,
                                        error.CaseId,
                                        errorField.FieldId,
                                        resultLocal,
                                        errorField.Type,
                                        failure
                                    )
                                  Type = okField.Type
                                  Origin = range })))
            | UnaryExpression(Negate, operand, _) ->
                match bindExpected builtins.I32 bindExpression operand with
                | Ok operand when operand.Type = builtins.I32 ->
                    Ok
                        { Kind = BoundUnary(BoundNegate, operand)
                          Type = builtins.I32
                          Origin = range }
                | Ok _ -> Error(diagnostic "SEM016" tree range "negation requires i32")
                | Error problem -> Error problem
            | BinaryExpression(left, operator, right, _) -> binary left operator right
            | CallExpression(MemberExpression(NameExpression typeName, Some methodName, _), [ argument ], _) when
                typeName.Text = "usize" && methodName.Text = "From"
                ->
                bindExpected builtins.U8 bindExpression argument
                |> Result.bind (fun value ->
                    if value.Type = builtins.U8 then
                        Ok
                            { Kind = BoundUnary(BoundUSizeFromU8, value)
                              Type = builtins.USize
                              Origin = range }
                    else
                        Error(diagnostic "SEM205" tree range "usize.From requires u8"))
            | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                             [],
                             _) when locals.ContainsKey receiverName.Text ->
                let local = locals[receiverName.Text]

                match tryDefinition local.Type, methodName.Text with
                | Some { Kind = BoxType payloadType }, "Get" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundBoxGet, receiver)
                          Type = requestBuiltinApplication BuiltinView payloadType
                          Origin = range })
                | Some { Kind = BoxType payloadType }, "GetMut" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "Box.GetMut requires a mutable owner")
                | Some { Kind = BoxType payloadType }, "GetMut" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundBoxGetMut, receiver)
                          Type = requestBuiltinApplication BuiltinMutView payloadType
                          Origin = range })
                | Some { Kind = SpanType _ }, "Count" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSpanCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = MutableSpanType _ }, "Count" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = MutableSpanType payloadType }, "AsSpan" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = SpanType _ }, "Iter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundSpanIter, receiver)
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = MutableSpanType payloadType }, "Iter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanIter, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = MutableSpanType _ }, "Mut" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "MutableSpan.Mut requires a mutable span")
                | Some { Kind = MutableSpanType _ }, "Mut" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundMutableSpanMut, receiver)
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = SpanType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "Span iterator Next requires a mutable iterator")
                | Some { Kind = SpanType payloadType }, "Next" ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match requestNamedApplication "Option" viewType with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundSpanNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" tree range "Span.Next requires Option[T]")
                | Some { Kind = MutableSpanType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "MutableSpan iterator Next requires a mutable iterator")
                | Some { Kind = MutableSpanType payloadType }, "Next" ->
                    let viewType = requestBuiltinApplication BuiltinMutView payloadType

                    match requestNamedApplication "Option" viewType with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundMutableSpanNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" tree range "MutableSpan.Next requires Option[T]")
                | Some { Kind = ListType _ }, "Count" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListCount, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = ListType _ }, "Capacity" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListCapacity, receiver)
                          Type = builtins.USize
                          Origin = range })
                | Some { Kind = ListType _ }, "IsEmpty" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListIsEmpty, receiver)
                          Type = builtins.Bool
                          Origin = range })
                | Some { Kind = ListType payloadType }, "AsSpan" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "AsMutableSpan" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "List.AsMutableSpan requires a mutable list")
                | Some { Kind = ListType payloadType }, "AsMutableSpan" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                          Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | Some { Kind = ListType payloadType }, "Iter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsSpan, receiver)
                          Type = requestBuiltinApplication BuiltinSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "Mut" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "List.Mut requires a mutable list")
                | Some { Kind = ListType payloadType }, "Mut" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        { Kind = BoundUnary(BoundListAsMutableSpan, receiver)
                          Type = requestBuiltinApplication BuiltinMutableSpan payloadType
                          Origin = range })
                | Some { Kind = ListType _ }, "IntoIter" when deferredLocals.Contains local.Id ->
                    Error(
                        diagnostic "SEM155" tree range $"binding '{receiverName.Text}' is required by an active defer"
                    )
                | Some { Kind = ListType _ }, "IntoIter" ->
                    bindExpression receiverSyntax
                    |> Result.map (fun receiver ->
                        let disarm = Map.tryFind local.Id armedUses
                        local.Available <- false
                        local.Retirements <- local.Retirements + 1
                        armedUses <- Map.remove local.Id armedUses

                        { Kind =
                            BoundUnary(
                                BoundListIntoIter,
                                { Kind = BoundTransfer(true, disarm, receiver)
                                  Type = receiver.Type
                                  Origin = range }
                            )
                          Type = receiver.Type
                          Origin = range })
                | Some { Kind = ListType payloadType }, "Next" when not local.Mutable ->
                    Error(diagnostic "SEM202" tree range "List iterator Next requires a mutable iterator")
                | Some { Kind = ListType payloadType }, "Next" ->
                    match requestNamedApplication "Option" payloadType with
                    | Some resultType ->
                        bindExpression receiverSyntax
                        |> Result.map (fun receiver ->
                            { Kind = BoundUnary(BoundListNext, receiver)
                              Type = resultType
                              Origin = range })
                    | None -> Error(diagnostic "SEM206" tree range "List.Next requires Option[T]")
                | _ ->
                    match Map.tryFind (local.Type, methodName.Text) methods with
                    | Some target ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindCall methodName target [ receiver ]
                    | None ->
                        resolveInterfaceMethod local.Type methodName
                        |> Result.bind
                            (fun
                                (interfaceId,
                                 functionId,
                                 parameterNames,
                                 parameterUsings,
                                 parameterModes,
                                 parameterTypes,
                                 resultType,
                                 failureType) ->
                                let receiver =
                                    match parameterModes with
                                    | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                    | _ -> receiverSyntax

                                bindInterfaceCall
                                    methodName
                                    local.Type
                                    interfaceId
                                    functionId
                                    parameterNames
                                    parameterUsings
                                    parameterModes
                                    parameterTypes
                                    resultType
                                    failureType
                                    [ receiver ])
            | CallExpression(MemberExpression((NameExpression receiverName as receiverSyntax), Some methodName, _),
                             arguments,
                             _) when locals.ContainsKey receiverName.Text ->
                let receiverType = locals[receiverName.Text].Type

                let bindSpanAccess operation resultType index =
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindExpected builtins.USize bindExpression index
                        |> Result.map (fun index ->
                            { Kind = BoundBinary(receiver, operation, index)
                              Type = resultType
                              Origin = range }))

                match tryDefinition receiverType, methodName.Text, arguments with
                | Some { Kind = SpanType payloadType }, "GetChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match requestNamedApplication "Option" viewType with
                    | Some resultType -> bindSpanAccess BoundSpanGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "Span.GetChecked requires Option[T]")
                | Some { Kind = MutableSpanType payloadType }, "GetChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match requestNamedApplication "Option" viewType with
                    | Some resultType -> bindSpanAccess BoundMutableSpanGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "MutableSpan.GetChecked requires Option[T]")
                | Some { Kind = MutableSpanType _ }, "GetMutChecked", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "MutableSpan.GetMutChecked requires a mutable span")
                | Some { Kind = MutableSpanType payloadType }, "GetMutChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinMutView payloadType

                    match requestNamedApplication "Option" viewType with
                    | Some resultType -> bindSpanAccess BoundMutableSpanGetMutChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "MutableSpan.GetMutChecked requires Option[T]")
                | Some { Kind = ListType payloadType }, "GetChecked", [ index ] ->
                    let viewType = requestBuiltinApplication BuiltinView payloadType

                    match requestNamedApplication "Option" viewType with
                    | Some resultType -> bindSpanAccess BoundListGetChecked resultType index
                    | None -> Error(diagnostic "SEM206" tree range "List.GetChecked requires Option[T]")
                | Some { Kind = ListType _ }, "AddReserved", _ when not locals[receiverName.Text].Mutable ->
                    Error(diagnostic "SEM202" tree range "List.AddReserved requires a mutable list")
                | Some { Kind = ListType payloadType }, "AddReserved", [ value ] ->
                    bindExpression receiverSyntax
                    |> Result.bind (fun receiver ->
                        bindArguments methodName [ "value" ] [ false ] [ Take ] [ payloadType ] [ value ]
                        |> Result.map (fun values ->
                            { Kind = BoundBinary(receiver, BoundListAddReserved, values.Head)
                              Type = builtins.Unit
                              Origin = range }))
                | _ ->
                    match Map.tryFind (receiverType, methodName.Text) methods with
                    | Some target ->
                        let receiver =
                            match target.ParameterModes with
                            | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                            | _ -> receiverSyntax

                        bindCall methodName target (receiver :: arguments)
                    | None ->
                        resolveInterfaceMethod receiverType methodName
                        |> Result.bind
                            (fun
                                (interfaceId,
                                 functionId,
                                 parameterNames,
                                 parameterUsings,
                                 parameterModes,
                                 parameterTypes,
                                 resultType,
                                 failureType) ->
                                let receiver =
                                    match parameterModes with
                                    | mode :: _ when mode <> Look -> PassingExpression(mode, receiverSyntax, range)
                                    | _ -> receiverSyntax

                                bindInterfaceCall
                                    methodName
                                    receiverType
                                    interfaceId
                                    functionId
                                    parameterNames
                                    parameterUsings
                                    parameterModes
                                    parameterTypes
                                    resultType
                                    failureType
                                    (receiver :: arguments))
            | CallExpression(MemberExpression((NameExpression typeName as typeExpression), Some caseName, _),
                             arguments,
                             _) when knownTypes.ContainsKey typeName.Text ->
                match
                    resolveTypeExpression typeExpression
                    |> Result.bind (fun id ->
                        match tryDefinition id with
                        | Some definition -> Ok definition
                        | None -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type"))
                with
                | Error _ -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type")
                | Ok definition -> bindSumCase definition caseName arguments
            | CallExpression(MemberExpression((BracketExpression(NameExpression _, _, _) as typeExpression),
                                              Some caseName,
                                              _),
                             arguments,
                             _) ->
                match
                    resolveTypeExpression typeExpression
                    |> Result.bind (fun id ->
                        match tryDefinition id with
                        | Some definition -> Ok definition
                        | None -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type"))
                with
                | Error _ -> Error(diagnostic "SEM055" tree range "sum construction requires a sum type")
                | Ok definition ->
                    match definition.Kind with
                    | BoxType payloadType when caseName.Text = "Create" ->
                        bindBoxCreate caseName definition.TypeId payloadType arguments
                    | BoxType _ -> Error(diagnostic "SEM039" tree caseName.Range "Box has no such static function")
                    | ListType payloadType when caseName.Text = "Create" ->
                        bindListCreate caseName definition.TypeId payloadType arguments
                    | ListType _ -> Error(diagnostic "SEM039" tree caseName.Range "List has no such static function")
                    | _ -> bindSumCase definition caseName arguments
            | CallExpression(MemberExpression((NameExpression _ as subjectSyntax), Some methodName, _), arguments, _) ->
                match resolveTypeExpression subjectSyntax with
                | Error problem -> Error problem
                | Ok subjectType ->
                    resolveInterfaceMethod subjectType methodName
                    |> Result.bind
                        (fun
                            (interfaceId,
                             functionId,
                             parameterNames,
                             parameterUsings,
                             parameterModes,
                             parameterTypes,
                             resultType,
                             failureType) ->
                            bindInterfaceCall
                                methodName
                                subjectType
                                interfaceId
                                functionId
                                parameterNames
                                parameterUsings
                                parameterModes
                                parameterTypes
                                resultType
                                failureType
                                arguments)
            | CallExpression(NameExpression name, arguments, _) ->
                match headers |> Map.tryFind name.Text with
                | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                | Some target when not target.GenericParameters.IsEmpty -> bindInferredCall name target arguments
                | Some target -> bindCall name target arguments
            | CallExpression((BracketExpression(NameExpression name, _, _) as targetSyntax), arguments, _) ->
                resolveFunctionExpression targetSyntax
                |> Result.bind (fun target -> bindCall name target arguments)
            | CallExpression(_, _, _) -> Error(diagnostic "SEM031" tree range "call target must be a function name")
            | ProductExpression(typeExpression, fields, _) ->
                match resolveTypeExpression typeExpression with
                | Error problem -> Error problem
                | Ok typeId ->
                    match tryDefinition typeId with
                    | None -> Error(diagnostic "SEM033" tree range "type is not constructible")
                    | Some { Kind = OpaqueType _ } ->
                        Error(diagnostic "SEM176" tree range "opaque representation is module-owned")
                    | Some definition when
                        (match definition.Kind with
                         | ViewType _
                         | MutViewType _
                         | SpanType _
                         | MutableSpanType _
                         | ListType _ -> true
                         | _ -> false)
                        ->
                        Error(
                            diagnostic
                                "SEM204"
                                tree
                                range
                                "compiler-known view construction requires an authenticated place"
                        )
                    | Some definition when not definition.Cases.IsEmpty ->
                        Error(diagnostic "SEM059" tree range $"sum case construction requires '{definition.Name}.Case'")
                    | Some definition ->
                        let supplied =
                            fields
                            |> List.choose (fun (name, value) ->
                                name |> Option.map (fun name -> name.Text, (name, value)))

                        let duplicate =
                            supplied
                            |> List.groupBy fst
                            |> List.tryFind (fun (_, values) -> values.Length > 1)

                        match duplicate with
                        | Some(name, values) ->
                            let token, _ = values[1] |> snd
                            Error(diagnostic "SEM034" tree token.Range $"duplicate field '{name}'")
                        | None ->
                            let byName = supplied |> Map.ofList

                            let unknown =
                                byName
                                |> Map.toList
                                |> List.tryFind (fun (name, _) ->
                                    definition.Fields |> List.exists (fun field -> field.Name = name) |> not)

                            match unknown with
                            | Some(name, (token, _)) ->
                                Error(
                                    diagnostic
                                        "SEM035"
                                        tree
                                        token.Range
                                        $"unknown field '{name}' on '{definition.Name}'"
                                )
                            | None ->
                                let missing =
                                    definition.Fields
                                    |> List.tryFind (fun field -> not (byName.ContainsKey field.Name))

                                match missing with
                                | Some field ->
                                    Error(
                                        diagnostic
                                            "SEM036"
                                            tree
                                            range
                                            $"missing field '{field.Name}' on '{definition.Name}'"
                                    )
                                | None ->
                                    let boundFields =
                                        definition.Fields
                                        |> List.map (fun field ->
                                            let _, syntax = byName[field.Name]
                                            field, bindTransfer field.Type syntax)

                                    match
                                        boundFields
                                        |> List.tryPick (fun (_, value) ->
                                            match value with
                                            | Error problem -> Some problem
                                            | Ok _ -> None)
                                    with
                                    | Some problem -> Error problem
                                    | None ->
                                        let values =
                                            boundFields
                                            |> List.choose (fun (field, value) ->
                                                match value with
                                                | Ok value -> Some(field, value)
                                                | Error _ -> None)

                                        if transferPrecedesExit (values |> List.map snd) then
                                            Error(
                                                diagnostic
                                                    "SEM173"
                                                    tree
                                                    range
                                                    "owning aggregate transfer must follow every operation that can exit"
                                            )
                                        else
                                            match
                                                values |> List.tryFind (fun (field, value) -> field.Type <> value.Type)
                                            with
                                            | Some(field, _) ->
                                                Error(
                                                    diagnostic
                                                        "SEM037"
                                                        tree
                                                        range
                                                        $"field '{field.Name}' has the wrong type"
                                                )
                                            | None ->
                                                Ok
                                                    { Kind =
                                                        BoundProduct(
                                                            typeId,
                                                            values
                                                            |> List.map (fun (field, value) -> field.FieldId, value)
                                                        )
                                                      Type = typeId
                                                      Origin = range }
            | MemberExpression((NameExpression typeName as typeExpression), Some caseName, _) when
                knownTypes.ContainsKey typeName.Text
                ->
                bindEmptyCase typeExpression caseName
            | MemberExpression((BracketExpression(NameExpression _, _, _) as typeExpression), Some caseName, _) ->
                bindEmptyCase typeExpression caseName
            | MemberExpression(receiver, name, _) ->
                match name, bindExpression receiver with
                | None, _ -> Error(diagnostic "SEM038" tree range "member name is missing")
                | _, Error problem -> Error problem
                | Some name, Ok receiver ->
                    match
                        tryDefinition receiver.Type
                        |> Option.filter (fun definition ->
                            match definition.Kind with
                            | OpaqueType _ -> false
                            | _ -> true)
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | ViewType payload
                            | MutViewType payload -> tryDefinition payload
                            | _ -> Some definition)
                        |> Option.bind (fun definition ->
                            definition.Fields |> List.tryFind (fun field -> field.Name = name.Text))
                    with
                    | None -> Error(diagnostic "SEM039" tree name.Range $"type has no field '{name.Text}'")
                    | Some field ->
                        Ok
                            { Kind = BoundField(receiver, field.FieldId)
                              Type = field.Type
                              Origin = range }
            | BracketExpression(_, _, _) ->
                Error(diagnostic "SEM079" tree range "bracket suffix is neither a generic application nor an index")
            | IsExpression(subject, pattern, _) ->
                match bindExpression subject with
                | Error problem -> Error problem
                | Ok subject when isBox subject.Type ->
                    Error(diagnostic "SEM153" tree range "Box pattern subject requires owner provenance")
                | Ok subject ->
                    bindPattern subject.Type false pattern
                    |> Result.map (fun pattern ->
                        let subjectLocal, next = SemanticContext.addLocal context
                        context <- next
                        let resultLocal, next = SemanticContext.addLocal context
                        context <- next

                        { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                          Type = builtins.Bool
                          Origin = range })
            | MatchExpression(subject, arms, _) ->
                match bindExpression subject with
                | Error problem -> Error problem
                | Ok subject when isBox subject.Type ->
                    Error(diagnostic "SEM153" tree range "Box match subject requires owner provenance")
                | Ok subject ->
                    let boundArms = ResizeArray<BoundMatchArm>()
                    let covered = HashSet<string>(StringComparer.Ordinal)
                    let coveredCases = HashSet<CaseId>()
                    let mutable wildcardCovered = false
                    let mutable productCovered = false
                    let outer = localNames ()
                    let initial = availability outer
                    let initialUses = armedUses
                    let armStates = ResizeArray<Map<string, bool>>()

                    let rec coverageKey pattern =
                        match pattern with
                        | BoundWildcard
                        | BoundBinding _ -> "*"
                        | BoundInt32Pattern value -> $"i:{value}"
                        | BoundInt32RangePattern(lower, upper, inclusive) -> $"r:{lower}:{upper}:{inclusive}"
                        | BoundBooleanPattern value -> $"b:{value}"
                        | BoundCasePattern(_, caseId, payload) ->
                            let payloadKey = payload |> List.map coverageKey |> String.concat ","
                            $"c:{CaseId.value caseId}({payloadKey})"
                        | BoundProductPattern(typeId, fields) ->
                            let fieldKey =
                                fields
                                |> List.map (fun (fieldId, fieldPattern) ->
                                    $"{FieldId.value fieldId}:{coverageKey fieldPattern}")
                                |> String.concat ","

                            $"p:{TypeId.value typeId}({fieldKey})"

                    let rec payloadIrrefutable pattern =
                        match pattern with
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let irrefutable pattern =
                        match pattern with
                        | BoundCasePattern(_, _, payload) -> payload |> List.forall payloadIrrefutable
                        | BoundProductPattern(_, fields) -> fields |> List.forall (snd >> payloadIrrefutable)
                        | BoundWildcard
                        | BoundBinding _ -> true
                        | _ -> false

                    let caseIdentity pattern =
                        match pattern with
                        | BoundCasePattern(_, caseId, _) -> Some caseId
                        | _ -> None

                    for arm in arms do
                        restoreAvailability initial
                        armedUses <- initialUses

                        match bindPattern subject.Type true arm.Pattern with
                        | Error problem -> errors.Add problem
                        | Ok pattern ->
                            let bindArmCondition syntax =
                                match syntax with
                                | IsExpression(conditionSubjectSyntax, conditionPatternSyntax, _) ->
                                    match bindExpression conditionSubjectSyntax with
                                    | Error problem -> Error problem
                                    | Ok conditionSubject when isNonCopyViewField conditionSubject ->
                                        Error(
                                            diagnostic
                                                "SEM206"
                                                tree
                                                (expressionRange syntax)
                                                "non-Copy View field cannot bind an owning pattern"
                                        )
                                    | Ok conditionSubject when isBox conditionSubject.Type ->
                                        Error(
                                            diagnostic
                                                "SEM153"
                                                tree
                                                (expressionRange syntax)
                                                "Box pattern subject requires owner provenance"
                                        )
                                    | Ok conditionSubject ->
                                        bindPattern conditionSubject.Type true conditionPatternSyntax
                                        |> Result.map (fun conditionPattern ->
                                            let subjectLocal, next = SemanticContext.addLocal context
                                            context <- next
                                            let resultLocal, next = SemanticContext.addLocal context
                                            context <- next

                                            { Kind =
                                                BoundIs(conditionSubject, subjectLocal, conditionPattern, resultLocal)
                                              Type = builtins.Bool
                                              Origin = expressionRange syntax })
                                | _ -> bindExpected builtins.Bool bindExpression syntax

                            let condition = arm.Condition |> Option.map bindArmCondition
                            let afterCondition = availability outer

                            if
                                initial
                                |> Map.exists (fun name available -> available && not afterCondition[name])
                            then
                                errors.Add(
                                    diagnostic "SEM126" tree arm.Range "match condition cannot retire an outer binding"
                                )

                            let value = bindExpression arm.Value

                            match condition with
                            | Some(Ok condition) when condition.Type <> builtins.Bool ->
                                errors.Add(diagnostic "SEM061" tree condition.Origin "match arm condition must be bool")
                            | Some(Error problem) -> errors.Add problem
                            | _ -> ()

                            match value with
                            | Error problem -> errors.Add problem
                            | Ok value ->
                                if armedUses <> initialUses then
                                    errors.Add(
                                        diagnostic
                                            "SEM169"
                                            tree
                                            arm.Range
                                            "match arm cannot conditionally consume a resource"
                                    )

                                armStates.Add(availability outer)
                                let key = coverageKey pattern
                                let caseCovered = caseIdentity pattern |> Option.exists coveredCases.Contains

                                if wildcardCovered || productCovered || caseCovered || covered.Contains key then
                                    errors.Add(diagnostic "SEM062" tree arm.Range "unreachable match arm")
                                else
                                    if arm.Condition.IsNone then
                                        covered.Add key |> ignore
                                        wildcardCovered <- key = "*"

                                        match caseIdentity pattern with
                                        | Some caseId when irrefutable pattern -> coveredCases.Add caseId |> ignore
                                        | _ -> ()

                                        match pattern with
                                        | BoundProductPattern _ when irrefutable pattern -> productCovered <- true
                                        | _ -> ()

                                    boundArms.Add(
                                        { Pattern = pattern
                                          Condition =
                                            condition
                                            |> Option.bind (function
                                                | Ok value -> Some value
                                                | Error _ -> None)
                                          Value = value
                                          Origin = arm.Range }
                                    )

                        restoreLocals outer

                    restoreAvailability initial
                    armedUses <- initialUses

                    if armStates.Count > 0 then
                        initial
                        |> Map.iter (fun name _ ->
                            locals[name].Available <- armStates |> Seq.forall (fun state -> state[name]))

                    if boundArms.Count = 0 then
                        Error(diagnostic "SEM063" tree range "match must have at least one valid arm")
                    else
                        let terminalRoot (expression: BoundExpression) =
                            match expression.Kind with
                            | BoundFail _
                            | BoundPanic
                            | BoundTrap -> true
                            | _ -> false

                        let resultType =
                            boundArms
                            |> Seq.tryFind (fun arm -> not (terminalRoot arm.Value))
                            |> Option.map (fun arm -> arm.Value.Type)
                            |> Option.defaultValue boundArms[0].Value.Type

                        let resultArms =
                            boundArms
                            |> Seq.map (fun arm ->
                                if terminalRoot arm.Value then
                                    { arm with
                                        Value = { arm.Value with Type = resultType } }
                                else
                                    arm)
                            |> Seq.toList

                        if resultArms |> List.exists (fun arm -> arm.Value.Type <> resultType) then
                            Error(diagnostic "SEM064" tree range "match arms must have the same result type")
                        else
                            let exhaustive =
                                if wildcardCovered then
                                    true
                                elif subject.Type = builtins.Bool then
                                    covered.Contains "b:True" && covered.Contains "b:False"
                                else
                                    match tryDefinition subject.Type with
                                    | Some definition when not definition.Cases.IsEmpty ->
                                        definition.Cases |> List.forall (fun case -> coveredCases.Contains case.CaseId)
                                    | Some definition when
                                        definition.Kind = StructType || definition.Kind = ViewStructType
                                        ->
                                        productCovered
                                    | _ -> false

                            if not exhaustive then
                                Error(diagnostic "SEM065" tree range "match is not exhaustive")
                            elif isBox resultType then
                                Error(diagnostic "SEM152" tree range "Box-valued match requires owner provenance")
                            else
                                let subjectLocal, next = SemanticContext.addLocal context
                                context <- next
                                let resultLocal, next = SemanticContext.addLocal context
                                context <- next

                                Ok
                                    { Kind = BoundMatch(subject, subjectLocal, resultArms, resultLocal)
                                      Type = resultType
                                      Origin = range }
            | InvalidExpression _ -> Error(diagnostic "SEM020" tree range "invalid expression")

        and bindTransfer expectedType syntax : Result<BoundExpression, Diagnostic> =
            if isOpaqueReturn expectedType then
                match syntax with
                | PassingExpression(_, _, range) ->
                    Error(
                        diagnostic
                            "SEM183"
                            tree
                            range
                            "explicit transfer into an opaque return requires projected owner disposition"
                    )
                | _ ->
                    bindWithoutExpected bindExpression syntax
                    |> Result.bind (bindOpaqueReturn expectedType)
            else
                bindOrdinaryTransfer expectedType syntax

        and bindOrdinaryTransfer expectedType syntax : Result<BoundExpression, Diagnostic> =
            let explicitTake, operand =
                match syntax with
                | PassingExpression(Take, operand, _) -> true, operand
                | PassingExpression(_, _, range) -> false, InvalidExpression range
                | _ -> false, syntax

            match operand with
            | InvalidExpression range -> Error(diagnostic "SEM121" tree range "storage transfer cannot use 'change'")
            | _ ->
                bindExpected expectedType bindExpression operand
                |> Result.bind (fun value ->
                    if value.Type <> expectedType then
                        Error(diagnostic "SEM019" tree (expressionRange syntax) "stored value has the wrong type")
                    elif isNonCopyViewField value && not explicitTake then
                        Error(
                            diagnostic
                                "SEM206"
                                tree
                                (expressionRange operand)
                                "non-Copy field observation through a View cannot transfer ownership"
                        )
                    elif not explicitTake && not (isMustDrop Set.empty expectedType) then
                        Ok value
                    elif isCopy Set.empty expectedType then
                        Ok value
                    else
                        match operand with
                        | MemberExpression _ when explicitTake ->
                            Error(
                                diagnostic
                                    "SEM124"
                                    tree
                                    (expressionRange operand)
                                    "field transfer requires Phase 3 place analysis"
                            )
                        | NameExpression token ->
                            match locals.TryGetValue token.Text with
                            | true, local when not local.Available ->
                                Error(diagnostic "SEM117" tree token.Range $"binding '{token.Text}' was retired")
                            | true, local when explicitTake ->
                                if deferredLocals.Contains local.Id then
                                    Error(
                                        diagnostic
                                            "SEM155"
                                            tree
                                            token.Range
                                            $"binding '{token.Text}' is required by an active defer"
                                    )
                                else
                                    let disarm = Map.tryFind local.Id armedUses
                                    local.Available <- false
                                    local.Retirements <- local.Retirements + 1
                                    armedUses <- Map.remove local.Id armedUses

                                    Ok
                                        { Kind = BoundTransfer(true, disarm, value)
                                          Type = value.Type
                                          Origin = expressionRange syntax }
                            | true, local when not (isCopy Set.empty local.Type) ->
                                Error(
                                    diagnostic
                                        "SEM120"
                                        tree
                                        token.Range
                                        $"storage transfer of '{token.Text}' requires explicit 'take'"
                                )
                            | true, _ ->
                                Ok
                                    { Kind = BoundTransfer(false, None, value)
                                      Type = value.Type
                                      Origin = expressionRange syntax }
                            | _ -> Error(diagnostic "SEM015" tree token.Range $"unknown value '{token.Text}'")
                        | _ ->
                            Ok
                                { Kind = BoundTransfer(false, None, value)
                                  Type = value.Type
                                  Origin = expressionRange syntax })

        let rec expressionDiverges (expression: BoundExpression) =
            match expression.Kind with
            | BoundFail _ -> true
            | BoundPanic
            | BoundTrap -> true
            | BoundTransfer(_, _, operand)
            | BoundOpaquePack(_, operand)
            | BoundErasedPack(_, _, operand)
            | BoundPass(_, _, _, _, operand)
            | BoundUnary(_, operand)
            | BoundField(operand, _)
            | BoundIs(operand, _, _, _) -> expressionDiverges operand
            | BoundBinary(left, _, right) -> expressionDiverges left || expressionDiverges right
            | BoundCall(_, _, _, arguments)
            | BoundInterfaceCall(_, _, _, _, _, arguments)
            | BoundSumCase(_, _, arguments) -> arguments |> List.exists expressionDiverges
            | BoundProduct(_, fields) -> fields |> List.exists (snd >> expressionDiverges)
            | BoundMatch(subject, _, arms, _) ->
                expressionDiverges subject
                || (arms |> List.forall (fun arm -> expressionDiverges arm.Value))
            | BoundCatch(value, _, handler, _) -> expressionDiverges value && expressionDiverges handler
            | BoundAttempt _
            | BoundTryResult _ -> false
            | _ -> false

        let rec statementDiverges statement =
            match statement with
            | BoundReturn _ -> true
            | BoundLocalDeclaration(_, _, value, _)
            | BoundAssignment(_, value, _)
            | BoundExpressionStatement(value, _) -> expressionDiverges value
            | BoundFieldAssignment(_, value, _) -> expressionDiverges value
            | BoundIf(_, whenTrue, whenFalse, _) -> sequenceDiverges whenTrue && sequenceDiverges whenFalse
            | BoundDefer _ -> false
            | BoundBlock(statements, _) -> sequenceDiverges statements
            | _ -> false

        and sequenceDiverges statements =
            statements |> List.exists statementDiverges

        let rec bindStatements (loopDepth: int) (statements: StatementSyntax list) : BoundStatement list =
            statements |> List.choose (bindStatement loopDepth)

        and bindNestedStatements loopDepth statements =
            ownerScopeDepth <- ownerScopeDepth + 1
            let outerDeferredLocals = deferredLocals
            let outerUses = armedUses |> Map.toSeq |> Seq.map fst |> Set.ofSeq

            try
                bindStatements loopDepth statements
            finally
                deferredLocals <- outerDeferredLocals
                armedUses <- armedUses |> Map.filter (fun local _ -> outerUses.Contains local)
                ownerScopeDepth <- ownerScopeDepth - 1

        and bindScopedStatements loopDepth statements =
            let before = locals.Keys |> Seq.toList |> Set.ofList
            let bound = bindNestedStatements loopDepth statements

            locals.Keys
            |> Seq.filter (before.Contains >> not)
            |> Seq.toList
            |> List.iter (locals.Remove >> ignore)

            bound

        and bindStatement (loopDepth: int) (statement: StatementSyntax) : BoundStatement option =
            let bindCondition syntax =
                match syntax with
                | IsExpression(subjectSyntax, patternSyntax, _) ->
                    match bindExpression subjectSyntax with
                    | Error problem -> Error problem
                    | Ok subject when isNonCopyViewField subject ->
                        Error(
                            diagnostic
                                "SEM206"
                                tree
                                (expressionRange syntax)
                                "non-Copy View field cannot bind an owning pattern"
                        )
                    | Ok subject when isBox subject.Type ->
                        Error(
                            diagnostic
                                "SEM153"
                                tree
                                (expressionRange syntax)
                                "Box pattern subject requires owner provenance"
                        )
                    | Ok subject ->
                        bindPattern subject.Type true patternSyntax
                        |> Result.map (fun pattern ->
                            let subjectLocal, next = SemanticContext.addLocal context
                            context <- next
                            let resultLocal, next = SemanticContext.addLocal context
                            context <- next

                            { Kind = BoundIs(subject, subjectLocal, pattern, resultLocal)
                              Type = builtins.Bool
                              Origin = expressionRange syntax })
                | _ -> bindExpected builtins.Bool bindExpression syntax

            match statement with
            | UseStatement(name, initializer, range) ->
                match name, bindExpression initializer with
                | None, _ ->
                    errors.Add(diagnostic "SEM023" tree range "resource binding name is missing")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
                | Some name, Ok value when not (isMustDrop Set.empty value.Type) ->
                    errors.Add(diagnostic "SEM164" tree range "use requires a MustDrop initializer")
                    None
                | Some _, Ok value when
                    expressionLocals value
                    |> List.exists (fun localId ->
                        locals.Values
                        |> Seq.exists (fun local -> local.Id = localId && isMustDrop Set.empty local.Type))
                    ->
                    errors.Add(diagnostic "SEM171" tree range "use initializer must create a fresh owner")
                    None
                | Some name, Ok value ->
                    match Map.tryFind value.Type cleanupByType with
                    | None ->
                        errors.Add(diagnostic "SEM165" tree range "use requires one exact @cleanup method")
                        None
                    | Some cleanup ->
                        match addLocal name.Text value.Type false range with
                        | None -> None
                        | Some local ->
                            let cleanupId, next = SemanticContext.addCleanup context
                            context <- next
                            armedUses <- Map.add local cleanupId armedUses
                            Some(BoundUse(cleanupId, local, cleanup.FunctionId, value, range))
            | BindingStatement(kind, name, annotation, value, range) ->
                let declared = annotation |> Option.map (fun syntax -> resolveType (Some syntax))

                let boundValue =
                    match declared with
                    | Some(Ok type') -> bindExpected type' bindExpression value
                    | _ -> bindExpression value

                match name, boundValue with
                | Some name, Ok value ->
                    match declared with
                    | _ when isNonCopyViewField value ->
                        errors.Add(
                            diagnostic
                                "SEM206"
                                tree
                                range
                                "non-Copy field observation through a View cannot transfer ownership"
                        )

                        None
                    | _ when value.Type = builtins.Allocator ->
                        errors.Add(
                            diagnostic "SEM148" tree range "Allocator can only be transported through using parameters"
                        )

                        None
                    | _ when isMustDrop Set.empty value.Type ->
                        errors.Add(
                            diagnostic "SEM166" tree range "MustDrop values must be bound with use or transferred"
                        )

                        None
                    | _ when
                        isBox value.Type
                        && (match value.Kind with
                            | BoundLocal _ -> true
                            | _ -> false)
                        ->
                        errors.Add(diagnostic "SEM149" tree range "Box assignment requires ownership transfer")
                        None
                    | _ when isBox value.Type && ownerScopeDepth > 0 ->
                        errors.Add(
                            diagnostic
                                "SEM151"
                                tree
                                range
                                "Box owners are not admitted in nested control scopes before edge cleanup"
                        )

                        None
                    | Some(Error problem) ->
                        errors.Add problem
                        None
                    | Some(Ok type') when type' <> value.Type ->
                        errors.Add(
                            diagnostic "SEM022" tree range $"binding '{name.Text}' initializer has the wrong type"
                        )

                        None
                    | _ ->
                        addLocal name.Text value.Type (kind = Mutable) range
                        |> Option.map (fun id -> BoundLocalDeclaration(id, (kind = Mutable), value, range))
                | None, _ ->
                    errors.Add(diagnostic "SEM023" tree range "binding name is missing")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
            | AssignmentStatement(name, value, range) ->
                let local = locals.TryGetValue name.Text

                let boundValue =
                    match local with
                    | true, local -> bindExpected local.Type bindExpression value
                    | _ -> bindExpression value

                match local, boundValue with
                | (true, local), Ok value when not local.Mutable ->
                    errors.Add(diagnostic "SEM024" tree name.Range $"cannot assign immutable binding '{name.Text}'")
                    None
                | (true, local), Ok value when local.Type <> value.Type ->
                    errors.Add(diagnostic "SEM025" tree range $"assignment to '{name.Text}' has the wrong type")
                    None
                | (true, _), Ok value when isNonCopyViewField value ->
                    errors.Add(
                        diagnostic
                            "SEM206"
                            tree
                            range
                            "non-Copy field observation through a View cannot transfer ownership"
                    )

                    None
                | (true, local), Ok _ when isBox local.Type ->
                    errors.Add(diagnostic "SEM149" tree range "Box assignment is not admitted before owner replacement")
                    None
                | (true, _), Ok value when not (Set.isEmpty (armedLocals value)) ->
                    errors.Add(diagnostic "SEM171" tree range "use owner cannot escape into storage")
                    None
                | (true, local), Ok value ->
                    local.Available <- true
                    Some(BoundAssignment(local.Id, value, range))
                | (false, _), _ ->
                    errors.Add(diagnostic "SEM015" tree name.Range $"unknown value '{name.Text}'")
                    None
                | _, Error problem ->
                    errors.Add problem
                    None
            | FieldAssignmentStatement(target, value, range) ->
                let boundTarget = bindExpression target

                let rootLocal (expression: BoundExpression) =
                    let rec find (expression: BoundExpression) =
                        match expression.Kind with
                        | BoundLocal local -> Some local
                        | BoundField(receiver, _) -> find receiver
                        | _ -> None

                    find expression

                let rec writesThroughMutView (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundField(receiver, _) ->
                        match tryDefinition receiver.Type |> Option.map _.Kind with
                        | Some(MutViewType _) -> true
                        | Some(ViewType _) -> false
                        | _ -> writesThroughMutView receiver
                    | _ -> false

                let rec crossesSharedView (expression: BoundExpression) =
                    match expression.Kind with
                    | BoundField(receiver, _) ->
                        match tryDefinition receiver.Type |> Option.map _.Kind with
                        | Some(ViewType _) -> true
                        | _ -> crossesSharedView receiver
                    | _ -> false

                let boundValue =
                    match boundTarget with
                    | Ok target -> bindExpected target.Type bindExpression value
                    | Error _ -> bindExpression value

                match boundTarget, boundValue with
                | Error problem, _
                | _, Error problem ->
                    errors.Add problem
                    None
                | Ok target, Ok value ->
                    match target.Kind, rootLocal target with
                    | BoundField _, Some localId ->
                        match locals.Values |> Seq.tryFind (fun local -> local.Id = localId) with
                        | Some _ when crossesSharedView target ->
                            errors.Add(diagnostic "SEM202" tree range "field assignment cannot cross a shared View")
                            None
                        | Some local when not local.Mutable && not (writesThroughMutView target) ->
                            errors.Add(diagnostic "SEM202" tree range "field assignment requires a mutable root")
                            None
                        | Some local when not local.Available ->
                            errors.Add(diagnostic "SEM117" tree range "field assignment root was retired")
                            None
                        | Some _ when not (isCopy Set.empty target.Type) ->
                            errors.Add(
                                diagnostic
                                    "SEM203"
                                    tree
                                    range
                                    "field owner replacement is not admitted for non-Copy values"
                            )

                            None
                        | Some _ when not (Set.isEmpty (armedLocals value)) ->
                            errors.Add(diagnostic "SEM171" tree range "use owner cannot escape into storage")
                            None
                        | Some _ -> Some(BoundFieldAssignment(target, value, range))
                        | None ->
                            errors.Add(diagnostic "SEM202" tree range "field assignment requires a local root")
                            None
                    | _ ->
                        errors.Add(diagnostic "SEM202" tree range "assignment target is not a field place")
                        None
            | ExpressionStatement(value, range) ->
                match bindExpression value with
                | Ok value when isMustDrop Set.empty value.Type ->
                    errors.Add(diagnostic "SEM167" tree range "MustDrop result cannot be discarded")
                    None
                | Ok value when isBox value.Type ->
                    errors.Add(diagnostic "SEM149" tree range "Box result requires an owning binding")
                    None
                | Ok value ->
                    match value.Kind with
                    | BoundFail _
                    | BoundPanic -> validateMustDropExit false range
                    | _ -> ()

                    Some(BoundExpressionStatement(value, range))
                | Error problem ->
                    errors.Add problem
                    None
            | ReturnStatement(Some value, range) ->
                match bindTransfer header.ResultType value with
                | Ok value when value.Type = header.ResultType ->
                    validateMustDropExit false range
                    let returnLocal, next = SemanticContext.addLocal context
                    context <- next
                    Some(BoundReturn(returnLocal, value, range))
                | Ok _ ->
                    errors.Add(diagnostic "SEM026" tree range "return value has the wrong type")
                    None
                | Error problem ->
                    errors.Add problem
                    None
            | ReturnStatement(None, range) ->
                if header.ResultType = builtins.Unit then
                    validateMustDropExit false range
                    let returnLocal, next = SemanticContext.addLocal context
                    context <- next

                    Some(
                        BoundReturn(
                            returnLocal,
                            { Kind = BoundUnitConstant
                              Type = builtins.Unit
                              Origin = range },
                            range
                        )
                    )
                else
                    errors.Add(diagnostic "SEM027" tree range "return value is required")
                    None
            | IfStatement(condition, whenTrue, whenFalse, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let initial = availability before
                    let initialUses = armedUses
                    let boundTrue = bindNestedStatements loopDepth whenTrue
                    let afterTrue = availability before
                    let afterTrueUses = armedUses
                    restoreLocals before
                    restoreAvailability initial
                    armedUses <- initialUses
                    let boundFalse = bindNestedStatements loopDepth whenFalse
                    let afterFalse = availability before
                    let afterFalseUses = armedUses
                    restoreLocals before

                    let trueDiverges = sequenceDiverges boundTrue
                    let falseDiverges = sequenceDiverges boundFalse

                    if not trueDiverges && not falseDiverges then
                        before
                        |> Seq.filter (fun name ->
                            isMustDrop Set.empty locals[name].Type && afterTrue[name] <> afterFalse[name])
                        |> Seq.iter (fun _ ->
                            errors.Add(
                                diagnostic "SEM169" tree range "MustDrop ownership differs across control-flow join"
                            ))

                    armedUses <-
                        match trueDiverges, falseDiverges with
                        | true, false -> afterFalseUses
                        | false, true -> afterTrueUses
                        | false, false when afterTrueUses = afterFalseUses -> afterTrueUses
                        | false, false ->
                            errors.Add(
                                diagnostic "SEM169" tree range "resource ownership differs across control-flow join"
                            )

                            Map.empty
                        | true, true -> initialUses

                    initial
                    |> Map.iter (fun name available ->
                        locals[name].Available <-
                            match trueDiverges, falseDiverges with
                            | true, false -> afterFalse[name]
                            | false, true -> afterTrue[name]
                            | false, false -> afterTrue[name] && afterFalse[name]
                            | true, true -> available)

                    Some(BoundIf(condition, boundTrue, boundFalse, range))
                | Ok condition ->
                    restoreLocals before
                    errors.Add(diagnostic "SEM021" tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    errors.Add problem
                    None
            | WhileStatement(condition, body, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList
                let beforeCondition = availability before
                let beforeRetirements = retirements before
                let beforeUses = armedUses

                match bindCondition condition with
                | Ok condition when condition.Type = builtins.Bool ->
                    let afterCondition = availability before
                    let afterConditionRetirements = retirements before

                    if armedUses <> beforeUses then
                        errors.Add(diagnostic "SEM169" tree condition.Origin "loop condition cannot consume a resource")

                    if
                        beforeRetirements
                        |> Map.exists (fun name count -> afterConditionRetirements[name] > count)
                    then
                        errors.Add(diagnostic "SEM123" tree condition.Origin "loop condition cannot retire a binding")

                    let boundBody = bindNestedStatements (loopDepth + 1) body
                    let afterBody = availability before
                    let afterBodyRetirements = retirements before

                    if
                        afterConditionRetirements
                        |> Map.exists (fun name count -> afterBodyRetirements[name] > count)
                    then
                        errors.Add(diagnostic "SEM123" tree range "loop body cannot retire an outer binding")

                    if armedUses <> beforeUses then
                        errors.Add(diagnostic "SEM169" tree range "loop body cannot consume an outer resource")

                    restoreLocals before
                    armedUses <- beforeUses

                    beforeCondition
                    |> Map.iter (fun name available -> locals[name].Available <- available && afterBody[name])

                    Some(BoundWhile(condition, boundBody, range))
                | Ok condition ->
                    restoreLocals before
                    errors.Add(diagnostic "SEM021" tree condition.Origin "condition must be bool")
                    None
                | Error problem ->
                    restoreLocals before
                    errors.Add problem
                    None
            | LoopStatement(body, range) ->
                let before = locals.Keys |> Seq.toList |> Set.ofList
                let initial = availability before
                let beforeRetirements = retirements before
                let beforeUses = armedUses
                let bound = bindNestedStatements (loopDepth + 1) body
                let afterBody = availability before
                let afterRetirements = retirements before

                if
                    beforeRetirements
                    |> Map.exists (fun name count -> afterRetirements[name] > count)
                then
                    errors.Add(diagnostic "SEM123" tree range "loop body cannot retire an outer binding")

                if armedUses <> beforeUses then
                    errors.Add(diagnostic "SEM169" tree range "loop body cannot consume an outer resource")

                restoreLocals before
                armedUses <- beforeUses

                initial
                |> Map.iter (fun name available -> locals[name].Available <- available && afterBody[name])

                Some(BoundLoop(bound, range))
            | BreakStatement range when loopDepth > 0 -> Some(BoundBreak range)
            | ContinueStatement range when loopDepth > 0 -> Some(BoundContinue range)
            | BreakStatement range ->
                errors.Add(diagnostic "SEM028" tree range "break is only valid inside a loop")
                None
            | ContinueStatement range ->
                errors.Add(diagnostic "SEM029" tree range "continue is only valid inside a loop")
                None
            | DeferStatement(actions, range) ->
                let rec transfersControl statement =
                    match statement with
                    | ReturnStatement _
                    | BreakStatement _
                    | ContinueStatement _ -> true
                    | IfStatement(_, yes, no, _) -> List.exists transfersControl yes || List.exists transfersControl no
                    | WhileStatement(_, body, _)
                    | LoopStatement(body, _)
                    | DeferStatement(body, _)
                    | BlockStatement(body, _) -> List.exists transfersControl body
                    | _ -> false

                let outerNames = locals.Keys |> Seq.toList |> Set.ofList
                let beforeActions = availability outerNames
                let beforeUses = armedUses
                let boundActions = bindNestedStatements loopDepth actions

                let captureModes = Dictionary<LocalId, PassingMode * bool * CleanupId option>()

                let capture (local: LocalId) (mode: PassingMode) (cleanup: CleanupId option) =
                    if outerNames |> Seq.exists (fun name -> locals[name].Id = local) then
                        match captureModes.TryGetValue local with
                        | true, (previous, conflict, previousCleanup) ->
                            let conflict =
                                conflict
                                || (previous = Change && mode = Take)
                                || (previous = Take && mode = Change)
                                || (cleanup.IsSome && previousCleanup.IsSome && cleanup <> previousCleanup)

                            let mode =
                                if previous = Take || mode = Take then Take
                                elif previous = Change || mode = Change then Change
                                else Look

                            captureModes[local] <- mode, conflict, (cleanup |> Option.orElse previousCleanup)
                        | _ -> captureModes.Add(local, (mode, false, cleanup))

                let rec captureExpression (expression: BoundExpression) =
                    let many values = values |> List.iter captureExpression

                    match expression.Kind with
                    | BoundLocal local -> capture local Look None
                    | BoundTransfer(retires, cleanup, { Kind = BoundLocal local }) ->
                        capture local (if retires then Take else Look) cleanup
                    | BoundTransfer(_, _, value)
                    | BoundOpaquePack(_, value)
                    | BoundErasedPack(_, _, value) -> captureExpression value
                    | BoundPass(_, mode, retires, cleanup, { Kind = BoundLocal local }) ->
                        capture
                            local
                            (if retires then Take
                             elif mode = Change then Change
                             else Look)
                            cleanup
                    | BoundPass(_, _, _, _, value) -> captureExpression value
                    | BoundCall(_, _, _, values)
                    | BoundBoxCreate(_, _, values)
                    | BoundInterfaceCall(_, _, _, _, _, values)
                    | BoundSumCase(_, _, values) -> many values
                    | BoundUnary(_, value)
                    | BoundField(value, _)
                    | BoundIs(value, _, _, _) -> captureExpression value
                    | BoundBinary(left, _, right) ->
                        captureExpression left
                        captureExpression right
                    | BoundProduct(_, fields) -> fields |> List.iter (snd >> captureExpression)
                    | BoundMatch(subject, _, arms, _) ->
                        captureExpression subject

                        arms
                        |> List.iter (fun arm ->
                            arm.Condition |> Option.iter captureExpression
                            captureExpression arm.Value)
                    | BoundFail(_, value, _, _)
                    | BoundTryResult(value, _, _, _, _, _, _, _)
                    | BoundAttempt(value, _, _, _, _) -> captureExpression value
                    | BoundCatch(value, _, handler, _) ->
                        captureExpression value
                        captureExpression handler
                    | _ -> ()

                let rec captureStatement statement =
                    match statement with
                    | BoundLocalDeclaration(_, _, value, _)
                    | BoundExpressionStatement(value, _)
                    | BoundReturn(_, value, _) -> captureExpression value
                    | BoundAssignment(local, value, _) ->
                        capture local Change None
                        captureExpression value
                    | BoundFieldAssignment(target, value, _) ->
                        target |> expressionLocals |> List.iter (fun local -> capture local Change None)
                        captureExpression value
                    | BoundIf(condition, yes, no, _) ->
                        captureExpression condition
                        List.iter captureStatement yes
                        List.iter captureStatement no
                    | BoundWhile(condition, body, _) ->
                        captureExpression condition
                        List.iter captureStatement body
                    | BoundLoop(body, _)
                    | BoundBlock(body, _) -> List.iter captureStatement body
                    | BoundDefer(_, _, captures, _) ->
                        captures
                        |> List.iter (fun (local, mode, _, cleanup) -> capture local mode cleanup)
                    | BoundUse(_, _, _, value, _) -> captureExpression value
                    | _ -> ()

                boundActions |> List.iter captureStatement
                restoreLocals outerNames

                let conflicting =
                    captureModes
                    |> Seq.tryFind (fun pair ->
                        let _, conflict, _ = pair.Value
                        conflict)

                if
                    actions.IsEmpty
                    || boundActions.Length <> actions.Length
                    || List.exists transfersControl actions
                then
                    errors.Add(
                        diagnostic
                            "SEM154"
                            tree
                            range
                            "defer requires a non-empty synchronous action without return, break, or continue"
                    )

                    restoreAvailability beforeActions
                    armedUses <- beforeUses
                    None
                elif conflicting.IsSome then
                    errors.Add(
                        diagnostic "SEM154" tree range "one defer capture cannot require both Change and Take authority"
                    )

                    restoreAvailability beforeActions
                    armedUses <- beforeUses
                    None
                else
                    let cleanupId, next = SemanticContext.addCleanup context
                    context <- next
                    let functionId, next = SemanticContext.addFunction context
                    context <- next
                    let bodyId, next = SemanticContext.addBody context
                    context <- next

                    let captures =
                        captureModes
                        |> Seq.map (fun pair ->
                            let local = pair.Key
                            let mode, _, cleanup = pair.Value
                            let binding = locals.Values |> Seq.find (fun binding -> binding.Id = local)
                            local, mode, binding.Type, cleanup)
                        |> Seq.sortBy (fun (local, _, _, _) -> LocalId.value local)
                        |> Seq.toList

                    restoreAvailability beforeActions
                    armedUses <- beforeUses

                    deferredLocals <-
                        captures
                        |> List.map (fun (local, _, _, _) -> local)
                        |> Set.ofList
                        |> Set.union deferredLocals

                    let captureParameters = ResizeArray<LocalId * LocalId>()

                    let parameters =
                        captures
                        |> List.map (fun (outerLocal, mode, typeId, _) ->
                            let parameterLocal, next = SemanticContext.addLocal context
                            context <- next
                            captureParameters.Add(outerLocal, parameterLocal)

                            { LocalId = parameterLocal
                              Name = "$capture"
                              IsUsing = false
                              Mode = mode
                              Type = typeId
                              Origin = range })

                    let captureParameters = captureParameters |> Seq.toList |> Map.ofList

                    let outerCleanupIds =
                        captures |> List.choose (fun (_, _, _, cleanup) -> cleanup) |> Set.ofList

                    let transferredCleanup cleanup =
                        cleanup
                        |> Option.filter (fun cleanupId -> not (outerCleanupIds.Contains cleanupId))

                    let local localId =
                        Map.tryFind localId captureParameters |> Option.defaultValue localId

                    let rec rewriteExpression (expression: BoundExpression) =
                        let rewriteMany values = values |> List.map rewriteExpression

                        let kind =
                            match expression.Kind with
                            | BoundLocal localId -> BoundLocal(local localId)
                            | BoundTransfer(retires, cleanup, value) ->
                                BoundTransfer(retires, transferredCleanup cleanup, rewriteExpression value)
                            | BoundOpaquePack(implementer, value) ->
                                BoundOpaquePack(implementer, rewriteExpression value)
                            | BoundErasedPack(implementer, interfaceId, value) ->
                                BoundErasedPack(implementer, interfaceId, rewriteExpression value)
                            | BoundPass(index, mode, retires, cleanup, value) ->
                                BoundPass(index, mode, retires, transferredCleanup cleanup, rewriteExpression value)
                            | BoundCall(target, failureType, failure, values) ->
                                BoundCall(target, failureType, failure, rewriteMany values)
                            | BoundBoxCreate(payloadType, failure, values) ->
                                BoundBoxCreate(payloadType, failure, rewriteMany values)
                            | BoundInterfaceCall(subject, interfaceId, target, failureType, failure, values) ->
                                BoundInterfaceCall(
                                    subject,
                                    interfaceId,
                                    target,
                                    failureType,
                                    failure,
                                    rewriteMany values
                                )
                            | BoundUnary(operation, value) -> BoundUnary(operation, rewriteExpression value)
                            | BoundBinary(left, operation, right) ->
                                BoundBinary(rewriteExpression left, operation, rewriteExpression right)
                            | BoundProduct(typeId, fields) ->
                                BoundProduct(
                                    typeId,
                                    fields |> List.map (fun (field, value) -> field, rewriteExpression value)
                                )
                            | BoundField(value, field) -> BoundField(rewriteExpression value, field)
                            | BoundSumCase(typeId, caseId, values) -> BoundSumCase(typeId, caseId, rewriteMany values)
                            | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                                BoundMatch(
                                    rewriteExpression subject,
                                    subjectLocal,
                                    arms
                                    |> List.map (fun arm ->
                                        { arm with
                                            Condition = arm.Condition |> Option.map rewriteExpression
                                            Value = rewriteExpression arm.Value }),
                                    resultLocal
                                )
                            | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                                BoundIs(rewriteExpression subject, subjectLocal, pattern, resultLocal)
                            | BoundFail(errorLocal, value, failureType, failure) ->
                                BoundFail(errorLocal, rewriteExpression value, failureType, failure)
                            | BoundCatch(value, errorLocal, handler, resultLocal) ->
                                BoundCatch(rewriteExpression value, errorLocal, rewriteExpression handler, resultLocal)
                            | BoundAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                                BoundAttempt(rewriteExpression value, okCase, errorCase, resultLocal, errorLocal)
                            | BoundTryResult(value,
                                             okCase,
                                             okField,
                                             errorCase,
                                             errorField,
                                             resultLocal,
                                             failureType,
                                             failure) ->
                                BoundTryResult(
                                    rewriteExpression value,
                                    okCase,
                                    okField,
                                    errorCase,
                                    errorField,
                                    resultLocal,
                                    failureType,
                                    failure
                                )
                            | other -> other

                        { expression with Kind = kind }

                    let rec rewriteStatement statement =
                        match statement with
                        | BoundLocalDeclaration(localId, mutable', value, origin) ->
                            BoundLocalDeclaration(localId, mutable', rewriteExpression value, origin)
                        | BoundAssignment(localId, value, origin) ->
                            BoundAssignment(local localId, rewriteExpression value, origin)
                        | BoundFieldAssignment(target, value, origin) ->
                            BoundFieldAssignment(rewriteExpression target, rewriteExpression value, origin)
                        | BoundExpressionStatement(value, origin) ->
                            BoundExpressionStatement(rewriteExpression value, origin)
                        | BoundReturn(localId, value, origin) -> BoundReturn(localId, rewriteExpression value, origin)
                        | BoundIf(condition, yes, no, origin) ->
                            BoundIf(
                                rewriteExpression condition,
                                List.map rewriteStatement yes,
                                List.map rewriteStatement no,
                                origin
                            )
                        | BoundWhile(condition, body, origin) ->
                            BoundWhile(rewriteExpression condition, List.map rewriteStatement body, origin)
                        | BoundLoop(body, origin) -> BoundLoop(List.map rewriteStatement body, origin)
                        | BoundDefer(cleanupId, target, nestedCaptures, origin) ->
                            BoundDefer(
                                cleanupId,
                                target,
                                nestedCaptures
                                |> List.map (fun (localId, mode, typeId, cleanup) ->
                                    local localId, mode, typeId, transferredCleanup cleanup),
                                origin
                            )
                        | BoundUse(cleanupId, localId, target, value, origin) ->
                            BoundUse(cleanupId, localId, target, rewriteExpression value, origin)
                        | BoundBlock(body, origin) -> BoundBlock(List.map rewriteStatement body, origin)
                        | other -> other

                    let returnLocal, next = SemanticContext.addLocal context
                    context <- next

                    let statements =
                        (boundActions |> List.map rewriteStatement)
                        @ [ BoundReturn(
                                returnLocal,
                                { Kind = BoundUnitConstant
                                  Type = builtins.Unit
                                  Origin = range },
                                range
                            ) ]

                    let thunk =
                        { FunctionId = functionId
                          BodyId = bodyId
                          Name = "$defer"
                          Exported = false
                          OwnerTypeId = None
                          ConformanceId = None
                          HasReceiver = false
                          IsCleanup = false
                          Pure = true
                          NoAlloc = true
                          Relations = RelationDescriptor.independent
                          Parameters = parameters
                          TakeFailureDispositions = []
                          ResultType = builtins.Unit
                          FailureType = None
                          Body =
                            { ResultType = builtins.Unit
                              FailureType = None
                              Parameters = parameters
                              Statements = statements }
                          Origin = range }

                    let thunkHeader =
                        { header with
                            FunctionId = functionId
                            BodyId = bodyId
                            Name = "$defer"
                            Exported = false
                            OwnerTypeId = None
                            ConformanceId = None
                            HasReceiver = false
                            IsCleanup = false
                            ParameterNames = parameters |> List.map _.Name
                            ParameterUsings = parameters |> List.map _.IsUsing
                            ParameterModes = parameters |> List.map _.Mode
                            ParameterTypes = parameters |> List.map _.Type
                            ResultType = builtins.Unit
                            FailureType = None }

                    deferredThunks.Add(thunk, header.GenericParameters, thunkHeader)

                    Some(BoundDefer(cleanupId, functionId, captures, range))
            | BlockStatement(body, range) -> Some(BoundBlock(bindScopedStatements loopDepth body, range))

        let statements = bindStatements 0 header.Syntax.Body

        let statements =
            if header.ResultType = builtins.Unit && not (sequenceDiverges statements) then
                let returnLocal, next = SemanticContext.addLocal context
                context <- next

                statements
                @ [ BoundReturn(
                        returnLocal,
                        { Kind = BoundUnitConstant
                          Type = builtins.Unit
                          Origin = header.Syntax.Range },
                        header.Syntax.Range
                    ) ]
            else
                statements

        parameters
        |> List.filter (fun parameter ->
            parameter.Mode = Take
            && isMustDrop Set.empty parameter.Type
            && not (deferredLocals.Contains parameter.LocalId)
            && not (header.IsCleanup && parameter.Name = "self"))
        |> List.filter (fun parameter ->
            locals.Values
            |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available))
        |> List.iter (fun parameter ->
            errors.Add(
                diagnostic
                    (if header.FailureType.IsSome then "SEM174" else "SEM170")
                    tree
                    parameter.Origin
                    (if header.FailureType.IsSome then
                         $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, or Committed disposition"
                     else
                         $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
            ))

        if header.ResultType <> builtins.Unit && not (sequenceDiverges statements) then
            errors.Add(diagnostic "SEM030" tree header.Syntax.Range $"function '{header.Name}' may not return a value")

        if errors.Count > 0 then
            Error(errors |> Seq.toList)
        else
            Ok(
                { FunctionId = header.FunctionId
                  BodyId = header.BodyId
                  Name = header.Name
                  Exported = header.Exported
                  OwnerTypeId = header.OwnerTypeId
                  ConformanceId = header.ConformanceId
                  HasReceiver = header.HasReceiver
                  IsCleanup = header.IsCleanup
                  Pure = header.Pure
                  NoAlloc = header.NoAlloc
                  Relations = header.Relations
                  Parameters = parameters
                  TakeFailureDispositions = []
                  ResultType = header.ResultType
                  FailureType = header.FailureType
                  Body =
                    { ResultType = header.ResultType
                      FailureType = header.FailureType
                      Parameters = parameters
                      Statements = statements }
                  Origin = header.Syntax.Range },
                deferredThunks |> Seq.toList,
                context
            )

    let private bindModuleCore
        (importedTypes: SemanticTypeDefinition list)
        (importedTypeTemplates: SemanticTypeTemplate list)
        (importedTypeApplications: SemanticTypeApplication list)
        (importedFixedArrays: SemanticFixedArray list)
        (importedFunctions: ImportedFunction list)
        (importedTemplates: ImportedGenericFunction list)
        (importedInterfaces: SemanticInterface list)
        (importedConformances: SemanticConformance list)
        (context: SemanticContext)
        (tree: SyntaxTree)
        =
        if not (List.isEmpty tree.Diagnostics) then
            Error(syntaxDiagnostics tree)
        else
            match tree.ModulePath with
            | [] -> Error [ diagnostic "SEM007" tree (TextRange.create 0 0) "module declaration is missing" ]
            | modulePath ->
                let moduleName = modulePath |> List.map _.Text |> String.concat "."
                let moduleId, mutableContext = SemanticContext.addModule context
                let mutable currentContext = mutableContext
                let typeHeaders = ResizeArray<TypeHeader>()
                let interfaceHeaders = ResizeArray<InterfaceHeader>()
                let headers = ResizeArray<FunctionHeader>()
                let errors = ResizeArray<Diagnostic>()

                for syntax in tree.Types do
                    match syntax.Name with
                    | None -> errors.Add(diagnostic "SEM040" tree syntax.Range "type name is missing")
                    | Some name ->
                        if reservedTypeName name.Text then
                            errors.Add(diagnostic "SEM041" tree name.Range $"reserved type '{name.Text}'")

                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next
                        let parameters = ResizeArray<SemanticGenericParameter>()
                        let parameterNames = HashSet<string>(StringComparer.Ordinal)

                        for parameter in syntax.GenericParameters do
                            match parameter with
                            | ConstParameterSyntax(token, _) ->
                                errors.Add(
                                    diagnostic
                                        "SEM081"
                                        tree
                                        token.Range
                                        "const generic parameters require the admitted usize const domain"
                                )
                            | TypeParameterSyntax token when
                                reservedTypeName token.Text || not (parameterNames.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate type parameter '{token.Text}'"
                                )
                            | TypeParameterSyntax token ->
                                let parameterId, next = SemanticContext.addType currentContext
                                currentContext <- next

                                parameters.Add(
                                    { TypeId = parameterId
                                      Name = token.Text }
                                )

                        typeHeaders.Add(
                            { Syntax = syntax
                              TypeId = typeId
                              Name = name.Text
                              Parameters = parameters |> Seq.toList }
                        )

                let duplicateTypes =
                    typeHeaders
                    |> Seq.groupBy _.Name
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)
                    |> Seq.toList

                for name, values in duplicateTypes do
                    errors.Add(
                        diagnostic
                            "SEM041"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate type '{name}'"
                    )

                for syntax in tree.Interfaces do
                    match syntax.Name with
                    | None -> errors.Add(diagnostic "SEM084" tree syntax.Range "interface name is missing")
                    | Some name ->
                        if reservedTypeName name.Text then
                            errors.Add(diagnostic "SEM085" tree name.Range $"reserved interface '{name.Text}'")

                        let interfaceId, next = SemanticContext.addInterface currentContext
                        currentContext <- next
                        let selfTypeId, next = SemanticContext.addType currentContext
                        currentContext <- next
                        let parameters = ResizeArray<SemanticGenericParameter>()
                        let names = HashSet<string>(StringComparer.Ordinal)

                        for parameter in syntax.GenericParameters do
                            match parameter with
                            | ConstParameterSyntax(token, _) ->
                                errors.Add(
                                    diagnostic
                                        "SEM081"
                                        tree
                                        token.Range
                                        "const generic parameters require the admitted usize const domain"
                                )
                            | TypeParameterSyntax token when
                                token.Text = "Self" || reservedTypeName token.Text || not (names.Add token.Text)
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM077"
                                        tree
                                        token.Range
                                        $"invalid or duplicate type parameter '{token.Text}'"
                                )
                            | TypeParameterSyntax token ->
                                let typeId, next = SemanticContext.addType currentContext
                                currentContext <- next
                                parameters.Add { TypeId = typeId; Name = token.Text }

                        interfaceHeaders.Add
                            { Syntax = syntax
                              InterfaceId = interfaceId
                              SelfTypeId = selfTypeId
                              Name = name.Text
                              Parameters = parameters |> Seq.toList }

                let duplicateInterfaces =
                    interfaceHeaders
                    |> Seq.groupBy _.Name
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)

                for name, values in duplicateInterfaces do
                    errors.Add(
                        diagnostic
                            "SEM085"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate interface '{name}'"
                    )

                let uniqueHeaders = typeHeaders |> Seq.distinctBy _.Name |> Seq.toList
                let uniqueInterfaceHeaders = interfaceHeaders |> Seq.distinctBy _.Name |> Seq.toList

                let interfacesByName =
                    ((uniqueInterfaceHeaders
                      |> List.map (fun header ->
                          header.Name,
                          { InterfaceId = header.InterfaceId
                            SelfTypeId = header.SelfTypeId
                            Name = header.Name
                            Parameters = header.Parameters
                            Origin = header.Syntax.Range }))
                     @ (importedInterfaces
                        |> List.map (fun interface' ->
                            interface'.Name,
                            { InterfaceId = interface'.InterfaceId
                              SelfTypeId = interface'.SelfTypeId
                              Name = interface'.Name
                              Parameters = interface'.Parameters
                              Origin = TextRange.create 0 0 })))
                    |> Map.ofList

                let importedTypeHeaders =
                    importedTypeTemplates
                    |> List.map (fun template ->
                        let definition = template.Definition

                        { Syntax =
                            { Attributes = []
                              ExportKeyword = None
                              Kind =
                                match definition.Kind with
                                | StructType -> StructDeclaration
                                | ViewStructType -> ViewStructDeclaration
                                | EnumType -> EnumDeclaration
                                | FlagsEnumType -> FlagsEnumDeclaration
                                | UnionType -> UnionDeclaration
                                | _ -> OpaqueDeclaration
                              Name = None
                              GenericParameters = []
                              Representation = None
                              Fields = []
                              Cases = []
                              Methods = []
                              Range = TextRange.create 0 0 }
                          TypeId = definition.TypeId
                          Name = definition.Name
                          Parameters = template.Parameters })

                let headersByName =
                    (importedTypeHeaders @ uniqueHeaders)
                    |> List.map (fun header -> header.Name, header)
                    |> Map.ofList

                let importedTypesByName =
                    importedTypes
                    |> List.map (fun definition -> definition.Name, definition.TypeId)
                    |> Map.ofList

                for definition in importedTypes do
                    let name = definition.Name

                    if uniqueHeaders |> List.exists (fun header -> header.Name = name) then
                        errors.Add(
                            diagnostic
                                "SEM187"
                                tree
                                (TextRange.create 0 0)
                                $"imported type '{name}' conflicts with a local declaration"
                        )

                for header in importedTypeHeaders do
                    if uniqueHeaders |> List.exists (fun local -> local.Name = header.Name) then
                        errors.Add(
                            diagnostic
                                "SEM187"
                                tree
                                (TextRange.create 0 0)
                                $"imported type '{header.Name}' conflicts with a local declaration"
                        )

                let knownTypes =
                    (uniqueHeaders |> Seq.map (fun header -> header.Name, header.TypeId) |> Map.ofSeq)
                    |> Map.fold (fun state name typeId -> Map.add name typeId state) importedTypesByName

                let builtins = SemanticContext.builtins currentContext
                let applications = ResizeArray<TypeApplicationDraft>()
                let applicationsByKey = Dictionary<TypeId * TypeId list, TypeApplicationDraft>()
                let applicationsById = Dictionary<TypeId, TypeApplicationDraft>()

                let applicationTemplateId =
                    function
                    | DeclaredTemplate template -> template.TypeId
                    | BuiltinTemplate BuiltinBox -> builtins.Box
                    | BuiltinTemplate BuiltinView -> builtins.View
                    | BuiltinTemplate BuiltinMutView -> builtins.MutView
                    | BuiltinTemplate BuiltinSpan -> builtins.Span
                    | BuiltinTemplate BuiltinMutableSpan -> builtins.MutableSpan
                    | BuiltinTemplate BuiltinList -> builtins.List

                for definition in importedTypes do
                    let template, arguments =
                        match definition.Kind with
                        | BoxType argument -> Some(BuiltinTemplate BuiltinBox), [ argument ]
                        | ViewType argument -> Some(BuiltinTemplate BuiltinView), [ argument ]
                        | MutViewType argument -> Some(BuiltinTemplate BuiltinMutView), [ argument ]
                        | SpanType argument -> Some(BuiltinTemplate BuiltinSpan), [ argument ]
                        | MutableSpanType argument -> Some(BuiltinTemplate BuiltinMutableSpan), [ argument ]
                        | ListType argument -> Some(BuiltinTemplate BuiltinList), [ argument ]
                        | _ -> None, []

                    match template with
                    | Some template ->
                        let application =
                            { TypeId = definition.TypeId
                              Template = template
                              Arguments = arguments
                              Imported = true
                              ImportedConcrete = Some true
                              FieldIds = []
                              CaseIds = [] }

                        applicationsByKey.Add((applicationTemplateId template, arguments), application)
                        applicationsById.Add(definition.TypeId, application)
                        applications.Add application
                    | None -> ()

                let importedTypeHeadersById =
                    importedTypeHeaders
                    |> List.map (fun header -> header.TypeId, header)
                    |> Map.ofList

                for imported in importedTypeApplications do
                    match Map.tryFind imported.TemplateTypeId importedTypeHeadersById with
                    | Some template ->
                        let application =
                            { TypeId = imported.TypeId
                              Template = DeclaredTemplate template
                              Arguments = imported.Arguments
                              Imported = true
                              ImportedConcrete = Some imported.Concrete
                              FieldIds = imported.FieldIds
                              CaseIds = imported.CaseIds }

                        applicationsByKey[(template.TypeId, imported.Arguments)] <- application
                        applicationsById[imported.TypeId] <- application
                        applications.Add application
                    | None -> ()

                let splitArguments (tokens: Token list) =
                    let result = ResizeArray<Token list>()
                    let current = ResizeArray<Token>()
                    let mutable depth = 0

                    for token in tokens do
                        match token.Kind with
                        | LeftBracket ->
                            depth <- depth + 1
                            current.Add token
                        | RightBracket ->
                            depth <- depth - 1
                            current.Add token
                        | Comma when depth = 0 ->
                            result.Add(current |> Seq.toList)
                            current.Clear()
                        | _ -> current.Add token

                    result.Add(current |> Seq.toList)
                    result |> Seq.toList

                let rec resolveTokens substitution (tokens: Token list) =
                    match tokens with
                    | [ name ] when name.Kind = Identifier -> resolveName substitution name []
                    | [ owner; dot; associated ] when
                        owner.Kind = Identifier && dot.Kind = Dot && associated.Kind = Identifier
                        ->
                        resolveName
                            substitution
                            { owner with
                                Text = $"{owner.Text}.{associated.Text}" }
                            []
                    | name :: rest when
                        name.Kind = Identifier
                        && rest.Length >= 2
                        && rest.Head.Kind = LeftBracket
                        && rest[rest.Length - 1].Kind = RightBracket
                        ->
                        resolveName substitution name (rest.Tail |> List.take (rest.Length - 2) |> splitArguments)
                    | _ ->
                        let range =
                            tokens
                            |> List.tryHead
                            |> Option.map _.Range
                            |> Option.defaultValue (TextRange.create 0 0)

                        Error(diagnostic "SEM078" tree range "generic argument must be a type")

                and resolveName substitution (name: Token) arguments =
                    match Map.tryFind name.Text substitution, Map.tryFind name.Text headersByName with
                    | Some parameter, _ when arguments.IsEmpty -> Ok parameter
                    | Some _, _ ->
                        Error(diagnostic "SEM075" tree name.Range $"type parameter '{name.Text}' takes no arguments")
                    | None, None when name.Text = "i32" && arguments.IsEmpty -> Ok builtins.I32
                    | None, None when arguments.IsEmpty && importedTypesByName.ContainsKey name.Text ->
                        Ok importedTypesByName[name.Text]
                    | None, None when name.Text = "u8" && arguments.IsEmpty -> Ok builtins.U8
                    | None, None when name.Text = "usize" && arguments.IsEmpty -> Ok builtins.USize
                    | None, None when name.Text = "bool" && arguments.IsEmpty -> Ok builtins.Bool
                    | None, None when name.Text = "Unit" && arguments.IsEmpty -> Ok builtins.Unit
                    | None, None when name.Text = "Allocator" && arguments.IsEmpty -> Ok builtins.Allocator
                    | None, None when name.Text = "AllocError" && arguments.IsEmpty -> Ok builtins.AllocError
                    | None, None when name.Text = "Box" && arguments.Length = 1 ->
                        arguments
                        |> List.map (resolveTokens substitution)
                        |> collectResults
                        |> Result.map (requestBoxApplication name.Range)
                    | None, None when name.Text = "Box" ->
                        Error(diagnostic "SEM076" tree name.Range "type 'Box' expects one argument")
                    | None, None when
                        (name.Text = "View"
                         || name.Text = "MutView"
                         || name.Text = "Span"
                         || name.Text = "MutableSpan"
                         || name.Text = "List")
                        && arguments.Length = 1
                        ->
                        let template =
                            match name.Text with
                            | "View" -> BuiltinView
                            | "MutView" -> BuiltinMutView
                            | "Span" -> BuiltinSpan
                            | "MutableSpan" -> BuiltinMutableSpan
                            | _ -> BuiltinList

                        arguments
                        |> List.map (resolveTokens substitution)
                        |> collectResults
                        |> Result.map (fun values -> requestApplicationCore (BuiltinTemplate template) values)
                    | None, None when
                        name.Text = "View"
                        || name.Text = "MutView"
                        || name.Text = "Span"
                        || name.Text = "MutableSpan"
                        || name.Text = "List"
                        ->
                        Error(diagnostic "SEM076" tree name.Range $"type '{name.Text}' expects one argument")
                    | None, None -> Error(diagnostic "SEM010" tree name.Range $"unknown type '{name.Text}'")
                    | None, Some header when header.Parameters.IsEmpty && arguments.IsEmpty -> Ok header.TypeId
                    | None, Some header when header.Parameters.IsEmpty ->
                        Error(diagnostic "SEM075" tree name.Range $"type '{name.Text}' is not generic")
                    | None, Some header when header.Parameters.Length <> arguments.Length ->
                        Error(
                            diagnostic
                                "SEM076"
                                tree
                                name.Range
                                $"type '{name.Text}' expects {header.Parameters.Length} arguments, found {arguments.Length}"
                        )
                    | None, Some header ->
                        arguments
                        |> List.map (resolveTokens substitution)
                        |> collectResults
                        |> Result.map (requestApplication header)

                and requestBoxApplication range arguments =
                    requestApplicationCore (BuiltinTemplate BuiltinBox) arguments

                and requestApplication header arguments =
                    requestApplicationCore (DeclaredTemplate header) arguments

                and requestApplicationCore template arguments =
                    if List.contains builtins.Allocator arguments then
                        errors.Add(
                            diagnostic
                                "SEM148"
                                tree
                                (TextRange.create 0 0)
                                "Allocator cannot be stored in a generic type"
                        )

                    if
                        match template with
                        | BuiltinTemplate _ -> false
                        | DeclaredTemplate _ ->
                            arguments
                            |> List.exists (fun typeId ->
                                match applicationsById.TryGetValue typeId with
                                | true, { Template = BuiltinTemplate BuiltinBox } -> true
                                | _ -> false)
                    then
                        errors.Add(
                            diagnostic
                                "SEM150"
                                tree
                                (match template with
                                 | DeclaredTemplate template -> template.Syntax.Range
                                 | BuiltinTemplate _ -> TextRange.create 0 0)
                                "Box cannot be used as a generic type argument before owner provenance"
                        )

                    let templateId = applicationTemplateId template

                    match applicationsByKey.TryGetValue((templateId, arguments)) with
                    | true, application -> application.TypeId
                    | _ ->
                        let typeId, next = SemanticContext.addType currentContext
                        currentContext <- next

                        let application =
                            { TypeId = typeId
                              Template = template
                              Arguments = arguments
                              Imported = false
                              ImportedConcrete = None
                              FieldIds = []
                              CaseIds = [] }

                        applications.Add application
                        applicationsByKey.Add((templateId, arguments), application)
                        applicationsById.Add(typeId, application)
                        typeId

                and collectResults values =
                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        Ok(
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)
                        )

                let resolveType (substitution: Map<string, TypeId>) (syntax: TypeSyntax option) =
                    match syntax with
                    | None -> Ok builtins.Unit
                    | Some syntax ->
                        match syntax.Boundary, syntax.Name, syntax.Associated with
                        | OpaqueInterfaceSyntax, _, _ ->
                            Error(
                                diagnostic
                                    "SEM179"
                                    tree
                                    syntax.Range
                                    "opaque interface type is admitted only at a verified static return boundary"
                            )
                        | ErasedInterfaceSyntax, _, _ ->
                            Error(
                                diagnostic
                                    "SEM180"
                                    tree
                                    syntax.Range
                                    "erased interface type requires a verified runtime dispatch representation"
                            )
                        | NamedTypeSyntax, None, _ -> Error(diagnostic "SEM009" tree syntax.Range "type is missing")
                        | NamedTypeSyntax, Some name, Some associated when syntax.Arguments.IsEmpty ->
                            match Map.tryFind $"{name.Text}.{associated.Text}" substitution with
                            | Some typeId -> Ok typeId
                            | None ->
                                Error(
                                    diagnostic
                                        "SEM103"
                                        tree
                                        syntax.Range
                                        $"associated type '{name.Text}.{associated.Text}' cannot be normalized"
                                )
                        | NamedTypeSyntax, Some _, Some _ ->
                            Error(
                                diagnostic
                                    "SEM104"
                                    tree
                                    syntax.Range
                                    "associated constructor application is not implemented"
                            )
                        | NamedTypeSyntax, Some name, None ->
                            resolveName substitution name (syntax.Arguments |> List.map _.Tokens)

                let definitionFor (header: TypeHeader) =
                    let substitution =
                        header.Parameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    let fields = ResizeArray<SemanticField>()
                    let cases = ResizeArray<SemanticCase>()
                    let seen = HashSet<string>(StringComparer.Ordinal)

                    if header.Syntax.Kind = FlagsEnumDeclaration then
                        errors.Add(
                            diagnostic
                                "SEM067"
                                tree
                                header.Syntax.Range
                                "flags enum requires unsigned bit-value semantics not yet admitted"
                        )

                    if header.Syntax.Kind = OpaqueDeclaration then
                        if not header.Parameters.IsEmpty then
                            errors.Add(
                                diagnostic
                                    "SEM190"
                                    tree
                                    header.Syntax.Range
                                    "generic opaque representations require representation substitution"
                            )

                        match header.Syntax.Representation with
                        | None ->
                            errors.Add(
                                diagnostic
                                    "SEM177"
                                    tree
                                    header.Syntax.Range
                                    "representationless opaque types require a compiler primitive owner"
                            )
                        | Some representation when representation.Boundary <> NamedTypeSyntax ->
                            errors.Add(
                                diagnostic
                                    "SEM178"
                                    tree
                                    representation.Range
                                    "opaque representation must be a named type"
                            )
                        | Some representation ->
                            match resolveType substitution (Some representation) with
                            | Error problem -> errors.Add problem
                            | Ok type' ->
                                let fieldId, next = SemanticContext.addField currentContext
                                currentContext <- next

                                fields.Add
                                    { FieldId = fieldId
                                      Name = "<representation>"
                                      Type = type'
                                      Origin = representation.Range }

                    for field in header.Syntax.Fields do
                        match field.Name, resolveType substitution (Some field.Type) with
                        | None, _ -> errors.Add(diagnostic "SEM042" tree field.Range "field name is missing")
                        | _, Error problem -> errors.Add problem
                        | Some name, Ok _ when not (seen.Add name.Text) ->
                            errors.Add(diagnostic "SEM043" tree name.Range $"duplicate field '{name.Text}'")
                        | Some name, Ok type' ->
                            let fieldId, next = SemanticContext.addField currentContext
                            currentContext <- next

                            fields.Add
                                { FieldId = fieldId
                                  Name = name.Text
                                  Type = type'
                                  Origin = field.Range }

                    let seenCases = HashSet<string>(StringComparer.Ordinal)

                    for case in header.Syntax.Cases do
                        match case.Name with
                        | None -> errors.Add(diagnostic "SEM045" tree case.Range "case name is missing")
                        | Some name when not (seenCases.Add name.Text) ->
                            errors.Add(diagnostic "SEM046" tree name.Range $"duplicate case '{name.Text}'")
                        | Some name ->
                            let caseId, next = SemanticContext.addCase currentContext
                            currentContext <- next
                            let payload = ResizeArray<SemanticField>()

                            if header.Syntax.Kind <> UnionDeclaration && not case.Payload.IsEmpty then
                                errors.Add(diagnostic "SEM068" tree case.Range "only union cases may carry payloads")

                            for index, syntax in
                                (if header.Syntax.Kind = UnionDeclaration then
                                     case.Payload
                                 else
                                     [])
                                |> List.indexed do
                                match resolveType substitution (Some syntax) with
                                | Error problem -> errors.Add problem
                                | Ok type' ->
                                    let fieldId, next = SemanticContext.addField currentContext
                                    currentContext <- next

                                    payload.Add
                                        { FieldId = fieldId
                                          Name = $"Item{index + 1}"
                                          Type = type'
                                          Origin = syntax.Range }

                            cases.Add
                                { CaseId = caseId
                                  Name = name.Text
                                  Fields = payload |> Seq.toList
                                  Origin = case.Range }

                    { TypeId = header.TypeId
                      Name = header.Name
                      Exported = header.Syntax.ExportKeyword.IsSome
                      MoveOnlyRoot =
                        header.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "move_only")
                      MustDropRoot =
                        header.Syntax.Attributes
                        |> List.exists (fun attribute -> attribute.Text = "must_drop")
                      Kind =
                        match header.Syntax.Kind with
                        | StructDeclaration -> StructType
                        | ViewStructDeclaration -> ViewStructType
                        | EnumDeclaration -> EnumType
                        | FlagsEnumDeclaration -> FlagsEnumType
                        | UnionDeclaration -> UnionType
                        | OpaqueDeclaration ->
                            match fields |> Seq.tryHead with
                            | Some field -> OpaqueType field.Type
                            | None -> OpaqueType builtins.Unit
                      Fields = fields |> Seq.toList
                      Cases = cases |> Seq.toList
                      Origin = header.Syntax.Range }

                let allDefinitions =
                    uniqueHeaders |> List.map (fun header -> header, definitionFor header)

                let definitionsById =
                    allDefinitions
                    |> List.map (fun (_, definition) -> definition.TypeId, definition)
                    |> Map.ofList

                let rec substituteBoundaryType substitution typeId =
                    match Map.tryFind typeId substitution with
                    | Some replacement -> replacement
                    | None ->
                        match applicationsById.TryGetValue typeId with
                        | true, application ->
                            application.Arguments
                            |> List.map (substituteBoundaryType substitution)
                            |> requestApplicationCore application.Template
                        | _ -> typeId

                let rec validateBoundaryPath typeId path =
                    match path with
                    | [] -> true
                    | name :: rest ->
                        let definition, substitution =
                            match applicationsById.TryGetValue typeId with
                            | true,
                              { Template = DeclaredTemplate template
                                Arguments = arguments } ->
                                Map.tryFind template.TypeId definitionsById,
                                List.zip (template.Parameters |> List.map _.TypeId) arguments |> Map.ofList
                            | _ -> Map.tryFind typeId definitionsById, Map.empty

                        match definition with
                        | Some definition when definition.Kind = StructType || definition.Kind = ViewStructType ->
                            definition.Fields
                            |> List.tryFind (fun field -> field.Name = name)
                            |> Option.exists (fun field ->
                                validateBoundaryPath (substituteBoundaryType substitution field.Type) rest)
                        | Some definition when definition.Kind = UnionType || definition.Kind = EnumType ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.Name = name)
                            |> Option.exists (fun case ->
                                match rest with
                                | [] -> true
                                | fieldName :: fieldRest ->
                                    case.Fields
                                    |> List.tryFind (fun field -> field.Name = fieldName)
                                    |> Option.exists (fun field ->
                                        validateBoundaryPath
                                            (substituteBoundaryType substitution field.Type)
                                            fieldRest))
                        | _ -> false

                let ordinaryTypes =
                    (importedTypes
                     |> List.filter (fun definition ->
                         importedTypeTemplates
                         |> List.exists (fun template -> template.Definition.TypeId = definition.TypeId)
                         |> not))
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then Some definition else None))

                let templates =
                    importedTypeTemplates
                    @ (allDefinitions
                       |> List.choose (fun (header, definition) ->
                           if header.Parameters.IsEmpty then
                               None
                           else
                               Some
                                   { Definition = definition
                                     Parameters = header.Parameters }))

                let templateDefinitions =
                    templates
                    |> List.map (fun template -> template.Definition.TypeId, template.Definition)
                    |> Map.ofList

                let resolveInterfaceType substitution (syntax: TypeSyntax) =
                    match syntax.Boundary, syntax.Name with
                    | OpaqueInterfaceSyntax, _
                    | ErasedInterfaceSyntax, _ ->
                        Error(
                            diagnostic
                                "SEM181"
                                tree
                                syntax.Range
                                "interface constraints use a named interface without an opaque or erased boundary"
                        )
                    | NamedTypeSyntax, None -> Error(diagnostic "SEM086" tree syntax.Range "interface name is missing")
                    | NamedTypeSyntax, Some name ->
                        match Map.tryFind name.Text interfacesByName with
                        | None -> Error(diagnostic "SEM086" tree name.Range $"unknown interface '{name.Text}'")
                        | Some header when header.Parameters.Length <> syntax.Arguments.Length ->
                            Error(
                                diagnostic
                                    "SEM087"
                                    tree
                                    name.Range
                                    $"interface '{name.Text}' expects {header.Parameters.Length} arguments, found {syntax.Arguments.Length}"
                            )
                        | Some header ->
                            syntax.Arguments
                            |> List.map (_.Tokens >> resolveTokens substitution)
                            |> collectResults
                            |> Result.bind (fun arguments ->
                                if List.contains builtins.Allocator arguments then
                                    Error(
                                        diagnostic
                                            "SEM148"
                                            tree
                                            syntax.Range
                                            "Allocator cannot be used as a generic interface argument"
                                    )
                                else
                                    Ok(header, arguments))

                let resolveConstraints (substitution: Map<string, TypeId>) (constraints: ConstraintSyntax list) =
                    let values =
                        constraints
                        |> List.collect (fun constraint' ->
                            constraint'.Interfaces
                            |> List.map (fun interfaceSyntax ->
                                match
                                    resolveType substitution (Some constraint'.Subject),
                                    resolveInterfaceType substitution interfaceSyntax
                                with
                                | Ok subject, Ok(interface', arguments) ->
                                    Ok
                                        { Subject = subject
                                          InterfaceId = interface'.InterfaceId
                                          Arguments = arguments }
                                | Error problem, _
                                | _, Error problem -> Error problem))

                    match
                        values
                        |> List.tryPick (function
                            | Error problem -> Some problem
                            | Ok _ -> None)
                    with
                    | Some problem -> Error problem
                    | None ->
                        Ok(
                            values
                            |> List.choose (function
                                | Ok value -> Some value
                                | Error _ -> None)
                        )

                let bindConst typeId syntax =
                    match syntax with
                    | IntegerExpression token when typeId = builtins.I32 ->
                        match Int32.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, value ->
                            Ok
                                { Kind = BoundInt32Constant value
                                  Type = typeId
                                  Origin = token.Range }
                        | _ -> Error(diagnostic "SEM006" tree token.Range "integer literal is outside i32 range")
                    | IntegerExpression token when typeId = builtins.U8 || typeId = builtins.USize ->
                        match UInt64.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture) with
                        | true, value when typeId = builtins.USize || value <= uint64 Byte.MaxValue ->
                            Ok
                                { Kind = BoundUnsignedConstant value
                                  Type = typeId
                                  Origin = token.Range }
                        | _ ->
                            let name = if typeId = builtins.U8 then "u8" else "usize"

                            Error(diagnostic "SEM006" tree token.Range $"integer literal is outside {name} range")
                    | BooleanExpression(token, value) when typeId = builtins.Bool ->
                        Ok
                            { Kind = BoundBooleanConstant value
                              Type = typeId
                              Origin = token.Range }
                    | _ ->
                        Error(
                            diagnostic
                                "SEM088"
                                tree
                                (expressionRange syntax)
                                "associated const default must be a matching primitive constant"
                        )

                let semanticInterfaces = ResizeArray<SemanticInterface>(importedInterfaces)

                for header in uniqueInterfaceHeaders do
                    if
                        not header.Parameters.IsEmpty
                        && not (
                            (header.Name = "From" || header.Name = "Discharge")
                            && header.Parameters.Length = 1
                        )
                    then
                        errors.Add(
                            diagnostic
                                "SEM108"
                                tree
                                header.Syntax.Range
                                "generic interfaces are not admitted by the named-static checkpoint"
                        )

                    let baseSubstitution =
                        ("Self", header.SelfTypeId)
                        :: (header.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId))
                        |> Map.ofList

                    let mutable interfaceSubstitution = baseSubstitution
                    let associatedTypes = ResizeArray<string * TypeId * TypeId option>()
                    let associatedConsts = ResizeArray<string * TypeId * BoundExpression option>()
                    let associatedRelations = ResizeArray<string * AssociatedRelationValue>()
                    let methods = ResizeArray<SemanticInterfaceMethod>()
                    let memberNames = HashSet<string>(StringComparer.Ordinal)

                    for associated in header.Syntax.AssociatedTypes do
                        match associated.Name with
                        | None ->
                            errors.Add(diagnostic "SEM089" tree associated.Range "associated type name is missing")
                        | Some name when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name ->
                            let associatedTypeId, next = SemanticContext.addType currentContext
                            currentContext <- next
                            interfaceSubstitution <- Map.add $"Self.{name.Text}" associatedTypeId interfaceSubstitution

                            let value =
                                associated.Value
                                |> Option.map (fun syntax -> resolveType interfaceSubstitution (Some syntax))

                            match value with
                            | Some(Error problem) -> errors.Add problem
                            | _ ->
                                associatedTypes.Add(name.Text, associatedTypeId, value |> Option.bind Result.toOption)

                    for associated in header.Syntax.AssociatedConsts do
                        match associated.Name, resolveType interfaceSubstitution (Some associated.Type) with
                        | None, _ ->
                            errors.Add(diagnostic "SEM091" tree associated.Range "associated const name is missing")
                        | _, Error problem -> errors.Add problem
                        | Some name, Ok _ when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name, Ok typeId ->
                            let value = associated.Value |> Option.map (bindConst typeId)

                            match value with
                            | Some(Error problem) -> errors.Add problem
                            | _ -> associatedConsts.Add(name.Text, typeId, value |> Option.bind Result.toOption)

                    for associated in header.Syntax.AssociatedRelations do
                        match associated.Name with
                        | None ->
                            errors.Add(diagnostic "SEM197" tree associated.Range "associated relation name is missing")
                        | Some name when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name ->
                            match bindRelationDescriptor associated.Descriptor with
                            | Ok descriptor -> associatedRelations.Add(name.Text, descriptor)
                            | Error message -> errors.Add(diagnostic "SEM198" tree associated.Range message)

                    for syntax in header.Syntax.Methods do
                        for attribute in syntax.Attributes do
                            errors.Add(
                                diagnostic
                                    (if attribute.Text = "cleanup" then "SEM161" else "SEM156")
                                    tree
                                    attribute.Range
                                    (if attribute.Text = "cleanup" then
                                         "@cleanup requires an inherent method"
                                     else
                                         $"unsupported attribute '@{attribute.Text}'")
                            )

                        if not syntax.DeclarationOnly then
                            errors.Add(
                                diagnostic
                                    "SEM109"
                                    tree
                                    syntax.Range
                                    "interface default bodies are not admitted by the named-static checkpoint"
                            )

                        if not syntax.GenericParameters.IsEmpty then
                            errors.Add(
                                diagnostic
                                    "SEM110"
                                    tree
                                    syntax.Range
                                    "generic interface methods are not admitted by the named-static checkpoint"
                            )

                        if not syntax.Constraints.IsEmpty then
                            errors.Add(
                                diagnostic
                                    "SEM116"
                                    tree
                                    syntax.Range
                                    "interface method prerequisites are not admitted by the named-static checkpoint"
                            )

                        match syntax.Name with
                        | None -> errors.Add(diagnostic "SEM092" tree syntax.Range "interface function name is missing")
                        | Some name when not (memberNames.Add name.Text) ->
                            errors.Add(diagnostic "SEM090" tree name.Range $"duplicate interface member '{name.Text}'")
                        | Some name ->
                            let parameters = ResizeArray<SemanticGenericParameter>()
                            let names = HashSet<string>(StringComparer.Ordinal)

                            for parameter in syntax.GenericParameters do
                                match parameter with
                                | ConstParameterSyntax(token, _) ->
                                    errors.Add(
                                        diagnostic
                                            "SEM081"
                                            tree
                                            token.Range
                                            "const generic parameters require the admitted usize const domain"
                                    )
                                | TypeParameterSyntax token when
                                    not (names.Add token.Text) || interfaceSubstitution.ContainsKey token.Text
                                    ->
                                    errors.Add(
                                        diagnostic
                                            "SEM077"
                                            tree
                                            token.Range
                                            $"invalid or duplicate type parameter '{token.Text}'"
                                    )
                                | TypeParameterSyntax token ->
                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next
                                    parameters.Add { TypeId = typeId; Name = token.Text }

                            let parameters = parameters |> Seq.toList

                            let substitution =
                                parameters
                                |> List.fold
                                    (fun state parameter -> Map.add parameter.Name parameter.TypeId state)
                                    interfaceSubstitution

                            let receiverTypes =
                                syntax.Receiver
                                |> Option.map (fun _ -> [ Ok header.SelfTypeId ])
                                |> Option.defaultValue []

                            let parameterTypes =
                                receiverTypes
                                @ (syntax.Parameters
                                   |> List.map (fun parameter -> resolveType substitution (Some parameter.Type)))

                            let resultType = resolveType substitution syntax.ReturnType

                            let failureType =
                                syntax.FailureType
                                |> Option.map (fun syntax -> resolveType substitution (Some syntax))

                            syntax.Parameters
                            |> List.tryFind (fun parameter -> parameter.IsUsing && parameter.Mode <> Look)
                            |> Option.iter (fun parameter ->
                                errors.Add(
                                    diagnostic "SEM146" tree parameter.Range "using parameter must use Look authority"
                                ))

                            match collectResults parameterTypes, resultType, failureType with
                            | Error problem, _, _
                            | _, Error problem, _
                            | _, _, Some(Error problem) -> errors.Add problem
                            | Ok parameterTypes, Ok resultType, failureType ->
                                let explicitParameterTypes =
                                    if syntax.Receiver.IsSome then
                                        parameterTypes.Tail
                                    else
                                        parameterTypes

                                if
                                    List.zip explicitParameterTypes syntax.Parameters
                                    |> List.exists (fun (typeId, parameter) ->
                                        typeId = builtins.Allocator
                                        && (not parameter.IsUsing || parameter.Mode <> Look))
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM148"
                                            tree
                                            syntax.Range
                                            "Allocator parameters require using Look authority"
                                    )

                                if
                                    List.zip explicitParameterTypes syntax.Parameters
                                    |> List.exists (fun (typeId, parameter) ->
                                        parameter.Mode <> Take
                                        && (match applicationsById.TryGetValue typeId with
                                            | true, { Template = BuiltinTemplate BuiltinBox } -> true
                                            | _ -> false))
                                then
                                    errors.Add(
                                        diagnostic "SEM153" tree syntax.Range "Box parameters require Take authority"
                                    )

                                if
                                    resultType = builtins.Allocator
                                    || failureType |> Option.bind Result.toOption = Some builtins.Allocator
                                then
                                    errors.Add(
                                        diagnostic "SEM148" tree syntax.Range "Allocator cannot be returned or failed"
                                    )

                                if
                                    failureType
                                    |> Option.bind Result.toOption
                                    |> Option.exists (fun typeId ->
                                        match applicationsById.TryGetValue typeId with
                                        | true, { Template = BuiltinTemplate BuiltinBox } -> true
                                        | _ -> false)
                                then
                                    errors.Add(
                                        diagnostic
                                            "SEM153"
                                            tree
                                            syntax.Range
                                            "Box failure type requires owner provenance"
                                    )

                                let functionId, next = SemanticContext.addFunction currentContext
                                currentContext <- next

                                let effects = bindEffectNames syntax.Effects

                                let pureEffect, noAlloc = effects.Contains "pure", effects.Contains "noalloc"
                                let noPanic, noTrap = effects.Contains "no_panic", effects.Contains "no_trap"

                                let validatePath root path =
                                    let typeId =
                                        match root with
                                        | ReceiverRoot ->
                                            if syntax.Receiver.IsSome then
                                                Some header.SelfTypeId
                                            else
                                                None
                                        | ParameterRoot index -> explicitParameterTypes |> List.tryItem index
                                        | ResultRoot -> Some resultType

                                    typeId |> Option.exists (fun typeId -> validateBoundaryPath typeId path)

                                let relations, relationApplications =
                                    match
                                        bindFunctionRelations
                                            syntax.Receiver
                                            syntax.Parameters
                                            validatePath
                                            (fun name ->
                                                associatedRelations |> Seq.tryFind (fst >> (=) name) |> Option.map snd)
                                            syntax.Effects
                                    with
                                    | Ok value -> value
                                    | Error message ->
                                        errors.Add(diagnostic "SEM201" tree syntax.Range message)
                                        RelationDescriptor.independent, []

                                if (pureEffect && not noAlloc) || noPanic <> noTrap || (noPanic && not noAlloc) then
                                    errors.Add(
                                        diagnostic
                                            "SEM196"
                                            tree
                                            syntax.Range
                                            "pure requires noalloc; no_panic/no_trap require noalloc and must be paired"
                                    )

                                methods.Add
                                    { FunctionId = functionId
                                      Name = name.Text
                                      HasReceiver = syntax.Receiver.IsSome
                                      GenericParameters = parameters
                                      ParameterNames =
                                        (syntax.Receiver |> Option.map (fun _ -> [ "self" ]) |> Option.defaultValue [])
                                        @ (syntax.Parameters
                                           |> List.map (fun parameter ->
                                               parameter.Name |> Option.map _.Text |> Option.defaultValue ""))
                                      ParameterUsings =
                                        (syntax.Receiver |> Option.map (fun _ -> [ false ]) |> Option.defaultValue [])
                                        @ (syntax.Parameters |> List.map _.IsUsing)
                                      ParameterModes =
                                        (syntax.Receiver |> Option.map List.singleton |> Option.defaultValue [])
                                        @ (syntax.Parameters |> List.map _.Mode)
                                      ParameterTypes = parameterTypes
                                      TakeFailureDispositions = []
                                      ResultType = resultType
                                      FailureType = failureType |> Option.bind Result.toOption
                                      Pure = effects.Contains "pure"
                                      NoAlloc = effects.Contains "noalloc"
                                      NoPanic = effects.Contains "no_panic"
                                      NoTrap = effects.Contains "no_trap"
                                      Relations = relations
                                      RelationApplications = relationApplications
                                      HasDefault = not syntax.DeclarationOnly }

                    match resolveConstraints interfaceSubstitution header.Syntax.Constraints with
                    | Error problem -> errors.Add problem
                    | Ok constraints ->
                        semanticInterfaces.Add
                            { InterfaceId = header.InterfaceId
                              SelfTypeId = header.SelfTypeId
                              Name = header.Name
                              Exported = header.Syntax.ExportKeyword.IsSome
                              Parameters = header.Parameters
                              Constraints = constraints
                              AssociatedTypes = associatedTypes |> Seq.toList
                              AssociatedConsts = associatedConsts |> Seq.toList
                              AssociatedRelations = associatedRelations |> Seq.toList
                              Methods = methods |> Seq.toList }

                let semanticInterfacesById =
                    semanticInterfaces
                    |> Seq.map (fun interface' -> interface'.InterfaceId, interface')
                    |> Map.ofSeq

                let opaqueDrafts = Dictionary<TypeId, OpaqueInterfaceDraft>()
                let erasedDrafts = Dictionary<TypeId, ErasedInterfaceDraft>()
                let erasedByContract = Dictionary<InterfaceId * TypeId list, ErasedInterfaceDraft>()

                let resolveClosedType syntax = resolveType Map.empty syntax

                let pendingFunctionApplications =
                    ResizeArray<Map<string, TypeId> * ExpressionSyntax>()

                let functionDeclarations =
                    (tree.Functions |> List.map (fun syntax -> None, syntax))
                    @ (uniqueHeaders
                       |> List.collect (fun owner ->
                           owner.Syntax.Methods |> List.map (fun syntax -> Some owner, syntax)))

                for owner, syntax in functionDeclarations do
                    let parameters = ResizeArray<SemanticGenericParameter>()
                    let names = HashSet<string>(StringComparer.Ordinal)

                    if
                        (syntax.Attributes |> List.exists (fun attribute -> attribute.Text = "cleanup"))
                        && not syntax.GenericParameters.IsEmpty
                    then
                        errors.Add(
                            diagnostic
                                "SEM159"
                                tree
                                syntax.Range
                                "cleanup cannot declare method-local generic parameters"
                        )

                    owner
                    |> Option.iter (fun owner ->
                        for parameter in owner.Parameters do
                            names.Add parameter.Name |> ignore)

                    for parameter in syntax.GenericParameters do
                        match parameter with
                        | ConstParameterSyntax(token, _) ->
                            errors.Add(
                                diagnostic
                                    "SEM081"
                                    tree
                                    token.Range
                                    "const generic parameters require the admitted usize const domain"
                            )
                        | TypeParameterSyntax token when reservedTypeName token.Text || not (names.Add token.Text) ->
                            errors.Add(
                                diagnostic
                                    "SEM077"
                                    tree
                                    token.Range
                                    $"invalid or duplicate type parameter '{token.Text}'"
                            )
                        | TypeParameterSyntax token ->
                            let typeId, next = SemanticContext.addType currentContext
                            currentContext <- next
                            parameters.Add { TypeId = typeId; Name = token.Text }

                    let parameters =
                        (owner |> Option.map _.Parameters |> Option.defaultValue [])
                        @ (parameters |> Seq.toList)

                    let ownerTypeId =
                        owner
                        |> Option.map (fun owner ->
                            if owner.Parameters.IsEmpty then
                                owner.TypeId
                            else
                                requestApplicationCore (DeclaredTemplate owner) (owner.Parameters |> List.map _.TypeId))

                    let substitution =
                        parameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    let substitution =
                        owner
                        |> Option.bind (fun _ -> ownerTypeId)
                        |> Option.map (fun ownerType -> Map.add "Self" ownerType substitution)
                        |> Option.defaultValue substitution

                    let allocate () =
                        let functionId, next = SemanticContext.addFunction currentContext
                        currentContext <- next
                        let bodyId, next = SemanticContext.addBody currentContext
                        currentContext <- next
                        functionId, bodyId

                    if syntax.DeclarationOnly then
                        errors.Add(diagnostic "SEM093" tree syntax.Range "only interface functions may omit a body")

                    syntax.FailureType
                    |> Option.filter (fun type' -> type'.Boundary = ErasedInterfaceSyntax)
                    |> Option.iter (fun type' ->
                        errors.Add(
                            diagnostic "SEM180" tree type'.Range "erased interface cannot be a typed failure payload"
                        ))

                    let resolveResultType syntax =
                        match syntax with
                        | Some { Boundary = OpaqueInterfaceSyntax } as boundary ->
                            if not parameters.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM182"
                                        tree
                                        boundary.Value.Range
                                        "generic opaque interface returns require projected generic capsules"
                                )
                            else
                                resolveInterfaceType
                                    substitution
                                    { boundary.Value with
                                        Boundary = NamedTypeSyntax }
                                |> Result.bind (fun (interface', arguments) ->
                                    let semanticInterface = semanticInterfacesById[interface'.InterfaceId]

                                    if
                                        not semanticInterface.AssociatedTypes.IsEmpty
                                        || not semanticInterface.AssociatedConsts.IsEmpty
                                    then
                                        Error(
                                            diagnostic
                                                "SEM188"
                                                tree
                                                boundary.Value.Range
                                                "opaque associated contracts require projected normalization"
                                        )
                                    else
                                        let typeId, next = SemanticContext.addType currentContext
                                        currentContext <- next

                                        opaqueDrafts.Add(
                                            typeId,
                                            { TypeId = typeId
                                              Interface = interface'
                                              InterfaceArguments = arguments
                                              FunctionId = None
                                              ImplementerTypeId = None }
                                        )

                                        Ok typeId)
                        | Some { Boundary = ErasedInterfaceSyntax } ->
                            Error(
                                diagnostic
                                    "SEM180"
                                    tree
                                    syntax.Value.Range
                                    "erased interface type requires a verified runtime dispatch representation"
                            )
                        | _ -> resolveType substitution syntax

                    let resolveParameterType syntax =
                        match syntax with
                        | Some { Boundary = ErasedInterfaceSyntax } as boundary ->
                            if not parameters.IsEmpty then
                                Error(
                                    diagnostic
                                        "SEM192"
                                        tree
                                        boundary.Value.Range
                                        "generic erased parameters require projected dispatch capsules"
                                )
                            else
                                resolveInterfaceType
                                    substitution
                                    { boundary.Value with
                                        Boundary = NamedTypeSyntax }
                                |> Result.bind (fun (interfaceHeader, arguments) ->
                                    let interface' = semanticInterfacesById[interfaceHeader.InterfaceId]

                                    let rec containsSelf visiting typeId =
                                        if typeId = interface'.SelfTypeId then
                                            true
                                        elif Set.contains typeId visiting then
                                            false
                                        else
                                            match applicationsById.TryGetValue typeId with
                                            | true, application ->
                                                application.Arguments
                                                |> List.exists (containsSelf (Set.add typeId visiting))
                                            | _ -> false

                                    let supported =
                                        interface'.Parameters.IsEmpty
                                        && interface'.Constraints.IsEmpty
                                        && interface'.AssociatedTypes.IsEmpty
                                        && interface'.AssociatedConsts.IsEmpty
                                        && interface'.Methods.Length = 1
                                        && (interface'.Methods
                                            |> List.forall (fun method' ->
                                                method'.GenericParameters.IsEmpty
                                                && method'.FailureType.IsNone
                                                && method'.Pure
                                                && method'.NoAlloc
                                                && method'.NoPanic
                                                && method'.NoTrap
                                                && not method'.ParameterModes.IsEmpty
                                                && method'.ParameterModes.Head = Look
                                                && method'.ParameterTypes.Head = interface'.SelfTypeId
                                                && not (containsSelf Set.empty method'.ResultType)
                                                && (method'.ParameterTypes.Tail
                                                    |> List.forall (containsSelf Set.empty >> not))))

                                    if not supported then
                                        Error(
                                            diagnostic
                                                "SEM193"
                                                tree
                                                boundary.Value.Range
                                                "erased interface requires scoped pure/noalloc/no_panic/no_trap Look dispatch without associated contracts"
                                        )
                                    else
                                        let key = interfaceHeader.InterfaceId, arguments

                                        match erasedByContract.TryGetValue key with
                                        | true, draft -> Ok draft.TypeId
                                        | _ ->
                                            let typeId, next = SemanticContext.addType currentContext
                                            currentContext <- next

                                            let draft =
                                                { TypeId = typeId
                                                  Interface = interfaceHeader
                                                  InterfaceArguments = arguments }

                                            erasedDrafts.Add(typeId, draft)
                                            erasedByContract.Add(key, draft)
                                            Ok typeId)
                        | _ -> resolveType substitution syntax

                    match resolveConstraints substitution syntax.Constraints with
                    | Error problem -> errors.Add problem
                    | Ok constraints ->
                        match
                            bindHeader
                                tree
                                ownerTypeId
                                None
                                parameters
                                constraints
                                resolveParameterType
                                resolveResultType
                                validateBoundaryPath
                                allocate
                                syntax
                        with
                        | Ok header ->
                            headers.Add header

                            match opaqueDrafts.TryGetValue header.ResultType with
                            | true, draft -> draft.FunctionId <- Some header.FunctionId
                            | _ -> ()
                        | Error problem -> errors.Add problem

                let rec discoverExpression substitution expression =
                    match expression with
                    | BracketExpression(NameExpression name, arguments, _) ->
                        resolveName substitution name (arguments |> List.map _.Tokens) |> ignore
                    | UnaryExpression(_, operand, _)
                    | FailExpression(operand, _)
                    | AttemptExpression(operand, _)
                    | TryExpression(operand, _)
                    | LabeledExpression(_, operand, _) -> discoverExpression substitution operand
                    | BinaryExpression(left, _, right, _) ->
                        discoverExpression substitution left
                        discoverExpression substitution right
                    | CallExpression(target, arguments, _) ->
                        match target with
                        | BracketExpression(NameExpression _, _, _) ->
                            pendingFunctionApplications.Add(substitution, target)
                        | _ -> ()

                        discoverExpression substitution target
                        arguments |> List.iter (discoverExpression substitution)
                    | MemberExpression(receiver, _, _) -> discoverExpression substitution receiver
                    | ProductExpression(target, fields, _) ->
                        discoverExpression substitution target
                        fields |> List.iter (snd >> discoverExpression substitution)
                    | MatchExpression(subject, arms, _) ->
                        discoverExpression substitution subject

                        arms
                        |> List.iter (fun arm ->
                            arm.Condition |> Option.iter (discoverExpression substitution)
                            discoverExpression substitution arm.Value)
                    | CatchExpression(subject, arms, _) ->
                        discoverExpression substitution subject

                        arms
                        |> List.iter (fun arm ->
                            arm.Condition |> Option.iter (discoverExpression substitution)
                            discoverExpression substitution arm.Value)
                    | IsExpression(subject, _, _) -> discoverExpression substitution subject
                    | _ -> ()

                let rec discoverStatement substitution statement =
                    match statement with
                    | BindingStatement(_, _, annotation, value, _) ->
                        annotation
                        |> Option.iter (fun syntax -> resolveType substitution (Some syntax) |> ignore)

                        discoverExpression substitution value
                    | UseStatement(_, value, _) -> discoverExpression substitution value
                    | AssignmentStatement(_, value, _)
                    | ExpressionStatement(value, _)
                    | ReturnStatement(Some value, _) -> discoverExpression substitution value
                    | FieldAssignmentStatement(target, value, _) ->
                        discoverExpression substitution target
                        discoverExpression substitution value
                    | IfStatement(condition, yes, no, _) ->
                        discoverExpression substitution condition
                        yes |> List.iter (discoverStatement substitution)
                        no |> List.iter (discoverStatement substitution)
                    | WhileStatement(condition, body, _) ->
                        discoverExpression substitution condition
                        body |> List.iter (discoverStatement substitution)
                    | LoopStatement(body, _)
                    | DeferStatement(body, _)
                    | BlockStatement(body, _) -> body |> List.iter (discoverStatement substitution)
                    | _ -> ()

                for header in headers do
                    let substitution =
                        header.GenericParameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    header.Syntax.Body |> List.iter (discoverStatement substitution)

                let rec substituteType substitution visiting typeId =
                    match Map.tryFind typeId substitution with
                    | Some replacement -> replacement
                    | None ->
                        match applicationsById.TryGetValue typeId with
                        | false, _ -> typeId
                        | true, symbolic ->
                            let arguments =
                                symbolic.Arguments |> List.map (substituteType substitution visiting)

                            let templateId = applicationTemplateId symbolic.Template
                            let key = templateId, arguments

                            match applicationsByKey.TryGetValue key with
                            | true, application -> application.TypeId
                            | _ when Set.contains templateId visiting ->
                                errors.Add(
                                    diagnostic
                                        "SEM080"
                                        tree
                                        (match symbolic.Template with
                                         | DeclaredTemplate template -> template.Syntax.Range
                                         | BuiltinTemplate _ -> TextRange.create 0 0)
                                        "generic application has expanding recursive value layout"
                                )

                                symbolic.TypeId
                            | _ -> requestApplicationCore symbolic.Template arguments

                let emptySyntax name =
                    { Attributes = []
                      ExportKeyword = None
                      Name = None
                      GenericParameters = []
                      Receiver = None
                      Parameters = []
                      ReturnType = None
                      FailureType = None
                      Effects = []
                      Constraints = []
                      DeclarationOnly = true
                      Body = []
                      Range = TextRange.create 0 0 }

                let importedHeaders =
                    importedFunctions
                    |> List.map (fun (imported: ImportedFunction) ->
                        ({ Syntax =
                            { emptySyntax imported.Name with
                                Receiver =
                                    if imported.HasReceiver then
                                        imported.ParameterModes |> List.tryHead
                                    else
                                        None }
                           FunctionId = imported.FunctionId
                           BodyId = imported.BodyId
                           Name = imported.Name
                           Exported = true
                           OwnerTypeId = imported.OwnerTypeId
                           ConformanceId = None
                           IsCleanup = imported.IsCleanup
                           HasReceiver = imported.HasReceiver
                           GenericParameters = []
                           Constraints = []
                           ParameterNames = imported.ParameterNames
                           ParameterUsings = imported.ParameterUsings
                           ParameterModes = imported.ParameterModes
                           ParameterTypes = imported.ParameterTypes
                           ResultType = imported.ResultType
                           FailureType = imported.FailureType
                           Pure = false
                           NoAlloc = imported.NoAlloc
                           Relations = imported.Relations }
                        : FunctionHeader))

                let importedTemplateHeaders =
                    importedTemplates
                    |> List.map (fun template ->
                        let function' = template.Function

                        ({ Syntax =
                            { emptySyntax function'.Name with
                                Receiver =
                                    if function'.HasReceiver then
                                        function'.ParameterModes |> List.tryHead
                                    else
                                        None }
                           FunctionId = function'.FunctionId
                           BodyId = function'.BodyId
                           Name = function'.Name
                           Exported = true
                           OwnerTypeId = function'.OwnerTypeId
                           ConformanceId = None
                           IsCleanup = false
                           HasReceiver = function'.HasReceiver
                           GenericParameters = template.GenericParameters
                           Constraints = template.Constraints
                           ParameterNames = function'.ParameterNames
                           ParameterUsings = function'.ParameterUsings
                           ParameterModes = function'.ParameterModes
                           ParameterTypes = function'.ParameterTypes
                           ResultType = function'.ResultType
                           FailureType = function'.FailureType
                           Pure = template.Pure
                           NoAlloc = template.NoAlloc
                           Relations = function'.Relations }
                        : FunctionHeader))

                let headersByFunctionName =
                    let localHeaders =
                        headers |> Seq.filter (fun header -> header.OwnerTypeId.IsNone) |> Seq.toList

                    for imported in
                        (importedHeaders @ importedTemplateHeaders)
                        |> List.filter (fun header -> header.OwnerTypeId.IsNone) do
                        if localHeaders |> List.exists (fun local -> local.Name = imported.Name) then
                            errors.Add(
                                diagnostic
                                    "SEM188"
                                    tree
                                    (TextRange.create 0 0)
                                    $"imported function '{imported.Name}' conflicts with a local declaration"
                            )

                    ((importedHeaders @ importedTemplateHeaders)
                     |> List.filter (fun header -> header.OwnerTypeId.IsNone))
                    @ localHeaders
                    |> List.map (fun header -> header.Name, header)
                    |> Map.ofList

                let conformanceDrafts = ResizeArray<ConformanceDraft>()
                let functionApplications = ResizeArray<FunctionApplicationDraft>()

                let functionApplicationsByKey =
                    Dictionary<FunctionId * TypeId list, FunctionHeader>()

                let requestFunctionApplication (template: FunctionHeader) arguments =
                    if List.contains builtins.Allocator arguments then
                        Error(
                            diagnostic
                                "SEM148"
                                tree
                                template.Syntax.Range
                                "Allocator cannot be used as a generic function argument"
                        )
                    elif
                        arguments
                        |> List.exists (fun typeId ->
                            match applicationsById.TryGetValue typeId with
                            | true, { Template = BuiltinTemplate BuiltinBox } -> true
                            | _ -> false)
                    then
                        Error(
                            diagnostic
                                "SEM150"
                                tree
                                template.Syntax.Range
                                "Box cannot be used as a generic function argument before owner provenance"
                        )
                    else
                        match functionApplicationsByKey.TryGetValue((template.FunctionId, arguments)) with
                        | true, application -> Ok application
                        | _ ->
                            let mutable substitution =
                                List.zip template.GenericParameters arguments
                                |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                |> Map.ofList

                            let unsatisfied =
                                template.Constraints
                                |> List.tryFind (fun constraint' ->
                                    let subject = substituteType substitution Set.empty constraint'.Subject

                                    let interfaceArguments =
                                        constraint'.Arguments |> List.map (substituteType substitution Set.empty)

                                    not (
                                        (conformanceDrafts
                                         |> Seq.exists (fun conformance ->
                                             conformance.TargetTypeId = subject
                                             && conformance.Interface.InterfaceId = constraint'.InterfaceId
                                             && conformance.InterfaceArguments = interfaceArguments))
                                        || (importedConformances
                                            |> List.exists (fun conformance ->
                                                conformance.TargetTypeId = subject
                                                && conformance.InterfaceId = constraint'.InterfaceId
                                                && conformance.InterfaceArguments = interfaceArguments))
                                    ))

                            match unsatisfied with
                            | Some constraint' ->
                                Error(
                                    diagnostic
                                        "SEM095"
                                        tree
                                        template.Syntax.Range
                                        $"type argument does not satisfy interface constraint #{InterfaceId.value constraint'.InterfaceId}"
                                )
                            | None ->
                                let functionId, next = SemanticContext.addFunction currentContext
                                currentContext <- next
                                let bodyId, next = SemanticContext.addBody currentContext
                                currentContext <- next

                                let application =
                                    { template with
                                        FunctionId = functionId
                                        BodyId = bodyId
                                        GenericParameters = []
                                        OwnerTypeId =
                                            template.OwnerTypeId |> Option.map (substituteType substitution Set.empty)
                                        ParameterTypes =
                                            template.ParameterTypes |> List.map (substituteType substitution Set.empty)
                                        ResultType = substituteType substitution Set.empty template.ResultType
                                        FailureType =
                                            template.FailureType |> Option.map (substituteType substitution Set.empty) }

                                functionApplications.Add
                                    { FunctionId = functionId
                                      BodyId = bodyId
                                      Template = template
                                      Arguments = arguments
                                      LocalIds = [] }

                                functionApplicationsByKey.Add((template.FunctionId, arguments), application)
                                Ok application

                let resolveFunctionExpression substitution expression =
                    match expression with
                    | NameExpression name ->
                        match Map.tryFind name.Text headersByFunctionName with
                        | Some header when header.GenericParameters.IsEmpty -> Ok header
                        | Some _ ->
                            Error(
                                diagnostic
                                    "SEM083"
                                    tree
                                    name.Range
                                    $"generic function '{name.Text}' requires type arguments"
                            )
                        | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                    | BracketExpression(NameExpression name, arguments, _) ->
                        match Map.tryFind name.Text headersByFunctionName with
                        | None -> Error(diagnostic "SEM017" tree name.Range $"unknown function '{name.Text}'")
                        | Some header when header.GenericParameters.IsEmpty ->
                            Error(diagnostic "SEM075" tree name.Range $"function '{name.Text}' is not generic")
                        | Some header when header.GenericParameters.Length <> arguments.Length ->
                            Error(
                                diagnostic
                                    "SEM076"
                                    tree
                                    name.Range
                                    $"function '{name.Text}' expects {header.GenericParameters.Length} arguments, found {arguments.Length}"
                            )
                        | Some header ->
                            arguments
                            |> List.map (_.Tokens >> resolveTokens substitution)
                            |> collectResults
                            |> Result.bind (requestFunctionApplication header)
                    | _ ->
                        Error(
                            diagnostic "SEM031" tree (expressionRange expression) "call target must be a function name"
                        )

                for syntax in tree.Conformances do
                    if not syntax.Constraints.IsEmpty then
                        errors.Add(
                            diagnostic
                                "SEM113"
                                tree
                                syntax.Range
                                "conformance prerequisites are not admitted by the named-static checkpoint"
                        )

                    if not syntax.GenericParameters.IsEmpty then
                        errors.Add(
                            diagnostic
                                "SEM111"
                                tree
                                syntax.Range
                                "generic conformances are not admitted by the named-static checkpoint"
                        )

                    let parameters = ResizeArray<SemanticGenericParameter>()
                    let names = HashSet<string>(StringComparer.Ordinal)

                    for parameter in syntax.GenericParameters do
                        match parameter with
                        | ConstParameterSyntax(token, _) ->
                            errors.Add(
                                diagnostic
                                    "SEM081"
                                    tree
                                    token.Range
                                    "const generic parameters require the admitted usize const domain"
                            )
                        | TypeParameterSyntax token when not (names.Add token.Text) ->
                            errors.Add(
                                diagnostic
                                    "SEM077"
                                    tree
                                    token.Range
                                    $"invalid or duplicate type parameter '{token.Text}'"
                            )
                        | TypeParameterSyntax token ->
                            let typeId, next = SemanticContext.addType currentContext
                            currentContext <- next
                            parameters.Add { TypeId = typeId; Name = token.Text }

                    let parameters = parameters |> Seq.toList

                    let substitution =
                        parameters
                        |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                        |> Map.ofList

                    match
                        resolveType substitution (Some syntax.Target),
                        resolveInterfaceType substitution syntax.Interface
                    with
                    | Error problem, _
                    | _, Error problem -> errors.Add problem
                    | Ok targetTypeId, Ok(interface', interfaceArguments) ->
                        let conformanceId, next = SemanticContext.addConformance currentContext
                        currentContext <- next

                        conformanceDrafts.Add
                            { ConformanceId = conformanceId
                              Syntax = syntax
                              TargetTypeId = targetTypeId
                              Interface = interface'
                              InterfaceArguments = interfaceArguments
                              Parameters = parameters }

                        let conformanceSubstitution = Map.add "Self" targetTypeId substitution

                        for methodSyntax in syntax.Methods do
                            let methodParameters = ResizeArray<SemanticGenericParameter>()
                            let methodNames = HashSet<string>(names, StringComparer.Ordinal)

                            for parameter in methodSyntax.GenericParameters do
                                match parameter with
                                | ConstParameterSyntax(token, _) ->
                                    errors.Add(
                                        diagnostic
                                            "SEM081"
                                            tree
                                            token.Range
                                            "const generic parameters require the admitted usize const domain"
                                    )
                                | TypeParameterSyntax token when not (methodNames.Add token.Text) ->
                                    errors.Add(
                                        diagnostic
                                            "SEM077"
                                            tree
                                            token.Range
                                            $"invalid or duplicate type parameter '{token.Text}'"
                                    )
                                | TypeParameterSyntax token ->
                                    let typeId, next = SemanticContext.addType currentContext
                                    currentContext <- next
                                    methodParameters.Add { TypeId = typeId; Name = token.Text }

                            let allParameters = parameters @ (methodParameters |> Seq.toList)

                            let methodSubstitution =
                                methodParameters
                                |> Seq.fold
                                    (fun state parameter -> Map.add parameter.Name parameter.TypeId state)
                                    conformanceSubstitution

                            let allocate () =
                                let functionId, next = SemanticContext.addFunction currentContext
                                currentContext <- next
                                let bodyId, next = SemanticContext.addBody currentContext
                                currentContext <- next
                                functionId, bodyId

                            match resolveConstraints methodSubstitution methodSyntax.Constraints with
                            | Error problem -> errors.Add problem
                            | Ok constraints ->
                                match
                                    bindHeader
                                        tree
                                        (Some targetTypeId)
                                        (Some conformanceId)
                                        allParameters
                                        constraints
                                        (resolveType methodSubstitution)
                                        (resolveType methodSubstitution)
                                        validateBoundaryPath
                                        allocate
                                        methodSyntax
                                with
                                | Error problem -> errors.Add problem
                                | Ok methodHeader ->
                                    headers.Add methodHeader
                                    methodSyntax.Body |> List.iter (discoverStatement methodSubstitution)

                for (_, values) in
                    conformanceDrafts
                    |> Seq.groupBy (fun conformance -> conformance.TargetTypeId, conformance.Interface.InterfaceId)
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1) do
                    errors.Add(
                        diagnostic
                            "SEM094"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            "overlapping nominal conformance"
                    )

                for substitution, target in pendingFunctionApplications do
                    resolveFunctionExpression substitution target |> ignore

                let applicationDefinitions = Dictionary<TypeId, SemanticTypeDefinition>()
                let mutable applicationIndex = 0

                while applicationIndex < applications.Count do
                    let application = applications[applicationIndex]

                    match application.Template with
                    | _ when application.Imported -> ()
                    | BuiltinTemplate builtin ->
                        let name, kind, moveOnly =
                            match builtin with
                            | BuiltinBox -> "Box", BoxType application.Arguments.Head, true
                            | BuiltinView -> "View", ViewType application.Arguments.Head, false
                            | BuiltinMutView -> "MutView", MutViewType application.Arguments.Head, true
                            | BuiltinSpan -> "Span", SpanType application.Arguments.Head, false
                            | BuiltinMutableSpan -> "MutableSpan", MutableSpanType application.Arguments.Head, true
                            | BuiltinList -> "List", ListType application.Arguments.Head, true

                        applicationDefinitions.Add(
                            application.TypeId,
                            { TypeId = application.TypeId
                              Name = name
                              Exported = true
                              Kind = kind
                              MoveOnlyRoot = moveOnly
                              MustDropRoot = false
                              Fields = []
                              Cases = []
                              Origin = TextRange.create 0 0 }
                        )
                    | DeclaredTemplate applicationTemplate ->
                        let template = templateDefinitions[applicationTemplate.TypeId]

                        let substitution =
                            List.zip applicationTemplate.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        let fieldMappings = ResizeArray<FieldId * FieldId>()
                        let caseMappings = ResizeArray<CaseId * CaseId>()

                        let cloneField field =
                            let fieldId, next = SemanticContext.addField currentContext
                            currentContext <- next
                            fieldMappings.Add(field.FieldId, fieldId)

                            { field with
                                FieldId = fieldId
                                Type = substituteType substitution (Set.singleton applicationTemplate.TypeId) field.Type }

                        let fields = template.Fields |> List.map cloneField

                        let cases =
                            template.Cases
                            |> List.map (fun case ->
                                let caseId, next = SemanticContext.addCase currentContext
                                currentContext <- next
                                caseMappings.Add(case.CaseId, caseId)

                                { case with
                                    CaseId = caseId
                                    Fields = case.Fields |> List.map cloneField })

                        application.FieldIds <- fieldMappings |> Seq.toList
                        application.CaseIds <- caseMappings |> Seq.toList

                        applicationDefinitions.Add(
                            application.TypeId,
                            { template with
                                TypeId = application.TypeId
                                Fields = fields
                                Cases = cases }
                        )

                    applicationIndex <- applicationIndex + 1

                let erasedDefinitions =
                    erasedDrafts.Values
                    |> Seq.map (fun draft ->
                        { TypeId = draft.TypeId
                          Name = $"<erased:{draft.Interface.Name}>"
                          Exported = false
                          MoveOnlyRoot = false
                          MustDropRoot = false
                          Kind = ErasedInterfaceType draft.Interface.InterfaceId
                          Fields = []
                          Cases = []
                          Origin = draft.Interface.Origin })
                    |> Seq.toList

                let definitionsById =
                    Seq.concat
                        [ ordinaryTypes :> seq<_>
                          erasedDefinitions
                          templateDefinitions.Values
                          applicationDefinitions.Values ]
                    |> Seq.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofSeq

                let storedFields (definition: SemanticTypeDefinition) =
                    definition.Fields @ (definition.Cases |> List.collect _.Fields)

                let rec isMustDrop visiting typeId =
                    if Set.contains typeId visiting then
                        false
                    else
                        match Map.tryFind typeId definitionsById with
                        | None -> false
                        | Some definition ->
                            definition.MustDropRoot
                            || (storedFields definition
                                |> List.exists (fun field -> isMustDrop (Set.add typeId visiting) field.Type))

                let rec isDispositionCopy visiting typeId =
                    if
                        typeId = builtins.I32
                        || typeId = builtins.U8
                        || typeId = builtins.USize
                        || typeId = builtins.Bool
                        || typeId = builtins.Unit
                        || typeId = builtins.AllocError
                    then
                        true
                    elif Set.contains typeId visiting then
                        true
                    else
                        match Map.tryFind typeId definitionsById with
                        | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                        | Some { Kind = BoxType _ }
                        | Some { Kind = ListType _ } -> false
                        | Some definition ->
                            storedFields definition
                            |> List.forall (fun field -> isDispositionCopy (Set.add typeId visiting) field.Type)
                        | None -> false

                let validateAttributes (allowed: Set<string>) (_range: TextRange) (attributes: Token list) =
                    attributes
                    |> List.groupBy _.Text
                    |> List.iter (fun (name, values) ->
                        if not (Set.contains name allowed) then
                            errors.Add(diagnostic "SEM156" tree values.Head.Range $"unsupported attribute '@{name}'")
                        elif values.Length > 1 then
                            errors.Add(diagnostic "SEM157" tree values[1].Range $"duplicate attribute '@{name}'"))

                for header in typeHeaders do
                    validateAttributes
                        (Set.ofList [ "must_drop"; "move_only" ])
                        header.Syntax.Range
                        header.Syntax.Attributes

                    if header.Syntax.Kind = ViewStructDeclaration && isMustDrop Set.empty header.TypeId then
                        errors.Add(
                            diagnostic "SEM158" tree header.Syntax.Range "view types cannot carry MustDrop ownership"
                        )

                for header in headers do
                    validateAttributes (Set.singleton "cleanup") header.Syntax.Range header.Syntax.Attributes

                let cleanupGroups =
                    headers |> Seq.filter _.IsCleanup |> Seq.groupBy _.OwnerTypeId |> Seq.toList

                let validCleanupContract (cleanup: FunctionHeader) =
                    cleanup.ConformanceId.IsNone
                    && cleanup.Syntax.GenericParameters.IsEmpty
                    && cleanup.Syntax.Receiver = Some Take
                    && cleanup.Syntax.Parameters.IsEmpty
                    && cleanup.ResultType = builtins.Unit
                    && cleanup.FailureType.IsNone
                    && not cleanup.Syntax.DeclarationOnly

                for owner, values in cleanupGroups do
                    let values = values |> Seq.toList

                    if values.Length > 1 then
                        errors.Add(
                            diagnostic "SEM160" tree values[1].Syntax.Range "type has more than one @cleanup method"
                        )

                    for cleanup in values do
                        match owner with
                        | None ->
                            errors.Add(
                                diagnostic "SEM161" tree cleanup.Syntax.Range "@cleanup requires an inherent method"
                            )
                        | Some owner when not (isMustDrop Set.empty owner) ->
                            errors.Add(diagnostic "SEM162" tree cleanup.Syntax.Range "@cleanup owner must be MustDrop")
                        | _ -> ()

                        if not (validCleanupContract cleanup) then
                            errors.Add(
                                diagnostic
                                    "SEM163"
                                    tree
                                    cleanup.Syntax.Range
                                    "@cleanup requires one inherent 'take self' receiver, Unit result, and no failure"
                            )

                let declaredCleanupByType =
                    cleanupGroups
                    |> List.choose (fun (owner, values) ->
                        match owner, values |> Seq.toList with
                        | Some owner, [ cleanup ] when validCleanupContract cleanup -> Some(owner, cleanup)
                        | _ -> None)
                    |> Map.ofList

                let declaredCleanupByTemplate =
                    declaredCleanupByType
                    |> Map.toSeq
                    |> Seq.choose (fun (owner, cleanup) ->
                        match applicationsById.TryGetValue owner with
                        | true, { Template = DeclaredTemplate template } -> Some(template.TypeId, cleanup)
                        | _ -> None)
                    |> Map.ofSeq

                let cleanupByType =
                    applications
                    |> Seq.choose (fun application ->
                        if declaredCleanupByType.ContainsKey application.TypeId then
                            None
                        else
                            match application.Template with
                            | BuiltinTemplate _ -> None
                            | DeclaredTemplate template ->
                                match Map.tryFind template.TypeId declaredCleanupByTemplate with
                                | None -> None
                                | Some cleanup ->
                                    match requestFunctionApplication cleanup application.Arguments with
                                    | Ok target -> Some(application.TypeId, target)
                                    | Error problem ->
                                        errors.Add problem
                                        None)
                    |> Map.ofSeq
                    |> Map.fold (fun state typeId cleanup -> Map.add typeId cleanup state) declaredCleanupByType

                let importedCleanupGroups =
                    importedHeaders |> List.filter _.IsCleanup |> List.groupBy _.OwnerTypeId

                for owner, values in importedCleanupGroups do
                    if owner.IsNone || values.Length <> 1 then
                        errors.Add(
                            diagnostic
                                "SEM160"
                                tree
                                (TextRange.create 0 0)
                                "imported type has an invalid or duplicate @cleanup method"
                        )

                let cleanupByType =
                    importedCleanupGroups
                    |> List.choose (function
                        | Some owner, [ cleanup ] -> Some(owner, cleanup)
                        | _ -> None)
                    |> List.fold (fun state (owner, cleanup) -> Map.add owner cleanup state) cleanupByType

                let resolveTypeExpression substitution expression =
                    match expression with
                    | NameExpression name -> resolveName substitution name []
                    | BracketExpression(NameExpression name, arguments, _) ->
                        resolveName substitution name (arguments |> List.map _.Tokens)
                    | _ ->
                        Error(
                            diagnostic
                                "SEM079"
                                tree
                                (expressionRange expression)
                                "bracket suffix is neither a generic application nor an index"
                        )

                let duplicates =
                    headers
                    |> Seq.groupBy (fun header -> header.OwnerTypeId, header.ConformanceId, header.Name)
                    |> Seq.filter (fun (_, values) -> Seq.length values > 1)
                    |> Seq.toList

                for (_, _, name), values in duplicates do
                    errors.Add(
                        diagnostic
                            "SEM003"
                            tree
                            (values |> Seq.skip 1 |> Seq.head).Syntax.Range
                            $"duplicate function '{name}'"
                    )

                let rec hasValueCycle visiting typeId =
                    if Set.contains typeId visiting then
                        true
                    else
                        match Map.tryFind typeId definitionsById with
                        | None -> false
                        | Some definition ->
                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

                let isBoxType typeId =
                    Map.tryFind typeId definitionsById
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | BoxType _
                        | ListType _ -> true
                        | _ -> false)

                for definition in Seq.append ordinaryTypes applicationDefinitions.Values do
                    let storedFields = definition.Fields @ (definition.Cases |> List.collect _.Fields)

                    if storedFields |> List.exists (fun field -> field.Type = builtins.Allocator) then
                        errors.Add(
                            diagnostic "SEM148" tree definition.Origin "Allocator cannot be stored in a user type"
                        )

                    if
                        storedFields
                        |> List.exists (fun field ->
                            match applicationsById.TryGetValue field.Type with
                            | true, { Template = BuiltinTemplate BuiltinBox } -> true
                            | _ -> false)
                    then
                        errors.Add(
                            diagnostic
                                "SEM150"
                                tree
                                definition.Origin
                                "Box storage in user-defined values is not admitted before payload discharge"
                        )

                    if hasValueCycle Set.empty definition.TypeId then
                        errors.Add(
                            diagnostic
                                "SEM044"
                                tree
                                definition.Origin
                                $"type '{definition.Name}' has recursive value layout"
                        )

                for header in headers do
                    if
                        header.ResultType = builtins.Allocator
                        || header.FailureType = Some builtins.Allocator
                    then
                        errors.Add(
                            diagnostic "SEM148" tree header.Syntax.Range "Allocator cannot be returned or failed"
                        )

                    if header.FailureType |> Option.exists isBoxType then
                        errors.Add(
                            diagnostic "SEM153" tree header.Syntax.Range "Box failure type requires owner provenance"
                        )

                    if
                        List.zip3 header.ParameterTypes header.ParameterUsings header.ParameterModes
                        |> List.exists (fun (typeId, using', mode) ->
                            typeId = builtins.Allocator && (not using' || mode <> Look))
                    then
                        errors.Add(
                            diagnostic
                                "SEM148"
                                tree
                                header.Syntax.Range
                                "Allocator parameters require using Look authority"
                        )

                    if
                        List.zip header.ParameterTypes header.ParameterModes
                        |> List.exists (fun (typeId, mode) ->
                            match applicationsById.TryGetValue typeId with
                            | true, { Template = BuiltinTemplate BuiltinBox } -> mode <> Take
                            | _ -> false)
                    then
                        errors.Add(diagnostic "SEM149" tree header.Syntax.Range "Box parameters require Take ownership")

                let genericParameterIds =
                    (uniqueHeaders |> List.collect _.Parameters |> List.map _.TypeId)
                    @ (headers |> Seq.collect _.GenericParameters |> Seq.map _.TypeId |> Seq.toList)
                    @ (importedTemplates |> List.collect _.GenericParameters |> List.map _.TypeId)
                    @ (semanticInterfaces
                       |> Seq.collect (fun interface' ->
                           interface'.SelfTypeId
                           :: ((interface'.Parameters |> List.map _.TypeId)
                               @ (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))))
                       |> Seq.toList)
                    |> Set.ofList

                let rec isConcrete visiting typeId =
                    if genericParameterIds.Contains typeId then
                        false
                    elif Set.contains typeId visiting then
                        true
                    else
                        match applicationsById.TryGetValue typeId with
                        | false, _ -> true
                        | true, application ->
                            application.Arguments |> List.forall (isConcrete (Set.add typeId visiting))

                if errors.Count > 0 then
                    Error(errors |> Seq.toList)
                else
                    let byName = headersByFunctionName
                    let functions = ResizeArray<BoundFunction>()
                    let functionTemplates = ResizeArray<SemanticFunctionTemplate>()
                    let syntheticHeaders = ResizeArray<FunctionHeader>()

                    syntheticHeaders.AddRange importedTemplateHeaders

                    for header in headers do
                        let substitution =
                            header.GenericParameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                            |> Map.ofList

                        let resolveInterfaceMethod subjectType (name: Token) =
                            let matchMethod interface' arguments =
                                interface'.Methods
                                |> List.tryFind (fun method' -> method'.Name = name.Text)
                                |> Option.bind (fun method' ->
                                    let unsupportedTypes =
                                        interface'.AssociatedTypes
                                        |> List.map (fun (_, typeId, _) -> typeId)
                                        |> Set.ofList

                                    let rec containsUnsupported visiting typeId =
                                        if unsupportedTypes.Contains typeId then
                                            true
                                        elif Set.contains typeId visiting then
                                            false
                                        else
                                            match applicationsById.TryGetValue typeId with
                                            | false, _ -> false
                                            | true, application ->
                                                application.Arguments
                                                |> List.exists (containsUnsupported (Set.add typeId visiting))

                                    if
                                        containsUnsupported Set.empty method'.ResultType
                                        || (method'.ParameterTypes |> List.exists (containsUnsupported Set.empty))
                                        || (method'.FailureType |> Option.exists (containsUnsupported Set.empty))
                                    then
                                        None
                                    else
                                        let typeSubstitution =
                                            List.zip interface'.Parameters arguments
                                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                            |> Map.ofList
                                            |> Map.add interface'.SelfTypeId subjectType

                                        Some(
                                            interface'.InterfaceId,
                                            method'.FunctionId,
                                            method'.ParameterNames,
                                            method'.ParameterUsings,
                                            method'.ParameterModes,
                                            method'.ParameterTypes
                                            |> List.map (substituteType typeSubstitution Set.empty),
                                            substituteType typeSubstitution Set.empty method'.ResultType,
                                            method'.FailureType
                                            |> Option.map (substituteType typeSubstitution Set.empty)
                                        ))

                            let constraintMatches =
                                header.Constraints
                                |> List.choose (fun constraint' ->
                                    if constraint'.Subject <> subjectType then
                                        None
                                    else
                                        matchMethod
                                            semanticInterfacesById[constraint'.InterfaceId]
                                            constraint'.Arguments)

                            let opaqueMatches =
                                match opaqueDrafts.TryGetValue subjectType with
                                | true, draft ->
                                    matchMethod
                                        semanticInterfacesById[draft.Interface.InterfaceId]
                                        draft.InterfaceArguments
                                    |> Option.toList
                                | _ -> []

                            let erasedMatches =
                                match erasedDrafts.TryGetValue subjectType with
                                | true, draft ->
                                    matchMethod
                                        semanticInterfacesById[draft.Interface.InterfaceId]
                                        draft.InterfaceArguments
                                    |> Option.toList
                                | _ -> []

                            let matches = erasedMatches @ opaqueMatches @ constraintMatches

                            match matches with
                            | [ result ] -> Ok result
                            | [] ->
                                Error(
                                    diagnostic
                                        "SEM105"
                                        tree
                                        name.Range
                                        $"type has no constrained interface method '{name.Text}'"
                                )
                            | _ ->
                                Error(
                                    diagnostic
                                        "SEM106"
                                        tree
                                        name.Range
                                        $"constrained interface method '{name.Text}' is ambiguous"
                                )

                        let resolveFailureConversion source target range =
                            if source = target then
                                Ok BoundFailureIdentity
                            else
                                let candidates =
                                    conformanceDrafts
                                    |> Seq.filter (fun conformance ->
                                        conformance.TargetTypeId = target
                                        && conformance.Interface.Name = "From"
                                        && conformance.InterfaceArguments = [ source ])
                                    |> Seq.collect (fun conformance ->
                                        let explicit =
                                            headers
                                            |> Seq.filter (fun candidate ->
                                                candidate.ConformanceId = Some conformance.ConformanceId
                                                && candidate.Name = "From")
                                            |> Seq.toList

                                        (if explicit.IsEmpty then
                                             headers
                                             |> Seq.filter (fun candidate ->
                                                 candidate.ConformanceId.IsNone
                                                 && candidate.OwnerTypeId = Some target
                                                 && candidate.Name = "From")
                                         else
                                             explicit)
                                        |> Seq.filter (fun candidate ->
                                            candidate.GenericParameters.IsEmpty
                                            && candidate.Constraints.IsEmpty
                                            && candidate.ParameterModes = [ Look ]
                                            && candidate.ParameterTypes = [ source ]
                                            && candidate.ResultType = target
                                            && candidate.FailureType.IsNone))
                                    |> Seq.distinctBy _.FunctionId
                                    |> Seq.toList

                                match candidates with
                                | [ candidate ] -> Ok(BoundFailureFrom candidate.FunctionId)
                                | [] ->
                                    Error(
                                        diagnostic
                                            "SEM137"
                                            tree
                                            range
                                            "failure type requires one visible direct From conversion"
                                    )
                                | _ ->
                                    Error(
                                        diagnostic
                                            "SEM139"
                                            tree
                                            range
                                            "failure type has multiple visible direct From conversions"
                                    )

                        match
                            bindBody
                                tree
                                knownTypes
                                definitionsById
                                byName
                                (Seq.concat
                                    [ headers :> seq<FunctionHeader>
                                      importedHeaders :> seq<FunctionHeader>
                                      importedTemplateHeaders :> seq<FunctionHeader> ]
                                 |> Seq.choose (fun candidate ->
                                     (if candidate.Syntax.Receiver.IsSome then
                                          candidate.OwnerTypeId
                                      else
                                          None)
                                     |> Option.map (fun owner -> (owner, candidate.Name), candidate))
                                 |> Seq.distinctBy fst
                                 |> Map.ofSeq)
                                cleanupByType
                                (resolveType substitution)
                                (resolveTypeExpression substitution)
                                (resolveFunctionExpression substitution)
                                (fun template actualTypes ->
                                    let genericIds = template.GenericParameters |> List.map _.TypeId |> Set.ofList

                                    let inferred =
                                        List.zip template.ParameterTypes actualTypes
                                        |> List.collect (fun (expected, actual) ->
                                            let rec infer visiting expected actual =
                                                if genericIds.Contains expected then
                                                    [ expected, actual ]
                                                elif Set.contains expected visiting then
                                                    []
                                                else
                                                    match
                                                        applicationsById.TryGetValue expected,
                                                        applicationsById.TryGetValue actual
                                                    with
                                                    | (true, expectedApplication), (true, actualApplication) when
                                                        applicationTemplateId expectedApplication.Template = applicationTemplateId
                                                            actualApplication.Template
                                                        && expectedApplication.Arguments.Length = actualApplication.Arguments.Length
                                                        ->
                                                        List.zip
                                                            expectedApplication.Arguments
                                                            actualApplication.Arguments
                                                        |> List.collect (fun (nestedExpected, nestedActual) ->
                                                            infer
                                                                (Set.add expected visiting)
                                                                nestedExpected
                                                                nestedActual)
                                                    | _ -> []

                                            infer Set.empty expected actual)
                                        |> List.groupBy fst

                                    let conflict =
                                        inferred
                                        |> List.exists (snd >> List.map snd >> List.distinct >> List.length >> (<) 1)

                                    let arguments =
                                        template.GenericParameters
                                        |> List.map (fun parameter ->
                                            inferred
                                            |> List.tryFind (fst >> (=) parameter.TypeId)
                                            |> Option.bind (snd >> List.tryHead)
                                            |> Option.map snd)

                                    if conflict || arguments |> List.exists Option.isNone then
                                        Error(
                                            diagnostic
                                                "SEM083"
                                                tree
                                                template.Syntax.Range
                                                $"generic function '{template.Name}' requires type arguments"
                                        )
                                    else
                                        arguments |> List.choose id |> requestFunctionApplication template)
                                (fun genericIds typeId ->
                                    let rec contains visiting current =
                                        genericIds.Contains current
                                        || (not (Set.contains current visiting)
                                            && match applicationsById.TryGetValue current with
                                               | true, application ->
                                                   application.Arguments
                                                   |> List.exists (contains (Set.add current visiting))
                                               | _ -> false)

                                    contains Set.empty typeId)
                                (fun typeId ->
                                    match applicationsById.TryGetValue typeId with
                                    | true, application ->
                                        match application.Template with
                                        | BuiltinTemplate _ -> false
                                        | DeclaredTemplate applicationTemplate ->
                                            match templateDefinitions.TryGetValue applicationTemplate.TypeId with
                                            | true, template when
                                                applicationTemplate.Name = "Result"
                                                && applicationTemplate.Parameters.Length = 2
                                                && template.Kind = UnionType
                                                && template.Fields.IsEmpty
                                                ->
                                                match
                                                    template.Cases |> List.tryFind (fun case -> case.Name = "Ok"),
                                                    template.Cases |> List.tryFind (fun case -> case.Name = "Err")
                                                with
                                                | Some ok, Some error ->
                                                    ok.Fields.Length = 1
                                                    && error.Fields.Length = 1
                                                    && ok.Fields.Head.Type = applicationTemplate.Parameters[0].TypeId
                                                    && error.Fields.Head.Type = applicationTemplate.Parameters[1]
                                                        .TypeId
                                                | _ -> false
                                            | _ -> false
                                    | _ -> false)
                                resolveInterfaceMethod
                                resolveFailureConversion
                                opaqueDrafts.ContainsKey
                                (fun opaqueType value ->
                                    let draft = opaqueDrafts[opaqueType]

                                    match draft.ImplementerTypeId with
                                    | Some implementer when implementer <> value.Type ->
                                        Error(
                                            diagnostic
                                                "SEM185"
                                                tree
                                                value.Origin
                                                "opaque return paths select different concrete implementers"
                                        )
                                    | _ ->
                                        let conforms =
                                            conformanceDrafts
                                            |> Seq.exists (fun conformance ->
                                                conformance.TargetTypeId = value.Type
                                                && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                                                && conformance.InterfaceArguments = draft.InterfaceArguments)
                                            || (importedConformances
                                                |> List.exists (fun conformance ->
                                                    conformance.TargetTypeId = value.Type
                                                    && conformance.InterfaceId = draft.Interface.InterfaceId
                                                    && conformance.InterfaceArguments = draft.InterfaceArguments))

                                        if not conforms then
                                            Error(
                                                diagnostic
                                                    "SEM184"
                                                    tree
                                                    value.Origin
                                                    "opaque return implementer lacks the required nominal conformance"
                                            )
                                        elif
                                            isMustDrop Set.empty value.Type
                                            || (Map.tryFind value.Type definitionsById
                                                |> Option.exists (fun definition ->
                                                    match definition.Kind with
                                                    | BoxType _
                                                    | ListType _ -> true
                                                    | _ -> false))
                                        then
                                            Error(
                                                diagnostic
                                                    "SEM189"
                                                    tree
                                                    value.Origin
                                                    "opaque return cannot erase a resource ownership obligation"
                                            )
                                        else
                                            draft.ImplementerTypeId <- Some value.Type

                                            Ok
                                                { Kind = BoundOpaquePack(value.Type, value)
                                                  Type = opaqueType
                                                  Origin = value.Origin })
                                (fun erasedType value ->
                                    let draft = erasedDrafts[erasedType]

                                    let conforms =
                                        conformanceDrafts
                                        |> Seq.exists (fun conformance ->
                                            conformance.TargetTypeId = value.Type
                                            && conformance.Interface.InterfaceId = draft.Interface.InterfaceId
                                            && conformance.InterfaceArguments = draft.InterfaceArguments)

                                    if not conforms then
                                        Error(
                                            diagnostic
                                                "SEM195"
                                                tree
                                                value.Origin
                                                "erased argument lacks the required nominal conformance"
                                        )
                                    else
                                        Ok
                                            { Kind = BoundErasedPack(value.Type, draft.Interface.InterfaceId, value)
                                              Type = erasedType
                                              Origin = value.Origin })
                                (fun builtin payload -> requestApplicationCore (BuiltinTemplate builtin) [ payload ])
                                (fun name payload ->
                                    Map.tryFind name headersByName
                                    |> Option.filter (fun template -> template.Parameters.Length = 1)
                                    |> Option.map (fun template -> requestApplication template [ payload ]))
                                (fun typeId ->
                                    match applicationsById.TryGetValue typeId with
                                    | true, application ->
                                        match application.Template with
                                        | BuiltinTemplate BuiltinBox -> Some(BoxType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinView ->
                                            Some(ViewType application.Arguments.Head, false)
                                        | BuiltinTemplate BuiltinMutView ->
                                            Some(MutViewType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinSpan ->
                                            Some(SpanType application.Arguments.Head, false)
                                        | BuiltinTemplate BuiltinMutableSpan ->
                                            Some(MutableSpanType application.Arguments.Head, true)
                                        | BuiltinTemplate BuiltinList ->
                                            Some(ListType application.Arguments.Head, true)
                                        | DeclaredTemplate _ -> None
                                    | _ -> None)
                                currentContext
                                header
                        with
                        | Ok(function', thunks, next) ->
                            if header.GenericParameters.IsEmpty then
                                functions.Add function'
                            else
                                functionTemplates.Add
                                    { Function = function'
                                      Parameters = header.GenericParameters
                                      Constraints = header.Constraints }

                            for thunk, parameters, thunkHeader in thunks do
                                syntheticHeaders.Add thunkHeader

                                if parameters.IsEmpty then
                                    functions.Add thunk
                                else
                                    functionTemplates.Add
                                        { Function = thunk
                                          Parameters = parameters
                                          Constraints = thunkHeader.Constraints }

                            currentContext <- next
                        | Error problems -> errors.AddRange problems

                    let templatesByFunctionId =
                        functionTemplates
                        |> Seq.map (fun template -> template.Function.FunctionId, template.Function)
                        |> Map.ofSeq

                    let syntheticHeadersByFunctionId =
                        syntheticHeaders
                        |> Seq.map (fun header -> header.FunctionId, header)
                        |> Map.ofSeq

                    let rec expressionCalls (expression: BoundExpression) =
                        match expression.Kind with
                        | BoundCall(target, _, _, arguments) -> target :: (arguments |> List.collect expressionCalls)
                        | BoundInterfaceCall(_, _, _, _, _, arguments)
                        | BoundSumCase(_, _, arguments) -> arguments |> List.collect expressionCalls
                        | BoundTransfer(_, _, operand)
                        | BoundOpaquePack(_, operand)
                        | BoundErasedPack(_, _, operand)
                        | BoundPass(_, _, _, _, operand)
                        | BoundUnary(_, operand)
                        | BoundField(operand, _) -> expressionCalls operand
                        | BoundBinary(left, _, right) -> expressionCalls left @ expressionCalls right
                        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionCalls)
                        | BoundMatch(subject, _, arms, _) ->
                            expressionCalls subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   (arm.Condition |> Option.map expressionCalls |> Option.defaultValue [])
                                   @ expressionCalls arm.Value))
                        | BoundIs(subject, _, _, _) -> expressionCalls subject
                        | BoundFail(_, value, _, BoundPropagate BoundFailureIdentity)
                        | BoundFail(_, value, _, BoundCapture) -> expressionCalls value
                        | BoundFail(_, value, _, BoundPropagate(BoundFailureFrom conversion)) ->
                            conversion :: expressionCalls value
                        | BoundCatch(value, _, handler, _) -> expressionCalls value @ expressionCalls handler
                        | BoundAttempt(value, _, _, _, _) -> expressionCalls value
                        | BoundTryResult(value, _, _, _, _, _, _, BoundPropagate BoundFailureIdentity)
                        | BoundTryResult(value, _, _, _, _, _, _, BoundCapture) -> expressionCalls value
                        | BoundTryResult(value, _, _, _, _, _, _, BoundPropagate(BoundFailureFrom conversion)) ->
                            conversion :: expressionCalls value
                        | _ -> []

                    let rec statementCalls statement =
                        match statement with
                        | BoundLocalDeclaration(_, _, value, _)
                        | BoundAssignment(_, value, _)
                        | BoundExpressionStatement(value, _)
                        | BoundReturn(_, value, _) -> expressionCalls value
                        | BoundFieldAssignment(target, value, _) -> expressionCalls target @ expressionCalls value
                        | BoundIf(condition, yes, no, _) ->
                            expressionCalls condition
                            @ (yes |> List.collect statementCalls)
                            @ (no |> List.collect statementCalls)
                        | BoundWhile(condition, body, _) ->
                            expressionCalls condition @ (body |> List.collect statementCalls)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementCalls
                        | BoundDefer(_, target, _, _) -> [ target ]
                        | BoundUse(_, _, target, value, _) -> target :: expressionCalls value
                        | _ -> []

                    let rec statementDeferredTargets statement =
                        match statement with
                        | BoundDefer(_, target, _, _) -> [ target ]
                        | BoundIf(_, yes, no, _) ->
                            (yes |> List.collect statementDeferredTargets)
                            @ (no |> List.collect statementDeferredTargets)
                        | BoundWhile(_, body, _)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementDeferredTargets
                        | _ -> []

                    let mutable functionApplicationIndex = 0

                    while functionApplicationIndex < functionApplications.Count do
                        let caller = functionApplications[functionApplicationIndex]

                        if caller.Arguments |> List.forall (isConcrete Set.empty) then
                            match Map.tryFind caller.Template.FunctionId templatesByFunctionId with
                            | None -> ()
                            | Some template ->
                                let substitution =
                                    List.zip caller.Template.GenericParameters caller.Arguments
                                    |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                                    |> Map.ofList

                                let applicationsByFunctionId =
                                    functionApplications
                                    |> Seq.map (fun application -> application.FunctionId, application)
                                    |> Map.ofSeq

                                template.Body.Statements
                                |> List.collect statementCalls
                                |> List.iter (fun target ->
                                    match
                                        Map.tryFind target applicationsByFunctionId,
                                        Map.tryFind target templatesByFunctionId
                                    with
                                    | Some nested, _ ->
                                        let arguments =
                                            nested.Arguments |> List.map (substituteType substitution Set.empty)

                                        match requestFunctionApplication nested.Template arguments with
                                        | Ok _ -> ()
                                        | Error problem -> errors.Add problem
                                    | None, Some nestedTemplate ->
                                        let nestedParameters =
                                            functionTemplates
                                            |> Seq.find (fun nested -> nested.Function.FunctionId = target)
                                            |> _.Parameters

                                        let arguments =
                                            nestedParameters
                                            |> List.map (fun parameter ->
                                                substituteType substitution Set.empty parameter.TypeId)

                                        match Map.tryFind nestedTemplate.FunctionId syntheticHeadersByFunctionId with
                                        | Some nestedHeader ->
                                            match requestFunctionApplication nestedHeader arguments with
                                            | Ok _ -> ()
                                            | Error problem -> errors.Add problem
                                        | None -> ()
                                    | _ -> ())

                        functionApplicationIndex <- functionApplicationIndex + 1

                    let rec patternLocals (pattern: BoundPattern) =
                        match pattern with
                        | BoundBinding local -> [ local ]
                        | BoundCasePattern(_, _, payload) -> payload |> List.collect patternLocals
                        | BoundProductPattern(_, fields) -> fields |> List.collect (snd >> patternLocals)
                        | _ -> []

                    let rec expressionLocals (expression: BoundExpression) =
                        match expression.Kind with
                        | BoundLocal local -> [ local ]
                        | BoundCall(_, _, _, arguments)
                        | BoundInterfaceCall(_, _, _, _, _, arguments)
                        | BoundSumCase(_, _, arguments) -> arguments |> List.collect expressionLocals
                        | BoundUnary(_, operand)
                        | BoundField(operand, _) -> expressionLocals operand
                        | BoundBinary(left, _, right) -> expressionLocals left @ expressionLocals right
                        | BoundProduct(_, fields) -> fields |> List.collect (snd >> expressionLocals)
                        | BoundMatch(subject, subjectLocal, arms, resultLocal) ->
                            subjectLocal :: resultLocal :: expressionLocals subject
                            @ (arms
                               |> List.collect (fun arm ->
                                   patternLocals arm.Pattern
                                   @ (arm.Condition |> Option.map expressionLocals |> Option.defaultValue [])
                                   @ expressionLocals arm.Value))
                        | BoundIs(subject, subjectLocal, pattern, resultLocal) ->
                            subjectLocal :: resultLocal :: patternLocals pattern @ expressionLocals subject
                        | BoundFail(local, value, _, _) -> local :: expressionLocals value
                        | BoundCatch(value, errorLocal, handler, resultLocal) ->
                            errorLocal :: resultLocal :: expressionLocals value @ expressionLocals handler
                        | BoundAttempt(value, _, _, resultLocal, errorLocal) ->
                            resultLocal :: errorLocal :: expressionLocals value
                        | BoundTryResult(value, _, _, _, _, resultLocal, _, _) -> resultLocal :: expressionLocals value
                        | _ -> []

                    let rec statementLocals (statement: BoundStatement) =
                        match statement with
                        | BoundLocalDeclaration(local, _, value, _)
                        | BoundAssignment(local, value, _) -> local :: expressionLocals value
                        | BoundExpressionStatement(value, _) -> expressionLocals value
                        | BoundFieldAssignment(target, value, _) -> expressionLocals target @ expressionLocals value
                        | BoundReturn(local, value, _) -> local :: expressionLocals value
                        | BoundIf(condition, yes, no, _) ->
                            expressionLocals condition
                            @ (yes |> List.collect statementLocals)
                            @ (no |> List.collect statementLocals)
                        | BoundWhile(condition, body, _) ->
                            expressionLocals condition @ (body |> List.collect statementLocals)
                        | BoundLoop(body, _)
                        | BoundBlock(body, _) -> body |> List.collect statementLocals
                        | BoundDefer(_, _, captures, _) -> captures |> List.map (fun (local, _, _, _) -> local)
                        | _ -> []

                    for application in functionApplications do
                        match Map.tryFind application.Template.FunctionId templatesByFunctionId with
                        | None -> ()
                        | Some template ->
                            let locals =
                                (template.Parameters |> List.map _.LocalId)
                                @ (template.Body.Statements |> List.collect statementLocals)
                                |> List.distinct

                            application.LocalIds <-
                                locals
                                |> List.map (fun local ->
                                    let replacement, next = SemanticContext.addLocal currentContext
                                    currentContext <- next
                                    local, replacement)

                    let semanticInterfacesById =
                        semanticInterfaces
                        |> Seq.map (fun interface' -> interface'.InterfaceId, interface')
                        |> Map.ofSeq

                    let semanticConformances = ResizeArray<SemanticConformance>(importedConformances)
                    let conformanceConstraints = Dictionary<ConformanceId, SemanticConstraint list>()

                    for conformance in conformanceDrafts do
                        let interface' = semanticInterfacesById[conformance.Interface.InterfaceId]

                        let mutable substitution =
                            List.zip interface'.Parameters conformance.InterfaceArguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList
                            |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                        let mutable nameSubstitution =
                            conformance.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.TypeId)
                            |> Map.ofList
                            |> Map.add "Self" conformance.TargetTypeId

                        match resolveConstraints nameSubstitution conformance.Syntax.Constraints with
                        | Error problem -> errors.Add problem
                        | Ok constraints -> conformanceConstraints.Add(conformance.ConformanceId, constraints)

                        let suppliedTypes =
                            conformance.Syntax.AssociatedTypes
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        let suppliedConsts =
                            conformance.Syntax.AssociatedConsts
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        let suppliedRelations =
                            conformance.Syntax.AssociatedRelations
                            |> List.choose (fun item -> item.Name |> Option.map (fun name -> name.Text, item))

                        suppliedTypes
                        |> List.groupBy fst
                        |> List.filter (snd >> List.length >> (<) 1)
                        |> List.iter (fun (name, items) ->
                            let _, duplicate = items[1]
                            errors.Add(diagnostic "SEM114" tree duplicate.Range $"duplicate associated type '{name}'"))

                        suppliedConsts
                        |> List.groupBy fst
                        |> List.filter (snd >> List.length >> (<) 1)
                        |> List.iter (fun (name, items) ->
                            let _, duplicate = items[1]
                            errors.Add(diagnostic "SEM115" tree duplicate.Range $"duplicate associated const '{name}'"))

                        suppliedRelations
                        |> List.groupBy fst
                        |> List.filter (snd >> List.length >> (<) 1)
                        |> List.iter (fun (name, items) ->
                            let _, duplicate = items[1]

                            errors.Add(
                                diagnostic "SEM199" tree duplicate.Range $"duplicate associated relation '{name}'"
                            ))

                        let associatedTypes = ResizeArray<string * TypeId>()
                        let associatedConsts = ResizeArray<string * BoundExpression>()
                        let associatedRelations = ResizeArray<string * AssociatedRelationValue>()

                        for name, defaultDescriptor in interface'.AssociatedRelations do
                            match suppliedRelations |> List.tryFind (fst >> (=) name) with
                            | Some(_, item) ->
                                match bindRelationDescriptor item.Descriptor with
                                | Ok descriptor -> associatedRelations.Add(name, descriptor)
                                | Error message -> errors.Add(diagnostic "SEM198" tree item.Range message)
                            | None -> associatedRelations.Add(name, defaultDescriptor)

                        for name, associatedTypeId, defaultType in interface'.AssociatedTypes do
                            let selected =
                                match suppliedTypes |> List.tryFind (fst >> (=) name) with
                                | Some(_, item) ->
                                    match resolveType nameSubstitution item.Value with
                                    | Ok typeId -> Some typeId
                                    | Error problem ->
                                        errors.Add problem
                                        None
                                | None ->
                                    match defaultType with
                                    | Some typeId -> Some(substituteType substitution Set.empty typeId)
                                    | None ->
                                        errors.Add(
                                            diagnostic
                                                "SEM096"
                                                tree
                                                conformance.Syntax.Range
                                                $"conformance must define associated type '{name}'"
                                        )

                                        None

                            selected
                            |> Option.iter (fun typeId ->
                                associatedTypes.Add(name, typeId)
                                substitution <- Map.add associatedTypeId typeId substitution
                                nameSubstitution <- Map.add $"Self.{name}" typeId nameSubstitution)

                        for name, typeId, defaultValue in interface'.AssociatedConsts do
                            let typeId = substituteType substitution Set.empty typeId

                            match suppliedConsts |> List.tryFind (fst >> (=) name) with
                            | Some(_, item) ->
                                match item.Value with
                                | None ->
                                    errors.Add(
                                        diagnostic
                                            "SEM097"
                                            tree
                                            item.Range
                                            $"associated const '{name}' requires a value"
                                    )
                                | Some value ->
                                    match bindConst typeId value with
                                    | Ok value -> associatedConsts.Add(name, value)
                                    | Error problem -> errors.Add problem
                            | None ->
                                match defaultValue with
                                | Some value -> associatedConsts.Add(name, { value with Type = typeId })
                                | None ->
                                    errors.Add(
                                        diagnostic
                                            "SEM097"
                                            tree
                                            conformance.Syntax.Range
                                            $"conformance must define associated const '{name}'"
                                    )

                        let knownAssociatedTypes =
                            interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name) |> Set.ofList

                        let knownAssociatedConsts =
                            interface'.AssociatedConsts |> List.map (fun (name, _, _) -> name) |> Set.ofList

                        let knownAssociatedRelations =
                            interface'.AssociatedRelations |> List.map fst |> Set.ofList

                        suppliedTypes
                        |> List.filter (fst >> knownAssociatedTypes.Contains >> not)
                        |> List.iter (fun (name, item) ->
                            errors.Add(diagnostic "SEM098" tree item.Range $"unknown associated type '{name}'"))

                        suppliedConsts
                        |> List.filter (fst >> knownAssociatedConsts.Contains >> not)
                        |> List.iter (fun (name, item) ->
                            errors.Add(diagnostic "SEM107" tree item.Range $"unknown associated const '{name}'"))

                        suppliedRelations
                        |> List.filter (fst >> knownAssociatedRelations.Contains >> not)
                        |> List.iter (fun (name, item) ->
                            errors.Add(diagnostic "SEM200" tree item.Range $"unknown associated relation '{name}'"))

                        let bindings = ResizeArray<FunctionId * FunctionId>()

                        for method in interface'.Methods do
                            let explicit =
                                headers
                                |> Seq.filter (fun header ->
                                    header.ConformanceId = Some conformance.ConformanceId
                                    && header.Name = method.Name)
                                |> Seq.toList

                            let inherent =
                                headers
                                |> Seq.filter (fun header ->
                                    header.ConformanceId.IsNone
                                    && header.OwnerTypeId = Some conformance.TargetTypeId
                                    && header.Name = method.Name)
                                |> Seq.toList

                            let candidates = if explicit.IsEmpty then inherent else explicit

                            let exact =
                                candidates
                                |> List.filter (fun candidate ->
                                    if
                                        not candidate.Constraints.IsEmpty
                                        || candidate.GenericParameters.Length <> method.GenericParameters.Length
                                    then
                                        false
                                    else
                                        let methodSubstitution =
                                            List.zip method.GenericParameters candidate.GenericParameters
                                            |> List.map (fun (source, target) -> source.TypeId, target.TypeId)
                                            |> List.fold
                                                (fun state (source, target) -> Map.add source target state)
                                                substitution

                                        candidate.ParameterUsings = method.ParameterUsings
                                        && candidate.ParameterModes = method.ParameterModes
                                        && candidate.ParameterTypes = (method.ParameterTypes
                                                                       |> List.map (
                                                                           substituteType methodSubstitution Set.empty
                                                                       ))
                                        && candidate.ResultType = substituteType
                                            methodSubstitution
                                            Set.empty
                                            method.ResultType
                                        && candidate.FailureType = (method.FailureType
                                                                    |> Option.map (
                                                                        substituteType methodSubstitution Set.empty
                                                                    )))

                            match exact with
                            | [ candidate ] -> bindings.Add(method.FunctionId, candidate.FunctionId)
                            | [] when method.HasDefault -> bindings.Add(method.FunctionId, method.FunctionId)
                            | [] ->
                                errors.Add(
                                    diagnostic
                                        "SEM100"
                                        tree
                                        conformance.Syntax.Range
                                        $"no exact inherent member satisfies '{method.Name}'"
                                )
                            | _ ->
                                errors.Add(
                                    diagnostic
                                        "SEM101"
                                        tree
                                        conformance.Syntax.Range
                                        $"multiple exact members satisfy '{method.Name}'"
                                )

                        let knownMethods = interface'.Methods |> List.map _.Name |> Set.ofList

                        conformance.Syntax.Methods
                        |> List.choose _.Name
                        |> List.filter (_.Text >> knownMethods.Contains >> not)
                        |> List.iter (fun name ->
                            errors.Add(
                                diagnostic "SEM102" tree name.Range $"unknown conformance function '{name.Text}'"
                            ))

                        semanticConformances.Add
                            { ConformanceId = conformance.ConformanceId
                              TargetTypeId = conformance.TargetTypeId
                              InterfaceId = interface'.InterfaceId
                              InterfaceArguments = conformance.InterfaceArguments
                              AssociatedTypes = associatedTypes |> Seq.toList
                              AssociatedConsts = associatedConsts |> Seq.toList
                              AssociatedRelations = associatedRelations |> Seq.toList
                              MethodBindings = bindings |> Seq.toList }

                    for conformance in semanticConformances do
                        let interface': SemanticInterface = semanticInterfacesById[conformance.InterfaceId]

                        let origin =
                            conformanceDrafts
                            |> Seq.tryFind (fun draft -> draft.ConformanceId = conformance.ConformanceId)
                            |> Option.map _.Syntax.Range
                            |> Option.defaultValue (TextRange.create 0 0)

                        if
                            interface'.Parameters.Length = conformance.InterfaceArguments.Length
                            && interface'.AssociatedTypes.Length = conformance.AssociatedTypes.Length
                        then
                            let substitution =
                                ((List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                                 @ (List.zip
                                     (interface'.AssociatedTypes |> List.map (fun (_, typeId, _) -> typeId))
                                     (conformance.AssociatedTypes |> List.map snd)))
                                |> Map.ofList
                                |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                            let declared =
                                conformanceConstraints
                                |> _.TryGetValue(conformance.ConformanceId)
                                |> function
                                    | true, constraints -> constraints
                                    | _ -> []

                            for prerequisite in interface'.Constraints do
                                let subject = substituteType substitution Set.empty prerequisite.Subject

                                let arguments =
                                    prerequisite.Arguments |> List.map (substituteType substitution Set.empty)

                                let satisfied =
                                    semanticConformances
                                    |> Seq.exists (fun candidate ->
                                        candidate.TargetTypeId = subject
                                        && candidate.InterfaceId = prerequisite.InterfaceId
                                        && candidate.InterfaceArguments = arguments)
                                    || (declared
                                        |> List.exists (fun constraint' ->
                                            constraint'.Subject = subject
                                            && constraint'.InterfaceId = prerequisite.InterfaceId
                                            && constraint'.Arguments = arguments))

                                if not satisfied then
                                    errors.Add(
                                        diagnostic
                                            "SEM187"
                                            tree
                                            origin
                                            "conformance does not satisfy an interface prerequisite"
                                    )

                    let allBoundFunctions =
                        Seq.append functions (functionTemplates |> Seq.map _.Function) |> Seq.toList

                    let functionsById =
                        allBoundFunctions
                        |> Seq.map (fun function' -> function'.FunctionId, function')
                        |> Map.ofSeq

                    let applicationTemplatesById =
                        functionApplications
                        |> Seq.map (fun application -> application.FunctionId, application.Template.FunctionId)
                        |> Map.ofSeq

                    let rec cleanupSafe visiting functionId =
                        if Set.contains functionId visiting then
                            true
                        else
                            let bodyFunctionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId

                            match Map.tryFind bodyFunctionId functionsById with
                            | None -> false
                            | Some function' when function'.FailureType.IsSome -> false
                            | Some function' ->
                                let visiting = Set.add functionId visiting

                                let rec expressionSafe (expression: BoundExpression) =
                                    let many values = values |> List.forall expressionSafe

                                    match expression.Kind with
                                    | BoundPanic
                                    | BoundTrap
                                    | BoundBoxCreate _
                                    | BoundInterfaceCall _
                                    | BoundFail _ -> false
                                    | BoundCall(target, _, _, arguments) ->
                                        many arguments && cleanupSafe visiting target
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundField(nested, _)
                                    | BoundIs(nested, _, _, _) -> expressionSafe nested
                                    | BoundUnary _ -> false
                                    | BoundBinary(left, operation, right) ->
                                        expressionSafe left
                                        && expressionSafe right
                                        && (match operation with
                                            | BoundDivide
                                            | BoundRemainder -> false
                                            | _ -> true)
                                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                    | BoundSumCase(_, _, values) -> many values
                                    | BoundMatch(subject, _, arms, _) ->
                                        expressionSafe subject
                                        && (arms
                                            |> List.forall (fun arm ->
                                                arm.Condition |> Option.forall expressionSafe
                                                && expressionSafe arm.Value))
                                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                                    | BoundAttempt(value, _, _, _, _)
                                    | BoundTryResult(value, _, _, _, _, _, _, _) -> expressionSafe value
                                    | _ -> true

                                let rec statementSafe (statement: BoundStatement) =
                                    match statement with
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> expressionSafe value
                                    | BoundFieldAssignment(target, value, _) ->
                                        expressionSafe target && expressionSafe value
                                    | BoundIf(condition, yes, no, _) ->
                                        expressionSafe condition
                                        && List.forall statementSafe yes
                                        && List.forall statementSafe no
                                    | BoundWhile(condition, body, _) ->
                                        expressionSafe condition && List.forall statementSafe body
                                    | BoundLoop(body, _)
                                    | BoundBlock(body, _) -> List.forall statementSafe body
                                    | BoundDefer(_, target, _, _) -> cleanupSafe visiting target
                                    | BoundUse(_, _, target, value, _) ->
                                        expressionSafe value && cleanupSafe visiting target
                                    | _ -> true

                                function'.Body.Statements |> List.forall statementSafe

                    let rec effectSafe visiting functionId =
                        if Set.contains functionId visiting then
                            true
                        else
                            let bodyFunctionId =
                                Map.tryFind functionId applicationTemplatesById
                                |> Option.defaultValue functionId

                            match Map.tryFind bodyFunctionId functionsById with
                            | None -> false
                            | Some function' ->
                                let visiting = Set.add functionId visiting

                                let rec expressionSafe (expression: BoundExpression) =
                                    let many values = values |> List.forall expressionSafe

                                    match expression.Kind with
                                    | BoundBoxCreate _ -> false
                                    | BoundCall(target, _, _, arguments) -> many arguments && effectSafe visiting target
                                    | BoundInterfaceCall(_, _, slot, _, _, arguments) ->
                                        many arguments
                                        && (semanticInterfaces
                                            |> Seq.collect _.Methods
                                            |> Seq.tryFind (fun method' -> method'.FunctionId = slot)
                                            |> Option.exists (fun method' -> method'.Pure && method'.NoAlloc))
                                    | BoundTransfer(_, _, nested)
                                    | BoundOpaquePack(_, nested)
                                    | BoundErasedPack(_, _, nested)
                                    | BoundPass(_, _, _, _, nested)
                                    | BoundUnary(_, nested)
                                    | BoundField(nested, _)
                                    | BoundIs(nested, _, _, _)
                                    | BoundFail(_, nested, _, _)
                                    | BoundAttempt(nested, _, _, _, _)
                                    | BoundTryResult(nested, _, _, _, _, _, _, _) -> expressionSafe nested
                                    | BoundBinary(left, _, right) -> expressionSafe left && expressionSafe right
                                    | BoundProduct(_, fields) -> fields |> List.forall (snd >> expressionSafe)
                                    | BoundSumCase(_, _, values) -> many values
                                    | BoundMatch(subject, _, arms, _) ->
                                        expressionSafe subject
                                        && (arms
                                            |> List.forall (fun arm ->
                                                arm.Condition |> Option.forall expressionSafe
                                                && expressionSafe arm.Value))
                                    | BoundCatch(value, _, handler, _) -> expressionSafe value && expressionSafe handler
                                    | _ -> true

                                let rec statementSafe =
                                    function
                                    | BoundLocalDeclaration(_, _, value, _)
                                    | BoundAssignment(_, value, _)
                                    | BoundExpressionStatement(value, _)
                                    | BoundReturn(_, value, _) -> expressionSafe value
                                    | BoundFieldAssignment(target, value, _) ->
                                        expressionSafe target && expressionSafe value
                                    | BoundIf(condition, yes, no, _) ->
                                        expressionSafe condition
                                        && List.forall statementSafe yes
                                        && List.forall statementSafe no
                                    | BoundWhile(condition, body, _) ->
                                        expressionSafe condition && List.forall statementSafe body
                                    | BoundLoop(body, _)
                                    | BoundBlock(body, _) -> List.forall statementSafe body
                                    | BoundDefer(_, target, _, _) -> effectSafe visiting target
                                    | BoundUse(_, _, target, value, _) ->
                                        expressionSafe value && effectSafe visiting target
                                    | _ -> true

                                function'.Body.Statements |> List.forall statementSafe

                    allBoundFunctions
                    |> Seq.filter _.IsCleanup
                    |> Seq.filter (fun cleanup -> not (cleanupSafe Set.empty cleanup.FunctionId))
                    |> Seq.iter (fun cleanup ->
                        errors.Add(
                            diagnostic
                                "SEM168"
                                tree
                                cleanup.Origin
                                "@cleanup must be transitively noalloc, no_panic, no_trap, and infallible"
                        ))

                    for conformance in semanticConformances do
                        let interface' = semanticInterfacesById[conformance.InterfaceId]

                        for slot, target in conformance.MethodBindings do
                            match interface'.Methods |> List.tryFind (fun method' -> method'.FunctionId = slot) with
                            | Some method' when
                                ((method'.Pure || method'.NoAlloc) && not (effectSafe Set.empty target))
                                || ((method'.NoPanic || method'.NoTrap) && not (cleanupSafe Set.empty target))
                                ->
                                errors.Add(
                                    diagnostic
                                        "SEM191"
                                        tree
                                        functionsById[target].Origin
                                        "interface implementation exceeds its pure/noalloc effect ceiling"
                                )
                            | _ -> ()

                    allBoundFunctions
                    |> Seq.collect (fun function' -> function'.Body.Statements |> List.collect statementDeferredTargets)
                    |> Seq.distinct
                    |> Seq.filter (cleanupSafe Set.empty >> not)
                    |> Seq.iter (fun target ->
                        let thunk = functionsById[target]

                        errors.Add(
                            diagnostic
                                "SEM168"
                                tree
                                thunk.Origin
                                "defer action must be transitively noalloc, no_panic, no_trap, and infallible"
                        ))

                    let exactFunction functionId =
                        Map.tryFind functionId applicationTemplatesById
                        |> Option.defaultValue functionId
                        |> fun target -> Map.tryFind target functionsById

                    let interfaceTargets subject interfaceId slot =
                        let targets exact =
                            semanticConformances
                            |> Seq.filter (fun conformance ->
                                conformance.InterfaceId = interfaceId
                                && (not exact || conformance.TargetTypeId = subject))
                            |> Seq.choose (fun conformance ->
                                conformance.MethodBindings |> List.tryFind (fst >> (=) slot) |> Option.map snd)
                            |> Seq.distinct
                            |> Seq.toList

                        match targets true with
                        | [] -> targets false
                        | exact -> exact

                    let directTakenLocal (value: BoundExpression) =
                        match value with
                        | { Kind = BoundPass(index, Take, true, _, { Kind = BoundLocal local }) } -> Some(index, local)
                        | _ -> None

                    let directDisposition target =
                        match exactFunction target with
                        | Some function' when function'.FailureType.IsSome -> None
                        | Some function' when function'.IsCleanup -> Some(Discharged target)
                        | Some _ -> Some(Committed target)
                        | None ->
                            importedFunctions
                            |> List.tryFind (fun imported -> imported.FunctionId = target)
                            |> Option.bind (fun imported ->
                                if imported.FailureType.IsSome then None
                                elif imported.IsCleanup then Some(Discharged target)
                                else Some(Committed target))

                    let analyzeParameter (function': BoundFunction) (parameter: BoundParameter) =
                        let rec analyzeExpression inFailurePayload (value: BoundExpression) =
                            let many values =
                                values
                                |> List.map (analyzeExpression inFailurePayload)
                                |> List.fold
                                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                        Set.union dispositions nextDispositions,
                                        Set.union dependencies nextDependencies)
                                    (Set.empty, Set.empty)

                            let call target values =
                                let nested = many values

                                values
                                |> List.choose directTakenLocal
                                |> List.filter (snd >> (=) parameter.LocalId)
                                |> List.fold
                                    (fun (dispositions, dependencies) (index, _) ->
                                        match directDisposition target with
                                        | Some disposition -> Set.add disposition dispositions, dependencies
                                        | None -> dispositions, Set.add (target, index) dependencies)
                                    nested

                            match value.Kind with
                            | BoundTransfer(true, _, { Kind = BoundLocal local }) when local = parameter.LocalId ->
                                if inFailurePayload then
                                    Set.singleton Returned, Set.empty
                                else
                                    Set.empty, Set.empty
                            | BoundCall(target, _, _, values) -> call target values
                            | BoundInterfaceCall(subject, interfaceId, slot, _, _, values) ->
                                interfaceTargets subject interfaceId slot
                                |> List.map (fun target -> call target values)
                                |> List.fold
                                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                        Set.union dispositions nextDispositions,
                                        Set.union dependencies nextDependencies)
                                    (many values)
                            | BoundBoxCreate(_, _, values) ->
                                let dispositions, dependencies = many values

                                values
                                |> List.choose directTakenLocal
                                |> List.filter (snd >> (=) parameter.LocalId)
                                |> List.fold
                                    (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                                    (dispositions, dependencies)
                            | BoundFail(_, nested, _, BoundPropagate _) -> analyzeExpression true nested
                            | BoundFail(_, nested, _, BoundCapture) -> analyzeExpression false nested
                            | BoundTransfer(_, _, nested)
                            | BoundOpaquePack(_, nested)
                            | BoundErasedPack(_, _, nested)
                            | BoundPass(_, _, _, _, nested)
                            | BoundUnary(_, nested)
                            | BoundField(nested, _)
                            | BoundIs(nested, _, _, _) -> analyzeExpression inFailurePayload nested
                            | BoundBinary(left, _, right) -> many [ left; right ]
                            | BoundProduct(_, fields) -> fields |> List.map snd |> many
                            | BoundSumCase(_, _, values) -> many values
                            | BoundMatch(subject, _, arms, _) ->
                                subject
                                :: (arms
                                    |> List.collect (fun arm -> (arm.Condition |> Option.toList) @ [ arm.Value ]))
                                |> many
                            | BoundCatch(value, _, handler, _) -> many [ value; handler ]
                            | BoundAttempt(nested, _, _, _, _)
                            | BoundTryResult(nested, _, _, _, _, _, _, _) -> analyzeExpression inFailurePayload nested
                            | _ -> Set.empty, Set.empty

                        let rec statement =
                            function
                            | BoundLocalDeclaration(_, _, value, _)
                            | BoundAssignment(_, value, _)
                            | BoundExpressionStatement(value, _)
                            | BoundReturn(_, value, _) -> analyzeExpression false value
                            | BoundFieldAssignment(target, value, _) ->
                                let firstDispositions, firstDependencies = analyzeExpression false target
                                let secondDispositions, secondDependencies = analyzeExpression false value

                                Set.union firstDispositions secondDispositions,
                                Set.union firstDependencies secondDependencies
                            | BoundIf(condition, yes, no, _) ->
                                sequence (BoundExpressionStatement(condition, condition.Origin) :: yes @ no)
                            | BoundWhile(condition, body, _) ->
                                sequence (BoundExpressionStatement(condition, condition.Origin) :: body)
                            | BoundLoop(body, _)
                            | BoundBlock(body, _) -> sequence body
                            | BoundUse(_, _, target, value, _) ->
                                let dispositions, dependencies = analyzeExpression false value

                                if value.Kind = BoundLocal parameter.LocalId then
                                    Set.add (Discharged target) dispositions, dependencies
                                else
                                    dispositions, dependencies
                            | BoundDefer(_, target, captures, _) when
                                captures
                                |> List.exists (fun (local, mode, _, _) -> local = parameter.LocalId && mode = Take)
                                ->
                                Set.singleton (Discharged target), Set.empty
                            | _ -> Set.empty, Set.empty

                        and sequence statements =
                            statements
                            |> List.map statement
                            |> List.fold
                                (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                    Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                                (Set.empty, Set.empty)

                        sequence function'.Body.Statements

                    let requiredParameters (function': BoundFunction) =
                        function'.Parameters
                        |> List.mapi (fun index parameter -> index, parameter)
                        |> List.filter (fun (_, parameter) ->
                            function'.FailureType.IsSome
                            && parameter.Mode = Take
                            && not (isDispositionCopy Set.empty parameter.Type))

                    let analyses =
                        allBoundFunctions
                        |> List.collect (fun function' ->
                            requiredParameters function'
                            |> List.map (fun (index, parameter) ->
                                (function'.FunctionId, index), analyzeParameter function' parameter))
                        |> Map.ofList

                    let mutable summaries =
                        importedFunctions
                        |> List.collect (fun imported ->
                            imported.TakeFailureDispositions
                            |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
                        |> List.fold
                            (fun state (key, values) -> Map.add key values state)
                            (analyses |> Map.map (fun _ (dispositions, _) -> dispositions))

                    let mutable changed = true

                    while changed do
                        changed <- false

                        for KeyValue(key, (direct, dependencies)) in analyses do
                            let resolved =
                                dependencies
                                |> Seq.fold
                                    (fun state (target, index) ->
                                        let target =
                                            Map.tryFind target applicationTemplatesById |> Option.defaultValue target

                                        Map.tryFind (target, index) summaries
                                        |> Option.map (Set.union state)
                                        |> Option.defaultValue state)
                                    direct

                            if Map.tryFind key summaries <> Some resolved then
                                summaries <- Map.add key resolved summaries
                                changed <- true

                    let finalizeFunction (function': BoundFunction) =
                        let dispositions =
                            requiredParameters function'
                            |> List.map (fun (index, parameter) ->
                                let key = function'.FunctionId, index

                                let values =
                                    match Map.tryFind key analyses with
                                    | Some(_, dependencies) when
                                        dependencies
                                        |> Set.forall (fun dependency ->
                                            Map.tryFind dependency summaries |> Option.exists (Set.isEmpty >> not))
                                        ->
                                        Map.tryFind key summaries |> Option.defaultValue Set.empty
                                    | _ -> Set.empty

                                if values.IsEmpty then
                                    errors.Add(
                                        diagnostic
                                            "SEM174"
                                            tree
                                            parameter.Origin
                                            $"fallible Take owner '{parameter.Name}' has no verified Returned, Transferred, Discharged, or Committed disposition"
                                    )

                                index, values |> Set.toList)

                        { function' with
                            TakeFailureDispositions = dispositions }

                    let finalizedFunctions = functions |> Seq.map finalizeFunction |> Seq.toList

                    let finalizedFunctionTemplates =
                        functionTemplates
                        |> Seq.map (fun template ->
                            { template with
                                Function = finalizeFunction template.Function })
                        |> Seq.toList

                    let dispositionRows
                        (functionId: FunctionId)
                        (parameterModes: PassingMode list)
                        (parameterTypes: TypeId list)
                        (failureType: TypeId option)
                        =
                        if failureType.IsSome then
                            List.zip parameterModes parameterTypes
                            |> List.indexed
                            |> List.choose (fun (index, (mode, typeId)) ->
                                if mode = Take && not (isDispositionCopy Set.empty typeId) then
                                    Map.tryFind (functionId, index) summaries
                                    |> Option.map (Set.toList >> fun values -> index, values)
                                else
                                    None)
                        else
                            []

                    let finalizedInterfaces =
                        semanticInterfaces
                        |> Seq.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        let implementations =
                                            semanticConformances
                                            |> Seq.choose (fun conformance ->
                                                if conformance.InterfaceId = interface'.InterfaceId then
                                                    conformance.MethodBindings
                                                    |> List.tryFind (fst >> (=) method'.FunctionId)
                                                    |> Option.map snd
                                                else
                                                    None)
                                            |> Seq.distinct
                                            |> Seq.toList

                                        let candidates =
                                            implementations
                                            |> List.map (fun target ->
                                                dispositionRows
                                                    target
                                                    method'.ParameterModes
                                                    method'.ParameterTypes
                                                    method'.FailureType)
                                            |> List.distinct

                                        let dispositions =
                                            if not method'.TakeFailureDispositions.IsEmpty then
                                                method'.TakeFailureDispositions
                                            else
                                                match candidates with
                                                | [ values ] -> values
                                                | _ -> []

                                        if
                                            (method'.FailureType.IsSome
                                             && List.zip method'.ParameterModes method'.ParameterTypes
                                                |> List.exists (fun (mode, typeId) ->
                                                    mode = Take && not (isDispositionCopy Set.empty typeId)))
                                            && (dispositions.IsEmpty || candidates |> List.exists ((<>) dispositions))
                                        then
                                            errors.Add(
                                                diagnostic
                                                    "SEM174"
                                                    tree
                                                    (TextRange.create 0 0)
                                                    $"fallible Take interface method '{method'.Name}' has no single verified disposition"
                                            )

                                        { method' with
                                            TakeFailureDispositions = dispositions }) })
                        |> Seq.toList

                    for draft in opaqueDrafts.Values do
                        if draft.ImplementerTypeId.IsNone then
                            errors.Add(
                                diagnostic
                                    "SEM186"
                                    tree
                                    draft.Interface.Origin
                                    "opaque return has no verified concrete implementer"
                            )

                    if errors.Count > 0 then
                        Error(errors |> Seq.toList)
                    else
                        Ok
                            { ModuleId = moduleId
                              Context = currentContext
                              Name = moduleName
                              FileId = tree.FileId
                              Types =
                                (ordinaryTypes
                                 |> List.filter (fun definition -> not (applicationsById.ContainsKey definition.TypeId)))
                                @ erasedDefinitions
                              TypeTemplates = templates
                              TypeApplications =
                                applications
                                |> Seq.map (fun application ->
                                    { TypeId = application.TypeId
                                      TemplateTypeId = applicationTemplateId application.Template
                                      Arguments = application.Arguments
                                      FieldIds = application.FieldIds
                                      CaseIds = application.CaseIds
                                      Concrete =
                                        application.ImportedConcrete
                                        |> Option.defaultWith (fun () -> isConcrete Set.empty application.TypeId) })
                                |> Seq.toList
                              FixedArrays = importedFixedArrays
                              Functions = finalizedFunctions
                              FunctionTemplates = finalizedFunctionTemplates
                              FunctionApplications =
                                functionApplications
                                |> Seq.map (fun application ->
                                    { FunctionId = application.FunctionId
                                      BodyId = application.BodyId
                                      TemplateFunctionId = application.Template.FunctionId
                                      Arguments = application.Arguments
                                      LocalIds = application.LocalIds
                                      Concrete = application.Arguments |> List.forall (isConcrete Set.empty) })
                                |> Seq.toList
                              ImportedFunctions = importedFunctions
                              Interfaces = finalizedInterfaces
                              Conformances = semanticConformances |> Seq.toList
                              OpaqueInterfaces =
                                opaqueDrafts.Values
                                |> Seq.choose (fun draft ->
                                    match draft.FunctionId, draft.ImplementerTypeId with
                                    | Some functionId, Some implementer ->
                                        Some
                                            { TypeId = draft.TypeId
                                              FunctionId = functionId
                                              InterfaceId = draft.Interface.InterfaceId
                                              InterfaceArguments = draft.InterfaceArguments
                                              ImplementerTypeId = implementer }
                                    | _ -> None)
                                |> Seq.toList
                              ErasedInterfaces =
                                erasedDrafts.Values
                                |> Seq.map (fun draft ->
                                    { TypeId = draft.TypeId
                                      InterfaceId = draft.Interface.InterfaceId
                                      InterfaceArguments = draft.InterfaceArguments })
                                |> Seq.toList }

    let bindModule context tree =
        bindModuleCore [] [] [] [] [] [] [] [] context tree

    let bindModuleWithImports
        importedTypes
        importedTypeTemplates
        importedTypeApplications
        importedFixedArrays
        importedFunctions
        importedTemplates
        importedInterfaces
        importedConformances
        context
        tree
        =
        bindModuleCore
            importedTypes
            importedTypeTemplates
            importedTypeApplications
            importedFixedArrays
            importedFunctions
            importedTemplates
            importedInterfaces
            importedConformances
            context
            tree

[<RequireQualifiedAccess>]
module EntryPoint =
    let private diagnostic id (module': BoundModule) range message =
        { Id = id
          Category = Semantic
          Stage = "entry-point"
          FileId = Some module'.FileId
          Range = Some range
          Message = message
          Related = []
          Notes = [] }

    let validateExecutable (builtins: BuiltinTypes) (module': BoundModule) =
        if module'.Name <> "Main" then
            Error [ diagnostic "SEM007" module' (TextRange.create 0 0) "entry source must declare module Main" ]
        else
            match
                module'.Functions
                |> List.filter (fun function' -> function'.OwnerTypeId.IsNone && function'.Name = "Main")
            with
            | [] -> Error [ diagnostic "SEM001" module' (TextRange.create 0 0) "entry module has no Main function" ]
            | _ :: second :: _ ->
                Error [ diagnostic "SEM003" module' second.Origin "entry module has duplicate Main functions" ]
            | [ main ] when not main.Exported ->
                Error [ diagnostic "SEM002" module' main.Origin "Main must be exported" ]
            | [ main ] when
                match main.Parameters with
                | [] -> false
                | [ parameter ] ->
                    not (
                        parameter.IsUsing
                        && parameter.Mode = Look
                        && parameter.Type = builtins.Allocator
                    )
                | _ -> true
                ->
                Error [ diagnostic "SEM004" module' main.Origin "Main accepts only one 'using Allocator' parameter" ]
            | [ main ] when main.ResultType <> builtins.I32 ->
                Error [ diagnostic "SEM005" module' main.Origin "Main must return i32" ]
            | [ main ] when main.FailureType.IsSome ->
                Error
                    [ diagnostic
                          "SEM138"
                          module'
                          main.Origin
                          "Main typed failure requires the later Startup failure policy" ]
            | [ main ] -> Ok { Module = module'; Main = main }
