namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

type MirPhase =
    | SemanticGeneric
    | Instantiated
    | Specialized
    | Primitive
    | CodegenReady

type SemanticGenericState = class end
type InstantiatedState = class end
type SpecializedState = class end
type PrimitiveState = class end
type CodegenReadyState = class end
type BlockId = private BlockId of int

[<RequireQualifiedAccess>]
module BlockId =
    let create value = BlockId value
    let value (BlockId value) = value

type MirUnaryOperator =
    | MirNegate
    | MirNot
    | MirUSizeFromU8
    | MirViewRead
    | MirStringByteCount
    | MirStringAsBytes
    | MirBoxGet
    | MirBoxGetMut
    | MirSpanCount
    | MirMutableSpanCount
    | MirMutableSpanAsSpan
    | MirSpanUtf8View
    | MirSpanIter
    | MirMutableSpanIter
    | MirMutableSpanMut
    | MirSpanNext
    | MirMutableSpanNext
    | MirFixedArrayCount
    | MirFixedArrayAsSpan
    | MirFixedArrayAsMutableSpan
    | MirListCount
    | MirListCapacity
    | MirListIsEmpty
    | MirListAsSpan
    | MirListAsMutableSpan
    | MirListIntoIter
    | MirListNext
    | MirListDischargeRemaining
    | MirOwnedArrayFromList
    | MirSmallListCreate
    | MirSmallListDischargeRemaining
    | MirSmallListCount
    | MirSmallListCapacity
    | MirSmallListClear
    | MirSmallListIntoIter
    | MirSmallListAsSpan
    | MirSmallListAsMutableSpan

type MirBinaryOperator =
    | MirAdd
    | MirSubtract
    | MirMultiply
    | MirDivide
    | MirRemainder
    | MirEqual
    | MirNotEqual
    | MirLess
    | MirLessEqual
    | MirGreater
    | MirGreaterEqual
    | MirAnd
    | MirStringGetByteChecked
    | MirSpanPrefix
    | MirSpanGetChecked
    | MirMutableSpanGetChecked
    | MirMutableSpanGetMutChecked
    | MirFixedArrayGetChecked
    | MirFixedArrayGetMutChecked
    | MirFixedArrayIndex
    | MirFixedArrayIntoIter
    | MirListGetChecked
    | MirListAddReserved
    | MirSmallListRemove
    | MirSmallListDrain

type MirValueKind =
    | MirInt32Constant of int32
    | MirInt64Constant of int64
    | MirUnsignedConstant of uint64
    | MirStringConstant of byte array
    | MirBooleanConstant of bool
    | MirUnitConstant
    | MirLoadLocal of LocalId
    | MirFunctionAddress of FunctionId
    | MirTransfer of bool * CleanupId option * MirValue
    | MirPass of int * PassingMode * bool * CleanupId option * MirValue
    | MirCall of FunctionId * MirValue list
    | MirInterfaceCall of TypeId * InterfaceId * FunctionId * MirValue list
    | MirOpaquePack of TypeId * MirValue
    | MirErasedPack of TypeId * InterfaceId * MirValue
    | MirUnary of MirUnaryOperator * MirValue
    | MirBinary of MirValue * MirBinaryOperator * MirValue
    | MirProduct of TypeId * (FieldId * MirValue) list
    | MirFixedArrayValue of MirValue list
    | MirFixedArrayRepeat of MirValue * uint64
    | MirField of MirValue * FieldId
    | MirSumCase of TypeId * CaseId * MirValue list
    | MirCaseTest of MirValue * CaseId
    | MirCasePayload of MirValue * CaseId * FieldId
    | MirInvokeSuccess of BlockId
    | MirInvokeFailure of BlockId

and MirValue = { Kind: MirValueKind; Type: TypeId }

type MirCleanupAction =
    | MirDeferredThunk of FunctionId * (LocalId * PassingMode * TypeId * CleanupId option) list
    | MirStaticCleanup of LocalId * TypeId * FunctionId

type MirInstruction =
    | MirDeclareLocal of LocalId * bool * TypeId
    | MirStoreLocal of LocalId * MirValue
    | MirStoreField of LocalId * (TypeId * FieldId) list * MirValue
    | MirEvaluate of MirValue
    | MirRegisterCleanup of CleanupId * MirCleanupAction
    | MirRunCleanups of CleanupId list
    | MirStorageReclaim of LocalId * TypeId

type MirTerminator =
    | MirReturn of MirValue
    | MirFail of MirValue
    | MirInvoke of FunctionId * MirValue list * BlockId * BlockId
    | MirInvokeNoPanic of FunctionId * MirValue list * BlockId
    | MirInvokePanic of FunctionId * MirValue list * BlockId * BlockId
    | MirInvokeFailurePanic of FunctionId * MirValue list * BlockId * BlockId * BlockId
    | MirInterfaceInvoke of TypeId * InterfaceId * FunctionId * MirValue list * BlockId * BlockId
    | MirInterfaceInvokePanic of TypeId * InterfaceId * FunctionId * MirValue list * BlockId * BlockId
    | MirInterfaceInvokeFailurePanic of TypeId * InterfaceId * FunctionId * MirValue list * BlockId * BlockId * BlockId
    | MirBoxCreate of TypeId * TypeId * MirValue list * BlockId * BlockId
    | MirSystemBoxAllocate of TypeId * TypeId * MirValue list * BlockId * BlockId
    | MirListReserve of MirValue * MirValue * BlockId * BlockId
    | MirSystemListReserve of MirValue * MirValue * BlockId * BlockId
    | MirSmallListAdd of MirValue * MirValue * BlockId * BlockId
    | MirSmallListSet of MirValue * MirValue * MirValue * BlockId * BlockId
    | MirTryResult of MirValue * CaseId * BlockId * CaseId * BlockId
    | MirPanic
    | MirTrap
    | MirGoto of BlockId
    | MirBranch of MirValue * BlockId * BlockId
    | MirUnreachable

type MirBlock =
    { Id: BlockId
      Instructions: MirInstruction list
      Terminator: MirTerminator option }

type MirParameter =
    { LocalId: LocalId
      Role: ParameterRole
      Mode: PassingMode
      Type: TypeId }

type MirFunction =
    { FunctionId: FunctionId
      BodyId: BodyId
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      Pure: bool
      NoAlloc: bool
      Relations: RelationDescriptor
      Parameters: MirParameter list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      Blocks: MirBlock list }

type MirFieldDefinition =
    { FieldId: FieldId
      Name: string
      Type: TypeId }

type MirTypeKind =
    | MirStruct
    | MirViewStruct
    | MirEnum
    | MirFlagsEnum
    | MirUnion
    | MirOpaque of TypeId
    | MirErasedInterface of InterfaceId
    | MirBox of TypeId
    | MirView of TypeId
    | MirMutView of TypeId
    | MirSpan of TypeId
    | MirMutableSpan of TypeId
    | MirList of TypeId
    | MirSmallList of TypeId * TypeId * uint64
    | MirOwnedArray of TypeId

type MirCaseDefinition =
    { CaseId: CaseId
      Name: string
      Fields: MirFieldDefinition list }

type MirTypeDefinition =
    { TypeId: TypeId
      Name: string
      Kind: MirTypeKind
      MoveOnlyRoot: bool
      MustDropRoot: bool
      Fields: MirFieldDefinition list
      Cases: MirCaseDefinition list }

type MirGenericParameter = { TypeId: TypeId }

type MirTypeTemplate =
    { Definition: MirTypeDefinition
      Parameters: MirGenericParameter list }

type MirTypeApplication =
    { TypeId: TypeId
      TemplateTypeId: TypeId
      Arguments: TypeId list
      FieldIds: (FieldId * FieldId) list
      CaseIds: (CaseId * CaseId) list
      Concrete: bool }

type MirFixedArray =
    { TypeId: TypeId
      ElementTypeId: TypeId
      Length: uint64 }

type MirFunctionTemplate =
    { Function: MirFunction
      Parameters: MirGenericParameter list }

type MirFunctionApplication =
    { FunctionId: FunctionId
      BodyId: BodyId
      TemplateFunctionId: FunctionId
      Arguments: TypeId list
      LocalIds: (LocalId * LocalId) list
      Concrete: bool }

type MirConstraint =
    { Subject: TypeId
      InterfaceId: InterfaceId
      Arguments: TypeId list }

type MirInterfaceMethod =
    { FunctionId: FunctionId
      HasReceiver: bool
      Parameters: MirGenericParameter list
      ParameterNames: string list
      ParameterRoles: ParameterRole list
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

type MirInterface =
    { InterfaceId: InterfaceId
      SelfTypeId: TypeId
      FailureConversion: bool
      Parameters: MirGenericParameter list
      Constraints: MirConstraint list
      AssociatedTypes: (TypeId * TypeId option) list
      AssociatedConsts: (TypeId * MirValue option) list
      AssociatedRelations: (string * AssociatedRelationValue) list
      Methods: MirInterfaceMethod list }

type MirConformance =
    { ConformanceId: ConformanceId
      TargetTypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      AssociatedTypes: TypeId list
      AssociatedConsts: MirValue list
      AssociatedRelations: (string * AssociatedRelationValue) list
      MethodBindings: (FunctionId * FunctionId) list }

type MirOpaqueInterface =
    { TypeId: TypeId
      FunctionId: FunctionId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list
      ImplementerTypeId: TypeId }

type MirErasedInterface =
    { TypeId: TypeId
      InterfaceId: InterfaceId
      InterfaceArguments: TypeId list }

type MirImportedFunction =
    { FunctionId: FunctionId
      Name: string
      LinkName: string
      OwnerTypeId: TypeId option
      IsCleanup: bool
      HasReceiver: bool
      ParameterRoles: ParameterRole list
      ParameterModes: PassingMode list
      ParameterTypes: TypeId list
      TakeFailureDispositions: (int * TakeFailureDisposition list) list
      ResultType: TypeId
      FailureType: TypeId option
      NoAlloc: bool
      MayPanic: bool
      MayTrap: bool
      Relations: RelationDescriptor }

type MirSourcePoint =
    { FunctionId: FunctionId
      BlockId: BlockId
      Index: int
      Origin: TextRange }

type MirFunctionOrigin =
    { FunctionId: FunctionId
      Origin: TextRange }

type MirLocalOrigin =
    { FunctionId: FunctionId
      LocalId: LocalId
      Origin: TextRange }

type BorrowConflict =
    { FunctionId: FunctionId
      Error: RelationError
      Source: Place
      SourceParameterIndex: int option
      Backings: (Place * int option) list
      Item: Place
      LoanKind: LoanKind
      IssuedAt: PointId
      IssuedLocation: BlockId * int
      WitnessUse: PointId option
      WitnessUseLocation: (BlockId * int) option
      ConflictAt: PointId
      ConflictLocation: BlockId * int }

type BorrowConflictOrigins =
    { FunctionOrigin: TextRange option
      SourceOrigin: TextRange option
      BackingOrigins: TextRange option list
      ItemOrigin: TextRange option
      IssuedOrigin: TextRange option
      WitnessUseOrigin: TextRange option
      ConflictOrigin: TextRange option }

type SourceMapProof =
    private | SourceMapProof of
        (FunctionId * BlockId * int) list *
        (FunctionId * LocalId) list *
        MirSourcePoint list *
        MirFunctionOrigin list *
        MirLocalOrigin list

type UncheckedMir =
    { Phase: MirPhase
      ModuleName: string
      MainFunctionId: FunctionId
      RequireExecutableEntry: bool
      Types: MirTypeDefinition list
      TypeTemplates: MirTypeTemplate list
      TypeApplications: MirTypeApplication list
      FixedArrays: MirFixedArray list
      FunctionTemplates: MirFunctionTemplate list
      FunctionApplications: MirFunctionApplication list
      ImportedFunctions: MirImportedFunction list
      Interfaces: MirInterface list
      Conformances: MirConformance list
      OpaqueInterfaces: MirOpaqueInterface list
      ErasedInterfaces: MirErasedInterface list
      SourceMapProof: SourceMapProof
      SourceBlocks: (FunctionId * BlockId * int) list
      SourceLocals: (FunctionId * LocalId) list
      SourcePoints: MirSourcePoint list
      FunctionOrigins: MirFunctionOrigin list
      LocalOrigins: MirLocalOrigin list
      Functions: MirFunction list }

type private AssociatedEventAuthority =
    { Relations: (string * AssociatedRelationValue) list
      Applications: (FunctionId * AssociatedRelationApplication list) list }

type private EventEffectAuthority =
    { Rows: Map<FunctionId, BoundaryRelation list>
      FunctionIds: Set<FunctionId>
      TemplateIds: Set<FunctionId>
      ApplicationIds: Set<FunctionId>
      InterfaceIds: Set<FunctionId>
      AssociatedAuthority: Map<InterfaceId, AssociatedEventAuthority>
      SourceBlocks: (FunctionId * BlockId * int) list
      SourceLocals: (FunctionId * LocalId) list
      SourcePoints: MirSourcePoint list
      FunctionOrigins: MirFunctionOrigin list
      LocalOrigins: MirLocalOrigin list }

type MirBody<'phase> = private MirBody of BuiltinTypes * EventEffectAuthority * UncheckedMir
type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState>

type private BlockDraft =
    { Id: BlockId
      Instructions: ResizeArray<MirInstruction>
      mutable Terminator: MirTerminator option }

[<RequireQualifiedAccess>]
module Pipeline =

    let rec valueHasCheckedIndex (value: MirValue) =
        let many values =
            values |> List.exists valueHasCheckedIndex

        match value.Kind with
        | MirBinary(_, (MirSpanPrefix | MirFixedArrayIndex), _) -> true
        | MirCall(_, values)
        | MirInterfaceCall(_, _, _, values)
        | MirSumCase(_, _, values) -> many values
        | MirTransfer(_, _, nested)
        | MirOpaquePack(_, nested)
        | MirErasedPack(_, _, nested)
        | MirPass(_, _, _, _, nested)
        | MirUnary(_, nested)
        | MirField(nested, _)
        | MirCaseTest(nested, _)
        | MirCasePayload(nested, _, _) -> valueHasCheckedIndex nested
        | MirBinary(left, _, right) -> valueHasCheckedIndex left || valueHasCheckedIndex right
        | MirProduct(_, fields) -> fields |> List.exists (snd >> valueHasCheckedIndex)
        | MirFixedArrayValue values -> many values
        | MirFixedArrayRepeat(value, _) -> valueHasCheckedIndex value
        | _ -> false

    let blockHasCheckedIndex (block: MirBlock) =
        let instruction =
            function
            | MirStoreLocal(_, value)
            | MirStoreField(_, _, value)
            | MirEvaluate value -> valueHasCheckedIndex value
            | _ -> false

        let terminator =
            match block.Terminator with
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirBranch(value, _, _)) -> valueHasCheckedIndex value
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> List.exists valueHasCheckedIndex values
            | Some(MirListReserve(left, right, _, _))
            | Some(MirSystemListReserve(left, right, _, _))
            | Some(MirSmallListAdd(left, right, _, _)) -> valueHasCheckedIndex left || valueHasCheckedIndex right
            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                valueHasCheckedIndex receiver
                || valueHasCheckedIndex index
                || valueHasCheckedIndex value
            | Some(MirTryResult(value, _, _, _, _)) -> valueHasCheckedIndex value
            | _ -> false

        terminator || List.exists instruction block.Instructions

    let private eventEffects relations =
        RelationDescriptor.relations relations
        |> List.filter (function
            | InvalidatedBy _
            | RetainedUntil _
            | GenerationBound _ -> true
            | _ -> false)

    let private captureEventEffectAuthority (body: UncheckedMir) : EventEffectAuthority =
        let direct =
            [ yield!
                  body.Functions
                  |> List.map (fun function' -> function'.FunctionId, eventEffects function'.Relations)
              yield!
                  body.FunctionTemplates
                  |> List.map (fun template -> template.Function.FunctionId, eventEffects template.Function.Relations)
              yield!
                  body.Interfaces
                  |> List.collect _.Methods
                  |> List.map (fun method' -> method'.FunctionId, eventEffects method'.Relations) ]
            |> Map.ofList

        let rows =
            body.FunctionApplications
            |> List.filter _.Concrete
            |> List.fold
                (fun authority application ->
                    Map.add
                        application.FunctionId
                        (Map.tryFind application.TemplateFunctionId direct |> Option.defaultValue [])
                        authority)
                direct

        { Rows = rows
          FunctionIds = body.Functions |> List.map _.FunctionId |> Set.ofList
          TemplateIds = body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList
          ApplicationIds =
            body.FunctionApplications
            |> List.filter _.Concrete
            |> List.map _.FunctionId
            |> Set.ofList
          InterfaceIds = body.Interfaces |> List.collect _.Methods |> List.map _.FunctionId |> Set.ofList
          AssociatedAuthority =
            body.Interfaces
            |> List.map (fun interface' ->
                interface'.InterfaceId,
                { Relations = interface'.AssociatedRelations
                  Applications =
                    interface'.Methods
                    |> List.map (fun method' -> method'.FunctionId, method'.RelationApplications) })
            |> Map.ofList
          SourceBlocks = body.SourceBlocks
          SourceLocals = body.SourceLocals
          SourcePoints = body.SourcePoints
          FunctionOrigins = body.FunctionOrigins
          LocalOrigins = body.LocalOrigins }

    let private verifyEventEffectAuthority (authority: EventEffectAuthority) (body: UncheckedMir) =
        let valid functionId relations =
            authority.Rows
            |> Map.tryFind functionId
            |> Option.exists ((=) (eventEffects relations))

        let functionIds = body.Functions |> List.map _.FunctionId |> Set.ofList

        let templateIds =
            body.FunctionTemplates |> List.map _.Function.FunctionId |> Set.ofList

        let interfaceIds =
            body.Interfaces |> List.collect _.Methods |> List.map _.FunctionId |> Set.ofList

        let expectedFunctionIds =
            if body.Phase = SemanticGeneric then
                authority.FunctionIds
            else
                Set.union authority.FunctionIds authority.ApplicationIds

        let validIdentityDomain =
            functionIds = expectedFunctionIds
            && templateIds = (if body.Phase = SemanticGeneric then
                                  authority.TemplateIds
                              else
                                  Set.empty)
            && (if body.Phase = SemanticGeneric || body.Phase = Instantiated then
                    interfaceIds = authority.InterfaceIds
                else
                    Set.isSubset interfaceIds authority.InterfaceIds)

        let validFunctions =
            body.Functions
            |> List.forall (fun function' -> valid function'.FunctionId function'.Relations)

        let validTemplates =
            body.FunctionTemplates
            |> List.forall (fun template -> valid template.Function.FunctionId template.Function.Relations)

        let validInterfaces =
            body.Interfaces
            |> List.collect _.Methods
            |> List.forall (fun method' -> valid method'.FunctionId method'.Relations)

        let validAssociatedAuthority =
            body.Interfaces
            |> List.forall (fun interface' ->
                let current =
                    { Relations = interface'.AssociatedRelations
                      Applications =
                        interface'.Methods
                        |> List.map (fun method' -> method'.FunctionId, method'.RelationApplications) }

                Map.tryFind interface'.InterfaceId authority.AssociatedAuthority = Some current)

        if
            validIdentityDomain
            && validFunctions
            && validTemplates
            && validInterfaces
            && validAssociatedAuthority
            && body.SourceBlocks = authority.SourceBlocks
            && body.SourceLocals = authority.SourceLocals
            && body.SourcePoints = authority.SourcePoints
            && body.FunctionOrigins = authority.FunctionOrigins
            && body.LocalOrigins = authority.LocalOrigins
        then
            Ok body
        else
            Error "MIR063 boundary event effect authority mismatch"

    let infer
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (mutableLocals: Set<LocalId>)
        resolveCall
        allowPartial
        (function': MirFunction)
        =
        let rec carriesView visiting typeId =
            if typeId = builtins.StringView then
                true
            elif
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.Allocator
                || typeId = builtins.AllocError
            then
                false
            elif Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    definition.Kind = MirViewStruct
                    || (match definition.Kind with
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    true
                | Some { Kind = MirOpaque representation } -> carriesView (Set.add typeId visiting) representation
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> carriesView (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length <> 0UL && carriesView (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        let rec place projections (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      Projections = projections }
            | MirField(receiver, field) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> place projections receiver
                | _ -> place (FieldProjection field :: projections) receiver
            | MirCasePayload(receiver, caseId, field) ->
                place (CaseFieldProjection(caseId, field) :: projections) receiver
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       nested) -> place projections nested
            | _ -> None

        let fieldNames =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> Seq.map (fun field -> field.FieldId, field.Name)
            |> Map.ofSeq

        let cases =
            typeDefinitions
            |> Map.values
            |> Seq.collect _.Cases
            |> Seq.map (fun case -> case.CaseId, case)
            |> Map.ofSeq

        let projectionNames projections =
            projections
            |> List.fold
                (fun names projection ->
                    names
                    |> Option.bind (fun values ->
                        match projection with
                        | FieldProjection field ->
                            Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                        | CaseFieldProjection(caseId, field) ->
                            Map.tryFind caseId cases
                            |> Option.bind (fun case ->
                                if case.Fields.Length = 1 then
                                    Some(values @ [ case.Name ])
                                else
                                    Map.tryFind field fieldNames
                                    |> Option.map (fun fieldName -> values @ [ case.Name; fieldName ]))
                        | IndexProjection _ -> None))
                (Some [])

        let mutable origins =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                let root =
                    if function'.HasReceiver && index = 0 then
                        ReceiverRoot
                    else
                        ParameterRoot(index - if function'.HasReceiver then 1 else 0)

                parameter.LocalId, ({ Root = root; Path = [] }, parameter.Mode))
            |> Map.ofList

        let rec origin value =
            match place [] value with
            | Some source ->
                Map.tryFind source.Root origins
                |> Option.bind (fun (boundary, mode) ->
                    projectionNames source.Projections
                    |> Option.map (fun path ->
                        let mode =
                            match value.Kind, Map.tryFind value.Type typeDefinitions with
                            | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanUtf8View | MirFixedArrayAsSpan | MirListAsSpan | MirSmallListAsSpan),
                                       _),
                              _
                            | _, Some { Kind = MirView _ }
                            | _, Some { Kind = MirSpan _ } -> Look
                            | _ -> mode

                        { boundary with
                            Path = boundary.Path @ path },
                        mode))
            | None ->
                match value.Kind with
                | MirBinary(source, (MirSpanPrefix | MirFixedArrayIndex), _) -> origin source
                | _ ->
                    match Map.tryFind value.Type typeDefinitions with
                    | Some definition when definition.Kind = MirViewStruct ->
                        resolveCall value |> Option.bind callOrigin
                    | _ -> None

        and callOrigin (hasReceiver, _, relations, arguments) =
            let source =
                RelationDescriptor.relations relations
                |> List.choose (function
                    | SharedBorrow({ Root = ResultRoot; Path = [] }, [ source ]) -> Some source
                    | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, source) -> Some source
                    | _ -> None)

            match source with
            | [ boundary ] ->
                let index =
                    match boundary.Root with
                    | ReceiverRoot when hasReceiver -> Some 0
                    | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                    | _ -> None

                index
                |> Option.bind (fun index -> List.tryItem index arguments)
                |> Option.bind origin
                |> Option.map (fun (place, mode) ->
                    { place with
                        Path = place.Path @ boundary.Path },
                    mode)
            | _ -> None

        let mutable ownedLocals = Set.empty

        let rec owned (value: MirValue) =
            match value.Kind with
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirStringConstant _
            | MirBooleanConstant _
            | MirUnitConstant -> true
            | MirUnary((MirStringByteCount | MirSpanCount | MirMutableSpanCount | MirFixedArrayCount | MirListCount | MirListCapacity | MirListIsEmpty),
                       _) -> true
            | MirLoadLocal local -> Set.contains local ownedLocals
            | MirTransfer(_, _, nested)
            | MirPass(_, _, _, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary(_, nested)
            | MirField(nested, _)
            | MirCasePayload(nested, _, _) -> owned nested
            | MirBinary(left, _, right) -> owned left && owned right
            | MirProduct(_, fields) -> fields |> List.forall (snd >> owned)
            | MirFixedArrayValue values -> values |> List.forall owned
            | MirFixedArrayRepeat(value, _) -> owned value
            | MirSumCase(_, _, values) -> values |> List.forall owned
            | _ -> false

        let instructions = function'.Blocks |> List.collect _.Instructions
        let terminators = function'.Blocks |> List.choose _.Terminator

        let storeCounts =
            instructions
            |> List.choose (function
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let stableCompilerBorrow (value: MirValue) =
            match value.Kind with
            | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       _) -> true
            | _ -> false

        let mutable changed = true

        while changed do
            changed <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when
                    (not (mutableLocals.Contains local) || stableCompilerBorrow value)
                    && Map.tryFind local storeCounts = Some 1
                    && not (Map.containsKey local origins)
                    && not (Set.contains local ownedLocals)
                    ->
                    match origin value with
                    | Some source ->
                        origins <- Map.add local source origins
                        changed <- true
                    | None when not (carriesView Set.empty value.Type) ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None when owned value ->
                        ownedLocals <- Set.add local ownedLocals
                        changed <- true
                    | None -> ()
                | _ -> ()

        let mutable joinedOrigins = origins |> Map.map (fun _ source -> [ source ])
        let mutable joinedChanged = true
        let mutable inferenceDiverged = false

        let rec joinedOrigin value =
            match place [] value with
            | Some source ->
                Map.tryFind source.Root joinedOrigins
                |> Option.bind (fun values ->
                    projectionNames source.Projections
                    |> Option.map (fun path ->
                        values
                        |> List.map (fun (boundary, mode) ->
                            let mode =
                                match Map.tryFind value.Type typeDefinitions with
                                | Some { Kind = MirView _ }
                                | Some { Kind = MirSpan _ } -> Look
                                | _ -> mode

                            { boundary with
                                Path = boundary.Path @ path },
                            mode)))
            | None -> resolveCall value |> Option.bind joinedCallOrigins

        and joinedCallOrigins (hasReceiver, _, relations, arguments) =
            let boundaryOrigins boundary =
                let index =
                    match boundary.Root with
                    | ReceiverRoot when hasReceiver -> Some 0
                    | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                    | _ -> None

                index
                |> Option.bind (fun index -> List.tryItem index arguments)
                |> Option.bind joinedOrigin
                |> Option.map (fun values ->
                    values
                    |> List.map (fun (source, mode) ->
                        { source with
                            Path = source.Path @ boundary.Path },
                        mode))

            let exact =
                RelationDescriptor.relations relations
                |> List.choose (function
                    | Owned { Root = ResultRoot; Path = [] } -> Some(Choice1Of3())
                    | SharedBorrow({ Root = ResultRoot; Path = [] }, sources) -> Some(Choice2Of3 sources)
                    | ExclusiveBorrow({ Root = ResultRoot; Path = [] }, source) -> Some(Choice3Of3 source)
                    | _ -> None)

            if exact.IsEmpty then
                None
            else
                exact
                |> List.fold
                    (fun state relation ->
                        state
                        |> Option.bind (fun accumulated ->
                            match relation with
                            | Choice1Of3 _ -> Some accumulated
                            | Choice2Of3 sources ->
                                sources
                                |> List.map boundaryOrigins
                                |> List.fold (Option.map2 (@)) (Some accumulated)
                            | Choice3Of3 source -> boundaryOrigins source |> Option.map ((@) accumulated)))
                    (Some [])
                |> Option.map (List.distinct >> List.sort)

        let mutable joinedPasses = 0

        while joinedChanged && joinedPasses <= instructions.Length do
            joinedPasses <- joinedPasses + 1
            joinedChanged <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match joinedOrigin value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local joinedOrigins |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local joinedOrigins <> Some combined then
                            joinedOrigins <- Map.add local combined joinedOrigins
                            joinedChanged <- true
                    | None -> ()
                | _ -> ()

        if joinedChanged then
            inferenceDiverged <- true

        let mutable localFacts =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * PassingMode)) list>

        let mutable unresolvedFactLocals = Set.empty<LocalId>

        let mutable sourceFactsByLocal =
            Map.empty<LocalId, (BoundaryPlace * (BoundaryPlace * PassingMode)) list>

        let mutable unresolvedSourceLocals = Set.empty<LocalId>

        let projectFacts
            (target: BoundaryPlace)
            (path: string list)
            (values: (BoundaryPlace * (BoundaryPlace * PassingMode)) list)
            =
            values
            |> List.choose (fun (nestedTarget, (source, mode)) ->
                let shared = min nestedTarget.Path.Length path.Length

                if List.take shared nestedTarget.Path <> List.take shared path then
                    None
                elif nestedTarget.Path.Length <= path.Length then
                    Some(
                        target,
                        ({ source with
                            Path = source.Path @ (path |> List.skip nestedTarget.Path.Length) },
                         mode)
                    )
                else
                    Some(
                        { target with
                            Path = target.Path @ (nestedTarget.Path |> List.skip path.Length) },
                        (source, mode)
                    ))
            |> List.distinct
            |> List.sort

        let rec facts target (value: MirValue) =
            match place [] value with
            | Some source when Set.contains source.Root unresolvedFactLocals -> None
            | Some source ->
                match Map.tryFind source.Root localFacts with
                | Some values ->
                    projectionNames source.Projections
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> factsCore target value
            | None -> factsCore target value

        and factsCore target (value: MirValue) =
            match joinedOrigin value with
            | Some sources when carriesView Set.empty value.Type ->
                Some(sources |> List.map (fun source -> target, source))
            | Some _ -> Some []
            | None when owned value -> Some []
            | None ->
                match resolveCall value with
                | Some call -> callFacts target call
                | None ->
                    match value.Kind with
                    | MirOpaquePack(_, nested) ->
                        facts { Root = ResultRoot; Path = [] } nested
                        |> Option.map (List.map (fun (_, source) -> target, source))
                    | MirProduct(_, fields) ->
                        fields
                        |> List.fold
                            (fun state (field, nested) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    Map.tryFind field fieldNames
                                    |> Option.bind (fun name ->
                                        facts
                                            { target with
                                                Path = target.Path @ [ name ] }
                                            nested
                                        |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                            (Some [])
                    | MirFixedArrayValue values ->
                        values
                        |> List.fold (fun state nested -> Option.map2 (@) state (facts target nested)) (Some [])
                    | MirFixedArrayRepeat(nested, _) -> facts target nested
                    | MirSumCase(_, caseId, values) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            List.zip case.Fields values
                            |> List.fold
                                (fun state (field, value) ->
                                    state
                                    |> Option.bind (fun accumulated ->
                                        facts
                                            { target with
                                                Path =
                                                    target.Path
                                                    @ (if case.Fields.Length = 1 then
                                                           [ case.Name ]
                                                       else
                                                           [ case.Name; field.Name ]) }
                                            value
                                        |> Option.map (fun nested -> accumulated @ nested)))
                                (Some []))
                    | MirField(nested, field) ->
                        Map.tryFind field fieldNames
                        |> Option.bind (fun name ->
                            facts { Root = ResultRoot; Path = [] } nested
                            |> Option.map (projectFacts target [ name ]))
                    | MirCasePayload(nested, caseId, field) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            let path =
                                if case.Fields.Length = 1 then
                                    Some [ case.Name ]
                                else
                                    Map.tryFind field fieldNames
                                    |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                            path
                            |> Option.bind (fun path ->
                                facts { Root = ResultRoot; Path = [] } nested
                                |> Option.map (projectFacts target path)))
                    | MirBinary(source, MirSpanPrefix, _) ->
                        joinedOrigin source |> Option.map (List.map (fun origin -> target, origin))
                    | MirBinary(source, operation, _) when
                        operation = MirSpanGetChecked
                        || operation = MirMutableSpanGetChecked
                        || operation = MirMutableSpanGetMutChecked
                        || operation = MirListGetChecked
                        ->
                        joinedOrigin source
                        |> Option.map (fun origins ->
                            origins
                            |> List.map (fun origin ->
                                { target with
                                    Path = target.Path @ [ "Some" ] },
                                origin))
                    | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                        joinedOrigin source
                        |> Option.map (fun origins ->
                            origins
                            |> List.map (fun origin ->
                                { target with
                                    Path = target.Path @ [ "Some" ] },
                                origin))
                    | _ -> None

        and callFacts target (hasReceiver, _, relations, arguments) =
            let boundaryOrigins boundary =
                let index =
                    match boundary.Root with
                    | ReceiverRoot when hasReceiver -> Some 0
                    | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                    | _ -> None

                index
                |> Option.bind (fun index -> List.tryItem index arguments)
                |> Option.bind (fun argument ->
                    sourceFacts { Root = ResultRoot; Path = [] } argument
                    |> Option.map (fun values ->
                        projectFacts { Root = ResultRoot; Path = [] } boundary.Path values
                        |> List.map snd))

            let resultRelations =
                RelationDescriptor.relations relations
                |> List.choose (function
                    | Owned({ Root = ResultRoot } as result) -> Some(Choice1Of3 result)
                    | SharedBorrow(({ Root = ResultRoot } as result), sources) -> Some(Choice2Of3(result, sources))
                    | ExclusiveBorrow(({ Root = ResultRoot } as result), source) -> Some(Choice3Of3(result, source))
                    | _ -> None)

            if resultRelations.IsEmpty then
                None
            else
                resultRelations
                |> List.fold
                    (fun state relation ->
                        state
                        |> Option.bind (fun accumulated ->
                            let targetFor result =
                                { target with
                                    Path = target.Path @ result.Path }

                            match relation with
                            | Choice1Of3 _ -> Some accumulated
                            | Choice2Of3(result, sources) ->
                                sources
                                |> List.map boundaryOrigins
                                |> List.fold
                                    (fun values source ->
                                        Option.map2
                                            (fun current mapped ->
                                                (mapped |> List.map (fun value -> targetFor result, value))
                                                @ current)
                                            values
                                            source)
                                    (Some accumulated)
                            | Choice3Of3(result, source) ->
                                boundaryOrigins source
                                |> Option.map (fun values ->
                                    (values |> List.map (fun value -> targetFor result, value)) @ accumulated)))
                    (Some [])

        and sourceFacts target (value: MirValue) =
            match place [] value with
            | Some source when Set.contains source.Root unresolvedSourceLocals -> None
            | Some source ->
                match Map.tryFind source.Root sourceFactsByLocal with
                | Some values ->
                    projectionNames source.Projections
                    |> Option.map (fun path -> projectFacts target path values)
                | None -> sourceFactsCore target value
            | None -> sourceFactsCore target value

        and sourceFactsCore target (value: MirValue) =
            match joinedOrigin value with
            | Some sources -> Some(sources |> List.map (fun source -> target, source))
            | None when owned value -> Some []
            | None ->
                match resolveCall value with
                | Some call -> callFacts target call
                | None ->
                    match value.Kind with
                    | MirOpaquePack(_, nested) ->
                        sourceFacts { Root = ResultRoot; Path = [] } nested
                        |> Option.map (List.map (fun (_, source) -> target, source))
                    | MirProduct(_, fields) ->
                        fields
                        |> List.fold
                            (fun state (field, nested) ->
                                state
                                |> Option.bind (fun accumulated ->
                                    Map.tryFind field fieldNames
                                    |> Option.bind (fun name ->
                                        sourceFacts
                                            { target with
                                                Path = target.Path @ [ name ] }
                                            nested
                                        |> Option.map (fun nestedFacts -> accumulated @ nestedFacts))))
                            (Some [])
                    | MirFixedArrayValue values ->
                        values
                        |> List.fold (fun state nested -> Option.map2 (@) state (sourceFacts target nested)) (Some [])
                    | MirFixedArrayRepeat(nested, _) -> sourceFacts target nested
                    | MirSumCase(_, caseId, values) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            List.zip case.Fields values
                            |> List.fold
                                (fun state (field, nested) ->
                                    state
                                    |> Option.bind (fun accumulated ->
                                        sourceFacts
                                            { target with
                                                Path =
                                                    target.Path
                                                    @ (if case.Fields.Length = 1 then
                                                           [ case.Name ]
                                                       else
                                                           [ case.Name; field.Name ]) }
                                            nested
                                        |> Option.map (fun nestedFacts -> accumulated @ nestedFacts)))
                                (Some []))
                    | MirField(nested, field) ->
                        Map.tryFind field fieldNames
                        |> Option.bind (fun name ->
                            sourceFacts { Root = ResultRoot; Path = [] } nested
                            |> Option.map (projectFacts target [ name ]))
                    | MirCasePayload(nested, caseId, field) ->
                        Map.tryFind caseId cases
                        |> Option.bind (fun case ->
                            let path =
                                if case.Fields.Length = 1 then
                                    Some [ case.Name ]
                                else
                                    Map.tryFind field fieldNames
                                    |> Option.map (fun fieldName -> [ case.Name; fieldName ])

                            path
                            |> Option.bind (fun path ->
                                sourceFacts { Root = ResultRoot; Path = [] } nested
                                |> Option.map (projectFacts target path)))
                    | MirBinary(source, MirSpanPrefix, _) ->
                        joinedOrigin source |> Option.map (List.map (fun origin -> target, origin))
                    | MirBinary(source, operation, _) when
                        operation = MirSpanGetChecked
                        || operation = MirMutableSpanGetChecked
                        || operation = MirMutableSpanGetMutChecked
                        || operation = MirListGetChecked
                        ->
                        joinedOrigin source
                        |> Option.map (fun origins ->
                            origins
                            |> List.map (fun origin ->
                                { target with
                                    Path = target.Path @ [ "Some" ] },
                                origin))
                    | MirUnary((MirSpanNext | MirMutableSpanNext | MirListNext), source) ->
                        joinedOrigin source
                        |> Option.map (fun origins ->
                            origins
                            |> List.map (fun origin ->
                                { target with
                                    Path = target.Path @ [ "Some" ] },
                                origin))
                    | _ -> None

        let mutable sourceFactsChanged = true
        let mutable sourceFactPasses = 0

        while sourceFactsChanged && sourceFactPasses <= instructions.Length do
            sourceFactPasses <- sourceFactPasses + 1
            sourceFactsChanged <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match sourceFacts { Root = ResultRoot; Path = [] } value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local sourceFactsByLocal |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local sourceFactsByLocal <> Some combined then
                            sourceFactsByLocal <- Map.add local combined sourceFactsByLocal
                            sourceFactsChanged <- true
                    | None -> ()
                | _ -> ()

        if sourceFactsChanged then
            inferenceDiverged <- true

        let mutable sourcePoisonChanged = true

        while sourcePoisonChanged do
            let unresolved =
                instructions
                |> List.choose (function
                    | MirStoreLocal(local, value) when
                        not (mutableLocals.Contains local)
                        && (sourceFacts { Root = ResultRoot; Path = [] } value).IsNone
                        ->
                        Some local
                    | _ -> None)
                |> Set.ofList
                |> Set.union unresolvedSourceLocals

            sourcePoisonChanged <- unresolved <> unresolvedSourceLocals
            unresolvedSourceLocals <- unresolved

        let mutable localFactsChanged = true
        let mutable localFactPasses = 0

        while localFactsChanged && localFactPasses <= instructions.Length do
            localFactPasses <- localFactPasses + 1
            localFactsChanged <- false

            for instruction in instructions do
                match instruction with
                | MirStoreLocal(local, value) when not (mutableLocals.Contains local) ->
                    match facts { Root = ResultRoot; Path = [] } value with
                    | Some values ->
                        let combined =
                            values @ (Map.tryFind local localFacts |> Option.defaultValue [])
                            |> List.distinct
                            |> List.sort

                        if Map.tryFind local localFacts <> Some combined then
                            localFacts <- Map.add local combined localFacts
                            localFactsChanged <- true
                    | None -> ()
                | _ -> ()

        if localFactsChanged then
            inferenceDiverged <- true

        let mutable factPoisonChanged = true

        while factPoisonChanged do
            let unresolved =
                instructions
                |> List.choose (function
                    | MirStoreLocal(local, value) when
                        not (mutableLocals.Contains local)
                        && carriesView Set.empty value.Type
                        && (facts { Root = ResultRoot; Path = [] } value).IsNone
                        ->
                        Some local
                    | _ -> None)
                |> Set.ofList
                |> Set.union unresolvedFactLocals

            factPoisonChanged <- unresolved <> unresolvedFactLocals
            unresolvedFactLocals <- unresolved

        let rec values (value: MirValue) =
            value
            :: (match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments)
                | MirSumCase(_, _, arguments) -> arguments |> List.collect values
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> values nested
                | MirBinary(left, _, right) -> values left @ values right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> values)
                | MirFixedArrayValue items -> items |> List.collect values
                | MirFixedArrayRepeat(item, _) -> values item
                | _ -> [])

        let terminatorValues =
            function
            | MirReturn value
            | MirFail value
            | MirBranch(value, _, _)
            | MirTryResult(value, _, _, _, _) -> [ value ]
            | MirInvoke(_, arguments, _, _)
            | MirInvokeNoPanic(_, arguments, _)
            | MirInvokePanic(_, arguments, _, _)
            | MirInvokeFailurePanic(_, arguments, _, _, _)
            | MirInterfaceInvoke(_, _, _, arguments, _, _)
            | MirInterfaceInvokePanic(_, _, _, arguments, _, _)
            | MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _)
            | MirBoxCreate(_, _, arguments, _, _)
            | MirSystemBoxAllocate(_, _, arguments, _, _) -> arguments
            | MirListReserve(receiver, additional, _, _)
            | MirSystemListReserve(receiver, additional, _, _)
            | MirSmallListAdd(receiver, additional, _, _) -> [ receiver; additional ]
            | MirSmallListSet(receiver, index, value, _, _) -> [ receiver; index; value ]
            | _ -> []

        let passesChange roots =
            roots
            |> List.collect values
            |> List.exists (fun value ->
                match value.Kind with
                | MirPass(_, Change, _, _, _) -> true
                | _ -> false)

        let hasMutation =
            (function'.Blocks
             |> List.exists (fun block ->
                 block.Instructions
                 |> List.indexed
                 |> List.exists (fun (index, instruction) ->
                     match instruction with
                     | MirStoreField _ -> true
                     | MirStoreLocal(local, value) when mutableLocals.Contains local ->
                         let storageMutation =
                             match List.tryItem (index - 1) block.Instructions with
                             | Some(MirDeclareLocal(declared, true, _)) when declared = local -> false
                             | _ -> true

                         storageMutation || passesChange [ value ]
                     | MirRegisterCleanup(_, MirDeferredThunk(_, captures)) ->
                         captures |> List.exists (fun (_, mode, _, _) -> mode = Change)
                     | MirStoreLocal(_, value)
                     | MirEvaluate value -> passesChange [ value ]
                     | _ -> false)))
            || (terminators |> List.collect terminatorValues |> passesChange)
            || (terminators
                |> List.exists (function
                    | MirSmallListAdd _
                    | MirSmallListSet _ -> true
                    | _ -> false))

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        if
            inferenceDiverged
            || not (carriesView Set.empty function'.ResultType)
            || returned.IsEmpty
        then
            None
        else
            let result = { Root = ResultRoot; Path = [] }
            let resolved = returned |> List.map (facts result)

            if
                resolved |> List.forall Option.isNone
                || (not allowPartial && resolved |> List.exists Option.isNone)
            then
                None
            else
                let inferredFacts = resolved |> List.choose id |> List.collect id |> List.distinct

                let rec boundaryType typeId path =
                    match path, Map.tryFind typeId typeDefinitions with
                    | [], _ -> Some typeId
                    | name :: rest, Some definition ->
                        match definition.Fields |> List.tryFind (fun field -> field.Name = name) with
                        | Some field -> boundaryType field.Type rest
                        | None ->
                            definition.Cases
                            |> List.tryFind (fun case -> case.Name = name && case.Fields.Length = 1)
                            |> Option.bind (fun case ->
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    boundaryType case.Fields.Head.Type fieldRest
                                | _ -> boundaryType case.Fields.Head.Type rest)
                    | _ -> None

                let rec addressBacked visiting typeId =
                    typeId = builtins.StringView
                    || (not (Set.contains typeId visiting)
                        && (Map.tryFind typeId typeDefinitions
                            |> Option.exists (fun definition ->
                                match definition.Kind with
                                | MirSpan _
                                | MirMutableSpan _ -> true
                                | MirOpaque _ -> true
                                | _ -> false)))

                let targetIsAddressBacked target =
                    target.Root = ResultRoot
                    && (boundaryType function'.ResultType target.Path
                        |> Option.exists (addressBacked Set.empty))

                let inferred =
                    if inferredFacts.IsEmpty then
                        Some [ Owned result ]
                    else
                        inferredFacts
                        |> List.groupBy fst
                        |> List.fold
                            (fun relations (target, sources) ->
                                relations
                                |> Option.bind (fun accumulated ->
                                    let sources = sources |> List.map snd |> List.distinct

                                    if sources |> List.forall (snd >> (=) Look) then
                                        let places = sources |> List.map fst
                                        let borrow = SharedBorrow(target, places) :: accumulated

                                        Some(
                                            if targetIsAddressBacked target then
                                                BackedBy(target, places) :: borrow
                                            else
                                                borrow
                                        )
                                    elif sources.Length = 1 && snd sources.Head = Change && not hasMutation then
                                        let source = fst sources.Head
                                        let borrow = ExclusiveBorrow(target, source) :: accumulated

                                        Some(
                                            if targetIsAddressBacked target then
                                                BackedBy(target, [ source ]) :: borrow
                                            else
                                                borrow
                                        )
                                    elif sources |> List.forall (snd >> (=) Take) then
                                        Some(Owned target :: accumulated)
                                    else
                                        None))
                            (Some [])

                inferred
                |> Option.bind (fun relations ->
                    let exclusiveSources =
                        relations
                        |> List.choose (function
                            | ExclusiveBorrow(_, source) -> Some source
                            | _ -> None)

                    let overlaps =
                        exclusiveSources
                        |> List.indexed
                        |> List.exists (fun (index, left) ->
                            exclusiveSources
                            |> List.skip (index + 1)
                            |> List.exists (fun right ->
                                left.Root = right.Root
                                && (let shared = min left.Path.Length right.Path.Length
                                    List.take shared left.Path = List.take shared right.Path)))

                    if overlaps then None else Some relations)

    let private verifyBoundaryLoans
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (functions: Map<FunctionId, MirFunction>)
        (importedFunctions: Map<FunctionId, MirImportedFunction>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (conformances: MirConformance list)
        (mutableLocals: Set<LocalId>)
        (function': MirFunction)
        =
        let blocks =
            function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

        let localTypes =
            (function'.Parameters
             |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
            @ (function'.Blocks
               |> List.collect (fun block ->
                   block.Instructions
                   |> List.choose (function
                       | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                       | _ -> None)))
            |> Map.ofList

        let storeCounts =
            function'.Blocks
            |> List.collect _.Instructions
            |> List.choose (function
                | MirStoreLocal(local, _) -> Some local
                | _ -> None)
            |> List.countBy id
            |> Map.ofList

        let stableStorage local =
            not (mutableLocals.Contains local) || Map.tryFind local storeCounts = Some 1

        let pointIds = Dictionary<BlockId * int, PointId>()
        let mutable nextPoint = 0

        for block in function'.Blocks do
            for index = 0 to block.Instructions.Length do
                pointIds[(block.Id, index)] <- PointId.create nextPoint
                nextPoint <- nextPoint + 1

        let point block index = pointIds[(block, index)]
        let firstPoint block = point block 0

        let successors =
            function
            | Some(MirInvoke(_, _, success, failure))
            | Some(MirBoxCreate(_, _, _, success, failure))
            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
            | Some(MirListReserve(_, _, success, failure))
            | Some(MirSystemListReserve(_, _, success, failure))
            | Some(MirSmallListAdd(_, _, success, failure))
            | Some(MirSmallListSet(_, _, _, success, failure))
            | Some(MirTryResult(_, _, success, _, failure))
            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
            | Some(MirInvokeNoPanic(_, _, success))
            | Some(MirGoto success) -> [ success ]
            | Some(MirInvokePanic(_, _, success, panic)) -> [ success; panic ]
            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
            | Some(MirInterfaceInvoke(_, _, _, _, success, failure)) -> [ success; failure ]
            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) -> [ success; panic ]
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic)) -> [ success; failure; panic ]
            | _ -> []

        let edges =
            [ for block in function'.Blocks do
                  for index = 0 to block.Instructions.Length - 1 do
                      yield point block.Id index, point block.Id (index + 1)

                  for target in successors block.Terminator do
                      match pointIds.TryGetValue((target, 0)) with
                      | true, targetPoint -> yield point block.Id block.Instructions.Length, targetPoint
                      | _ -> () ]

        let rec place projections (value: MirValue) =
            match value.Kind with
            | MirLoadLocal local ->
                Some
                    { Root = local
                      Projections = projections }
            | MirField(receiver, field) ->
                match Map.tryFind receiver.Type typeDefinitions with
                | Some { Kind = MirView _ }
                | Some { Kind = MirMutView _ } -> place projections receiver
                | _ -> place (FieldProjection field :: projections) receiver
            | MirCasePayload(receiver, caseId, field) ->
                place (CaseFieldProjection(caseId, field) :: projections) receiver
            | MirPass(_, _, _, _, nested)
            | MirTransfer(_, _, nested)
            | MirOpaquePack(_, nested)
            | MirErasedPack(_, _, nested)
            | MirUnary((MirStringAsBytes | MirMutableSpanAsSpan | MirSpanUtf8View | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirListIntoIter | MirSmallListIntoIter | MirSmallListAsSpan | MirSmallListAsMutableSpan),
                       nested) -> place projections nested
            | _ -> None

        let rec appendPath typeId names place' =
            match names with
            | [] -> Some place'
            | name :: rest ->
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = (MirStruct | MirViewStruct | MirOpaque _)
                         Fields = fields } ->
                    fields
                    |> List.tryFind (fun field -> field.Name = name)
                    |> Option.bind (fun field ->
                        appendPath
                            field.Type
                            rest
                            { place' with
                                Projections = place'.Projections @ [ FieldProjection field.FieldId ] })
                | Some definition when definition.Kind = MirUnion || definition.Kind = MirEnum ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.Name = name)
                    |> Option.bind (fun case ->
                        if case.Fields.Length = 1 then
                            let field = case.Fields.Head

                            let rest =
                                match rest with
                                | fieldName :: fieldRest when fieldName = field.Name -> fieldRest
                                | _ -> rest

                            appendPath
                                field.Type
                                rest
                                { place' with
                                    Projections =
                                        place'.Projections @ [ CaseFieldProjection(case.CaseId, field.FieldId) ] }
                        else
                            match rest with
                            | [] -> Some place'
                            | fieldName :: fieldRest ->
                                case.Fields
                                |> List.tryFind (fun field -> field.Name = fieldName)
                                |> Option.bind (fun field ->
                                    appendPath
                                        field.Type
                                        fieldRest
                                        { place' with
                                            Projections =
                                                place'.Projections
                                                @ [ CaseFieldProjection(case.CaseId, field.FieldId) ] }))
                | _ -> None

        let effectiveInterfaceRelations subject interfaceId slot =
            match Map.tryFind slot interfaceMethods with
            | Some(owner, _, method') when owner = interfaceId ->
                conformances
                |> List.tryFind (fun conformance ->
                    conformance.TargetTypeId = subject && conformance.InterfaceId = interfaceId)
                |> Option.bind (fun conformance ->
                    RelationDescriptor.instantiateAssociated
                        conformance.AssociatedRelations
                        method'.RelationApplications
                        method'.Relations
                    |> Result.toOption
                    |> Option.map (fun relations -> method'.HasReceiver, method'.ResultType, relations))
            | _ -> None

        let callable target arguments =
            match Map.tryFind target functions with
            | Some callee -> Some(callee.HasReceiver, callee.ResultType, callee.Relations, arguments)
            | None ->
                Map.tryFind target importedFunctions
                |> Option.map (fun callee -> callee.HasReceiver, callee.ResultType, callee.Relations, arguments)

        let terminatorCall =
            function
            | Some(MirInvoke(target, arguments, _, _))
            | Some(MirInvokeNoPanic(target, arguments, _))
            | Some(MirInvokePanic(target, arguments, _, _))
            | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> callable target arguments
            | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, _, _))
            | Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, _, _))
            | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, target, arguments, _, _, _)) ->
                effectiveInterfaceRelations subject interfaceId target
                |> Option.map (fun (hasReceiver, resultType, relations) ->
                    hasReceiver, resultType, relations, arguments)
            | _ -> None

        let rec valueBoundary (value: MirValue) path =
            let passed =
                match value.Kind with
                | MirPass(_, _, _, _, nested) -> nested
                | _ -> value

            match place [] passed |> Option.bind (appendPath passed.Type path) with
            | Some place -> Some place
            | None ->
                let call =
                    match passed.Kind with
                    | MirCall(target, arguments) ->
                        callable target arguments
                        |> Option.map (fun (hasReceiver, _, relations, arguments) -> hasReceiver, relations, arguments)
                    | MirInterfaceCall(subject, interfaceId, target, arguments) ->
                        effectiveInterfaceRelations subject interfaceId target
                        |> Option.map (fun (hasReceiver, _, relations) -> hasReceiver, relations, arguments)
                    | MirInvokeSuccess predecessor ->
                        Map.tryFind predecessor blocks
                        |> Option.bind (fun block -> terminatorCall block.Terminator)
                        |> Option.map (fun (hasReceiver, _, relations, arguments) -> hasReceiver, relations, arguments)
                    | _ -> None

                call
                |> Option.bind (fun (hasReceiver, relations, arguments) ->
                    RelationDescriptor.relations relations
                    |> List.choose (function
                        | SharedBorrow(({ Root = ResultRoot } as result), [ source ])
                        | ExclusiveBorrow(({ Root = ResultRoot } as result), source) when
                            result.Path.Length <= path.Length
                            && List.take result.Path.Length path = result.Path
                            ->
                            Some(source, path |> List.skip result.Path.Length)
                        | _ -> None)
                    |> function
                        | [ (source, suffix) ] ->
                            let index =
                                match source.Root with
                                | ReceiverRoot when hasReceiver -> Some 0
                                | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                                | _ -> None

                            index
                            |> Option.bind (fun index -> List.tryItem index arguments)
                            |> Option.bind (fun argument -> valueBoundary argument (source.Path @ suffix))
                        | _ -> None)

        let boundaryPlace hasReceiver arguments boundary =
            let index =
                match boundary.Root with
                | ReceiverRoot when hasReceiver -> Some 0
                | ParameterRoot index when index >= 0 -> Some(index + if hasReceiver then 1 else 0)
                | _ -> None

            index
            |> Option.bind (fun index -> List.tryItem index arguments)
            |> Option.bind (fun argument -> valueBoundary argument boundary.Path)

        let directCall (value: MirValue) =
            match value.Kind with
            | MirCall(target, arguments) -> callable target arguments
            | MirInterfaceCall(subject, interfaceId, target, arguments) ->
                effectiveInterfaceRelations subject interfaceId target
                |> Option.map (fun (hasReceiver, resultType, relations) ->
                    hasReceiver, resultType, relations, arguments)
            | _ -> None

        let invokedCall predecessor =
            Map.tryFind predecessor blocks
            |> Option.bind (fun block -> terminatorCall block.Terminator)

        let resolvedCall (value: MirValue) =
            match value.Kind with
            | MirInvokeSuccess predecessor -> invokedCall predecessor
            | _ -> directCall value

        let borrowsResult (_, _, relations, _) =
            RelationDescriptor.relations relations
            |> List.exists (function
                | SharedBorrow({ Root = ResultRoot }, _)
                | ExclusiveBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _)
                | InvalidatedBy({ Root = ResultRoot }, _)
                | RetainedUntil({ Root = ResultRoot }, _)
                | GenerationBound({ Root = ResultRoot }, _) -> true
                | _ -> false)

        let ownsResult (_, _, relations, _) =
            RelationDescriptor.relations relations
            |> List.exists (function
                | Owned { Root = ResultRoot; Path = [] } -> true
                | _ -> false)

        let eventPlace =
            function
            | NextChange place
            | Reset place
            | Rewind place
            | Release place -> place

        let invalidationLoanKind =
            function
            | NextChange _ -> InvalidationLoan
            | Reset _ -> ResetInvalidationLoan
            | Rewind _ -> RewindInvalidationLoan
            | Release _ -> ReleaseInvalidationLoan

        let retentionLoanKind =
            function
            | NextChange _ -> NextChangeRetentionLoan
            | Reset _ -> ResetRetentionLoan
            | Rewind _ -> RewindRetentionLoan
            | Release _ -> ReleaseRetentionLoan

        let eventAccessKind =
            function
            | NextChange _ -> WriteAccess
            | Reset _ -> ResetAccess
            | Rewind _ -> RewindAccess
            | Release _ -> ReleaseAccess

        let unsupportedBoundary (_, _, relations, _) =
            RelationDescriptor.relations relations
            |> List.exists (function
                | SharedBorrow({ Root = ResultRoot }, _)
                | ExclusiveBorrow({ Root = ResultRoot }, _)
                | BackedBy({ Root = ResultRoot }, _)
                | InvalidatedBy({ Root = ResultRoot }, _)
                | RetainedUntil({ Root = ResultRoot }, _)
                | GenerationBound({ Root = ResultRoot }, _) -> false
                | InvalidatedBy(target, event) when target = eventPlace event -> false
                | SharedBorrow _
                | ExclusiveBorrow _
                | BackedBy _
                | InvalidatedBy _
                | RetainedUntil _
                | GenerationBound _ -> true
                | _ -> false)

        let rec values (value: MirValue) : MirValue list =
            value
            :: (match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments)
                | MirSumCase(_, _, arguments) -> arguments |> List.collect values
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> values nested
                | MirBinary(left, _, right) -> values left @ values right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> values)
                | MirFixedArrayValue items -> items |> List.collect values
                | MirFixedArrayRepeat(item, _) -> values item
                | _ -> [])

        let instructionValues =
            function
            | MirStoreLocal(_, value)
            | MirStoreField(_, _, value)
            | MirEvaluate value -> [ value ]
            | _ -> []

        let terminatorValues =
            function
            | Some(MirReturn value)
            | Some(MirFail value)
            | Some(MirBranch(value, _, _))
            | Some(MirTryResult(value, _, _, _, _)) -> [ value ]
            | Some(MirInvoke(_, values, _, _))
            | Some(MirInvokeNoPanic(_, values, _))
            | Some(MirInvokePanic(_, values, _, _))
            | Some(MirInvokeFailurePanic(_, values, _, _, _))
            | Some(MirInterfaceInvoke(_, _, _, values, _, _))
            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _))
            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _))
            | Some(MirBoxCreate(_, _, values, _, _))
            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values
            | Some(MirListReserve(receiver, additional, _, _))
            | Some(MirSystemListReserve(receiver, additional, _, _))
            | Some(MirSmallListAdd(receiver, additional, _, _)) -> [ receiver; additional ]
            | Some(MirSmallListSet(receiver, index, value, _, _)) -> [ receiver; index; value ]
            | _ -> []

        let entries =
            [ for block in function'.Blocks do
                  for index, instruction in block.Instructions |> List.indexed do
                      yield
                          point block.Id index,
                          Some(point block.Id (index + 1)),
                          Some instruction,
                          instructionValues instruction

                  yield point block.Id block.Instructions.Length, None, None, terminatorValues block.Terminator ]

        let issues = ResizeArray<LoanIssue * ResizeArray<Place>>()
        let loanKills = ResizeArray<LoanId * PointId>()
        let mutable nextLoan = 0
        let mutable problem = None

        let isCompilerKnownBorrow (value: MirValue) =
            match value.Kind with
            | MirUnary((MirBoxGet | MirBoxGetMut | MirStringAsBytes | MirMutableSpanAsSpan | MirSpanUtf8View | MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan | MirListAsSpan | MirListAsMutableSpan | MirSmallListAsSpan | MirSmallListAsMutableSpan | MirSpanIter | MirMutableSpanIter | MirMutableSpanMut | MirSpanNext | MirMutableSpanNext),
                       _) -> true
            | MirBinary(_, operation, _) ->
                operation = MirSpanPrefix
                || operation = MirSpanGetChecked
                || operation = MirMutableSpanGetChecked
                || operation = MirMutableSpanGetMutChecked
                || operation = MirFixedArrayGetChecked
                || operation = MirFixedArrayGetMutChecked
                || operation = MirFixedArrayIndex
                || operation = MirListGetChecked
            | _ -> false

        let rec nestedBorrowedCalls (value: MirValue) =
            match resolvedCall value with
            | Some call when borrowsResult call -> [ value ]
            | Some(_, _, _, arguments) -> arguments |> List.collect nestedBorrowedCalls
            | _ ->
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested) -> nestedBorrowedCalls nested
                | MirProduct(_, fields) -> fields |> List.collect (snd >> nestedBorrowedCalls)
                | MirSumCase(_, _, values)
                | MirFixedArrayValue values -> values |> List.collect nestedBorrowedCalls
                | MirFixedArrayRepeat(value, _) -> nestedBorrowedCalls value
                | _ -> []

        let rec nestedPath borrowed (value: MirValue) =
            if value = borrowed then
                Some []
            else
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested) -> nestedPath borrowed nested
                | MirProduct(_, fields) ->
                    fields
                    |> List.tryPick (fun (field, nested) ->
                        nestedPath borrowed nested
                        |> Option.map (fun path -> FieldProjection field :: path))
                | MirSumCase(typeId, caseId, values) ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.bind (fun definition ->
                        definition.Cases |> List.tryFind (fun case -> case.CaseId = caseId))
                    |> Option.bind (fun case ->
                        List.zip case.Fields values
                        |> List.tryPick (fun (field, nested) ->
                            nestedPath borrowed nested
                            |> Option.map (fun path -> CaseFieldProjection(caseId, field.FieldId) :: path)))
                | MirFixedArrayValue values ->
                    values
                    |> List.indexed
                    |> List.tryPick (fun (index, nested) ->
                        nestedPath borrowed nested
                        |> Option.map (fun path -> IndexProjection index :: path))
                | _ -> None

        let startsWith (prefix: PlaceProjection list) (value: PlaceProjection list) =
            prefix.Length <= value.Length && List.take prefix.Length value = prefix

        let carries (carrier: Place) (stored: Place) =
            carrier.Root = stored.Root && startsWith stored.Projections carrier.Projections

        for pointId, afterPoint, instruction, _ in entries do
            match instruction with
            | Some(MirStoreLocal(local, value)) ->
                let compilerKnownLoan =
                    match value.Kind with
                    | MirUnary((MirBoxGet | MirBoxGetMut as operation), operand) ->
                        Some(
                            operand,
                            [ if operation = MirBoxGet then
                                  SharedLoan
                              else
                                  ExclusiveLoan
                                  BackingLoan ],
                            []
                        )
                    | MirUnary(MirMutableSpanAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirStringAsBytes, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirSpanUtf8View, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirFixedArrayAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirFixedArrayAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirSmallListAsSpan, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirSmallListAsMutableSpan, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary((MirSpanIter | MirMutableSpanIter), operand) ->
                        Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirUnary(MirMutableSpanMut, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [])
                    | MirUnary(MirSpanNext, operand) -> Some(operand, [ SharedLoan; BackingLoan ], [ "Some" ])
                    | MirUnary(MirMutableSpanNext, operand) -> Some(operand, [ ExclusiveLoan; BackingLoan ], [ "Some" ])
                    | MirBinary(operand, MirSpanPrefix, _) -> Some(operand, [ SharedLoan; BackingLoan ], [])
                    | MirBinary(operand, operation, _) when
                        operation = MirSpanGetChecked
                        || operation = MirMutableSpanGetChecked
                        || operation = MirMutableSpanGetMutChecked
                        || operation = MirFixedArrayGetChecked
                        || operation = MirFixedArrayGetMutChecked
                        || operation = MirListGetChecked
                        ->
                        Some(
                            operand,
                            [ if
                                  operation = MirMutableSpanGetMutChecked
                                  || operation = MirFixedArrayGetMutChecked
                              then
                                  ExclusiveLoan
                              else
                                  SharedLoan
                              BackingLoan ],
                            [ "Some" ]
                        )
                    | MirBinary(operand, MirFixedArrayIndex, _) when
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirView _ -> true
                            | _ -> false)
                        ->
                        Some(operand, [ SharedLoan; BackingLoan ], [])
                    | _ -> None

                match compilerKnownLoan, afterPoint with
                | Some(operand, kinds, targetPath), Some issuePoint ->
                    match place [] operand, appendPath value.Type targetPath { Root = local; Projections = [] } with
                    | Some source, Some carrier ->
                        for kind in kinds do
                            let loan = LoanId.create nextLoan
                            nextLoan <- nextLoan + 1

                            issues.Add(
                                { Loan = loan
                                  Origin = OriginId.create (LoanId.value loan)
                                  Place = source
                                  Kind = kind
                                  Point = issuePoint },
                                ResizeArray [ carrier ]
                            )

                            loanKills.Add(loan, pointId)
                    | _ -> problem <- Some "MIR061 invalid compiler-known view source"
                | _ -> ()

                match resolvedCall value with
                | Some(hasReceiver, resultType, relations, arguments) ->
                    let add kind target sourceBoundary =
                        match
                            boundaryPlace hasReceiver arguments sourceBoundary,
                            appendPath resultType target.Path { Root = local; Projections = [] }
                        with
                        | Some source, Some carrier when stableStorage local && afterPoint.IsSome ->
                            let loan = LoanId.create nextLoan
                            nextLoan <- nextLoan + 1

                            issues.Add(
                                { Loan = loan
                                  Origin = OriginId.create (LoanId.value loan)
                                  Place = source
                                  Kind = kind
                                  Point = afterPoint.Value },
                                ResizeArray [ carrier ]
                            )

                            loanKills.Add(loan, pointId)
                        | Some _, Some _ -> problem <- Some "MIR061 borrowed result requires immutable storage"
                        | _ -> problem <- Some "MIR061 invalid imported boundary place"

                    let boundaryRelations = RelationDescriptor.relations relations

                    for relation in boundaryRelations do
                        match relation with
                        | SharedBorrow(({ Root = ResultRoot } as target), sources) ->
                            sources |> List.iter (add SharedLoan target)
                        | ExclusiveBorrow(({ Root = ResultRoot } as target), source) -> add ExclusiveLoan target source
                        | BackedBy(({ Root = ResultRoot } as target), sources) ->
                            sources |> List.iter (add BackingLoan target)
                        | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) ->
                            add InvalidationLoan target source
                        | InvalidatedBy(({ Root = ResultRoot } as target), event) ->
                            add (invalidationLoanKind event) target (eventPlace event)
                        | RetainedUntil(({ Root = ResultRoot } as target), event) ->
                            add (retentionLoanKind event) target (eventPlace event)
                        | GenerationBound(({ Root = ResultRoot } as target), source) ->
                            add GenerationBoundLoan target source
                        | _ -> ()
                | _ -> ()

                for borrowed in nestedBorrowedCalls value |> List.filter ((<>) value) do
                    match resolvedCall borrowed, nestedPath borrowed value, afterPoint with
                    | Some(hasReceiver, resultType, relations, arguments), Some path, Some issuePoint ->
                        let add kind target sourceBoundary =
                            match
                                boundaryPlace hasReceiver arguments sourceBoundary,
                                appendPath resultType target.Path { Root = local; Projections = path }
                            with
                            | Some source, Some carrier when stableStorage local ->
                                let loan = LoanId.create nextLoan
                                nextLoan <- nextLoan + 1

                                issues.Add(
                                    { Loan = loan
                                      Origin = OriginId.create (LoanId.value loan)
                                      Place = source
                                      Kind = kind
                                      Point = issuePoint },
                                    ResizeArray [ carrier ]
                                )

                                loanKills.Add(loan, pointId)
                            | Some _, Some _ -> problem <- Some "MIR061 borrowed result requires immutable storage"
                            | _ -> problem <- Some "MIR061 invalid imported boundary place"

                        for relation in RelationDescriptor.relations relations do
                            match relation with
                            | SharedBorrow(({ Root = ResultRoot } as target), sources) ->
                                sources |> List.iter (add SharedLoan target)
                            | ExclusiveBorrow(({ Root = ResultRoot } as target), source) ->
                                add ExclusiveLoan target source
                            | BackedBy(({ Root = ResultRoot } as target), sources) ->
                                sources |> List.iter (add BackingLoan target)
                            | _ -> ()
                    | _ -> ()
            | _ -> ()

        let rec valuePlaces (value: MirValue) =
            match place [] value with
            | Some place -> [ place ]
            | None ->
                match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments)
                | MirSumCase(_, _, arguments) -> arguments |> List.collect valuePlaces
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> valuePlaces nested
                | MirBinary(left, _, right) -> valuePlaces left @ valuePlaces right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> valuePlaces)
                | MirFixedArrayValue values -> values |> List.collect valuePlaces
                | MirFixedArrayRepeat(value, _) -> valuePlaces value
                | _ -> []

        let rec canCarryView visiting typeId =
            if typeId = builtins.StringView then
                true
            elif Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when
                    definition.Kind = MirViewStruct
                    || (match definition.Kind with
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    true
                | Some { Kind = MirOpaque representation } -> canCarryView (Set.add typeId visiting) representation
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> canCarryView (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]

                    array.Length <> 0UL
                    && canCarryView (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        let mutable changed = true

        while changed do
            changed <- false

            for _, _, instruction, _ in entries do
                match instruction with
                | Some(MirStoreLocal(target, ({ Kind = MirProduct(_, fields) } as value))) when
                    Map.tryFind value.Type typeDefinitions
                    |> Option.exists (fun definition -> definition.Kind = MirViewStruct)
                    ->
                    for field, nested in fields do
                        match place [] nested with
                        | Some source ->
                            for _, carriers in issues do
                                for carrier in carriers |> Seq.toList do
                                    if
                                        carrier.Root = source.Root && startsWith source.Projections carrier.Projections
                                    then
                                        let rebased =
                                            { Root = target
                                              Projections =
                                                FieldProjection field
                                                :: List.skip source.Projections.Length carrier.Projections }

                                        if not (carriers.Contains rebased) then
                                            carriers.Add rebased
                                            changed <- true
                        | None -> ()
                | Some(MirStoreLocal(target, value)) when
                    not (mutableLocals.Contains target) && canCarryView Set.empty value.Type
                    ->
                    match place [] value with
                    | Some source ->
                        for _, carriers in issues do
                            for carrier in carriers |> Seq.toList do
                                if
                                    carrier.Root = source.Root
                                    && (startsWith source.Projections carrier.Projections
                                        || startsWith carrier.Projections source.Projections)
                                then
                                    let rebased =
                                        { Root = target
                                          Projections =
                                            if startsWith source.Projections carrier.Projections then
                                                List.skip source.Projections.Length carrier.Projections
                                            else
                                                [] }

                                    if not (carriers.Contains rebased) then
                                        carriers.Add rebased
                                        changed <- true
                    | None -> ()
                | _ -> ()

        let imported = issues |> Seq.toList

        let preserves upstream downstream =
            upstream = downstream || (upstream = ExclusiveLoan && downstream = SharedLoan)

        let rec originalSources visiting (current: LoanIssue) currentCarriers source =
            let upstream =
                imported
                |> List.filter (fun (issue, carriers) ->
                    if
                        not (Set.contains issue.Loan visiting)
                        && (carriers
                            |> Seq.exists (fun carrier -> carries source carrier || carries carrier source))
                    then
                        true
                    else
                        false)

            if upstream.IsEmpty then
                [ source ]
            else
                let siblingKinds =
                    imported
                    |> List.choose (fun (issue, carriers) ->
                        if
                            issue.Point = current.Point
                            && issue.Place = current.Place
                            && (carriers |> Seq.toList) = currentCarriers
                        then
                            Some issue.Kind
                        else
                            None)

                if
                    upstream
                    |> List.exists (fun (issue, _) -> siblingKinds |> List.exists (preserves issue.Kind) |> not)
                then
                    problem <- Some "MIR061 forwarded relation cannot weaken its source loan"

                let matching =
                    upstream |> List.filter (fun (issue, _) -> preserves issue.Kind current.Kind)

                if matching.IsEmpty then
                    problem <- Some "MIR061 forwarded relation cannot weaken its source loan"
                    [ source ]
                else
                    let inherited =
                        matching
                        |> List.collect (fun (issue, carriers) ->
                            originalSources (Set.add issue.Loan visiting) issue (carriers |> Seq.toList) issue.Place)

                    let exact =
                        matching
                        |> List.exists (fun (_, carriers) -> carriers |> Seq.exists ((=) source))

                    (if exact then
                         if current.Kind = ExclusiveLoan then
                             [ source ]
                         else
                             inherited
                     else
                         source :: inherited)
                    |> List.distinct

        issues.Clear()

        for issue, carriers in imported do
            let carriers = carriers |> Seq.toList

            let sources = originalSources (Set.singleton issue.Loan) issue carriers issue.Place

            for index, source in sources |> List.indexed do
                let issue =
                    if index = 0 then
                        { issue with Place = source }
                    else
                        let loan = LoanId.create nextLoan
                        nextLoan <- nextLoan + 1

                        { issue with
                            Loan = loan
                            Origin = OriginId.create (LoanId.value loan)
                            Place = source }

                issues.Add(issue, ResizeArray carriers)

        let carriesImportedLoan value =
            let rec detachedScalar (value: MirValue) =
                match value.Kind with
                | MirPass(_, _, _, _, nested)
                | MirTransfer(_, _, nested) -> detachedScalar nested
                | MirUnary(MirViewRead, _) -> true
                | MirBinary _ when not (canCarryView Set.empty value.Type) -> true
                | _ -> false

            if detachedScalar value then
                false
            else
                let stored = valuePlaces value

                issues
                |> Seq.exists (fun (_, carriers) ->
                    carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))

        let callDropsProvenance ((hasReceiver, resultType, relations, arguments: MirValue list) as call) =
            let borrowedArguments = arguments |> List.filter carriesImportedLoan

            not borrowedArguments.IsEmpty
            && (not (ownsResult call)
                && not (borrowsResult call)
                && (canCarryView Set.empty resultType
                    || (borrowedArguments |> List.exists (fun argument -> argument.Type = resultType))
                    || (arguments
                        |> List.exists (fun argument ->
                            canCarryView Set.empty argument.Type
                            && (match argument.Kind with
                                | MirPass(_, Change, _, _, _) -> borrowedArguments |> List.contains argument |> not
                                | MirPass(_, Take, _, _, _) -> true
                                | _ -> false)))))

        for _, _, _, roots in entries do
            let calls = roots |> List.collect values |> List.choose directCall

            if List.exists unsupportedBoundary calls then
                problem <- Some "MIR061 boundary relation requires dedicated import"
            else
                match calls |> List.tryFind callDropsProvenance with
                | Some call ->
                    problem <-
                        Some
                            $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
                | None -> ()

        for block in function'.Blocks do
            match terminatorCall block.Terminator with
            | Some call when unsupportedBoundary call ->
                problem <- Some "MIR061 boundary relation requires dedicated import"
            | Some call when callDropsProvenance call ->
                problem <-
                    Some
                        $"MIR061 borrowed argument forwarding is not yet admitted in function #{FunctionId.value function'.FunctionId}: {call}"
            | _ -> ()

        for pointId, _, instruction, roots in entries do
            let rec materializedBorrowedCalls (value: MirValue) =
                match resolvedCall value with
                | Some call when borrowsResult call -> [ value ]
                | Some(_, _, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                | _ ->
                    match value.Kind with
                    | MirPass(_, _, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _) -> materializedBorrowedCalls nested
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> materializedBorrowedCalls)
                    | MirFixedArrayValue values -> values |> List.collect materializedBorrowedCalls
                    | MirFixedArrayRepeat(value, _) -> materializedBorrowedCalls value
                    | MirSumCase(_, _, arguments) -> arguments |> List.collect materializedBorrowedCalls
                    | MirBinary(left, _, right) -> materializedBorrowedCalls left @ materializedBorrowedCalls right
                    | _ -> []

            let borrowedCalls = roots |> List.collect materializedBorrowedCalls

            let rec scalarProjectionOf borrowed (value: MirValue) =
                if value = borrowed then
                    not (canCarryView Set.empty value.Type)
                else
                    match value.Kind with
                    | MirField(nested, _)
                    | MirCasePayload(nested, _, _) ->
                        not (canCarryView Set.empty value.Type)
                        && (nested = borrowed || scalarProjectionOf borrowed nested)
                    | _ -> false

            let rec directlyCarries (borrowed: MirValue) (value: MirValue) =
                value = borrowed
                || (match value.Kind with
                    | MirPass(_, Look, _, _, nested)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested) -> directlyCarries borrowed nested
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> directlyCarries borrowed)
                    | MirSumCase(_, _, values)
                    | MirFixedArrayValue values -> values |> List.exists (directlyCarries borrowed)
                    | MirFixedArrayRepeat(value, _) -> directlyCarries borrowed value
                    | _ -> false)

            let returnedDirectly borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (match block.Terminator with
                        | Some(MirReturn value) -> directlyCarries borrowed value
                        | _ -> false))

            let argumentsConsumeByLook (borrowed: MirValue) (arguments: MirValue list) =
                let borrowedPlaces = valuePlaces borrowed

                let conflicts =
                    arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, (Change | Take), _, _, nested) ->
                            valuePlaces nested
                            |> List.exists (fun changed ->
                                borrowedPlaces |> List.exists (Relations.placeOverlaps changed))
                        | _ -> false)

                not conflicts
                && (arguments
                    |> List.exists (fun argument ->
                        match argument.Kind with
                        | MirPass(_, Look, _, _, nested) -> directlyCarries borrowed nested
                        | _ -> false))

            let consumedByLook (borrowed: MirValue) (value: MirValue) =
                resolvedCall value
                |> Option.exists (fun (_, _, _, arguments) -> argumentsConsumeByLook borrowed arguments)

            let consumedByTerminatorLook borrowed =
                blocks
                |> Map.values
                |> Seq.exists (fun block ->
                    point block.Id block.Instructions.Length = pointId
                    && (terminatorCall block.Terminator
                        |> Option.exists (fun (_, _, _, arguments) -> argumentsConsumeByLook borrowed arguments)))

            let scalarBorrowedSource borrowed =
                resolvedCall borrowed
                |> Option.exists (fun (_, _, _, arguments) ->
                    arguments
                    |> List.exists (fun argument ->
                        not (canCarryView Set.empty argument.Type)
                        && (valuePlaces argument
                            |> List.exists (fun source ->
                                issues
                                |> Seq.exists (fun (_, carriers) ->
                                    carriers
                                    |> Seq.exists (fun carrier ->
                                        carrier.Root = source.Root
                                        && startsWith carrier.Projections source.Projections))))))

            let exactMaterialization =
                match instruction, borrowedCalls with
                | Some(MirStoreLocal(local, value)), [ borrowed ] ->
                    consumedByLook borrowed value
                    || (stableStorage local && directlyCarries borrowed value)
                    || scalarProjectionOf borrowed value
                | None, [ borrowed ] when returnedDirectly borrowed && not (scalarBorrowedSource borrowed) -> true
                | None, _ when borrowedCalls |> List.forall consumedByTerminatorLook -> true
                | _, [ borrowed ] when roots |> List.forall (scalarProjectionOf borrowed) -> true
                | _ when
                    borrowedCalls
                    |> List.forall (fun borrowed -> roots |> List.exists (consumedByLook borrowed))
                    ->
                    true
                | _ -> false

            if not borrowedCalls.IsEmpty && not exactMaterialization then
                problem <-
                    Some
                        $"MIR061 borrowed result requires direct immutable storage in function #{FunctionId.value function'.FunctionId} at point {PointId.value pointId}"

            match instruction with
            | Some(MirStoreLocal(target, value)) when mutableLocals.Contains target ->
                let targetIsViewStruct =
                    Map.tryFind target localTypes
                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                    |> Option.exists (fun definition -> definition.Kind = MirViewStruct)

                match place [] value with
                | Some source when
                    not (isCompilerKnownBorrow value)
                    && (issues
                        |> Seq.exists (fun (_, carriers) ->
                            carriers |> Seq.exists (fun carrier -> carries carrier source)))
                    ->
                    problem <- Some "MIR061 borrowed result requires immutable storage"
                | None ->
                    let stored = valuePlaces value

                    if
                        not targetIsViewStruct
                        && canCarryView Set.empty value.Type
                        && not (isCompilerKnownBorrow value)
                        && issues
                           |> Seq.exists (fun (_, carriers) ->
                               carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))
                    then
                        problem <- Some "MIR061 borrowed result cannot escape into aggregate storage"
                | _ -> ()
            | Some(MirStoreLocal(_, value)) when
                (place [] value).IsNone
                && (resolvedCall value).IsNone
                && canCarryView Set.empty value.Type
                && not (isCompilerKnownBorrow value)
                && (Map.tryFind value.Type typeDefinitions
                    |> Option.exists (fun definition -> definition.Kind = MirViewStruct)
                    |> not)
                ->
                let stored = valuePlaces value

                if
                    issues
                    |> Seq.exists (fun (_, carriers) ->
                        carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))
                then
                    problem <- Some "MIR061 borrowed result cannot escape into aggregate storage"
            | Some(MirStoreField(_, _, value)) when canCarryView Set.empty value.Type ->
                let stored = valuePlaces value

                if
                    issues
                    |> Seq.exists (fun (_, carriers) ->
                        carriers |> Seq.exists (fun carrier -> stored |> List.exists (carries carrier)))
                then
                    problem <- Some "MIR061 borrowed result cannot escape into field storage"
            | _ -> ()

        let functionBoundaryPlace boundary =
            let index =
                match boundary.Root with
                | ReceiverRoot when function'.HasReceiver -> Some 0
                | ParameterRoot index when index >= 0 -> Some(index + if function'.HasReceiver then 1 else 0)
                | _ -> None

            index
            |> Option.bind (fun index -> List.tryItem index function'.Parameters)
            |> Option.bind (fun parameter ->
                appendPath
                    parameter.Type
                    boundary.Path
                    { Root = parameter.LocalId
                      Projections = [] })

        let fieldNames =
            typeDefinitions
            |> Map.values
            |> Seq.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> Seq.map (fun field -> field.FieldId, field.Name)
            |> Map.ofSeq

        let caseDefinitions =
            typeDefinitions
            |> Map.values
            |> Seq.collect _.Cases
            |> Seq.map (fun case -> case.CaseId, case)
            |> Map.ofSeq

        let projectionNames =
            fun projections ->
                projections
                |> List.fold
                    (fun path projection ->
                        path
                        |> Option.bind (fun values ->
                            match projection with
                            | FieldProjection field ->
                                Map.tryFind field fieldNames |> Option.map (fun name -> values @ [ name ])
                            | CaseFieldProjection(case, field) ->
                                Option.map2
                                    (fun caseName fieldName -> values @ [ caseName; fieldName ])
                                    (Map.tryFind case caseDefinitions |> Option.map _.Name)
                                    (Map.tryFind field fieldNames)
                            | IndexProjection _ -> None))
                    (Some [])

        let mutable callerOrigins =
            function'.Parameters
            |> List.indexed
            |> List.map (fun (index, parameter) ->
                let root =
                    if function'.HasReceiver && index = 0 then
                        ReceiverRoot
                    else
                        ParameterRoot(index - if function'.HasReceiver then 1 else 0)

                parameter.LocalId, { Root = root; Path = [] })
            |> Map.ofList

        let callerBoundary (source: Place) =
            Map.tryFind source.Root callerOrigins
            |> Option.bind (fun boundary ->
                projectionNames source.Projections
                |> Option.map (fun path ->
                    { boundary with
                        Path = boundary.Path @ path }))

        let mutable callerOriginsChanged = true

        while callerOriginsChanged do
            callerOriginsChanged <- false

            for _, _, instruction, _ in entries do
                match instruction with
                | Some(MirStoreLocal(local, value)) when
                    not (mutableLocals.Contains local) && not (Map.containsKey local callerOrigins)
                    ->
                    match place [] value |> Option.bind callerBoundary with
                    | Some boundary ->
                        callerOrigins <- Map.add local boundary callerOrigins
                        callerOriginsChanged <- true
                    | None -> ()
                | _ -> ()

        let rebaseEvent event boundary =
            match event with
            | NextChange _ -> NextChange boundary
            | Reset _ -> Reset boundary
            | Rewind _ -> Rewind boundary
            | Release _ -> Release boundary

        let exportsEvent boundary event =
            let expected = rebaseEvent event boundary

            RelationDescriptor.relations function'.Relations
            |> List.contains (InvalidatedBy(boundary, expected))

        let authenticateCallEvents (hasReceiver, _, relations, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace hasReceiver arguments target
                    |> Option.bind callerBoundary
                    |> Option.iter (fun boundary ->
                        if not (exportsEvent boundary event) then
                            problem <- Some "MIR064 boundary event effect was not exported")
                | _ -> ())

        for pointId, _, instruction, roots in entries do
            roots
            |> List.collect values
            |> List.iter (fun value -> directCall value |> Option.iter authenticateCallEvents)

            if instruction.IsNone then
                blocks
                |> Map.values
                |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                |> Option.bind (fun block -> terminatorCall block.Terminator)
                |> Option.iter authenticateCallEvents

        let returned =
            function'.Blocks
            |> List.choose (fun block ->
                match block.Terminator with
                | Some(MirReturn value) -> Some value
                | _ -> None)

        if canCarryView Set.empty function'.ResultType && not returned.IsEmpty then
            match infer builtins typeDefinitions fixedArrays mutableLocals resolvedCall false function' with
            | None ->
                problem <-
                    Some
                        $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inference failed"
            | Some inferred ->
                let declared = RelationDescriptor.relations function'.Relations

                let covers broader narrower =
                    broader.Root = narrower.Root
                    && broader.Path.Length <= narrower.Path.Length
                    && List.take broader.Path.Length narrower.Path = broader.Path

                let preciseSource boundary =
                    let index =
                        match boundary.Root with
                        | ReceiverRoot when function'.HasReceiver -> Some 0
                        | ParameterRoot index when index >= 0 -> Some(index + if function'.HasReceiver then 1 else 0)
                        | _ -> None

                    index
                    |> Option.bind (fun index -> List.tryItem index function'.Parameters)
                    |> Option.bind (fun parameter -> Map.tryFind parameter.Type typeDefinitions)
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirViewStruct
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)

                let authenticatesSource candidate source =
                    candidate = source || (not (preciseSource candidate) && covers candidate source)

                let authenticated =
                    inferred
                    |> List.forall (fun relation ->
                        match relation with
                        | Owned _ -> true
                        | _ ->
                            declared
                            |> List.exists (function
                                | SharedBorrow(target, declared) ->
                                    match relation with
                                    | SharedBorrow(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | ExclusiveBorrow(target, declared) ->
                                    match relation with
                                    | ExclusiveBorrow(inferredTarget, inferredSource) ->
                                        covers target inferredTarget && authenticatesSource declared inferredSource
                                    | _ -> false
                                | BackedBy(target, declared) ->
                                    match relation with
                                    | BackedBy(inferredTarget, inferredSources) ->
                                        covers target inferredTarget
                                        && (inferredSources
                                            |> List.forall (fun source ->
                                                declared
                                                |> List.exists (fun candidate -> authenticatesSource candidate source)))
                                    | _ -> false
                                | _ -> false))

                if not declared.IsEmpty && not authenticated then
                    let weakensSource =
                        inferred
                        |> List.exists (function
                            | SharedBorrow(_, sources)
                            | BackedBy(_, sources) ->
                                declared
                                |> List.exists (function
                                    | SharedBorrow(_, candidates)
                                    | BackedBy(_, candidates) ->
                                        sources
                                        |> List.exists (fun source ->
                                            candidates
                                            |> List.exists (fun candidate ->
                                                preciseSource candidate
                                                && candidate <> source
                                                && covers candidate source))
                                    | _ -> false)
                            | ExclusiveBorrow(_, source) ->
                                declared
                                |> List.exists (function
                                    | ExclusiveBorrow(_, candidate) ->
                                        preciseSource candidate && candidate <> source && covers candidate source
                                    | _ -> false)
                            | _ -> false)

                    problem <-
                        Some(
                            if weakensSource then
                                "MIR061 forwarded relation cannot weaken its source loan"
                            else
                                $"MIR062 invalid inferred relation summary in function#{FunctionId.value function'.FunctionId}: inferred={inferred}; declared={declared}"
                        )

        let authenticatesReturnedLoan returnedValue carrier (issue: LoanIssue) =
            let rec returnedPlaces path (value: MirValue) =
                match path, value.Kind with
                | [], _ -> valuePlaces value
                | _, MirLoadLocal local ->
                    appendPath value.Type path { Root = local; Projections = [] } |> Option.toList
                | name :: rest, MirProduct(_, fields) ->
                    fields
                    |> List.tryPick (fun (field, nested) ->
                        if Map.tryFind field fieldNames = Some name then
                            Some(returnedPlaces rest nested)
                        else
                            None)
                    |> Option.defaultValue []
                | caseName :: rest, MirSumCase(_, caseId, values) ->
                    match Map.tryFind caseId caseDefinitions with
                    | Some case when case.Name = caseName && case.Fields.Length = 1 ->
                        let rest =
                            match rest with
                            | fieldName :: fieldRest when fieldName = case.Fields.Head.Name -> fieldRest
                            | _ -> rest

                        values
                        |> List.tryHead
                        |> Option.map (returnedPlaces rest)
                        |> Option.defaultValue []
                    | Some case when case.Name = caseName ->
                        match rest with
                        | fieldName :: fieldRest ->
                            List.zip case.Fields values
                            |> List.tryPick (fun (field, nested) ->
                                if field.Name = fieldName then
                                    Some(returnedPlaces fieldRest nested)
                                else
                                    None)
                            |> Option.defaultValue []
                        | [] -> valuePlaces value
                    | _ -> []
                | _ ->
                    place [] value
                    |> Option.bind (appendPath value.Type path)
                    |> Option.map List.singleton
                    |> Option.defaultValue []

            let sourceCovered boundary =
                let covers broader narrower =
                    broader.Root = narrower.Root
                    && broader.Path.Length <= narrower.Path.Length
                    && List.take broader.Path.Length narrower.Path = broader.Path

                let precise =
                    let index =
                        match boundary.Root with
                        | ReceiverRoot when function'.HasReceiver -> Some 0
                        | ParameterRoot index when index >= 0 -> Some(index + if function'.HasReceiver then 1 else 0)
                        | _ -> None

                    index
                    |> Option.bind (fun index -> List.tryItem index function'.Parameters)
                    |> Option.bind (fun parameter -> Map.tryFind parameter.Type typeDefinitions)
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | MirViewStruct
                        | MirView _
                        | MirMutView _
                        | MirSpan _
                        | MirMutableSpan _ -> true
                        | _ -> false)

                match callerBoundary issue.Place with
                | Some actual -> boundary = actual || (not precise && covers boundary actual)
                | None ->
                    functionBoundaryPlace boundary
                    |> Option.exists (fun declared ->
                        declared = issue.Place
                        || (not precise
                            && declared.Root = issue.Place.Root
                            && declared.Projections.Length <= issue.Place.Projections.Length
                            && List.take declared.Projections.Length issue.Place.Projections = declared.Projections))

            let targetCovered target =
                returnedPlaces target.Path returnedValue |> List.exists (carries carrier)
                || (target.Path.IsEmpty
                    && (resolvedCall returnedValue |> Option.exists borrowsResult)
                    && (valuePlaces returnedValue |> List.exists (carries carrier)))

            RelationDescriptor.relations function'.Relations
            |> List.exists (function
                | SharedBorrow(({ Root = ResultRoot } as target), sources) when
                    issue.Kind = SharedLoan || issue.Kind = ExclusiveLoan
                    ->
                    targetCovered target && List.exists sourceCovered sources
                | BackedBy(({ Root = ResultRoot } as target), sources) when issue.Kind = BackingLoan ->
                    targetCovered target && List.exists sourceCovered sources
                | ExclusiveBorrow(({ Root = ResultRoot } as target), source) when issue.Kind = ExclusiveLoan ->
                    targetCovered target && sourceCovered source
                | InvalidatedBy(({ Root = ResultRoot } as target), NextChange source) when issue.Kind = InvalidationLoan ->
                    targetCovered target && sourceCovered source
                | InvalidatedBy(({ Root = ResultRoot } as target), event) when issue.Kind = invalidationLoanKind event ->
                    targetCovered target && sourceCovered (eventPlace event)
                | RetainedUntil(({ Root = ResultRoot } as target), event) when issue.Kind = retentionLoanKind event ->
                    targetCovered target && sourceCovered (eventPlace event)
                | GenerationBound(({ Root = ResultRoot } as target), source) when issue.Kind = GenerationBoundLoan ->
                    targetCovered target && sourceCovered source
                | _ -> false)

        for block in function'.Blocks do
            match block.Terminator with
            | Some(MirReturn value) ->
                let returned = valuePlaces value

                let unauthenticated =
                    issues
                    |> Seq.tryPick (fun (issue, carriers) ->
                        carriers
                        |> Seq.tryFind (fun carrier ->
                            returned |> List.exists (carries carrier)
                            && not (authenticatesReturnedLoan value carrier issue))
                        |> Option.map (fun carrier -> issue, carrier))

                match unauthenticated with
                | Some(issue, carrier) ->
                    problem <-
                        Some
                            $"MIR061 borrowed result cannot escape without an authenticated relation in function#{FunctionId.value function'.FunctionId}: {issue.Kind} {issue.Place} via {carrier}; declared={RelationDescriptor.relations function'.Relations}"
                | None -> ()
            | Some(MirFail value) when carriesImportedLoan value ->
                problem <- Some "MIR061 borrowed failure cannot escape without an authenticated relation"
            | _ -> ()

        let loanUses =
            [ for issue, carriers in issues do
                  for pointId, _, _, roots in entries do
                      let used = roots |> List.collect valuePlaces

                      if
                          carriers
                          |> Seq.exists (fun carrier -> used |> List.exists (Relations.placeOverlaps carrier))
                      then
                          yield issue.Loan, pointId ]

        let accesses = ResizeArray<Access>()

        let addArgumentAccesses pointId call (arguments: MirValue list) =
            let stableReceiver =
                call
                |> Option.exists (fun (hasReceiver, _, relations, _) ->
                    if not hasReceiver then
                        false
                    else
                        let relations = RelationDescriptor.relations relations

                        (relations
                         |> List.exists (function
                             | SharedBorrow({ Root = ResultRoot }, sources) ->
                                 sources
                                 |> List.exists (fun source -> source.Root = ReceiverRoot && not source.Path.IsEmpty)
                             | _ -> false))
                        && (relations
                            |> List.exists (function
                                | BackedBy({ Root = ResultRoot }, sources) ->
                                    sources
                                    |> List.exists (fun source ->
                                        source.Root = ReceiverRoot && not source.Path.IsEmpty)
                                | _ -> false))
                        && (relations
                            |> List.exists (function
                                | InvalidatedBy({ Root = ResultRoot }, NextChange { Root = ReceiverRoot }) -> true
                                | _ -> false)
                            |> not))

            for argument in arguments do
                match argument.Kind with
                | MirPass(0, Change, _, _, _) when stableReceiver -> ()
                | MirPass(_, Change, _, _, passed) ->
                    place [] passed
                    |> Option.iter (fun place ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = WriteAccess })
                | MirPass(_, Take, _, _, passed) ->
                    place [] passed
                    |> Option.iter (fun place ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = MoveAccess })
                | _ -> ()

        let addBoundaryEventAccesses pointId (hasReceiver, _, relations, arguments) =
            RelationDescriptor.relations relations
            |> List.iter (function
                | InvalidatedBy(target, event) when target = eventPlace event ->
                    boundaryPlace hasReceiver arguments target
                    |> Option.iter (fun place ->
                        accesses.Add
                            { Point = pointId
                              Place = place
                              Kind = eventAccessKind event })
                | _ -> ())

        for pointId, _, instruction, roots in entries do
            for place in roots |> List.collect valuePlaces do
                accesses.Add
                    { Point = pointId
                      Place = place
                      Kind = ReadAccess }

            for value in roots |> List.collect values do
                match value.Kind with
                | MirUnary(MirBoxGetMut, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirMutableSpanGetMutChecked, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirListAsMutableSpan, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirMutableSpanNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirListAddReserved, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListRemove, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirBinary(operand, MirSmallListDrain, _) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirListNext, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirUnary(MirSmallListClear, operand) ->
                    place [] operand
                    |> Option.iter (fun source ->
                        accesses.Add
                            { Point = pointId
                              Place = source
                              Kind = WriteAccess })
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments) ->
                    let call = directCall value
                    addArgumentAccesses pointId call arguments
                    call |> Option.iter (addBoundaryEventAccesses pointId)
                | _ -> ()

            if instruction.IsNone then
                blocks
                |> Map.values
                |> Seq.tryFind (fun block -> point block.Id block.Instructions.Length = pointId)
                |> Option.iter (fun block ->
                    let call = terminatorCall block.Terminator
                    call |> Option.iter (addBoundaryEventAccesses pointId)

                    match block.Terminator with
                    | Some(MirInvoke(_, arguments, _, _))
                    | Some(MirInvokeNoPanic(_, arguments, _))
                    | Some(MirInvokePanic(_, arguments, _, _))
                    | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, arguments, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _)) ->
                        addArgumentAccesses pointId call arguments
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _)) ->
                        addArgumentAccesses pointId call arguments
                    | Some(MirSmallListAdd(receiver, _, _, _)) ->
                        place [] receiver
                        |> Option.iter (fun source ->
                            accesses.Add
                                { Point = pointId
                                  Place = source
                                  Kind = WriteAccess })
                    | Some(MirSmallListSet(receiver, _, _, _, _)) ->
                        place [] receiver
                        |> Option.iter (fun source ->
                            accesses.Add
                                { Point = pointId
                                  Place = source
                                  Kind = WriteAccess })
                    | _ -> ())

            match instruction with
            | Some(MirStoreField(local, path, _)) ->
                accesses.Add
                    { Point = pointId
                      Place =
                        { Root = local
                          Projections = path |> List.map (snd >> FieldProjection) }
                      Kind = WriteAccess }
            | Some(MirStoreLocal(local, _)) ->
                accesses.Add
                    { Point = pointId
                      Place = { Root = local; Projections = [] }
                      Kind = WriteAccess }
            | _ -> ()

        let conflicts = ResizeArray<BorrowConflict>()

        if problem.IsNone && issues.Count > 0 then
            let solution =
                Relations.solve
                    { Points = pointIds.Values |> Seq.toList
                      Edges = edges
                      Loans = issues |> Seq.map fst |> Seq.toList
                      LoanUses = loanUses
                      LoanKills = loanKills |> Seq.toList
                      ChangeReservations = []
                      Accesses = accesses |> Seq.toList
                      Backings = []
                      PlaceBackings = []
                      Invalidations = []
                      RegionChildren = []
                      Marks = []
                      BackingsAfterMarks = []
                      Rewinds = [] }

            if not solution.Errors.IsEmpty then
                problem <- Some "MIR061 conflicting imported boundary relation"

                let location point =
                    pointIds |> Seq.find (fun pair -> pair.Value = point) |> (fun pair -> pair.Key)

                let addConflict error point loan lastUse =
                    issues
                    |> Seq.tryFind (fun (issue, _) -> issue.Loan = loan)
                    |> Option.iter (fun (issue, carriers) ->
                        let item = carriers |> Seq.tryHead |> Option.defaultValue issue.Place

                        let backings =
                            issues
                            |> Seq.choose (fun (candidate, candidateCarriers) ->
                                if
                                    candidate.Kind = BackingLoan
                                    && candidate.Point = issue.Point
                                    && candidateCarriers.Contains item
                                then
                                    let place = candidate.Place

                                    Some(
                                        place,
                                        (function'.Parameters
                                         |> List.tryFindIndex (fun parameter -> parameter.LocalId = place.Root))
                                    )
                                else
                                    None)
                            |> Seq.distinct
                            |> Seq.toList

                        conflicts.Add
                            { FunctionId = function'.FunctionId
                              Error = error
                              Source = issue.Place
                              SourceParameterIndex =
                                function'.Parameters
                                |> List.tryFindIndex (fun parameter -> parameter.LocalId = issue.Place.Root)
                              Backings = backings
                              Item = item
                              LoanKind = issue.Kind
                              IssuedAt = issue.Point
                              IssuedLocation = location issue.Point
                              WitnessUse = lastUse
                              WitnessUseLocation = lastUse |> Option.map location
                              ConflictAt = point
                              ConflictLocation = location point })

                for error, loan, lastUse in solution.ConflictWitnesses do
                    match error with
                    | ConflictingLoans(point, left, right) ->
                        if loan = left || loan = right then
                            addConflict error point loan lastUse
                    | ConflictingAccess(point, candidate, _)
                    | InvalidatedLiveBacking(point, candidate, _) when candidate = loan ->
                        addConflict error point loan lastUse
                    | _ -> ()

        problem, (conflicts |> Seq.toList)

    let private verifyValue
        (builtins: BuiltinTypes)
        (validTypes: Set<TypeId>)
        (typeDefinitions: Map<TypeId, MirTypeDefinition>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fields: Map<FieldId, TypeId * TypeId>)
        (cases: Map<CaseId, TypeId * MirCaseDefinition>)
        (signatures: Map<FunctionId, PassingMode list * TypeId list * TypeId * TypeId option>)
        (interfaceMethods: Map<FunctionId, InterfaceId * MirInterface * MirInterfaceMethod>)
        (opaqueTypes: Map<TypeId, TypeId>)
        (opaqueInterfaces: Map<TypeId, InterfaceId>)
        (substituteType: Map<TypeId, TypeId> -> TypeId -> TypeId)
        (cleanupSafe: FunctionId -> bool)
        (drainSafe: FunctionId -> bool)
        (locals: Map<LocalId, TypeId>)
        (mutableLocals: Set<LocalId>)
        (assigned: Set<LocalId>)
        (caseFacts: Set<MirValue * CaseId>)
        (invokeValues: Map<BlockId, TypeId * TypeId * BlockId * BlockId>)
        (dominates: BlockId -> BlockId -> bool)
        (currentBlock: BlockId)
        (value: MirValue)
        =
        let isInteger typeId =
            typeId = builtins.I32
            || typeId = builtins.I64
            || typeId = builtins.U8
            || typeId = builtins.U16
            || typeId = builtins.U32
            || typeId = builtins.USize

        let rec isCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.AllocError
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId fixedArrays, Map.tryFind typeId typeDefinitions with
                | Some array, _ -> array.Length = 0UL || isCopy (Set.add typeId visiting) array.ElementTypeId
                | None, Some definition ->
                    match definition.Kind with
                    | MirBox _
                    | MirList _
                    | MirErasedInterface _ -> false
                    | MirSmallList _ -> false
                    | _ when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | _ ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)
                | _ -> false

        let rec verify (value: MirValue) =
            let rec place (candidate: MirValue) =
                match candidate.Kind with
                | MirLoadLocal _ -> true
                | MirField(receiver, _) -> place receiver
                | _ -> false

            let rec mutablePlace (candidate: MirValue) =
                match candidate.Kind with
                | MirLoadLocal local -> mutableLocals.Contains local
                | MirField(receiver, _) -> mutablePlace receiver
                | _ -> false

            let singleFieldOwner (candidate: MirValue) =
                match candidate.Kind with
                | MirField({ Kind = MirLoadLocal _; Type = owner }, field) ->
                    Map.tryFind owner typeDefinitions
                    |> Option.exists (fun definition ->
                        definition.Fields
                        |> List.tryFind (fun owned -> owned.FieldId = field)
                        |> Option.exists (fun owned ->
                            not (isCopy Set.empty owned.Type)
                            && (definition.Fields
                                |> List.filter (fun candidate -> candidate.FieldId <> field)
                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))))
                | MirCasePayload({ Kind = MirLoadLocal _; Type = owner }, caseId, field) ->
                    Map.tryFind owner typeDefinitions
                    |> Option.exists (fun definition ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.CaseId = caseId)
                        |> Option.exists (fun case ->
                            (case.Fields |> List.exists (fun candidate -> candidate.FieldId = field))
                            && (case.Fields
                                |> List.filter (fun candidate -> candidate.FieldId <> field)
                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                            && (definition.Cases
                                |> List.filter (fun candidate -> candidate.CaseId <> caseId)
                                |> List.forall (fun candidate -> candidate.Fields.IsEmpty))))
                | _ -> false

            if not (validTypes.Contains value.Type) then
                Error "MIR001 invalid value type"
            else
                match value.Kind with
                | MirInt32Constant _ when value.Type = builtins.I32 -> Ok()
                | MirInt64Constant _ when value.Type = builtins.I64 -> Ok()
                | MirUnsignedConstant number when
                    (value.Type = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                    || (value.Type = builtins.U16 && number <= uint64 System.UInt16.MaxValue)
                    || (value.Type = builtins.U32 && number <= uint64 System.UInt32.MaxValue)
                    || value.Type = builtins.USize
                    ->
                    Ok()
                | MirStringConstant _ when value.Type = builtins.StringView -> Ok()
                | MirBooleanConstant _ when value.Type = builtins.Bool -> Ok()
                | MirUnitConstant when value.Type = builtins.Unit -> Ok()
                | MirLoadLocal local when Map.tryFind local locals = Some value.Type && assigned.Contains local -> Ok()
                | MirFunctionAddress target when value.Type = builtins.USize && Map.containsKey target signatures ->
                    Ok()
                | MirTransfer(retires, cleanup, transferred) when transferred.Type = value.Type ->
                    match retires, cleanup, transferred.Kind with
                    | true, _, MirLoadLocal _ -> verify transferred
                    | true, _, _ when singleFieldOwner transferred -> verify transferred
                    | false, None, _ -> verify transferred
                    | _ -> Error "MIR056 invalid storage transfer"
                | MirCall(target, arguments) ->
                    match Map.tryFind target signatures with
                    | Some(parameterModes, parameterTypes, resultType, None) when
                        resultType = value.Type
                        && parameterModes.Length = arguments.Length
                        && parameterTypes.Length = arguments.Length
                        ->
                        arguments
                        |> List.sortBy (fun argument ->
                            match argument.Kind with
                            | MirPass(index, _, _, _, _) -> index
                            | _ -> -1)
                        |> List.mapi (fun index argument ->
                            let expectedMode = parameterModes[index]
                            let expectedType = parameterTypes[index]

                            match argument.Kind with
                            | MirPass(parameterIndex, mode, retires, _, passed) when
                                parameterIndex = index
                                && mode = expectedMode
                                && (mode = Take || not retires)
                                && argument.Type = expectedType
                                && passed.Type = expectedType
                                && (mode <> Change || mutablePlace passed)
                                ->
                                verify passed
                            | _ -> Error "MIR002 call argument passing mode mismatch")
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | Some(parameterModes, parameterTypes, resultType, failureType) ->
                        Error
                            $"MIR003 invalid call signature #{FunctionId.value target}: expected %A{parameterModes}/%A{parameterTypes} -> {TypeId.value resultType} fails %A{failureType}, found %A{arguments |> List.map (fun argument -> argument.Type)} -> {TypeId.value value.Type}"
                    | None -> Error $"MIR003 invalid call target #{FunctionId.value target}"
                | MirInterfaceCall(subject, interfaceId, target, arguments) when
                    validTypes.Contains subject
                    && (Map.tryFind subject opaqueInterfaces |> Option.forall ((=) interfaceId))
                    && (Map.tryFind subject typeDefinitions
                        |> Option.forall (fun definition ->
                            match definition.Kind with
                            | MirErasedInterface erasedInterface -> erasedInterface = interfaceId
                            | _ -> true))
                    ->
                    match Map.tryFind target interfaceMethods with
                    | Some(owner, interface', method') when owner = interfaceId && method'.FailureType.IsNone ->
                        let substitution = Map.ofList [ interface'.SelfTypeId, subject ]

                        let parameterTypes =
                            method'.ParameterTypes |> List.map (substituteType substitution)

                        let resultType = substituteType substitution method'.ResultType

                        if
                            resultType <> value.Type
                            || method'.ParameterModes.Length <> arguments.Length
                            || parameterTypes.Length <> arguments.Length
                        then
                            Error "MIR031 invalid interface call signature"
                        else
                            arguments
                            |> List.sortBy (fun argument ->
                                match argument.Kind with
                                | MirPass(index, _, _, _, _) -> index
                                | _ -> -1)
                            |> List.mapi (fun index argument ->
                                let expectedMode = method'.ParameterModes[index]
                                let expectedType = parameterTypes[index]

                                match argument.Kind with
                                | MirPass(parameterIndex, mode, retires, _, passed) when
                                    parameterIndex = index
                                    && mode = expectedMode
                                    && (mode = Take || not retires)
                                    && argument.Type = expectedType
                                    && passed.Type = expectedType
                                    && (mode <> Change || mutablePlace passed)
                                    ->
                                    verify passed
                                | _ -> Error "MIR031 invalid interface call passing mode")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok())
                    | _ -> Error "MIR031 invalid interface call signature"
                | MirOpaquePack(implementer, nested) when
                    Map.tryFind value.Type opaqueTypes = Some implementer
                    && nested.Type = implementer
                    ->
                    verify nested
                | MirErasedPack(implementer, interfaceId, ({ Kind = MirLoadLocal _ } as nested)) when
                    nested.Type = implementer
                    && (Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition -> definition.Kind = MirErasedInterface interfaceId))
                    ->
                    verify nested
                | MirUnary(MirNegate, operand) when value.Type = builtins.I32 && operand.Type = builtins.I32 ->
                    verify operand
                | MirUnary(MirNot, operand) when value.Type = builtins.Bool && operand.Type = builtins.Bool ->
                    verify operand
                | MirUnary(MirUSizeFromU8, operand) when value.Type = builtins.USize && operand.Type = builtins.U8 ->
                    verify operand
                | MirUnary(MirViewRead, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirView payload } when value.Type = payload -> verify operand
                    | _ -> Error "MIR070 invalid Copy read through View"
                | MirUnary(MirStringByteCount, operand) when
                    value.Type = builtins.USize && operand.Type = builtins.StringView
                    ->
                    verify operand
                | MirUnary(MirStringAsBytes, operand) ->
                    match Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSpan payload } when operand.Type = builtins.StringView && payload = builtins.U8 ->
                        verify operand
                    | _ -> Error "MIR070 invalid StringView.AsBytes"
                | MirUnary(MirBoxGet, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirBox payload }, Some { Kind = MirView viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR070 invalid Box.Get address construction"
                | MirUnary(MirBoxGetMut, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirBox payload }, Some { Kind = MirMutView viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR070 invalid Box.GetMut address construction"
                | MirUnary((MirSpanCount | MirMutableSpanCount as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some definition when
                        value.Type = builtins.USize
                        && (match operation, definition.Kind with
                            | MirSpanCount, MirSpan _
                            | MirMutableSpanCount, MirMutableSpan _ -> true
                            | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid Span.Count"
                | MirUnary(MirMutableSpanAsSpan, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirMutableSpan payload }, Some { Kind = MirSpan viewed } when payload = viewed ->
                        verify operand
                    | _ -> Error "MIR071 invalid MutableSpan.AsSpan"
                | MirUnary(MirSpanUtf8View, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirSpan payload } when payload = builtins.U8 && value.Type = builtins.StringView ->
                        verify operand
                    | _ -> Error "MIR074 invalid authenticated UTF-8 view"
                | MirUnary(MirFixedArrayCount, operand) when
                    fixedArrays.ContainsKey operand.Type && value.Type = builtins.USize
                    ->
                    verify operand
                | MirUnary((MirFixedArrayAsSpan | MirFixedArrayAsMutableSpan as operation), operand) ->
                    match
                        Map.tryFind operand.Type fixedArrays, Map.tryFind value.Type typeDefinitions, operand.Kind
                    with
                    | Some array, Some result, _ when
                        ((operation = MirFixedArrayAsSpan
                          && result.Kind = MirSpan array.ElementTypeId
                          && place operand)
                         || (operation = MirFixedArrayAsMutableSpan
                             && result.Kind = MirMutableSpan array.ElementTypeId
                             && mutablePlace operand))
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid fixed-array span construction"
                | MirUnary((MirSpanIter | MirMutableSpanIter | MirMutableSpanMut as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some source, Some result when
                        (match operation, source.Kind, result.Kind with
                         | MirSpanIter, MirSpan payload, MirSpan viewed
                         | MirMutableSpanIter, MirMutableSpan payload, MirSpan viewed
                         | MirMutableSpanMut, MirMutableSpan payload, MirMutableSpan viewed -> payload = viewed
                         | _ -> false)
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid Span iterator construction"
                | MirUnary((MirSpanNext | MirMutableSpanNext as operation), operand) ->
                    let expectedPayload =
                        match Map.tryFind operand.Type typeDefinitions, operation with
                        | Some { Kind = MirSpan payload }, MirSpanNext ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirMutableSpan payload }, MirMutableSpanNext ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirMutView payload)
                            |> Option.map _.TypeId
                        | _ -> None

                    let validOption payload (result: MirTypeDefinition) =
                        match
                            result.Cases |> List.tryFind (fun case -> case.Name = "None"),
                            result.Cases |> List.tryFind (fun case -> case.Name = "Some")
                        with
                        | Some none, Some some ->
                            none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                        | _ -> false

                    match expectedPayload, Map.tryFind value.Type typeDefinitions, operand.Kind with
                    | Some payload, Some result, MirLoadLocal local when
                        mutableLocals.Contains local && validOption payload result
                        ->
                        verify operand
                    | _ -> Error "MIR071 invalid Span iterator Next"
                | MirUnary((MirListCount | MirListCapacity | MirListIsEmpty as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirList _ } when
                        ((operation = MirListIsEmpty && value.Type = builtins.Bool)
                         || (operation <> MirListIsEmpty && value.Type = builtins.USize))
                        ->
                        verify operand
                    | Some { Kind = MirOwnedArray _ } when
                        operation <> MirListCapacity
                        && ((operation = MirListIsEmpty && value.Type = builtins.Bool)
                            || (operation = MirListCount && value.Type = builtins.USize))
                        ->
                        verify operand
                    | _ -> Error "MIR072 invalid List query"
                | MirUnary((MirListAsSpan | MirListAsMutableSpan as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirList payload }, Some result when
                        (operation = MirListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirListAsMutableSpan && result.Kind = MirMutableSpan payload)
                        ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, Some result when
                        (operation = MirListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirListAsMutableSpan && result.Kind = MirMutableSpan payload)
                        ->
                        verify operand
                    | _ -> Error "MIR072 invalid List span construction"
                | MirUnary(MirListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirList payload }, Some { Kind = MirList result } when payload = result ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, Some { Kind = MirOwnedArray result } when payload = result ->
                        verify operand
                    | _ -> Error "MIR072 invalid List.IntoIter"
                | MirUnary(MirListNext, operand) ->
                    let validOption payload =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    match Map.tryFind operand.Type typeDefinitions, operand.Kind with
                    | Some { Kind = MirList payload }, MirLoadLocal local when
                        mutableLocals.Contains local && validOption payload
                        ->
                        verify operand
                    | Some { Kind = MirOwnedArray payload }, MirLoadLocal local when
                        mutableLocals.Contains local && validOption payload
                        ->
                        verify operand
                    | _ -> Error "MIR072 invalid List iterator Next"
                | MirUnary(MirOwnedArrayFromList, operand) ->
                    match
                        Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions, operand.Kind
                    with
                    | Some { Kind = MirList payload },
                      Some { Kind = MirOwnedArray result },
                      MirPass(0, Take, true, _, passed) when payload = result && passed.Type = operand.Type ->
                        verify passed
                    | _ -> Error "MIR072 invalid OwnedArray.FromList"
                | MirUnary(MirSmallListCreate, operand) ->
                    match Map.tryFind value.Type typeDefinitions, operand.Kind with
                    | Some { Kind = MirSmallList(payload, _, _) }, MirFunctionAddress target when
                        operand.Type = builtins.USize
                        && (Map.tryFind target signatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = [ Take ]
                                && types = [ payload ]
                                && result = builtins.Unit
                                && failure.IsNone
                                && cleanupSafe target))
                        ->
                        verify operand
                    | Some { Kind = MirSmallList _ }, MirUnsignedConstant 0UL when operand.Type = builtins.USize ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.Create"
                | MirUnary(MirSmallListDischargeRemaining, operand) ->
                    let owner =
                        match operand.Kind with
                        | MirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = MirSmallList _ }, MirLoadLocal _
                    | Some { Kind = MirOpaque _
                             Name = "<SmallList.IntoIter>" },
                      MirLoadLocal _ when value.Type = builtins.Unit -> verify operand
                    | _ -> Error "MIR073 invalid SmallList.DischargeRemaining"
                | MirUnary(MirListDischargeRemaining, operand) ->
                    let owner =
                        match operand.Kind with
                        | MirTransfer(true, _, nested) -> nested
                        | _ -> operand

                    match Map.tryFind operand.Type typeDefinitions, owner.Kind with
                    | Some { Kind = MirList _ }, MirLoadLocal _
                    | Some { Kind = MirOwnedArray _ }, MirLoadLocal _ when value.Type = builtins.Unit -> verify operand
                    | _ -> Error "MIR073 invalid collection DischargeRemaining"
                | MirUnary((MirSmallListCount | MirSmallListCapacity as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ } when value.Type = builtins.USize -> verify operand
                    | _ -> Error $"MIR073 invalid SmallList query {operation}"
                | MirUnary(MirSmallListClear, operand) ->
                    match Map.tryFind operand.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ } when value.Type = builtins.Unit && mutablePlace operand ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList.Clear"
                | MirUnary(MirSmallListIntoIter, operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSmallList _ },
                      Some { Kind = MirOpaque representation
                             Name = "<SmallList.IntoIter>" } when representation = operand.Type -> verify operand
                    | _ -> Error "MIR073 invalid SmallList.IntoIter"
                | MirUnary((MirSmallListAsSpan | MirSmallListAsMutableSpan as operation), operand) ->
                    match Map.tryFind operand.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSmallList(payload, _, _) }, Some result when
                        (operation = MirSmallListAsSpan && result.Kind = MirSpan payload)
                        || (operation = MirSmallListAsMutableSpan
                            && result.Kind = MirMutableSpan payload
                            && mutablePlace operand)
                        ->
                        verify operand
                    | _ -> Error "MIR073 invalid SmallList span construction"
                | MirBinary(left, MirSmallListDrain, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = MirSmallList(payload, _, _) }, MirCall(target, captures) when
                        value.Type = builtins.Unit
                        && right.Type = builtins.Unit
                        && mutablePlace left
                        && (Map.tryFind target signatures
                            |> Option.exists (fun (modes, types, result, failure) ->
                                modes = (captures
                                         |> List.map (fun capture ->
                                             match capture.Kind with
                                             | MirPass(_, mode, _, _, _) -> mode
                                             | _ -> Look))
                                        @ [ Take ]
                                && types = (captures |> List.map _.Type) @ [ payload ]
                                && result = builtins.Unit
                                && failure.IsNone
                                && drainSafe target))
                        ->
                        verify left
                        |> Result.bind (fun () ->
                            captures
                            |> List.map (fun capture ->
                                match capture.Kind with
                                | MirPass(_, _, false, None, nested) -> verify nested
                                | _ -> Error "MIR073 invalid SmallList.Drain capture")
                            |> List.tryFind Result.isError
                            |> Option.defaultValue (Ok()))
                    | _ -> Error "MIR073 invalid SmallList.Drain"
                | MirBinary(left, MirSmallListRemove, right) ->
                    let validOption payload =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    let payload =
                        match Map.tryFind left.Type typeDefinitions with
                        | Some { Kind = MirSmallList(payload, _, _) } -> Some payload
                        | Some { Kind = MirOpaque representation
                                 Name = "<SmallList.IntoIter>" } ->
                            match Map.tryFind representation typeDefinitions with
                            | Some { Kind = MirSmallList(payload, _, _) } -> Some payload
                            | _ -> None
                        | _ -> None

                    match payload with
                    | Some payload when right.Type = builtins.USize && mutablePlace left && validOption payload ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR073 invalid SmallList.Remove"
                | MirBinary(left, MirStringGetByteChecked, right) ->
                    let validOption =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty
                                && some.Fields.Length = 1
                                && some.Fields.Head.Type = builtins.U8
                            | _ -> false)

                    if left.Type = builtins.StringView && right.Type = builtins.USize && validOption then
                        verify left |> Result.bind (fun () -> verify right)
                    else
                        Error "MIR073 invalid StringView checked byte access"
                | MirBinary(left, MirSpanPrefix, right) ->
                    match Map.tryFind left.Type typeDefinitions, Map.tryFind value.Type typeDefinitions with
                    | Some { Kind = MirSpan payload }, Some { Kind = MirSpan result } when
                        payload = result && right.Type = builtins.USize
                        ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR071 invalid Span.Prefix"
                | MirBinary(left, MirFixedArrayIndex, right) ->
                    match Map.tryFind left.Type fixedArrays with
                    | Some array when right.Type = builtins.USize && place left ->
                        let validResult =
                            if isCopy Set.empty array.ElementTypeId then
                                value.Type = array.ElementTypeId
                            else
                                Map.tryFind value.Type typeDefinitions
                                |> Option.exists (fun definition -> definition.Kind = MirView array.ElementTypeId)

                        if validResult then
                            verify left |> Result.bind (fun () -> verify right)
                        else
                            Error "MIR073 invalid fixed-array index result"
                    | _ -> Error "MIR073 invalid fixed-array index"
                | MirBinary(left, MirFixedArrayIntoIter, right) ->
                    match Map.tryFind left.Type fixedArrays, Map.tryFind value.Type typeDefinitions with
                    | Some array,
                      Some { Kind = MirOpaque representation
                             Name = "<SmallList.IntoIter>" } ->
                        match Map.tryFind representation typeDefinitions with
                        | Some { Kind = MirSmallList(payload, storage, capacity) } when
                            payload = array.ElementTypeId
                            && storage = array.TypeId
                            && capacity = array.Length
                            && right.Type = builtins.USize
                            ->
                            verify left |> Result.bind (fun () -> verify right)
                        | _ -> Error "MIR073 invalid fixed-array IntoIter representation"
                    | _ -> Error "MIR073 invalid fixed-array IntoIter"
                | MirBinary(left, operation, right) when
                    operation = MirSpanGetChecked
                    || operation = MirMutableSpanGetChecked
                    || operation = MirMutableSpanGetMutChecked
                    || operation = MirFixedArrayGetChecked
                    || operation = MirFixedArrayGetMutChecked
                    || operation = MirListGetChecked
                    ->
                    let expectedPayload =
                        match Map.tryFind left.Type typeDefinitions, operation with
                        | Some { Kind = MirSpan payload }, MirSpanGetChecked
                        | Some { Kind = MirMutableSpan payload }, MirMutableSpanGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirList payload }, MirListGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirOwnedArray payload }, MirListGetChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirView payload)
                            |> Option.map _.TypeId
                        | Some { Kind = MirMutableSpan payload }, MirMutableSpanGetMutChecked ->
                            typeDefinitions
                            |> Map.values
                            |> Seq.tryFind (fun definition -> definition.Kind = MirMutView payload)
                            |> Option.map _.TypeId
                        | None, MirFixedArrayGetChecked ->
                            Map.tryFind left.Type fixedArrays
                            |> Option.bind (fun array ->
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = MirView array.ElementTypeId)
                                |> Option.map _.TypeId)
                        | None, MirFixedArrayGetMutChecked ->
                            Map.tryFind left.Type fixedArrays
                            |> Option.bind (fun array ->
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = MirMutView array.ElementTypeId)
                                |> Option.map _.TypeId)
                        | _ -> None

                    let validOption payload =
                        Map.tryFind value.Type typeDefinitions
                        |> Option.exists (fun definition ->
                            match
                                definition.Cases |> List.tryFind (fun case -> case.Name = "None"),
                                definition.Cases |> List.tryFind (fun case -> case.Name = "Some")
                            with
                            | Some none, Some some ->
                                none.Fields.IsEmpty && some.Fields.Length = 1 && some.Fields.Head.Type = payload
                            | _ -> false)

                    let validReceiver =
                        match operation with
                        | MirFixedArrayGetChecked -> place left
                        | MirFixedArrayGetMutChecked -> mutablePlace left
                        | _ -> true

                    match expectedPayload with
                    | Some payload when right.Type = builtins.USize && validOption payload && validReceiver ->
                        verify left |> Result.bind (fun () -> verify right)
                    | _ -> Error "MIR071 invalid Span checked access"
                | MirBinary(left, MirListAddReserved, right) ->
                    match Map.tryFind left.Type typeDefinitions, right.Kind with
                    | Some { Kind = MirList payload }, MirPass(0, Take, _, _, passed) when
                        right.Type = payload && passed.Type = payload && value.Type = builtins.Unit
                        ->
                        verify left |> Result.bind (fun () -> verify passed)
                    | _ -> Error "MIR072 invalid List.AddReserved"
                | MirBinary(left, operation, right) when left.Type = right.Type ->
                    let arithmetic =
                        match operation with
                        | MirAdd
                        | MirSubtract
                        | MirMultiply
                        | MirDivide
                        | MirRemainder -> true
                        | _ -> false

                    let logical = operation = MirAnd
                    let comparison = not arithmetic && not logical

                    if arithmetic && (not (isInteger left.Type) || value.Type <> left.Type) then
                        Error "MIR004 invalid arithmetic"
                    elif logical && (left.Type <> builtins.Bool || value.Type <> builtins.Bool) then
                        Error "MIR024 invalid logical operation"
                    elif
                        comparison
                        && (value.Type <> builtins.Bool
                            || (not (isInteger left.Type) && left.Type <> builtins.Bool))
                    then
                        Error "MIR005 invalid comparison"
                    else
                        verify left |> Result.bind (fun () -> verify right)
                | MirProduct(typeId, values) when typeId = value.Type ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some definition when
                        (definition.Kind = MirStruct
                         || definition.Kind = MirViewStruct
                         || (match definition.Kind with
                             | MirOpaque _ -> true
                             | _ -> false))
                        && definition.Fields.Length = values.Length
                        ->
                        List.zip definition.Fields values
                        |> List.map (fun (field, (fieldId, fieldValue)) ->
                            if field.FieldId <> fieldId || field.Type <> fieldValue.Type then
                                Error "MIR016 invalid product field"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR017 invalid product type"
                | MirFixedArrayValue values ->
                    match Map.tryFind value.Type fixedArrays with
                    | Some array when
                        array.Length = uint64 values.Length
                        && values |> List.forall (fun item -> item.Type = array.ElementTypeId)
                        ->
                        values
                        |> List.map verify
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR074 invalid fixed-array literal"
                | MirFixedArrayRepeat(item, length) ->
                    match Map.tryFind value.Type fixedArrays with
                    | Some array when
                        array.Length = length
                        && item.Type = array.ElementTypeId
                        && isCopy Set.empty item.Type
                        ->
                        verify item
                    | _ -> Error "MIR075 invalid fixed-array repeat literal"
                | MirField(receiver, field) ->
                    let receiverDefinition = Map.tryFind receiver.Type typeDefinitions

                    let owner =
                        receiverDefinition
                        |> Option.bind (fun definition ->
                            match definition.Kind with
                            | MirStruct
                            | MirViewStruct
                            | MirOpaque _ -> Some receiver.Type
                            | MirView payload
                            | MirMutView payload -> Some payload
                            | _ -> None)

                    match owner |> Option.bind (fun owner -> Map.tryFind owner typeDefinitions) with
                    | Some definition when
                        definition.Kind = MirStruct
                        || definition.Kind = MirViewStruct
                        || (match definition.Kind with
                            | MirOpaque _ -> true
                            | _ -> false)
                        ->
                        match definition.Fields |> List.tryFind (fun candidate -> candidate.FieldId = field) with
                        | Some field ->
                            let projectedType kind =
                                typeDefinitions
                                |> Map.values
                                |> Seq.tryFind (fun definition -> definition.Kind = kind field.Type)
                                |> Option.map _.TypeId

                            let expectedTypes =
                                [ if isCopy Set.empty field.Type then
                                      field.Type

                                  match receiverDefinition with
                                  | Some { Kind = MirView _ } -> yield! projectedType MirView |> Option.toList
                                  | Some { Kind = MirMutView _ } -> yield! projectedType MirMutView |> Option.toList
                                  | _ when not (isCopy Set.empty field.Type) -> field.Type
                                  | _ -> () ]

                            if List.contains value.Type expectedTypes then
                                verify receiver
                            else
                                Error "MIR018 invalid field projection"
                        | _ -> Error "MIR018 invalid field projection"
                    | _ -> Error "MIR018 invalid field projection"
                | MirSumCase(typeId, caseId, payload) when typeId = value.Type ->
                    match Map.tryFind caseId cases with
                    | Some(owner, case) when owner = typeId && case.Fields.Length = payload.Length ->
                        List.zip case.Fields payload
                        |> List.map (fun (field, fieldValue) ->
                            if field.Type <> fieldValue.Type then
                                Error "MIR020 invalid case payload"
                            else
                                verify fieldValue)
                        |> List.tryFind Result.isError
                        |> Option.defaultValue (Ok())
                    | _ -> Error "MIR021 invalid sum construction"
                | MirCaseTest(receiver, caseId) when value.Type = builtins.Bool ->
                    match Map.tryFind caseId cases with
                    | Some(owner, _) when owner = receiver.Type -> verify receiver
                    | _ -> Error "MIR023 invalid case test"
                | MirCasePayload(receiver, caseId, fieldId) ->
                    match Map.tryFind caseId cases, Map.tryFind fieldId fields with
                    | Some(owner, case), Some(fieldOwner, fieldType) when
                        owner = receiver.Type
                        && fieldOwner = owner
                        && fieldType = value.Type
                        && (case.Fields |> List.exists (fun field -> field.FieldId = fieldId))
                        ->
                        if caseFacts.Contains(receiver, caseId) then
                            verify receiver
                        else
                            Error "MIR026 case payload lacks dominating tag proof"
                    | _ -> Error "MIR022 invalid case payload projection"
                | MirInvokeSuccess predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(successType, _, successTarget, _) when
                        dominates successTarget currentBlock && successType = value.Type
                        ->
                        Ok()
                    | actual ->
                        Error(
                            $"MIR034 invalid invoke success edge value from bb{BlockId.value predecessor} to bb{BlockId.value currentBlock} type #{TypeId.value value.Type}; expected {actual}"
                        )
                | MirInvokeFailure predecessor ->
                    match Map.tryFind predecessor invokeValues with
                    | Some(_, failureType, _, failureTarget) when
                        dominates failureTarget currentBlock && failureType = value.Type
                        ->
                        Ok()
                    | _ -> Error "MIR035 invalid invoke failure edge value"
                | _ -> Error "MIR006 malformed value"

        verify value

    let private substituteStructuralType
        (applications: Map<TypeId, MirTypeApplication>)
        (applicationsByKey: Map<TypeId * TypeId list, MirTypeApplication>)
        (fixedArrays: Map<TypeId, MirFixedArray>)
        (fixedArraysByKey: Map<TypeId * uint64, TypeId>)
        substitution
        root
        =
        let resolved = Dictionary<TypeId, TypeId>()
        let active = HashSet<TypeId>()
        let pending = Stack<TypeId * bool>()
        pending.Push(root, false)

        let value typeId =
            match resolved.TryGetValue typeId with
            | true, replacement -> replacement
            | false, _ -> typeId

        while pending.Count > 0 do
            let typeId, expanded = pending.Pop()

            match Map.tryFind typeId substitution with
            | Some replacement -> resolved[typeId] <- replacement
            | None when resolved.ContainsKey typeId -> ()
            | None when expanded ->
                active.Remove typeId |> ignore

                match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                | None, None -> resolved[typeId] <- typeId
                | None, Some array ->
                    let element = value array.ElementTypeId

                    resolved[typeId] <-
                        Map.tryFind (element, array.Length) fixedArraysByKey
                        |> Option.defaultValue typeId
                | Some application, _ ->
                    let arguments = application.Arguments |> List.map value

                    resolved[typeId] <-
                        applicationsByKey
                        |> Map.tryFind (application.TemplateTypeId, arguments)
                        |> Option.map _.TypeId
                        |> Option.defaultValue typeId
            | None when active.Add typeId ->
                pending.Push(typeId, true)

                match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                | Some application, _ ->
                    application.Arguments
                    |> List.rev
                    |> List.iter (fun dependency -> pending.Push(dependency, false))
                | None, Some array -> pending.Push(array.ElementTypeId, false)
                | _ -> ()
            | None -> resolved[typeId] <- typeId

        value root

    let private materializeApplications (builtins: BuiltinTypes) concreteOnly (body: UncheckedMir) =
        let templates =
            body.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            body.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            body.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let substitute =
            substituteStructuralType applications applicationsByKey fixedArrays fixedArraysByKey

        body.TypeApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            let builtin =
                if application.TemplateTypeId = builtins.Box && application.Arguments.Length = 1 then
                    Some("Box", MirBox application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.View && application.Arguments.Length = 1 then
                    Some("View", MirView application.Arguments.Head, false)
                elif
                    application.TemplateTypeId = builtins.MutView
                    && application.Arguments.Length = 1
                then
                    Some("MutView", MirMutView application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.Span && application.Arguments.Length = 1 then
                    Some("Span", MirSpan application.Arguments.Head, false)
                elif
                    application.TemplateTypeId = builtins.MutableSpan
                    && application.Arguments.Length = 1
                then
                    Some("MutableSpan", MirMutableSpan application.Arguments.Head, true)
                elif application.TemplateTypeId = builtins.List && application.Arguments.Length = 1 then
                    Some("List", MirList application.Arguments.Head, true)
                elif
                    application.TemplateTypeId = builtins.SmallListIterator
                    && application.Arguments.Length = 1
                then
                    Some("<SmallList.IntoIter>", MirOpaque application.Arguments.Head, true)
                elif
                    application.TemplateTypeId = builtins.OwnedArray
                    && application.Arguments.Length = 1
                then
                    Some("OwnedArray", MirOwnedArray application.Arguments.Head, true)
                elif
                    application.TemplateTypeId = builtins.SmallList
                    && application.Arguments.Length = 2
                then
                    body.FixedArrays
                    |> List.tryFind (fun array -> array.TypeId = application.Arguments[1])
                    |> Option.map (fun storage ->
                        "SmallList", MirSmallList(application.Arguments[0], storage.TypeId, storage.Length), true)
                else
                    None

            if builtin.IsSome then
                let name, kind, moveOnly = builtin.Value

                Some
                    { TypeId = application.TypeId
                      Name = name
                      Kind = kind
                      MoveOnlyRoot = moveOnly
                      MustDropRoot = false
                      Fields = []
                      Cases = [] }
            else
                templates
                |> Map.tryFind application.TemplateTypeId
                |> Option.bind (fun template ->
                    let fields =
                        template.Definition.Fields
                        @ (template.Definition.Cases |> List.collect _.Fields)
                        |> List.map _.FieldId
                        |> Set.ofList

                    let cases = template.Definition.Cases |> List.map _.CaseId |> Set.ofList
                    let fieldIds = application.FieldIds |> Map.ofList
                    let caseIds = application.CaseIds |> Map.ofList

                    if
                        application.Arguments.Length <> template.Parameters.Length
                        || fieldIds.Count <> fields.Count
                        || caseIds.Count <> cases.Count
                        || (fields |> Set.exists (fieldIds.ContainsKey >> not))
                        || (cases |> Set.exists (caseIds.ContainsKey >> not))
                    then
                        None
                    else
                        let substitution =
                            List.zip template.Parameters application.Arguments
                            |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                            |> Map.ofList

                        let lowerField (field: MirFieldDefinition) =
                            { field with
                                FieldId = fieldIds[field.FieldId]
                                Type = substitute substitution field.Type }

                        { template.Definition with
                            TypeId = application.TypeId
                            Kind =
                                match template.Definition.Kind with
                                | MirOpaque representation -> MirOpaque(substitute substitution representation)
                                | kind -> kind
                            Fields = template.Definition.Fields |> List.map lowerField
                            Cases =
                                template.Definition.Cases
                                |> List.map (fun case ->
                                    { case with
                                        CaseId = caseIds[case.CaseId]
                                        Fields = case.Fields |> List.map lowerField }) }
                        |> Some))

    let private materializeFunctions builtins concreteOnly (body: UncheckedMir) =
        let typeApplications =
            body.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let typeApplicationsByKey =
            body.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let functionTemplates =
            body.FunctionTemplates
            |> List.map (fun template -> template.Function.FunctionId, template)
            |> Map.ofList

        let functionApplications =
            body.FunctionApplications
            |> List.map (fun application -> application.FunctionId, application)
            |> Map.ofList

        let functionApplicationsByKey =
            body.FunctionApplications
            |> List.map (fun application -> (application.TemplateFunctionId, application.Arguments), application)
            |> Map.ofList

        let fixedArrays =
            body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            body.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let concreteTypes =
            (body.Types @ materializeApplications builtins concreteOnly body)
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let substituteType =
            substituteStructuralType typeApplications typeApplicationsByKey fixedArrays fixedArraysByKey

        let rec dispositionCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.StringView
                || typeId = builtins.AllocError
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId concreteTypes with
                | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                | Some { Kind = MirBox _ }
                | Some { Kind = MirList _ }
                | Some { Kind = MirOwnedArray _ } -> false
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.forall (fun field -> dispositionCopy (Set.add typeId visiting) field.Type)
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]

                    array.Length = 0UL
                    || dispositionCopy (Set.add typeId visiting) array.ElementTypeId
                | None -> false

        let substituteFunction substitution functionId =
            match Map.tryFind functionId functionApplications with
            | None ->
                match Map.tryFind functionId functionTemplates with
                | Some template ->
                    let arguments =
                        template.Parameters
                        |> List.map (fun parameter -> substituteType substitution parameter.TypeId)

                    functionApplicationsByKey
                    |> Map.tryFind (functionId, arguments)
                    |> Option.map _.FunctionId
                    |> Option.defaultValue functionId
                | None -> functionId
            | Some application ->
                let arguments = application.Arguments |> List.map (substituteType substitution)

                functionApplicationsByKey
                |> Map.tryFind (application.TemplateFunctionId, arguments)
                |> Option.map _.FunctionId
                |> Option.defaultValue functionId

        let rec substituteField originalOwner replacementOwner fieldId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement when
                (original.TemplateTypeId = builtins.View
                 || original.TemplateTypeId = builtins.MutView)
                && original.TemplateTypeId = replacement.TemplateTypeId
                && original.Arguments.Length = 1
                && replacement.Arguments.Length = 1
                ->
                substituteField original.Arguments.Head replacement.Arguments.Head fieldId
            | Some original, Some replacement ->
                original.FieldIds
                |> List.tryFind (snd >> (=) fieldId)
                |> Option.bind (fun (templateField, _) ->
                    replacement.FieldIds |> List.tryFind (fst >> (=) templateField))
                |> Option.map snd
                |> Option.defaultValue fieldId
            | _ -> fieldId

        let substituteCase originalOwner replacementOwner caseId =
            match Map.tryFind originalOwner typeApplications, Map.tryFind replacementOwner typeApplications with
            | Some original, Some replacement ->
                original.CaseIds
                |> List.tryFind (snd >> (=) caseId)
                |> Option.bind (fun (templateCase, _) -> replacement.CaseIds |> List.tryFind (fst >> (=) templateCase))
                |> Option.map snd
                |> Option.defaultValue caseId
            | _ -> caseId

        body.FunctionApplications
        |> List.filter (fun application -> not concreteOnly || application.Concrete)
        |> List.choose (fun application ->
            functionTemplates
            |> Map.tryFind application.TemplateFunctionId
            |> Option.bind (fun template ->
                if application.Arguments.Length <> template.Parameters.Length then
                    None
                else
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    let locals = application.LocalIds |> Map.ofList

                    let local localId =
                        Map.tryFind localId locals |> Option.defaultValue localId

                    let rec value (input: MirValue) =
                        let replacementType = substituteType substitution input.Type

                        let kind =
                            match input.Kind with
                            | MirLoadLocal localId -> MirLoadLocal(local localId)
                            | MirTransfer(retires, disarm, transferred) ->
                                MirTransfer(retires, disarm, value transferred)
                            | MirPass(index, mode, retires, disarm, passed) ->
                                MirPass(index, mode, retires, disarm, value passed)
                            | MirCall(functionId, arguments) ->
                                MirCall(substituteFunction substitution functionId, arguments |> List.map value)
                            | MirInterfaceCall(subject, interfaceId, functionId, arguments) ->
                                MirInterfaceCall(
                                    substituteType substitution subject,
                                    interfaceId,
                                    functionId,
                                    arguments |> List.map value
                                )
                            | MirUnary(operation, operand) -> MirUnary(operation, value operand)
                            | MirBinary(left, operation, right) -> MirBinary(value left, operation, value right)
                            | MirProduct(typeId, fields) ->
                                let owner = substituteType substitution typeId

                                MirProduct(
                                    owner,
                                    fields
                                    |> List.map (fun (fieldId, fieldValue) ->
                                        substituteField typeId owner fieldId, value fieldValue)
                                )
                            | MirFixedArrayValue values -> MirFixedArrayValue(values |> List.map value)
                            | MirFixedArrayRepeat(item, length) -> MirFixedArrayRepeat(value item, length)
                            | MirField(receiver, fieldId) ->
                                let replacement = value receiver
                                MirField(replacement, substituteField receiver.Type replacement.Type fieldId)
                            | MirSumCase(typeId, caseId, payload) ->
                                let owner = substituteType substitution typeId
                                MirSumCase(owner, substituteCase typeId owner caseId, payload |> List.map value)
                            | MirCaseTest(receiver, caseId) ->
                                let replacement = value receiver
                                MirCaseTest(replacement, substituteCase receiver.Type replacement.Type caseId)
                            | MirCasePayload(receiver, caseId, fieldId) ->
                                let replacement = value receiver

                                MirCasePayload(
                                    replacement,
                                    substituteCase receiver.Type replacement.Type caseId,
                                    substituteField receiver.Type replacement.Type fieldId
                                )
                            | MirOpaquePack(implementer, packed) ->
                                MirOpaquePack(substituteType substitution implementer, value packed)
                            | MirErasedPack(implementer, interfaceId, packed) ->
                                MirErasedPack(substituteType substitution implementer, interfaceId, value packed)
                            | constant -> constant

                        { Kind = kind; Type = replacementType }

                    let instruction =
                        function
                        | MirDeclareLocal(localId, mutable', typeId) ->
                            MirDeclareLocal(local localId, mutable', substituteType substitution typeId)
                        | MirStoreLocal(localId, stored) -> MirStoreLocal(local localId, value stored)
                        | MirStoreField(localId, path, stored) ->
                            MirStoreField(
                                local localId,
                                path
                                |> List.map (fun (owner, field) ->
                                    let replacement = substituteType substitution owner
                                    replacement, substituteField owner replacement field),
                                value stored
                            )
                        | MirEvaluate evaluated -> MirEvaluate(value evaluated)
                        | MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirDeferredThunk(
                                    substituteFunction substitution target,
                                    captures
                                    |> List.map (fun (localId, mode, typeId, disarm) ->
                                        local localId, mode, substituteType substitution typeId, disarm)
                                )
                            )
                        | MirRegisterCleanup(cleanupId, MirStaticCleanup(owner, ownerType, target)) ->
                            MirRegisterCleanup(
                                cleanupId,
                                MirStaticCleanup(
                                    local owner,
                                    substituteType substitution ownerType,
                                    substituteFunction substitution target
                                )
                            )
                        | MirRunCleanups cleanupIds -> MirRunCleanups cleanupIds
                        | MirStorageReclaim(localId, typeId) ->
                            MirStorageReclaim(local localId, substituteType substitution typeId)

                    let terminator =
                        function
                        | MirReturn returned -> MirReturn(value returned)
                        | MirFail failed -> MirFail(value failed)
                        | MirInvoke(target, arguments, success, failure) ->
                            MirInvoke(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirInvokeNoPanic(target, arguments, success) ->
                            MirInvokeNoPanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success
                            )
                        | MirInvokePanic(target, arguments, success, panic) ->
                            MirInvokePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                panic
                            )
                        | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                            MirInvokeFailurePanic(
                                substituteFunction substitution target,
                                arguments |> List.map value,
                                success,
                                failure,
                                panic
                            )
                        | MirInterfaceInvoke(subject, interfaceId, target, arguments, success, failure) ->
                            MirInterfaceInvoke(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirInterfaceInvokePanic(subject, interfaceId, target, arguments, success, panic) ->
                            MirInterfaceInvokePanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                panic
                            )
                        | MirInterfaceInvokeFailurePanic(subject,
                                                         interfaceId,
                                                         target,
                                                         arguments,
                                                         success,
                                                         failure,
                                                         panic) ->
                            MirInterfaceInvokeFailurePanic(
                                substituteType substitution subject,
                                interfaceId,
                                target,
                                arguments |> List.map value,
                                success,
                                failure,
                                panic
                            )
                        | MirBoxCreate(payloadType, boxType, arguments, success, failure) ->
                            MirBoxCreate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure) ->
                            MirSystemBoxAllocate(
                                substituteType substitution payloadType,
                                substituteType substitution boxType,
                                arguments |> List.map value,
                                success,
                                failure
                            )
                        | MirListReserve(receiver, additional, success, failure) ->
                            MirListReserve(value receiver, value additional, success, failure)
                        | MirSystemListReserve(receiver, additional, success, failure) ->
                            MirSystemListReserve(value receiver, value additional, success, failure)
                        | MirSmallListAdd(receiver, added, success, failure) ->
                            MirSmallListAdd(value receiver, value added, success, failure)
                        | MirSmallListSet(receiver, index, replacement, success, failure) ->
                            MirSmallListSet(value receiver, value index, value replacement, success, failure)
                        | MirTryResult(result, okCase, success, errorCase, failure) ->
                            let replacement = value result

                            MirTryResult(
                                replacement,
                                substituteCase result.Type replacement.Type okCase,
                                success,
                                substituteCase result.Type replacement.Type errorCase,
                                failure
                            )
                        | MirBranch(condition, yes, no) -> MirBranch(value condition, yes, no)
                        | other -> other

                    let materialized: MirFunction =
                        { FunctionId = application.FunctionId
                          BodyId = application.BodyId
                          OwnerTypeId = template.Function.OwnerTypeId |> Option.map (substituteType substitution)
                          HasReceiver = template.Function.HasReceiver
                          IsCleanup = template.Function.IsCleanup
                          Pure = template.Function.Pure
                          NoAlloc = template.Function.NoAlloc
                          Relations = template.Function.Relations
                          Parameters =
                            template.Function.Parameters
                            |> List.map (fun parameter ->
                                { LocalId = local parameter.LocalId
                                  Role = parameter.Role
                                  Mode = parameter.Mode
                                  Type = substituteType substitution parameter.Type })
                          TakeFailureDispositions =
                            template.Function.TakeFailureDispositions
                            |> List.filter (fun (index, _) ->
                                template.Function.Parameters
                                |> List.tryItem index
                                |> Option.exists (fun parameter ->
                                    parameter.Mode = Take
                                    && not (dispositionCopy Set.empty (substituteType substitution parameter.Type))))
                            |> List.map (fun (index, dispositions) ->
                                index,
                                dispositions
                                |> List.map (function
                                    | Transferred typeId -> Transferred(substituteType substitution typeId)
                                    | Discharged target -> Discharged(substituteFunction substitution target)
                                    | Committed target -> Committed(substituteFunction substitution target)
                                    | Returned -> Returned))
                          ResultType = substituteType substitution template.Function.ResultType
                          FailureType = template.Function.FailureType |> Option.map (substituteType substitution)
                          Blocks =
                            template.Function.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Instructions = block.Instructions |> List.map instruction
                                    Terminator = block.Terminator |> Option.map terminator }) }

                    let mutableLocals =
                        materialized.Blocks
                        |> List.collect _.Instructions
                        |> List.choose (function
                            | MirDeclareLocal(local, true, _) -> Some local
                            | _ -> None)
                        |> Set.ofList

                    let inferred =
                        if not (RelationDescriptor.relations materialized.Relations).IsEmpty then
                            None
                        else
                            infer
                                builtins
                                concreteTypes
                                (body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList)
                                mutableLocals
                                (fun _ -> None)
                                false
                                materialized
                            |> Option.bind (RelationDescriptor.create >> Result.toOption)

                    inferred
                    |> Option.map (fun relations ->
                        { materialized with
                            Relations = relations })
                    |> Option.defaultValue materialized
                    |> Some))

    let private inferMaterializedRelations
        builtins
        typeDefinitions
        (body: UncheckedMir)
        (materialized: MirFunction list)
        =
        let pinned =
            materialized
            |> List.choose (fun function' ->
                if (RelationDescriptor.relations function'.Relations).IsEmpty then
                    None
                else
                    Some function'.FunctionId)
            |> Set.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, method')))
            |> Map.ofList

        let importedFunctions =
            body.ImportedFunctions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let inferPass (current: MirFunction list) =
            let functions =
                body.Functions @ current
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            current
            |> List.map (fun function' ->
                if Set.contains function'.FunctionId pinned then
                    function'
                else
                    let blocks =
                        function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                    let call target arguments =
                        Map.tryFind target functions
                        |> Option.map (fun callee ->
                            callee.HasReceiver, callee.ResultType, callee.Relations, arguments)
                        |> Option.orElseWith (fun () ->
                            Map.tryFind target importedFunctions
                            |> Option.map (fun callee ->
                                callee.HasReceiver, callee.ResultType, callee.Relations, arguments))

                    let interfaceCall interfaceId target arguments =
                        match Map.tryFind target interfaceMethods with
                        | Some(owner, method') when owner = interfaceId ->
                            Some(method'.HasReceiver, method'.ResultType, method'.Relations, arguments)
                        | _ -> None

                    let terminatorCall =
                        function
                        | Some(MirInvoke(target, arguments, _, _))
                        | Some(MirInvokeNoPanic(target, arguments, _))
                        | Some(MirInvokePanic(target, arguments, _, _))
                        | Some(MirInvokeFailurePanic(target, arguments, _, _, _)) -> call target arguments
                        | Some(MirInterfaceInvoke(_, interfaceId, target, arguments, _, _))
                        | Some(MirInterfaceInvokePanic(_, interfaceId, target, arguments, _, _))
                        | Some(MirInterfaceInvokeFailurePanic(_, interfaceId, target, arguments, _, _, _)) ->
                            interfaceCall interfaceId target arguments
                        | _ -> None

                    let resolveCall (value: MirValue) =
                        match value.Kind with
                        | MirCall(target, arguments) -> call target arguments
                        | MirInterfaceCall(_, interfaceId, target, arguments) ->
                            interfaceCall interfaceId target arguments
                        | MirInvokeSuccess predecessor ->
                            Map.tryFind predecessor blocks
                            |> Option.bind (fun block -> terminatorCall block.Terminator)
                        | _ -> None

                    let mutableLocals =
                        function'.Blocks
                        |> List.collect _.Instructions
                        |> List.choose (function
                            | MirDeclareLocal(local, true, _) -> Some local
                            | _ -> None)
                        |> Set.ofList

                    infer
                        builtins
                        typeDefinitions
                        (body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList)
                        mutableLocals
                        resolveCall
                        true
                        function'
                    |> Option.bind (RelationDescriptor.create >> Result.toOption)
                    |> Option.map (fun relations -> { function' with Relations = relations })
                    |> Option.defaultValue function')

        let mutable inferred = materialized
        let mutable changed = true

        let passLimit =
            max
                1
                (materialized.Length
                 * (materialized |> List.sumBy (fun function' -> function'.Parameters.Length + 1))
                 + 1)

        let mutable passes = 0

        while changed && passes <= passLimit do
            passes <- passes + 1
            let next = inferPass inferred
            changed <- next <> inferred
            inferred <- next

        if changed then materialized else inferred

    let private verifyUnchecked (expectedPhase: MirPhase) (builtins: BuiltinTypes) (body: UncheckedMir) =
        let typeDefinitions =
            body.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let verifyCleanupFlow (function': MirFunction) =
            let blocks =
                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

            let incoming =
                Dictionary<BlockId, (CleanupId * MirCleanupAction) list * Set<LocalId>>()

            let queue = Queue<BlockId>()
            let registrations = HashSet<CleanupId>()
            let mutable problem = None

            for block in function'.Blocks do
                for instruction in block.Instructions do
                    match instruction with
                    | MirRegisterCleanup(cleanupId, action) when
                        expectedPhase <> Primitive && expectedPhase <> CodegenReady
                        ->
                        if not (registrations.Add cleanupId) then
                            problem <- Some "MIR048 invalid cleanup registration"
                    | MirRunCleanups cleanupIds when expectedPhase <> Primitive && expectedPhase <> CodegenReady ->
                        if cleanupIds.IsEmpty then
                            problem <- Some "MIR049 invalid cleanup run"
                    | MirRegisterCleanup _
                    | MirRunCleanups _ -> problem <- Some "MIR050 semantic cleanup reached primitive MIR"
                    | _ -> ()

            let merge target stack cleaned =
                match incoming.TryGetValue target with
                | true, (knownStack, _) when knownStack <> stack -> problem <- Some "MIR049 defer stack mismatch"
                | true, (knownStack, knownCleaned) ->
                    let merged = Set.union knownCleaned cleaned

                    if merged <> knownCleaned then
                        incoming[target] <- knownStack, merged
                        queue.Enqueue target
                | _ ->
                    incoming[target] <- stack, cleaned
                    queue.Enqueue target

            let rec valueLocals (value: MirValue) =
                let many values = values |> List.collect valueLocals

                match value.Kind with
                | MirLoadLocal local -> [ local ]
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values)
                | MirSumCase(_, _, values) -> many values
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> valueLocals nested
                | MirBinary(left, _, right) -> valueLocals left @ valueLocals right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> valueLocals)
                | MirFixedArrayValue values -> many values
                | MirFixedArrayRepeat(value, _) -> valueLocals value
                | _ -> []

            let rec retiredLocals (value: MirValue) =
                let many values = values |> List.collect retiredLocals

                match value.Kind with
                | MirTransfer(true, _, { Kind = MirLoadLocal local })
                | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> [ local ]
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values)
                | MirSumCase(_, _, values) -> many values
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> retiredLocals nested
                | MirBinary(left, _, right) -> retiredLocals left @ retiredLocals right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> retiredLocals)
                | MirFixedArrayValue values -> many values
                | MirFixedArrayRepeat(value, _) -> retiredLocals value
                | _ -> []

            let pinnedLocals stack =
                stack
                |> List.collect (fun (_, action) ->
                    match action with
                    | MirDeferredThunk(_, captures) -> captures |> List.map (fun (local, _, _, _) -> local)
                    | MirStaticCleanup _ -> [])
                |> Set.ofList

            let staticOwners stack =
                stack
                |> List.choose (function
                    | _, MirStaticCleanup(owner, _, _) -> Some owner
                    | _ -> None)
                |> Set.ofList

            let disarm stack cleanupId mode retires (passed: MirValue) =
                match mode, retires, passed.Kind with
                | Take, true, MirLoadLocal owner ->
                    match stack |> List.tryFind (fun (id, _) -> id = cleanupId) with
                    | Some(_, MirStaticCleanup(expectedOwner, ownerType, _)) when
                        expectedOwner = owner && ownerType = passed.Type
                        ->
                        stack |> List.filter (fun (id, _) -> id <> cleanupId)
                    | _ ->
                        problem <- Some "MIR052 invalid cleanup disarm"
                        stack
                | _ ->
                    problem <- Some "MIR052 invalid cleanup disarm"
                    stack

            let rec evaluateValue stack (value: MirValue) =
                let evaluateMany values = values |> List.fold evaluateValue stack

                match value.Kind with
                | MirCall(_, arguments)
                | MirInterfaceCall(_, _, _, arguments) -> evaluateArguments stack arguments
                | MirTransfer(retires, cleanup, nested) ->
                    let stack = evaluateValue stack nested

                    match cleanup with
                    | Some cleanupId -> disarm stack cleanupId Take retires nested
                    | None -> stack
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested) -> evaluateValue stack nested
                | MirPass(_, _, _, Some _, _) ->
                    problem <- Some "MIR052 cleanup disarm outside call entry"
                    stack
                | MirPass(_, _, _, None, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> evaluateValue stack nested
                | MirSumCase(_, _, values) -> evaluateMany values
                | MirBinary(left, _, right) -> evaluateValue (evaluateValue stack left) right
                | MirProduct(_, fields) -> fields |> List.map snd |> List.fold evaluateValue stack
                | MirFixedArrayValue values -> values |> List.fold evaluateValue stack
                | MirFixedArrayRepeat(value, _) -> evaluateValue stack value
                | _ -> stack

            and evaluateArguments stack arguments =
                arguments
                |> List.fold
                    (fun stack argument ->
                        match argument.Kind with
                        | MirPass(_, mode, retires, cleanup, passed) ->
                            let stack = evaluateValue stack passed

                            match cleanup with
                            | Some cleanupId -> disarm stack cleanupId mode retires passed
                            | None -> stack
                        | _ ->
                            problem <- Some "MIR019 cleanup-flow call argument has no passing form"
                            stack)
                    stack

            let evaluateInstruction stack =
                function
                | MirStoreLocal(_, value)
                | MirStoreField(_, _, value)
                | MirEvaluate value -> evaluateValue stack value
                | _ -> stack

            let evaluateTerminator stack =
                function
                | Some(MirInvoke(_, arguments, _, _))
                | Some(MirInvokeNoPanic(_, arguments, _))
                | Some(MirInvokePanic(_, arguments, _, _))
                | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                | Some(MirInterfaceInvoke(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _)) -> evaluateArguments stack arguments
                | Some(MirBoxCreate(_, boxType, arguments, _, _))
                | Some(MirSystemBoxAllocate(_, boxType, arguments, _, _)) ->
                    match arguments with
                    | [ count; allocator; discharge; ({ Kind = MirCall _ } as initialize) ] ->
                        evaluateValue (evaluateArguments stack [ count; allocator; discharge ]) initialize
                    | _ -> evaluateArguments stack arguments
                | Some(MirListReserve(receiver, additional, _, _))
                | Some(MirSystemListReserve(receiver, additional, _, _))
                | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                    evaluateValue (evaluateValue stack receiver) additional
                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                    evaluateValue (evaluateValue (evaluateValue stack receiver) index) value
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _)) -> evaluateValue stack value
                | _ -> stack

            let instructionRetirements =
                function
                | MirStoreLocal(_, value)
                | MirStoreField(_, _, value)
                | MirEvaluate value -> retiredLocals value
                | _ -> []

            let terminatorRetirements =
                function
                | Some(MirReturn value)
                | Some(MirFail value)
                | Some(MirTryResult(value, _, _, _, _))
                | Some(MirBranch(value, _, _)) -> retiredLocals value
                | Some(MirInvoke(_, arguments, _, _))
                | Some(MirInvokeNoPanic(_, arguments, _))
                | Some(MirInvokePanic(_, arguments, _, _))
                | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                | Some(MirInterfaceInvoke(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _))
                | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _))
                | Some(MirBoxCreate(_, _, arguments, _, _))
                | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> arguments |> List.collect retiredLocals
                | Some(MirListReserve(receiver, additional, _, _))
                | Some(MirSystemListReserve(receiver, additional, _, _))
                | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                    [ receiver; additional ] |> List.collect retiredLocals
                | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                    [ receiver; index; value ] |> List.collect retiredLocals
                | _ -> []

            let drain () =
                while queue.Count > 0 && problem.IsNone do
                    let block = blocks[queue.Dequeue()]
                    let initialStack, initialCleaned = incoming[block.Id]
                    let mutable stack = initialStack
                    let mutable cleaned = initialCleaned

                    for instruction in block.Instructions do
                        if problem.IsNone then
                            let used =
                                match instruction with
                                | MirStoreLocal(_, value)
                                | MirEvaluate value -> valueLocals value
                                | MirStoreField(local, _, value) -> local :: valueLocals value
                                | _ -> []

                            if used |> List.exists cleaned.Contains then
                                problem <- Some "MIR052 cleaned owner is used"

                            let before = stack
                            stack <- evaluateInstruction stack instruction

                            if instructionRetirements instruction |> List.exists (pinnedLocals before).Contains then
                                problem <- Some "MIR051 active defer local is retired"

                            if instructionRetirements instruction |> List.exists (staticOwners stack).Contains then
                                problem <- Some "MIR052 active cleanup owner is retired without disarm"

                            if
                                match instruction with
                                | MirStoreLocal(target, value) ->
                                    valueLocals value
                                    |> List.exists (fun source ->
                                        source <> target
                                        && (stack
                                            |> List.exists (function
                                                | _, MirStaticCleanup(owner, ownerType, _) ->
                                                    owner = source && ownerType = value.Type
                                                | _ -> false)))
                                | _ -> false
                            then
                                problem <- Some "MIR052 active cleanup owner escapes into storage"

                            match instruction with
                            | MirStoreLocal(local, _) when (staticOwners before).Contains local ->
                                problem <- Some "MIR052 active cleanup owner is overwritten"
                            | MirStoreLocal(local, _) -> cleaned <- Set.remove local cleaned
                            | MirRegisterCleanup(_, MirStaticCleanup(owner, _, _)) when
                                (staticOwners stack).Contains owner || cleaned.Contains owner
                                ->
                                problem <- Some "MIR052 duplicate cleanup owner"
                            | MirRegisterCleanup(cleanupId, action) -> stack <- (cleanupId, action) :: stack
                            | MirRunCleanups cleanupIds when cleanupIds.Length <= stack.Length ->
                                let mutable disarmed = Set.empty<CleanupId>

                                for cleanupId in cleanupIds do
                                    if disarmed.Contains cleanupId then
                                        disarmed <- Set.remove cleanupId disarmed
                                    else
                                        match stack with
                                        | (registered, action) :: rest when registered = cleanupId ->
                                            stack <- rest

                                            match action with
                                            | MirStaticCleanup(owner, _, _) -> cleaned <- Set.add owner cleaned
                                            | MirDeferredThunk(_, captures) ->
                                                for local, mode, typeId, captureCleanup in captures do
                                                    if mode = Take then
                                                        cleaned <- Set.add local cleaned

                                                    match captureCleanup with
                                                    | Some captured ->
                                                        match stack |> List.tryFind (fst >> (=) captured) with
                                                        | Some(_, MirStaticCleanup(owner, ownerType, _)) when
                                                            owner = local && ownerType = typeId && mode = Take
                                                            ->
                                                            stack <-
                                                                disarm
                                                                    stack
                                                                    captured
                                                                    mode
                                                                    true
                                                                    { Kind = MirLoadLocal local
                                                                      Type = typeId }

                                                            cleaned <- Set.add owner cleaned
                                                            disarmed <- Set.add captured disarmed
                                                        | _ -> problem <- Some "MIR052 invalid deferred cleanup disarm"
                                                    | None -> ()
                                        | _ -> problem <- Some "MIR049 defer run is not exact LIFO"
                            | MirRunCleanups _ -> problem <- Some "MIR049 cleanup run exceeds active stack"
                            | _ -> ()

                    if problem.IsNone then
                        let used =
                            match block.Terminator with
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueLocals value
                            | Some(MirInvoke(_, values, _, _))
                            | Some(MirInvokeNoPanic(_, values, _))
                            | Some(MirInvokePanic(_, values, _, _))
                            | Some(MirInvokeFailurePanic(_, values, _, _, _))
                            | Some(MirInterfaceInvoke(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _))
                            | Some(MirBoxCreate(_, _, values, _, _))
                            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values |> List.collect valueLocals
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                [ receiver; additional ] |> List.collect valueLocals
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                [ receiver; index; value ] |> List.collect valueLocals
                            | _ -> []

                        if used |> List.exists cleaned.Contains then
                            problem <- Some "MIR052 cleaned owner is used"

                        let before = stack
                        stack <- evaluateTerminator stack block.Terminator

                        if
                            terminatorRetirements block.Terminator
                            |> List.exists (pinnedLocals before).Contains
                        then
                            problem <- Some "MIR051 active defer local is retired"

                        if
                            terminatorRetirements block.Terminator
                            |> List.exists (staticOwners stack).Contains
                        then
                            problem <- Some "MIR052 active cleanup owner is retired without disarm"

                        let successors =
                            match block.Terminator with
                            | Some(MirInvoke(_, _, success, failure))
                            | Some(MirInterfaceInvoke(_, _, _, _, success, failure))
                            | Some(MirBoxCreate(_, _, _, success, failure))
                            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                            | Some(MirListReserve(_, _, success, failure))
                            | Some(MirSystemListReserve(_, _, success, failure))
                            | Some(MirSmallListAdd(_, _, success, failure))
                            | Some(MirSmallListSet(_, _, _, success, failure))
                            | Some(MirTryResult(_, _, success, _, failure))
                            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
                            | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                            | Some(MirInvokePanic(_, _, success, panic))
                            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) -> [ success; panic ]
                            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic)) ->
                                [ success; failure; panic ]
                            | Some(MirGoto target) -> [ target ]
                            | Some(MirReturn _) when not stack.IsEmpty ->
                                problem <- Some "MIR049 return bypasses active defer"
                                []
                            | _ -> []

                        successors |> List.iter (fun target -> merge target stack cleaned)

            if problem.IsNone then
                incoming[function'.Blocks.Head.Id] <- [], Set.empty
                queue.Enqueue function'.Blocks.Head.Id
                drain ()

            for block in function'.Blocks do
                if problem.IsNone && not (incoming.ContainsKey block.Id) then
                    incoming[block.Id] <- [], Set.empty
                    queue.Enqueue block.Id
                    drain ()

            match problem with
            | Some value -> Error value
            | None -> Ok()

        if body.Phase <> expectedPhase then
            Error $"MIR007 phase mismatch: expected {expectedPhase}, found {body.Phase}"
        elif body.ModuleName = "" || body.Functions.IsEmpty then
            Error "MIR008 module has no functions"
        else
            let effectiveTypes =
                if expectedPhase = SemanticGeneric then
                    body.Types @ materializeApplications builtins false body
                else
                    body.Types

            let effectiveFunctions =
                if expectedPhase = SemanticGeneric then
                    let applications =
                        materializeFunctions builtins false body
                        |> inferMaterializedRelations
                            builtins
                            (effectiveTypes |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
                            body

                    body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ applications
                else
                    body.Functions

            let rec validTransferValue allowTransfer (value: MirValue) =
                let all allow values =
                    values |> List.forall (validTransferValue allow)

                let rec containsTransfer (value: MirValue) =
                    let many values = values |> List.exists containsTransfer

                    match value.Kind with
                    | MirTransfer _
                    | MirPass(_, Take, true, _, _) -> true
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> containsTransfer nested
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values)
                    | MirSumCase(_, _, values) -> many values
                    | MirBinary(left, _, right) -> containsTransfer left || containsTransfer right
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> containsTransfer)
                    | MirFixedArrayValue values -> values |> List.exists containsTransfer
                    | MirFixedArrayRepeat(value, _) -> containsTransfer value
                    | _ -> false

                let rec mayExit (value: MirValue) =
                    let many values = values |> List.exists mayExit

                    match value.Kind with
                    | MirCall _
                    | MirInterfaceCall _ -> true
                    | MirBinary(_, (MirDivide | MirRemainder), _) -> true
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> mayExit nested
                    | MirBinary(left, _, right) -> mayExit left || mayExit right
                    | MirProduct(_, fields) -> fields |> List.exists (snd >> mayExit)
                    | MirFixedArrayValue values -> values |> List.exists mayExit
                    | MirFixedArrayRepeat(value, _) -> mayExit value
                    | MirSumCase(_, _, values) -> many values
                    | _ -> false

                let ordered (values: MirValue list) =
                    values
                    |> List.mapi (fun index value ->
                        not (containsTransfer value)
                        || (values
                            |> List.mapi (fun otherIndex other -> otherIndex, other)
                            |> List.forall (fun (otherIndex, other) -> otherIndex = index || not (mayExit other))))
                    |> List.forall id

                match value.Kind with
                | MirTransfer(retires, cleanup, nested) ->
                    allowTransfer
                    && nested.Type = value.Type
                    && (match retires, cleanup, nested.Kind with
                        | true, _, MirLoadLocal _ -> true
                        | true, _, MirField _ -> true
                        | true, _, MirCasePayload _ -> true
                        | false, None, _ -> true
                        | _ -> false)
                    && validTransferValue false nested
                | MirOpaquePack(_, nested) -> validTransferValue allowTransfer nested
                | MirErasedPack(_, _, nested) -> validTransferValue false nested
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values) -> ordered values && all false values
                | MirSumCase(_, _, values) -> ordered values && all true values
                | MirUnary((MirListIntoIter | MirListDischargeRemaining | MirSmallListIntoIter | MirSmallListDischargeRemaining),
                           nested) -> validTransferValue true nested
                | MirBinary(left, MirFixedArrayIntoIter, right) ->
                    validTransferValue true left && validTransferValue false right
                | MirPass(_, Take, _, _, nested) -> validTransferValue true nested
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> validTransferValue false nested
                | MirBinary(left, MirListAddReserved, right) ->
                    validTransferValue false left && validTransferValue true right
                | MirBinary(left, _, right) -> validTransferValue false left && validTransferValue false right
                | MirProduct(_, fields) ->
                    let values = fields |> List.map snd
                    ordered values && List.forall (validTransferValue true) values
                | MirFixedArrayValue values -> ordered values && List.forall (validTransferValue true) values
                | MirFixedArrayRepeat(value, _) -> validTransferValue false value
                | _ -> true

            let invalidTransferPlacement =
                effectiveFunctions
                |> List.exists (fun function' ->
                    function'.Blocks
                    |> List.exists (fun block ->
                        let validReturnSpill local value =
                            validTransferValue true value
                            && (match block.Terminator with
                                | Some(MirReturn { Kind = MirLoadLocal returned }) when returned = local -> true
                                | _ -> false)
                            && (block.Instructions
                                |> List.skipWhile (function
                                    | MirStoreLocal(stored, _) when stored = local -> false
                                    | _ -> true)
                                |> function
                                    | MirStoreLocal(stored, _) :: rest when stored = local ->
                                        rest
                                        |> List.forall (function
                                            | MirRunCleanups _ -> true
                                            | _ -> false)
                                    | _ -> false)

                        let validPatternTransfer (value: MirValue) =
                            match value.Kind with
                            | MirTransfer(true, None, ({ Kind = MirCasePayload _ } as payload)) ->
                                validTransferValue false payload
                            | _ -> false

                        let validEmptyCaseDiscard (value: MirValue) =
                            match value.Kind with
                            | MirTransfer(true, None, { Kind = MirLoadLocal local }) ->
                                function'.Blocks
                                |> List.exists (fun predecessor ->
                                    match predecessor.Terminator with
                                    | Some(MirBranch(condition, _, failure)) when failure = block.Id ->
                                        match condition.Kind with
                                        | MirCaseTest(subject, selectedCase) ->
                                            match subject.Kind with
                                            | MirLoadLocal tested when tested = local ->
                                                effectiveTypes
                                                |> List.tryFind (fun definition -> definition.TypeId = subject.Type)
                                                |> Option.exists (fun definition ->
                                                    definition.Cases
                                                    |> List.filter (fun case -> case.CaseId <> selectedCase)
                                                    |> List.forall (fun case -> case.Fields.IsEmpty))
                                            | _ -> false
                                        | _ -> false
                                    | _ -> false)
                            | _ -> false

                        (block.Instructions
                         |> List.exists (function
                             | MirStoreLocal(local, value) ->
                                 not (
                                     validTransferValue false value
                                     || validReturnSpill local value
                                     || validPatternTransfer value
                                 )
                             | MirStoreField(_, _, value) -> not (validTransferValue false value)
                             | MirEvaluate value ->
                                 not (validTransferValue false value || validEmptyCaseDiscard value)
                             | _ -> false))
                        || (match block.Terminator with
                            | Some(MirReturn value)
                            | Some(MirFail value) -> not (validTransferValue true value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> not (validTransferValue false value)
                            | Some(MirInvoke(_, values, _, _))
                            | Some(MirInvokeNoPanic(_, values, _))
                            | Some(MirInvokePanic(_, values, _, _))
                            | Some(MirInvokeFailurePanic(_, values, _, _, _))
                            | Some(MirInterfaceInvoke(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _))
                            | Some(MirBoxCreate(_, _, values, _, _))
                            | Some(MirSystemBoxAllocate(_, _, values, _, _)) ->
                                not (
                                    validTransferValue
                                        false
                                        { Kind = MirCall(function'.FunctionId, values)
                                          Type = builtins.Unit }
                                )
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _)) ->
                                not (validTransferValue false receiver && validTransferValue false additional)
                            | Some(MirSmallListAdd(receiver, added, _, _)) ->
                                not (validTransferValue false receiver && validTransferValue true added)
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                not (
                                    validTransferValue false receiver
                                    && validTransferValue false index
                                    && validTransferValue true value
                                )
                            | _ -> false)))

            let invalidGenericMetadata =
                let validMapping expected mappings =
                    List.length mappings = List.length expected
                    && (mappings |> List.map fst |> Set.ofList) = (expected |> Set.ofList)
                    && (mappings |> List.map snd |> Set.ofList |> Set.count) = List.length mappings

                let concreteTypes =
                    body.Types
                    |> List.map (fun definition -> definition.TypeId, definition)
                    |> Map.ofList

                let invalidConcreteApplications =
                    expectedPhase <> SemanticGeneric
                    && ((body.TypeApplications
                         |> List.exists (fun application ->
                             Map.containsKey application.TypeId concreteTypes <> application.Concrete))
                        || (materializeApplications builtins true body
                            |> List.exists (fun definition ->
                                Map.tryFind definition.TypeId concreteTypes <> Some definition)))

                let typeIdentities =
                    (body.Types |> List.map _.TypeId)
                    @ (body.TypeApplications
                       |> List.choose (fun application ->
                           if expectedPhase = SemanticGeneric || not application.Concrete then
                               Some application.TypeId
                           else
                               None))
                    @ (body.TypeTemplates
                       |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.FunctionTemplates
                       |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                    @ (body.Interfaces
                       |> List.collect (fun interface' ->
                           interface'.SelfTypeId
                           :: ((interface'.Parameters |> List.map _.TypeId)
                               @ (interface'.AssociatedTypes |> List.map fst)
                               @ (interface'.Methods
                                  |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId)))))

                let opaqueTypeIdentities = body.OpaqueInterfaces |> List.map _.TypeId

                let invalidTypeIdentities =
                    let expectedIdentityCount =
                        let typeTemplateParameters =
                            body.TypeTemplates
                            |> List.map (fun template ->
                                template.Definition.TypeId, (template.Parameters |> List.map _.TypeId |> Set.ofList))
                            |> Map.ofList

                        let applicationTemplates =
                            body.TypeApplications
                            |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                            |> Map.ofList

                        let ownerParameters owner =
                            let template = Map.tryFind owner applicationTemplates |> Option.defaultValue owner
                            Map.tryFind template typeTemplateParameters |> Option.defaultValue Set.empty

                        let deferredParents =
                            body.FunctionTemplates
                            |> List.collect (fun template ->
                                template.Function.Blocks
                                |> List.collect (fun block ->
                                    block.Instructions
                                    |> List.choose (function
                                        | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> Some target
                                        | _ -> None))
                                |> List.map (fun target ->
                                    target, (template.Parameters |> List.map _.TypeId |> Set.ofList)))
                            |> Map.ofList

                        let functionDeclarations =
                            body.FunctionTemplates
                            |> List.collect (fun template ->
                                let inherited =
                                    (template.Function.OwnerTypeId
                                     |> Option.map ownerParameters
                                     |> Option.defaultValue Set.empty)
                                    |> Set.union (
                                        Map.tryFind template.Function.FunctionId deferredParents
                                        |> Option.defaultValue Set.empty
                                    )

                                template.Parameters
                                |> List.map _.TypeId
                                |> List.filter (fun parameter -> not (inherited.Contains parameter)))

                        let genericDeclarations =
                            (body.TypeTemplates
                             |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                            @ functionDeclarations
                            @ (body.Interfaces
                               |> List.collect (fun interface' ->
                                   (interface'.Parameters |> List.map _.TypeId)
                                   @ (interface'.Methods
                                      |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))

                        body.Types.Length
                        + (body.TypeApplications
                           |> List.filter (fun application ->
                               expectedPhase = SemanticGeneric || not application.Concrete)
                           |> List.length)
                        + genericDeclarations.Length
                        + (body.Interfaces
                           |> List.sumBy (fun interface' -> 1 + interface'.AssociatedTypes.Length))

                    (typeIdentities |> Set.ofList |> Set.count) <> expectedIdentityCount
                    || (opaqueTypeIdentities |> Set.ofList |> Set.count) <> opaqueTypeIdentities.Length
                    || not (
                        Set.intersect (typeIdentities |> Set.ofList) (opaqueTypeIdentities |> Set.ofList)
                        |> Set.isEmpty
                    )
                    || ((typeIdentities @ opaqueTypeIdentities)
                        |> List.exists (fun typeId ->
                            typeId = builtins.I32
                            || typeId = builtins.I64
                            || typeId = builtins.U8
                            || typeId = builtins.U16
                            || typeId = builtins.U32
                            || typeId = builtins.USize
                            || typeId = builtins.Bool
                            || typeId = builtins.Unit
                            || typeId = builtins.StringView
                            || typeId = builtins.Allocator
                            || typeId = builtins.Box
                            || typeId = builtins.AllocError
                            || typeId = builtins.View
                            || typeId = builtins.MutView
                            || typeId = builtins.Span
                            || typeId = builtins.MutableSpan
                            || typeId = builtins.List))

                let typeTemplates =
                    body.TypeTemplates
                    |> List.map (fun template -> template.Definition.TypeId, template)
                    |> Map.ofList

                let functionTemplates =
                    body.FunctionTemplates
                    |> List.map (fun template -> template.Function.FunctionId, template)
                    |> Map.ofList

                invalidTypeIdentities
                || invalidConcreteApplications
                || (expectedPhase <> SemanticGeneric
                    && (not body.FunctionTemplates.IsEmpty || not body.FunctionApplications.IsEmpty))
                || typeTemplates.Count <> body.TypeTemplates.Length
                || functionTemplates.Count <> body.FunctionTemplates.Length
                || (body.TypeApplications |> List.map _.TypeId |> Set.ofList |> Set.count)
                   <> body.TypeApplications.Length
                || (body.TypeApplications
                    |> List.map (fun application -> application.TemplateTypeId, application.Arguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.TypeApplications.Length
                || (body.TypeApplications
                    |> List.exists (fun application ->
                        match Map.tryFind application.TemplateTypeId typeTemplates with
                        | None when application.TemplateTypeId = builtins.Box ->
                            application.Arguments.Length <> 1
                            || application.Arguments.Head = builtins.Allocator
                            || (body.TypeApplications
                                |> List.exists (fun nested ->
                                    nested.TypeId = application.Arguments.Head
                                    && nested.TemplateTypeId = builtins.Box))
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None when
                            application.TemplateTypeId = builtins.View
                            || application.TemplateTypeId = builtins.MutView
                            || application.TemplateTypeId = builtins.Span
                            || application.TemplateTypeId = builtins.MutableSpan
                            || application.TemplateTypeId = builtins.List
                            || application.TemplateTypeId = builtins.SmallListIterator
                            || application.TemplateTypeId = builtins.OwnedArray
                            ->
                            application.Arguments.Length <> 1
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None when application.TemplateTypeId = builtins.SmallList ->
                            application.Arguments.Length <> 2
                            || (body.FixedArrays
                                |> List.tryFind (fun storage -> storage.TypeId = application.Arguments[1])
                                |> Option.forall (fun storage -> storage.ElementTypeId <> application.Arguments[0]))
                            || not application.FieldIds.IsEmpty
                            || not application.CaseIds.IsEmpty
                        | None -> true
                        | Some template ->
                            let fields =
                                template.Definition.Fields
                                @ (template.Definition.Cases |> List.collect _.Fields)
                                |> List.map _.FieldId

                            application.Arguments.Length <> template.Parameters.Length
                            || List.contains builtins.Allocator application.Arguments
                            || (application.Arguments
                                |> List.exists (fun typeId ->
                                    body.TypeApplications
                                    |> List.exists (fun nested ->
                                        nested.TypeId = typeId && nested.TemplateTypeId = builtins.Box)))
                            || not (validMapping fields application.FieldIds)
                            || not (validMapping (template.Definition.Cases |> List.map _.CaseId) application.CaseIds)))
                || (body.FunctionApplications |> List.map _.FunctionId |> Set.ofList |> Set.count)
                   <> body.FunctionApplications.Length
                || (body.FunctionApplications
                    |> List.map (fun application -> application.TemplateFunctionId, application.Arguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.FunctionApplications.Length
                || (body.FunctionApplications
                    |> List.exists (fun application ->
                        match Map.tryFind application.TemplateFunctionId functionTemplates with
                        | None -> true
                        | Some template ->
                            application.Arguments.Length <> template.Parameters.Length
                            || List.contains builtins.Allocator application.Arguments
                            || (application.LocalIds |> List.map fst |> Set.ofList |> Set.count)
                               <> application.LocalIds.Length
                            || (application.LocalIds |> List.map snd |> Set.ofList |> Set.count)
                               <> application.LocalIds.Length))

            let typeApplications =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let typeTemplates =
                body.TypeTemplates
                |> List.map (fun template -> template.Definition.TypeId, template)
                |> Map.ofList

            let typeApplicationsByKey =
                body.TypeApplications
                |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
                |> Map.ofList

            let fixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let fixedArraysByKey =
                body.FixedArrays
                |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
                |> Map.ofList

            let substituteType =
                substituteStructuralType typeApplications typeApplicationsByKey fixedArrays fixedArraysByKey

            let validTypes =
                (effectiveTypes |> List.map _.TypeId) @ (body.FixedArrays |> List.map _.TypeId)
                |> Set.ofList
                |> Set.add builtins.I32
                |> Set.add builtins.I64
                |> Set.add builtins.U8
                |> Set.add builtins.U16
                |> Set.add builtins.U32
                |> Set.add builtins.USize
                |> Set.add builtins.Bool
                |> Set.add builtins.Unit
                |> Set.add builtins.StringView
                |> Set.add builtins.Allocator
                |> Set.add builtins.AllocError

            let validTypes =
                body.Interfaces
                |> List.collect (fun interface' ->
                    interface'.SelfTypeId
                    :: ((interface'.Parameters |> List.map _.TypeId)
                        @ (interface'.AssociatedTypes |> List.map fst)
                        @ (interface'.Methods
                           |> List.collect (fun method' -> method'.Parameters |> List.map _.TypeId))))
                |> List.fold (fun types typeId -> Set.add typeId types) validTypes

            let validTypes =
                (body.TypeTemplates
                 |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (body.FunctionTemplates
                   |> List.collect (fun template -> template.Parameters |> List.map _.TypeId))
                @ (body.TypeApplications |> List.map _.TypeId)
                @ (body.OpaqueInterfaces |> List.map _.TypeId)
                |> List.fold (fun types typeId -> Set.add typeId types) validTypes

            let typeDefinitions =
                effectiveTypes
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let boundaryApplicationTemplates =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application.TemplateTypeId)
                |> Map.ofList

            let boundaryTemplates =
                body.TypeTemplates
                |> List.map (fun template -> template.Definition.TypeId, template.Definition)
                |> Map.ofList

            let boundaryDefinition typeId =
                Map.tryFind typeId typeDefinitions
                |> Option.orElseWith (fun () ->
                    Map.tryFind typeId boundaryApplicationTemplates
                    |> Option.bind (fun template ->
                        Map.tryFind template typeDefinitions
                        |> Option.orElseWith (fun () -> Map.tryFind template boundaryTemplates)))

            let rec validBoundaryPath typeId path =
                match path, boundaryDefinition typeId with
                | [], _ -> true
                | name :: rest, Some definition ->
                    match definition.Kind with
                    | MirStruct
                    | MirViewStruct
                    | MirOpaque _ ->
                        definition.Fields
                        |> List.tryFind (fun field -> field.Name = name)
                        |> Option.exists (fun field -> validBoundaryPath field.Type rest)
                    | MirUnion
                    | MirEnum ->
                        definition.Cases
                        |> List.tryFind (fun case -> case.Name = name)
                        |> Option.exists (fun case ->
                            if case.Fields.Length = 1 then
                                match rest with
                                | fieldName :: fieldRest when fieldName = case.Fields.Head.Name ->
                                    validBoundaryPath case.Fields.Head.Type fieldRest
                                | _ -> validBoundaryPath case.Fields.Head.Type rest
                            else
                                match rest with
                                | [] -> true
                                | fieldName :: fieldRest ->
                                    case.Fields
                                    |> List.tryFind (fun field -> field.Name = fieldName)
                                    |> Option.exists (fun field -> validBoundaryPath field.Type fieldRest))
                    | _ -> false
                | _ -> false

            let validBoundaryDescriptor hasReceiver parameterTypes resultType descriptor =
                let offset = if hasReceiver then 1 else 0

                let rootType place =
                    match place.Root with
                    | ReceiverRoot when hasReceiver -> List.tryHead parameterTypes
                    | ParameterRoot index when index >= 0 -> List.tryItem (index + offset) parameterTypes
                    | ResultRoot -> Some resultType
                    | _ -> None

                descriptor
                |> RelationDescriptor.relations
                |> List.collect RelationDescriptor.places
                |> List.forall (fun place ->
                    rootType place
                    |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path))

            let opaqueTypes =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.ImplementerTypeId)
                |> Map.ofList

            let opaqueInterfaces =
                body.OpaqueInterfaces
                |> List.map (fun opaque -> opaque.TypeId, opaque.InterfaceId)
                |> Map.ofList

            let rec isMustDrop visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId typeDefinitions with
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        array.Length <> 0UL && isMustDrop (Set.add typeId visiting) array.ElementTypeId
                    | None -> false
                    | Some definition ->
                        definition.MustDropRoot
                        || (match definition.Kind with
                            | MirList payload
                            | MirOwnedArray payload
                            | MirSmallList(payload, _, _) -> isMustDrop (Set.add typeId visiting) payload
                            | MirOpaque representation -> isMustDrop (Set.add typeId visiting) representation
                            | _ -> false)
                        || ((definition.Fields @ (definition.Cases |> List.collect _.Fields))
                            |> List.exists (fun field -> isMustDrop (Set.add typeId visiting) field.Type))

            let rec dispositionCopy visiting typeId =
                if
                    typeId = builtins.I32
                    || typeId = builtins.I64
                    || typeId = builtins.U8
                    || typeId = builtins.U16
                    || typeId = builtins.U32
                    || typeId = builtins.USize
                    || typeId = builtins.Bool
                    || typeId = builtins.Unit
                    || typeId = builtins.StringView
                    || typeId = builtins.AllocError
                then
                    true
                elif Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId typeDefinitions with
                    | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ } -> false
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.forall (fun field -> dispositionCopy (Set.add typeId visiting) field.Type)
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]

                        array.Length = 0UL
                        || dispositionCopy (Set.add typeId visiting) array.ElementTypeId
                    | None -> false

            let validResultApplication typeId =
                match Map.tryFind typeId typeApplications with
                | None -> false
                | Some application ->
                    match Map.tryFind application.TemplateTypeId typeTemplates with
                    | Some template when
                        template.Definition.Name = "Result"
                        && template.Definition.Kind = MirUnion
                        && template.Definition.Fields.IsEmpty
                        && template.Parameters.Length = 2
                        && template.Parameters[0].TypeId <> template.Parameters[1].TypeId
                        ->
                        match
                            template.Definition.Cases |> List.tryFind (fun case -> case.Name = "Ok"),
                            template.Definition.Cases |> List.tryFind (fun case -> case.Name = "Err")
                        with
                        | Some ok, Some error ->
                            ok.Fields.Length = 1
                            && error.Fields.Length = 1
                            && ok.Fields.Head.Type = template.Parameters[0].TypeId
                            && error.Fields.Head.Type = template.Parameters[1].TypeId
                        | _ -> false
                    | _ -> false

            let fields =
                effectiveTypes
                |> List.collect (fun definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.map (fun field -> field.FieldId, (definition.TypeId, field.Type)))
                |> Map.ofList

            let cases =
                effectiveTypes
                |> List.collect (fun definition ->
                    definition.Cases
                    |> List.map (fun case -> case.CaseId, (definition.TypeId, case)))
                |> Map.ofList

            let signatures =
                (effectiveFunctions
                 |> List.map (fun function' ->
                     function'.FunctionId,
                     (function'.Parameters |> List.map _.Mode,
                      function'.Parameters |> List.map _.Type,
                      function'.ResultType,
                      function'.FailureType)))
                @ (body.ImportedFunctions
                   |> List.map (fun imported ->
                       imported.FunctionId,
                       (imported.ParameterModes, imported.ParameterTypes, imported.ResultType, imported.FailureType)))
                |> Map.ofList

            let functionsById =
                effectiveFunctions
                |> List.map (fun function' -> function'.FunctionId, function')
                |> Map.ofList

            let importedFunctionsById =
                body.ImportedFunctions
                |> List.map (fun imported -> imported.FunctionId, imported)
                |> Map.ofList

            let importedCleanup owner target =
                Map.tryFind target importedFunctionsById
                |> Option.exists (fun cleanup ->
                    cleanup.IsCleanup
                    && cleanup.OwnerTypeId = Some owner
                    && cleanup.HasReceiver
                    && cleanup.ParameterRoles = [ Ordinary ]
                    && cleanup.ParameterModes = [ Take ]
                    && cleanup.ParameterTypes = [ owner ]
                    && cleanup.ResultType = builtins.Unit
                    && cleanup.FailureType.IsNone
                    && cleanup.NoAlloc
                    && not cleanup.MayPanic
                    && not cleanup.MayTrap)

            let invalidSourceMetadata =
                let authenticSourceMap =
                    match body.SourceMapProof with
                    | SourceMapProof(blocks, locals, points, functions, localOrigins) ->
                        blocks = body.SourceBlocks
                        && locals = body.SourceLocals
                        && points = body.SourcePoints
                        && functions = body.FunctionOrigins
                        && localOrigins = body.LocalOrigins

                let sourceFunctions =
                    body.Functions @ (body.FunctionTemplates |> List.map _.Function)
                    |> List.map (fun function' -> function'.FunctionId, function')
                    |> Map.ofList

                let functionOriginIds =
                    body.FunctionOrigins
                    |> List.map (fun (origin: MirFunctionOrigin) -> origin.FunctionId)

                let originDomain = functionOriginIds |> Set.ofList

                let sourceBlockKeys =
                    body.SourceBlocks
                    |> List.map (fun (functionId, blockId, _) -> functionId, blockId)

                let sourceBlocks =
                    body.SourceBlocks
                    |> List.map (fun (functionId, blockId, count) -> (functionId, blockId), count)
                    |> Map.ofList

                let sourceLocals = body.SourceLocals |> Set.ofList

                let validRange range = range.Start >= 0 && range.Length >= 0

                let validPoint (point: MirSourcePoint) =
                    originDomain.Contains point.FunctionId
                    && validRange point.Origin
                    && point.Index >= 0
                    && BlockId.value point.BlockId >= 0
                    && (sourceBlocks
                        |> Map.tryFind (point.FunctionId, point.BlockId)
                        |> Option.exists (fun count -> point.Index <= count))

                let validLocal (origin: MirLocalOrigin) =
                    originDomain.Contains origin.FunctionId
                    && validRange origin.Origin
                    && LocalId.value origin.LocalId >= 0
                    && sourceLocals.Contains(origin.FunctionId, origin.LocalId)

                [ "unauthenticated source map", not authenticSourceMap
                  "duplicate function origin", functionOriginIds.Length <> originDomain.Count
                  "invalid function origin range",
                  (body.FunctionOrigins
                   |> List.exists (fun (origin: MirFunctionOrigin) -> not (validRange origin.Origin)))
                  "wrong semantic function origin domain",
                  (expectedPhase = SemanticGeneric
                   && originDomain <> (sourceFunctions |> Map.keys |> Set.ofSeq))
                  "duplicate source block", (sourceBlockKeys.Length <> (sourceBlockKeys |> Set.ofList |> Set.count))
                  "invalid source block",
                  (body.SourceBlocks
                   |> List.exists (fun (functionId, blockId, count) ->
                       not (originDomain.Contains functionId) || BlockId.value blockId < 0 || count < 0))
                  "duplicate source local", (body.SourceLocals.Length <> sourceLocals.Count)
                  "invalid source local",
                  (body.SourceLocals
                   |> List.exists (fun (functionId, local) ->
                       not (originDomain.Contains functionId) || LocalId.value local < 0))
                  "duplicate source point",
                  (body.SourcePoints.Length
                   <> (body.SourcePoints
                       |> List.map (fun (point: MirSourcePoint) -> point.FunctionId, point.BlockId, point.Index)
                       |> Set.ofList
                       |> Set.count))
                  "invalid source point", (body.SourcePoints |> List.exists (validPoint >> not))
                  "duplicate local origin",
                  (body.LocalOrigins.Length
                   <> (body.LocalOrigins
                       |> List.map (fun (origin: MirLocalOrigin) -> origin.FunctionId, origin.LocalId)
                       |> Set.ofList
                       |> Set.count))
                  "invalid local origin", (body.LocalOrigins |> List.exists (validLocal >> not)) ]
                |> List.tryPick (fun (problem, invalid) -> if invalid then Some problem else None)

            let functionRelations =
                (effectiveFunctions
                 |> List.map (fun function' -> function'.FunctionId, function'.Relations))
                @ (body.ImportedFunctions
                   |> List.map (fun imported -> imported.FunctionId, imported.Relations))
                |> Map.ofList

            let dispositionInterfaceTargets subject interfaceId slot =
                let targets exact =
                    body.Conformances
                    |> List.filter (fun conformance ->
                        conformance.InterfaceId = interfaceId
                        && (not exact || conformance.TargetTypeId = subject))
                    |> List.choose (fun conformance ->
                        conformance.MethodBindings |> List.tryFind (fst >> (=) slot) |> Option.map snd)
                    |> List.distinct

                match targets true with
                | [] -> targets false
                | exact -> exact

            let dispositionTakenLocal (value: MirValue) =
                match value.Kind with
                | MirPass(index, Take, true, _, { Kind = MirLoadLocal local }) -> Some(index, local)
                | _ -> None

            let directTakeDisposition target =
                match Map.tryFind target functionsById with
                | Some function' when function'.FailureType.IsSome -> None
                | Some function' when function'.IsCleanup -> Some(Discharged target)
                | Some _ -> Some(Committed target)
                | None when
                    Map.tryFind target importedFunctionsById
                    |> Option.exists (fun imported ->
                        imported.OwnerTypeId
                        |> Option.exists (fun owner -> importedCleanup owner target))
                    ->
                    Some(Discharged target)
                | None when
                    Map.tryFind target importedFunctionsById
                    |> Option.exists (fun imported -> not imported.IsCleanup && imported.FailureType.IsNone)
                    ->
                    Some(Committed target)
                | None -> None

            let invalidDispositionFailureType (function': MirFunction) =
                function'.FailureType
                |> Option.exists (fun typeId ->
                    typeId = builtins.Allocator
                    || (Map.tryFind typeId typeDefinitions
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | MirBox _
                            | MirList _ -> true
                            | _ -> false)))

            let analyzeTakeDisposition (function': MirFunction) parameterLocal =
                let rec analyzeValue inFailurePayload (value: MirValue) =
                    let many values =
                        values
                        |> List.map (analyzeValue inFailurePayload)
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)

                    let call target values =
                        values
                        |> List.choose dispositionTakenLocal
                        |> List.filter (snd >> (=) parameterLocal)
                        |> List.fold
                            (fun (dispositions, dependencies) (index, _) ->
                                match directTakeDisposition target with
                                | Some disposition -> Set.add disposition dispositions, dependencies
                                | None -> dispositions, Set.add (target, index) dependencies)
                            (many values)

                    match value.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal local }) when local = parameterLocal ->
                        if inFailurePayload then
                            Set.singleton Returned, Set.empty
                        else
                            Set.empty, Set.empty
                    | MirCall(target, values) -> call target values
                    | MirInterfaceCall(subject, interfaceId, slot, values) ->
                        dispositionInterfaceTargets subject interfaceId slot
                        |> List.map (fun target -> call target values)
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (many values)
                    | MirTransfer(_, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> analyzeValue inFailurePayload nested
                    | MirBinary(left, _, right) -> many [ left; right ]
                    | MirProduct(_, fields) -> fields |> List.map snd |> many
                    | MirFixedArrayValue values -> many values
                    | MirFixedArrayRepeat(value, _) -> analyzeValue inFailurePayload value
                    | MirSumCase(_, _, values) -> many values
                    | _ -> Set.empty, Set.empty

                let instruction failurePayloadLocal =
                    function
                    | MirStoreLocal(local, value) ->
                        match value.Kind with
                        | MirUnary(MirOwnedArrayFromList,
                                   { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal source }) }) when
                            source = parameterLocal
                            ->
                            Set.singleton (Transferred value.Type), Set.empty
                        | _ -> analyzeValue (failurePayloadLocal = Some local) value
                    | MirStoreField(_, _, value) -> analyzeValue false value
                    | MirEvaluate value -> analyzeValue false value
                    | MirRegisterCleanup(_, MirDeferredThunk(target, captures)) when
                        captures
                        |> List.exists (fun (local, mode, _, _) -> local = parameterLocal && mode = Take)
                        ->
                        Set.singleton (Discharged target), Set.empty
                    | _ -> Set.empty, Set.empty

                let terminator =
                    function
                    | Some(MirReturn value) -> analyzeValue false value
                    | Some(MirFail value) -> analyzeValue true value
                    | Some(MirInvoke(target, values, _, _))
                    | Some(MirInvokeNoPanic(target, values, _))
                    | Some(MirInvokePanic(target, values, _, _))
                    | Some(MirInvokeFailurePanic(target, values, _, _, _)) ->
                        let nested = values |> List.map (analyzeValue false)

                        values
                        |> List.choose dispositionTakenLocal
                        |> List.filter (snd >> (=) parameterLocal)
                        |> List.fold
                            (fun (dispositions, dependencies) (index, _) ->
                                match directTakeDisposition target with
                                | Some disposition -> Set.add disposition dispositions, dependencies
                                | None -> dispositions, Set.add (target, index) dependencies)
                            (nested
                             |> List.fold
                                 (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                     Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                                 (Set.empty, Set.empty))
                    | Some(MirInterfaceInvoke(subject, interfaceId, slot, values, _, _))
                    | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, values, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(subject, interfaceId, slot, values, _, _, _)) ->
                        dispositionInterfaceTargets subject interfaceId slot
                        |> List.map (fun target ->
                            values
                            |> List.choose dispositionTakenLocal
                            |> List.filter (snd >> (=) parameterLocal)
                            |> List.fold
                                (fun (dispositions, dependencies) (index, _) ->
                                    match directTakeDisposition target with
                                    | Some disposition -> Set.add disposition dispositions, dependencies
                                    | None -> dispositions, Set.add (target, index) dependencies)
                                (Set.empty, Set.empty))
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirBoxCreate(_, _, values, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _)) ->
                        values
                        |> List.choose dispositionTakenLocal
                        |> List.filter (snd >> (=) parameterLocal)
                        |> List.fold
                            (fun (dispositions, dependencies) _ -> Set.add Returned dispositions, dependencies)
                            (Set.empty, Set.empty)
                    | Some(MirListReserve(receiver, additional, _, _))
                    | Some(MirSystemListReserve(receiver, additional, _, _)) ->
                        [ receiver; additional ]
                        |> List.map (analyzeValue false)
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirSmallListAdd(receiver, added, _, _)) ->
                        [ analyzeValue false receiver; analyzeValue true added ]
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        [ analyzeValue false receiver
                          analyzeValue false index
                          analyzeValue true value ]
                        |> List.fold
                            (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                                Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                            (Set.empty, Set.empty)
                    | Some(MirTryResult(value, _, _, _, _))
                    | Some(MirBranch(value, _, _)) -> analyzeValue false value
                    | _ -> Set.empty, Set.empty

                function'.Blocks
                |> List.collect (fun block ->
                    let failurePayloadLocal =
                        match block.Terminator with
                        | Some(MirFail { Kind = MirLoadLocal local }) -> Some local
                        | _ -> None

                    (block.Instructions |> List.map (instruction failurePayloadLocal))
                    @ [ terminator block.Terminator ])
                |> List.fold
                    (fun (dispositions, dependencies) (nextDispositions, nextDependencies) ->
                        Set.union dispositions nextDispositions, Set.union dependencies nextDependencies)
                    (Set.empty, Set.empty)

            let takeDispositionAnalyses =
                effectiveFunctions
                |> List.collect (fun function' ->
                    function'.Parameters
                    |> List.mapi (fun index parameter -> index, parameter)
                    |> List.filter (fun (_, parameter) ->
                        function'.FailureType.IsSome
                        && not (invalidDispositionFailureType function')
                        && parameter.Mode = Take
                        && not (dispositionCopy Set.empty parameter.Type))
                    |> List.map (fun (index, parameter) ->
                        (function'.FunctionId, index), analyzeTakeDisposition function' parameter.LocalId))
                |> Map.ofList

            let mutable verifiedTakeDispositions =
                body.ImportedFunctions
                |> List.collect (fun imported ->
                    imported.TakeFailureDispositions
                    |> List.map (fun (index, values) -> (imported.FunctionId, index), Set.ofList values))
                |> List.fold
                    (fun state (key, values) -> Map.add key values state)
                    (takeDispositionAnalyses |> Map.map (fun _ (dispositions, _) -> dispositions))

            let mutable takeDispositionChanged = true

            while takeDispositionChanged do
                takeDispositionChanged <- false

                for KeyValue(key, (direct, dependencies)) in takeDispositionAnalyses do
                    let resolved =
                        dependencies
                        |> Seq.fold
                            (fun state dependency ->
                                Map.tryFind dependency verifiedTakeDispositions
                                |> Option.map (Set.union state)
                                |> Option.defaultValue state)
                            direct

                    if Map.tryFind key verifiedTakeDispositions <> Some resolved then
                        verifiedTakeDispositions <- Map.add key resolved verifiedTakeDispositions
                        takeDispositionChanged <- true

            let invalidTakeDispositions =
                let invalidImported =
                    body.ImportedFunctions
                    |> List.exists (fun import ->
                        let requiredIndices =
                            if import.FailureType.IsSome then
                                List.zip import.ParameterModes import.ParameterTypes
                                |> List.indexed
                                |> List.choose (fun (index, (mode, typeId)) ->
                                    if mode = Take && not (dispositionCopy Set.empty typeId) then
                                        Some index
                                    else
                                        None)
                            else
                                []

                        (import.TakeFailureDispositions |> List.map fst) <> requiredIndices
                        || (import.TakeFailureDispositions
                            |> List.exists (fun (_, values) ->
                                values.IsEmpty
                                || values <> (values |> List.distinct |> List.sort)
                                || (values
                                    |> List.exists (function
                                        | Returned -> false
                                        | Transferred typeId -> not (validTypes.Contains typeId)
                                        | Discharged target -> directTakeDisposition target <> Some(Discharged target)
                                        | Committed target -> directTakeDisposition target <> Some(Committed target))))))

                invalidImported
                || (effectiveFunctions
                    |> List.exists (fun function' ->
                        let expected =
                            function'.Parameters
                            |> List.mapi (fun index parameter -> index, parameter)
                            |> List.choose (fun (index, parameter) ->
                                if
                                    function'.FailureType.IsSome
                                    && not (invalidDispositionFailureType function')
                                    && parameter.Mode = Take
                                    && not (dispositionCopy Set.empty parameter.Type)
                                then
                                    let key = function'.FunctionId, index

                                    let values =
                                        match Map.tryFind key takeDispositionAnalyses with
                                        | Some(_, dependencies) when
                                            dependencies
                                            |> Set.forall (fun dependency ->
                                                Map.tryFind dependency verifiedTakeDispositions
                                                |> Option.exists (Set.isEmpty >> not))
                                            ->
                                            Map.tryFind key verifiedTakeDispositions |> Option.defaultValue Set.empty
                                        | _ -> Set.empty

                                    Some(index, values |> Set.toList)
                                else
                                    None)

                        if expected |> List.exists (snd >> List.isEmpty) then
                            true
                        elif expectedPhase = Primitive || expectedPhase = CodegenReady then
                            let requiredIndices = expected |> List.map fst

                            expected <> function'.TakeFailureDispositions
                            || (function'.TakeFailureDispositions |> List.map fst) <> requiredIndices
                            || (function'.TakeFailureDispositions
                                |> List.exists (fun (index, dispositions) ->
                                    index < 0
                                    || index >= function'.Parameters.Length
                                    || dispositions.IsEmpty
                                    || dispositions <> (dispositions |> List.distinct |> List.sort)
                                    || (dispositions
                                        |> List.exists (function
                                            | Returned -> false
                                            | Transferred typeId -> not (validTypes.Contains typeId)
                                            | Discharged target ->
                                                directTakeDisposition target <> Some(Discharged target)
                                            | Committed target ->
                                                directTakeDisposition target <> Some(Committed target)))))
                        else
                            expected <> function'.TakeFailureDispositions))

            let rec cleanupFunctionSafe visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.exists (fun imported ->
                            imported.FailureType.IsNone
                            && imported.NoAlloc
                            && not imported.MayPanic
                            && not imported.MayTrap)
                    | Some function' when function'.FailureType.IsSome -> false
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) -> many arguments && cleanupFunctionSafe visiting target
                            | MirInterfaceCall _ -> false
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _) -> valueSafe nested
                            | MirUnary(_, nested) -> valueSafe nested
                            | MirBinary(left, operation, right) ->
                                valueSafe left
                                && valueSafe right
                                && (match operation with
                                    | MirDivide
                                    | MirRemainder
                                    | MirListAddReserved -> false
                                    | _ -> true)
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values -> many values
                            | MirFixedArrayRepeat(value, _) -> valueSafe value
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> cleanupFunctionSafe visiting target
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                cleanupFunctionSafe visiting target
                            | _ -> true

                        let terminatorSafe =
                            function
                            | Some(MirReturn value) -> valueSafe value
                            | Some(MirGoto _)
                            | Some MirUnreachable
                            | None -> true
                            | Some(MirBranch(condition, _, _)) -> valueSafe condition
                            | Some(MirInvokeNoPanic(target, arguments, _)) ->
                                List.forall valueSafe arguments && cleanupFunctionSafe visiting target
                            | _ -> false

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let rec drainFunctionSafe visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.exists (fun imported -> not imported.MayPanic && not imported.MayTrap)
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) -> many arguments && drainFunctionSafe visiting target
                            | MirInterfaceCall _ -> false
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _) -> valueSafe nested
                            | MirUnary(_, nested) -> valueSafe nested
                            | MirBinary(left, operation, right) ->
                                valueSafe left
                                && valueSafe right
                                && operation <> MirDivide
                                && operation <> MirRemainder
                                && operation <> MirListAddReserved
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values -> many values
                            | MirFixedArrayRepeat(value, _) -> valueSafe value
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> cleanupFunctionSafe visiting target
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                cleanupFunctionSafe visiting target
                            | _ -> true

                        let terminatorSafe =
                            function
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueSafe value
                            | Some(MirInvoke(target, arguments, _, _))
                            | Some(MirInvokeNoPanic(target, arguments, _)) ->
                                List.forall valueSafe arguments && drainFunctionSafe visiting target
                            | Some(MirInterfaceInvoke(_, _, _, arguments, _, _))
                            | Some(MirBoxCreate(_, _, arguments, _, _))
                            | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> List.forall valueSafe arguments
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                valueSafe receiver && valueSafe additional
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                valueSafe receiver && valueSafe index && valueSafe value
                            | Some(MirGoto _)
                            | Some MirUnreachable
                            | None -> true
                            | _ -> false

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let rec effectFunctionSafe visiting functionId =
                if Set.contains functionId visiting then
                    true
                else
                    match Map.tryFind functionId functionsById with
                    | None ->
                        Map.tryFind functionId importedFunctionsById
                        |> Option.exists (fun imported -> imported.NoAlloc)
                    | Some function' ->
                        let visiting = Set.add functionId visiting

                        let rec valueSafe (value: MirValue) =
                            let many values = values |> List.forall valueSafe

                            match value.Kind with
                            | MirCall(target, arguments) -> many arguments && effectFunctionSafe visiting target
                            | MirInterfaceCall(_, _, slot, arguments) ->
                                many arguments
                                && (body.Interfaces
                                    |> List.collect _.Methods
                                    |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                    |> Option.exists (fun method' -> method'.Pure && method'.NoAlloc))
                            | MirOpaquePack(_, nested)
                            | MirErasedPack(_, _, nested)
                            | MirPass(_, _, _, _, nested)
                            | MirUnary(_, nested)
                            | MirField(nested, _)
                            | MirCaseTest(nested, _)
                            | MirCasePayload(nested, _, _) -> valueSafe nested
                            | MirBinary(left, _, right) -> valueSafe left && valueSafe right
                            | MirProduct(_, fields) -> fields |> List.forall (snd >> valueSafe)
                            | MirFixedArrayValue values -> many values
                            | MirFixedArrayRepeat(value, _) -> valueSafe value
                            | MirSumCase(_, _, values) -> many values
                            | _ -> true

                        let instructionSafe =
                            function
                            | MirStoreLocal(_, value)
                            | MirStoreField(_, _, value)
                            | MirEvaluate value -> valueSafe value
                            | MirRegisterCleanup(_, MirDeferredThunk(target, _)) -> effectFunctionSafe visiting target
                            | MirRegisterCleanup(_, MirStaticCleanup(_, _, target)) ->
                                effectFunctionSafe visiting target
                            | _ -> true

                        let argumentsSafe values = List.forall valueSafe values

                        let terminatorSafe =
                            function
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> valueSafe value
                            | Some(MirInvoke(target, values, _, _))
                            | Some(MirInvokeNoPanic(target, values, _))
                            | Some(MirInvokePanic(target, values, _, _))
                            | Some(MirInvokeFailurePanic(target, values, _, _, _)) ->
                                argumentsSafe values && effectFunctionSafe visiting target
                            | Some(MirInterfaceInvoke(_, _, slot, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, slot, values, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, slot, values, _, _, _)) ->
                                argumentsSafe values
                                && (body.Interfaces
                                    |> List.collect _.Methods
                                    |> List.tryFind (fun method' -> method'.FunctionId = slot)
                                    |> Option.exists (fun method' -> method'.Pure && method'.NoAlloc))
                            | Some(MirBoxCreate _)
                            | Some(MirSystemBoxAllocate _)
                            | Some(MirListReserve _)
                            | Some(MirSystemListReserve _)
                            | Some(MirSmallListAdd _)
                            | Some(MirSmallListSet _) -> false
                            | _ -> true

                        function'.Blocks
                        |> List.forall (fun block ->
                            List.forall instructionSafe block.Instructions
                            && terminatorSafe block.Terminator)

            let functionRoles =
                (effectiveFunctions
                 |> List.map (fun function' -> function'.FunctionId, (function'.Parameters |> List.map _.Role)))
                @ (body.ImportedFunctions
                   |> List.map (fun imported -> imported.FunctionId, imported.ParameterRoles))
                |> Map.ofList

            let functionDispositions =
                (effectiveFunctions
                 |> List.map (fun function' -> function'.FunctionId, function'.TakeFailureDispositions))
                @ (body.ImportedFunctions
                   |> List.map (fun imported -> imported.FunctionId, imported.TakeFailureDispositions))
                |> Map.ofList

            let mutable panicFunctions =
                Set.union
                    (effectiveFunctions
                     |> List.choose (fun function' ->
                         if
                             function'.Blocks
                             |> List.exists (fun block ->
                                 block.Terminator = Some MirPanic || blockHasCheckedIndex block)
                         then
                             Some function'.FunctionId
                         else
                             None)
                     |> Set.ofList)
                    (body.ImportedFunctions
                     |> List.choose (fun function' ->
                         if function'.MayPanic then
                             Some function'.FunctionId
                         else
                             None)
                     |> Set.ofList)

            let mutable panicChanged = true

            let panicSlots functions =
                body.Conformances
                |> List.collect _.MethodBindings
                |> List.choose (fun (slot, target) -> if Set.contains target functions then Some slot else None)
                |> Set.ofList

            while panicChanged do
                let slots = panicSlots panicFunctions

                let next =
                    effectiveFunctions
                    |> List.fold
                        (fun state function' ->
                            if
                                function'.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvokePanic(target, _, _, _))
                                    | Some(MirInvokeFailurePanic(target, _, _, _, _)) ->
                                        panicFunctions.Contains target
                                    | Some(MirInterfaceInvoke(_, _, slot, _, _, _))
                                    | Some(MirInterfaceInvokePanic(_, _, slot, _, _, _))
                                    | Some(MirInterfaceInvokeFailurePanic(_, _, slot, _, _, _, _)) ->
                                        slots.Contains slot
                                    | Some(MirBoxCreate(_, _, arguments, _, _))
                                    | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) ->
                                        arguments
                                        |> List.exists (fun argument ->
                                            match argument.Kind with
                                            | MirCall(target, _) -> panicFunctions.Contains target
                                            | _ -> false)
                                    | _ -> false)
                            then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                panicChanged <- next <> panicFunctions
                panicFunctions <- next

            let panicInterfaceMethods = panicSlots panicFunctions

            let nonPanicSignatures =
                signatures
                |> Map.filter (fun functionId _ -> not (panicFunctions.Contains functionId))

            let bodyIds = effectiveFunctions |> List.map _.BodyId |> Set.ofList

            let invalidCleanupRoles =
                (effectiveFunctions
                 |> List.exists (fun function' ->
                     function'.IsCleanup
                     && (function'.OwnerTypeId |> Option.exists (isMustDrop Set.empty) |> not)))
                || (effectiveFunctions
                    |> List.filter _.IsCleanup
                    |> List.choose _.OwnerTypeId
                    |> List.countBy id
                    |> List.exists (fun (_, count) -> count <> 1))
                || (body.ImportedFunctions
                    |> List.exists (fun imported ->
                        imported.IsCleanup
                        && (imported.OwnerTypeId
                            |> Option.forall (fun owner ->
                                not (isMustDrop Set.empty owner)
                                || not (importedCleanup owner imported.FunctionId)))))
                || (body.ImportedFunctions
                    |> List.filter _.IsCleanup
                    |> List.choose _.OwnerTypeId
                    |> List.countBy id
                    |> List.exists (fun (_, count) -> count <> 1))

            let localIds =
                effectiveFunctions
                |> List.collect (fun function' ->
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect (fun block ->
                           block.Instructions
                           |> List.choose (function
                               | MirDeclareLocal(local, _, _) -> Some local
                               | _ -> None))))

            let interfaceIds = body.Interfaces |> List.map _.InterfaceId |> Set.ofList
            let conformanceIds = body.Conformances |> List.map _.ConformanceId |> Set.ofList

            let interfacesById =
                body.Interfaces
                |> List.map (fun value -> value.InterfaceId, value)
                |> Map.ofList

            let interfaceMethods =
                body.Interfaces
                |> List.collect (fun interface' ->
                    interface'.Methods
                    |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
                |> Map.ofList

            let primitiveConst typeId (value: MirValue) =
                match value.Kind with
                | MirInt32Constant _ -> typeId = builtins.I32 && value.Type = typeId
                | MirInt64Constant _ -> typeId = builtins.I64 && value.Type = typeId
                | MirUnsignedConstant number ->
                    value.Type = typeId
                    && ((typeId = builtins.U8 && number <= uint64 System.Byte.MaxValue)
                        || (typeId = builtins.U16 && number <= uint64 System.UInt16.MaxValue)
                        || (typeId = builtins.U32 && number <= uint64 System.UInt32.MaxValue)
                        || typeId = builtins.USize)
                | MirStringConstant _ -> typeId = builtins.StringView && value.Type = typeId
                | MirBooleanConstant _ -> typeId = builtins.Bool && value.Type = typeId
                | _ -> false

            let invalidOpaqueMetadata =
                let ordinarySignatures =
                    body.Functions
                    |> List.map (fun function' ->
                        function'.FunctionId,
                        (function'.Parameters |> List.map _.Mode,
                         function'.Parameters |> List.map _.Type,
                         function'.ResultType,
                         function'.FailureType))
                    |> Map.ofList

                opaqueTypes.Count <> body.OpaqueInterfaces.Length
                || (body.OpaqueInterfaces
                    |> List.exists (fun opaque ->
                        match
                            Map.tryFind opaque.InterfaceId interfacesById,
                            Map.tryFind opaque.FunctionId ordinarySignatures
                        with
                        | Some interface', Some(_, _, resultType, _) ->
                            opaque.InterfaceArguments.Length <> interface'.Parameters.Length
                            || not interface'.AssociatedTypes.IsEmpty
                            || not interface'.AssociatedConsts.IsEmpty
                            || not interface'.AssociatedRelations.IsEmpty
                            || (opaque.InterfaceArguments |> List.exists (validTypes.Contains >> not))
                            || not (validTypes.Contains opaque.ImplementerTypeId)
                            || opaque.ImplementerTypeId = opaque.TypeId
                            || isMustDrop Set.empty opaque.ImplementerTypeId
                            || (Map.tryFind opaque.ImplementerTypeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _
                                    | MirList _ -> true
                                    | _ -> false))
                            || resultType <> opaque.TypeId
                            || not (
                                body.Conformances
                                |> List.exists (fun conformance ->
                                    conformance.TargetTypeId = opaque.ImplementerTypeId
                                    && conformance.InterfaceId = opaque.InterfaceId
                                    && conformance.InterfaceArguments = opaque.InterfaceArguments)
                            )
                        | _ -> true))

            let rec opaquePacks (value: MirValue) =
                let many values = values |> List.collect opaquePacks

                match value.Kind with
                | MirOpaquePack(_, nested) -> value.Type :: opaquePacks nested
                | MirErasedPack(_, _, nested) -> opaquePacks nested
                | MirCall(_, values)
                | MirInterfaceCall(_, _, _, values)
                | MirSumCase(_, _, values) -> many values
                | MirTransfer(_, _, nested)
                | MirPass(_, _, _, _, nested)
                | MirUnary(_, nested)
                | MirField(nested, _)
                | MirCaseTest(nested, _)
                | MirCasePayload(nested, _, _) -> opaquePacks nested
                | MirBinary(left, _, right) -> opaquePacks left @ opaquePacks right
                | MirProduct(_, fields) -> fields |> List.collect (snd >> opaquePacks)
                | MirFixedArrayValue values -> many values
                | MirFixedArrayRepeat(value, _) -> opaquePacks value
                | _ -> []

            let invalidOpaquePackOrigins =
                let empty value = opaquePacks value |> List.isEmpty

                let validTerminator functionId =
                    let ownsOpaque =
                        body.OpaqueInterfaces
                        |> List.exists (fun opaque -> opaque.FunctionId = functionId)

                    function
                    | Some(MirReturn({ Kind = MirOpaquePack _ } as value)) ->
                        opaquePacks value = [ value.Type ]
                        && (body.OpaqueInterfaces
                            |> List.exists (fun opaque -> opaque.TypeId = value.Type && opaque.FunctionId = functionId))
                    | Some(MirReturn value) -> not ownsOpaque && empty value
                    | Some(MirFail value)
                    | Some(MirTryResult(value, _, _, _, _))
                    | Some(MirBranch(value, _, _)) -> empty value
                    | Some(MirInvoke(_, values, _, _))
                    | Some(MirInvokeNoPanic(_, values, _))
                    | Some(MirInvokePanic(_, values, _, _))
                    | Some(MirInvokeFailurePanic(_, values, _, _, _))
                    | Some(MirInterfaceInvoke(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokePanic(_, _, _, values, _, _))
                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _))
                    | Some(MirBoxCreate(_, _, values, _, _))
                    | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> values |> List.forall empty
                    | Some(MirListReserve(receiver, additional, _, _))
                    | Some(MirSystemListReserve(receiver, additional, _, _))
                    | Some(MirSmallListAdd(receiver, additional, _, _)) -> empty receiver && empty additional
                    | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                        empty receiver && empty index && empty value
                    | _ -> true

                let validBlock functionId (block: MirBlock) =
                    let packed =
                        block.Instructions
                        |> List.indexed
                        |> List.choose (fun (index, instruction) ->
                            match instruction with
                            | MirStoreLocal(local, value) when not (empty value) -> Some(index, local, value)
                            | MirStoreField(_, _, value) when not (empty value) ->
                                Some(index, LocalId.create -1, value)
                            | MirEvaluate value when not (empty value) -> Some(index, LocalId.create -1, value)
                            | _ -> None)

                    match packed with
                    | [] ->
                        (block.Instructions
                         |> List.forall (function
                             | MirStoreLocal(_, value)
                             | MirStoreField(_, _, value)
                             | MirEvaluate value -> empty value
                             | _ -> true))
                        && validTerminator functionId block.Terminator
                    | [ index, local, ({ Kind = MirOpaquePack _ } as value) ] ->
                        index > 0
                        && (match block.Instructions[index - 1] with
                            | MirDeclareLocal(declared, false, typeId) -> declared = local && typeId = value.Type
                            | _ -> false)
                        && (block.Instructions
                            |> List.skip (index + 1)
                            |> List.forall (function
                                | MirRunCleanups _ -> true
                                | _ -> false))
                        && (match block.Terminator with
                            | Some(MirReturn { Kind = MirLoadLocal returned
                                               Type = typeId }) ->
                                returned = local
                                && typeId = value.Type
                                && (body.OpaqueInterfaces
                                    |> List.exists (fun opaque ->
                                        opaque.TypeId = value.Type && opaque.FunctionId = functionId))
                            | _ -> false)
                    | _ -> false

                (effectiveFunctions
                 |> List.exists (fun function' ->
                     (function'.Blocks |> List.exists (validBlock function'.FunctionId >> not))
                     || (body.OpaqueInterfaces
                         |> List.exists (fun opaque ->
                             function'.ResultType = opaque.TypeId
                             && function'.FunctionId <> opaque.FunctionId))))
                || (body.OpaqueInterfaces
                    |> List.exists (fun opaque ->
                        effectiveFunctions
                        |> List.tryFind (fun function' -> function'.FunctionId = opaque.FunctionId)
                        |> Option.exists (fun owner ->
                            owner.Blocks
                            |> List.collect _.Instructions
                            |> List.exists (function
                                | MirStoreLocal(_, { Kind = MirOpaquePack _ }) -> true
                                | _ -> false)
                            |> not
                            && (owner.Blocks
                                |> List.exists (fun block ->
                                    match block.Terminator with
                                    | Some(MirReturn { Kind = MirOpaquePack _ }) -> true
                                    | _ -> false)
                                |> not))))

            let opaqueIds = body.OpaqueInterfaces |> List.map _.TypeId |> Set.ofList

            let invalidOpaqueTypePositions =
                (effectiveTypes
                 |> List.exists (fun definition ->
                     (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                     |> List.exists (fun field -> opaqueIds.Contains field.Type)))
                || (effectiveFunctions
                    |> List.exists (fun function' ->
                        (function'.Parameters
                         |> List.exists (fun parameter -> opaqueIds.Contains parameter.Type))
                        || (function'.FailureType |> Option.exists opaqueIds.Contains)))
                || (body.TypeApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))
                || (body.FunctionApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists opaqueIds.Contains))

            let erasedByType =
                body.ErasedInterfaces
                |> List.map (fun erased -> erased.TypeId, erased)
                |> Map.ofList

            let erasedIds = body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

            let erasedApplications =
                body.TypeApplications
                |> List.map (fun application -> application.TypeId, application)
                |> Map.ofList

            let rec containsInterfaceSelf selfType visiting typeId =
                if typeId = selfType then
                    true
                elif Set.contains typeId visiting then
                    false
                else
                    Map.tryFind typeId erasedApplications
                    |> Option.exists (fun application ->
                        application.Arguments
                        |> List.exists (containsInterfaceSelf selfType (Set.add typeId visiting)))

            let invalidErasedMetadata =
                erasedByType.Count <> body.ErasedInterfaces.Length
                || (effectiveTypes
                    |> List.filter (fun definition ->
                        match definition.Kind with
                        | MirErasedInterface _ -> true
                        | _ -> false)
                    |> List.map _.TypeId
                    |> Set.ofList)
                   <> erasedIds
                || (body.ErasedInterfaces
                    |> List.exists (fun erased ->
                        match
                            Map.tryFind erased.TypeId typeDefinitions, Map.tryFind erased.InterfaceId interfacesById
                        with
                        | Some definition, Some interface' ->
                            definition.Kind <> MirErasedInterface erased.InterfaceId
                            || not definition.Fields.IsEmpty
                            || not definition.Cases.IsEmpty
                            || erased.InterfaceArguments.Length <> interface'.Parameters.Length
                            || not erased.InterfaceArguments.IsEmpty
                            || not interface'.Parameters.IsEmpty
                            || not interface'.Constraints.IsEmpty
                            || not interface'.AssociatedTypes.IsEmpty
                            || not interface'.AssociatedConsts.IsEmpty
                            || not interface'.AssociatedRelations.IsEmpty
                            || interface'.Methods.Length <> 1
                            || (interface'.Methods
                                |> List.exists (fun method' ->
                                    not method'.Parameters.IsEmpty
                                    || method'.FailureType.IsSome
                                    || not method'.Pure
                                    || not method'.NoAlloc
                                    || not method'.NoPanic
                                    || not method'.NoTrap
                                    || method'.ParameterModes.IsEmpty
                                    || method'.ParameterModes.Head <> Look
                                    || method'.ParameterTypes.Head <> interface'.SelfTypeId
                                    || containsInterfaceSelf interface'.SelfTypeId Set.empty method'.ResultType
                                    || (method'.ParameterTypes.Tail
                                        |> List.exists (containsInterfaceSelf interface'.SelfTypeId Set.empty))))
                        | _ -> true))

            let invalidErasedTypePositions =
                not (Set.intersect erasedIds opaqueIds).IsEmpty
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> erasedIds.Contains field.Type)))
                || (effectiveFunctions
                    |> List.exists (fun function' ->
                        erasedIds.Contains function'.ResultType
                        || (function'.FailureType |> Option.exists erasedIds.Contains)
                        || (function'.Parameters
                            |> List.exists (fun parameter ->
                                erasedIds.Contains parameter.Type && parameter.Mode <> Look))))
                || (body.TypeApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))
                || (body.FunctionApplications
                    |> List.exists (fun application -> application.Arguments |> List.exists erasedIds.Contains))

            let hiddenIds = Set.union opaqueIds erasedIds

            let rec containsHidden visiting typeId =
                hiddenIds.Contains typeId
                || (not (Set.contains typeId visiting)
                    && (Map.tryFind typeId erasedApplications
                        |> Option.exists (fun application ->
                            application.Arguments |> List.exists (containsHidden (Set.add typeId visiting)))))

            let invalidHiddenInterfaceMetadata =
                (body.Interfaces
                 |> List.exists (fun interface' ->
                     (interface'.Constraints
                      |> List.exists (fun constraint' ->
                          containsHidden Set.empty constraint'.Subject
                          || (constraint'.Arguments |> List.exists (containsHidden Set.empty))))
                     || (interface'.AssociatedTypes
                         |> List.exists (snd >> Option.exists (containsHidden Set.empty)))
                     || (interface'.AssociatedConsts
                         |> List.exists (fun (typeId, value) ->
                             containsHidden Set.empty typeId
                             || (value
                                 |> Option.exists (fun expression -> containsHidden Set.empty expression.Type))))
                     || (interface'.Methods
                         |> List.exists (fun method' ->
                             (method'.ParameterTypes |> List.exists (containsHidden Set.empty))
                             || containsHidden Set.empty method'.ResultType
                             || (method'.FailureType |> Option.exists (containsHidden Set.empty))))))
                || (body.Conformances
                    |> List.exists (fun conformance ->
                        containsHidden Set.empty conformance.TargetTypeId
                        || (conformance.InterfaceArguments |> List.exists (containsHidden Set.empty))
                        || (conformance.AssociatedTypes |> List.exists (containsHidden Set.empty))
                        || (conformance.AssociatedConsts
                            |> List.exists (fun expression -> containsHidden Set.empty expression.Type))))

            let rec validErasedPackExpression allowPack (value: MirValue) =
                let rec argument (value: MirValue) =
                    match value.Kind with
                    | MirPass(_, Look, false, None, ({ Kind = MirErasedPack _ } as packed)) ->
                        validErasedPackExpression true packed
                    | _ -> noErasedPack value

                and noErasedPack (value: MirValue) =
                    match value.Kind with
                    | MirErasedPack _ -> false
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values)
                    | MirSumCase(_, _, values) -> values |> List.forall argument
                    | MirTransfer(_, _, nested)
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> noErasedPack nested
                    | MirBinary(left, _, right) -> noErasedPack left && noErasedPack right
                    | MirProduct(_, fields) -> fields |> List.forall (snd >> noErasedPack)
                    | MirFixedArrayValue values -> values |> List.forall noErasedPack
                    | MirFixedArrayRepeat(value, _) -> noErasedPack value
                    | _ -> true

                match value.Kind with
                | MirErasedPack(implementer, interfaceId, { Kind = MirLoadLocal _ }) when allowPack ->
                    Map.tryFind value.Type erasedByType
                    |> Option.exists (fun erased ->
                        erased.InterfaceId = interfaceId
                        && (body.Conformances
                            |> List.exists (fun conformance ->
                                conformance.TargetTypeId = implementer
                                && conformance.InterfaceId = interfaceId
                                && conformance.InterfaceArguments = erased.InterfaceArguments)))
                | _ -> noErasedPack value

            let invalidErasedPackOrigins =
                let arguments (values: MirValue list) =
                    values
                    |> List.forall (fun (value: MirValue) ->
                        match value.Kind with
                        | MirPass(_, Look, false, None, ({ Kind = MirErasedPack _ } as packed)) ->
                            validErasedPackExpression true packed
                        | _ -> validErasedPackExpression false value)

                effectiveFunctions
                |> List.exists (fun function' ->
                    function'.Blocks
                    |> List.exists (fun block ->
                        (block.Instructions
                         |> List.exists (function
                             | MirStoreLocal(_, value)
                             | MirStoreField(_, _, value)
                             | MirEvaluate value -> not (validErasedPackExpression false value)
                             | _ -> false))
                        || (match block.Terminator with
                            | Some(MirReturn value)
                            | Some(MirFail value)
                            | Some(MirTryResult(value, _, _, _, _))
                            | Some(MirBranch(value, _, _)) -> not (validErasedPackExpression false value)
                            | Some(MirInvoke(_, values, _, _))
                            | Some(MirInvokeNoPanic(_, values, _))
                            | Some(MirInvokePanic(_, values, _, _))
                            | Some(MirInvokeFailurePanic(_, values, _, _, _))
                            | Some(MirInterfaceInvoke(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokePanic(_, _, _, values, _, _))
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, values, _, _, _))
                            | Some(MirBoxCreate(_, _, values, _, _))
                            | Some(MirSystemBoxAllocate(_, _, values, _, _)) -> not (arguments values)
                            | Some(MirListReserve(receiver, additional, _, _))
                            | Some(MirSystemListReserve(receiver, additional, _, _))
                            | Some(MirSmallListAdd(receiver, additional, _, _)) ->
                                not (arguments [ receiver; additional ])
                            | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                not (arguments [ receiver; index; value ])
                            | _ -> false)))

            let invalidInterfaceMetadata =
                let runtimeInterfaceIds =
                    body.ErasedInterfaces |> List.map _.InterfaceId |> Set.ofList

                let effectiveMethodRelations selected method' =
                    RelationDescriptor.instantiateAssociated selected method'.RelationApplications method'.Relations
                    |> Result.toOption

                let validRelationApplication
                    (method': MirInterfaceMethod)
                    (application: AssociatedRelationApplication)
                    =
                    let offset = if method'.HasReceiver then 1 else 0

                    let valid place =
                        let rootType =
                            match place.Root with
                            | ReceiverRoot when method'.HasReceiver -> List.tryHead method'.ParameterTypes
                            | ParameterRoot index when index >= 0 ->
                                List.tryItem (index + offset) method'.ParameterTypes
                            | ResultRoot -> Some method'.ResultType
                            | _ -> None

                        rootType |> Option.exists (fun typeId -> validBoundaryPath typeId place.Path)

                    valid application.Target && valid application.Source

                let validAssociatedDescriptor descriptor =
                    RelationDescriptor.validateSignature true [ Change ] descriptor |> List.isEmpty
                    && (descriptor
                        |> RelationDescriptor.relations
                        |> List.collect RelationDescriptor.places
                        |> List.forall (fun place ->
                            match place.Root with
                            | ResultRoot
                            | ReceiverRoot -> true
                            | ParameterRoot _ -> false))

                (effectiveFunctions
                 |> List.exists (fun function' ->
                     RelationDescriptor.validateSignature
                         function'.HasReceiver
                         (function'.Parameters |> List.map _.Mode)
                         function'.Relations
                     |> List.isEmpty
                     |> not
                     || not (
                         validBoundaryDescriptor
                             function'.HasReceiver
                             (function'.Parameters |> List.map _.Type)
                             function'.ResultType
                             function'.Relations
                     )))
                || ((expectedPhase = Specialized
                     || expectedPhase = Primitive
                     || expectedPhase = CodegenReady)
                    && (not body.OpaqueInterfaces.IsEmpty
                        || (body.Interfaces
                            |> List.exists (fun interface' -> not (runtimeInterfaceIds.Contains interface'.InterfaceId)))
                        || (body.Conformances
                            |> List.exists (fun conformance ->
                                not (runtimeInterfaceIds.Contains conformance.InterfaceId)))))
                || interfaceIds.Count <> body.Interfaces.Length
                || conformanceIds.Count <> body.Conformances.Length
                || (body.Conformances
                    |> List.map (fun conformance ->
                        conformance.TargetTypeId, conformance.InterfaceId, conformance.InterfaceArguments)
                    |> Set.ofList
                    |> Set.count)
                   <> body.Conformances.Length
                || interfaceMethods.Count
                   <> (body.Interfaces |> List.sumBy (fun interface' -> interface'.Methods.Length))
                || (body.Interfaces
                    |> List.exists (fun interface' ->
                        interface'.AssociatedRelations.Length
                        <> (interface'.AssociatedRelations |> List.map fst |> Set.ofList |> Set.count)
                        || (interface'.AssociatedRelations
                            |> List.exists (fun (_, value) ->
                                match value with
                                | ExactRelation descriptor -> not (RelationDescriptor.isAssociatedPreset descriptor)
                                | ForwardedRelation -> false))
                        || (not interface'.Parameters.IsEmpty
                            && not (
                                interface'.Parameters.Length = 1
                                && interface'.Constraints.IsEmpty
                                && interface'.AssociatedTypes.IsEmpty
                                && interface'.AssociatedConsts.IsEmpty
                                && interface'.AssociatedRelations.IsEmpty
                                && interface'.Methods.Length = 1
                                && interface'.Methods.Head.Parameters.IsEmpty
                                && interface'.Methods.Head.ParameterTypes = [ interface'.Parameters.Head.TypeId ]
                                && interface'.Methods.Head.FailureType.IsNone
                                && not interface'.Methods.Head.HasDefault
                                && (if interface'.FailureConversion then
                                        interface'.Methods.Head.ParameterModes = [ Look ]
                                        && interface'.Methods.Head.ResultType = interface'.SelfTypeId
                                    else
                                        not interface'.Methods.Head.HasReceiver
                                        && interface'.Methods.Head.ParameterModes = [ Take ]
                                        && interface'.Methods.Head.ResultType = builtins.Unit)
                            ))
                        || (interface'.Constraints
                            |> List.exists (fun constraint' ->
                                constraint'.Subject <> interface'.SelfTypeId
                                || not (interfaceIds.Contains constraint'.InterfaceId)
                                || (constraint'.Arguments |> List.exists (validTypes.Contains >> not))))
                        || (interface'.AssociatedTypes
                            |> List.exists (fun (identity, defaultType) ->
                                not (validTypes.Contains identity)
                                || defaultType |> Option.exists (validTypes.Contains >> not)))
                        || (interface'.AssociatedConsts
                            |> List.exists (fun (typeId, value) ->
                                not (validTypes.Contains typeId)
                                || value |> Option.exists (primitiveConst typeId >> not)))
                        || (interface'.Methods
                            |> List.exists (fun method' ->
                                not method'.Parameters.IsEmpty
                                || method'.HasDefault
                                || method'.ParameterNames.Length <> method'.ParameterTypes.Length
                                || method'.ParameterRoles.Length <> method'.ParameterTypes.Length
                                || method'.ParameterModes.Length <> method'.ParameterTypes.Length
                                || (let required =
                                        if method'.FailureType.IsSome then
                                            List.zip method'.ParameterModes method'.ParameterTypes
                                            |> List.indexed
                                            |> List.choose (fun (index, (mode, typeId)) ->
                                                if mode = Take && not (dispositionCopy Set.empty typeId) then
                                                    Some index
                                                else
                                                    None)
                                        else
                                            []

                                    method'.TakeFailureDispositions |> List.map fst <> required
                                    || method'.TakeFailureDispositions
                                       |> List.exists (fun (_, values) ->
                                           values.IsEmpty
                                           || values <> (values |> List.distinct |> List.sort)
                                           || values
                                              |> List.exists (function
                                                  | Returned -> false
                                                  | Transferred typeId -> not (validTypes.Contains typeId)
                                                  | Discharged target ->
                                                      directTakeDisposition target <> Some(Discharged target)
                                                  | Committed target ->
                                                      directTakeDisposition target <> Some(Committed target))))
                                || method'.RelationApplications.Length
                                   <> (method'.RelationApplications |> List.map _.Name |> Set.ofList |> Set.count)
                                || (RelationDescriptor.validateSignature
                                        method'.HasReceiver
                                        method'.ParameterModes
                                        method'.Relations
                                    |> List.isEmpty
                                    |> not)
                                || not (
                                    validBoundaryDescriptor
                                        method'.HasReceiver
                                        method'.ParameterTypes
                                        method'.ResultType
                                        method'.Relations
                                )
                                || (method'.RelationApplications
                                    |> List.exists (validRelationApplication method' >> not))
                                || (effectiveMethodRelations interface'.AssociatedRelations method'
                                    |> Option.forall (fun relations ->
                                        not (
                                            RelationDescriptor.validateSignature
                                                method'.HasReceiver
                                                method'.ParameterModes
                                                relations
                                            |> List.isEmpty
                                        )
                                        || not (
                                            validBoundaryDescriptor
                                                method'.HasReceiver
                                                method'.ParameterTypes
                                                method'.ResultType
                                                relations
                                        )))
                                || (method'.Pure && not method'.NoAlloc)
                                || (method'.NoPanic && not method'.NoAlloc)
                                || method'.NoPanic <> method'.NoTrap
                                || (List.zip method'.ParameterRoles method'.ParameterModes
                                    |> List.exists (fun (role, mode) -> role <> Ordinary && mode <> Look))
                                || not (validTypes.Contains method'.ResultType)
                                || method'.ResultType = builtins.Allocator
                                || method'.FailureType
                                   |> Option.exists (fun typeId ->
                                       not (validTypes.Contains typeId)
                                       || typeId = builtins.Allocator
                                       || (Map.tryFind typeId typeDefinitions
                                           |> Option.exists (fun definition ->
                                               match definition.Kind with
                                               | MirBox _
                                               | MirList _ -> true
                                               | _ -> false)))
                                || List.zip3 method'.ParameterTypes method'.ParameterRoles method'.ParameterModes
                                   |> List.exists (fun (typeId, role, mode) ->
                                       (typeId = builtins.Allocator && (role = UsingCapability || mode <> Look))
                                       || (mode <> Take
                                           && (Map.tryFind typeId typeDefinitions
                                               |> Option.exists (fun definition ->
                                                   match definition.Kind with
                                                   | MirBox _
                                                   | MirList _ -> true
                                                   | _ -> false))))
                                || (method'.ParameterTypes |> List.exists (validTypes.Contains >> not))))))
                || (body.Conformances
                    |> List.exists (fun conformance ->
                        match Map.tryFind conformance.InterfaceId interfacesById with
                        | None -> true
                        | Some interface' ->
                            let slots = conformance.MethodBindings |> List.map fst

                            let substitution =
                                (List.zip (interface'.Parameters |> List.map _.TypeId) conformance.InterfaceArguments)
                                @ (List.zip (interface'.AssociatedTypes |> List.map fst) conformance.AssociatedTypes)
                                |> Map.ofList
                                |> Map.add interface'.SelfTypeId conformance.TargetTypeId

                            not (validTypes.Contains conformance.TargetTypeId)
                            || conformance.InterfaceArguments.Length <> interface'.Parameters.Length
                            || List.contains builtins.Allocator conformance.InterfaceArguments
                            || (conformance.InterfaceArguments |> List.exists (validTypes.Contains >> not))
                            || conformance.AssociatedTypes.Length <> interface'.AssociatedTypes.Length
                            || conformance.AssociatedConsts.Length <> interface'.AssociatedConsts.Length
                            || conformance.AssociatedRelations.Length <> interface'.AssociatedRelations.Length
                            || (conformance.AssociatedRelations |> List.map fst)
                               <> (interface'.AssociatedRelations |> List.map fst)
                            || (conformance.AssociatedRelations
                                |> List.exists (fun (_, value) ->
                                    match value with
                                    | ExactRelation descriptor -> not (validAssociatedDescriptor descriptor)
                                    | ForwardedRelation -> false))
                            || slots.Length <> interface'.Methods.Length
                            || (slots |> Set.ofList)
                               <> (interface'.Methods |> List.map _.FunctionId |> Set.ofList)
                            || (conformance.AssociatedTypes |> List.exists (validTypes.Contains >> not))
                            || (interface'.Constraints
                                |> List.exists (fun prerequisite ->
                                    let subject = substituteType substitution prerequisite.Subject
                                    let arguments = prerequisite.Arguments |> List.map (substituteType substitution)

                                    body.Conformances
                                    |> List.exists (fun candidate ->
                                        candidate.TargetTypeId = subject
                                        && candidate.InterfaceId = prerequisite.InterfaceId
                                        && candidate.InterfaceArguments = arguments)
                                    |> not))
                            || (conformance.AssociatedConsts
                                |> List.exists (fun value ->
                                    not (validTypes.Contains value.Type) || not (primitiveConst value.Type value)))
                            || (conformance.MethodBindings
                                |> List.exists (fun (slot, target) ->
                                    match Map.tryFind slot interfaceMethods with
                                    | Some(interfaceId, _, method') when interfaceId = conformance.InterfaceId ->
                                        Map.tryFind target functionRoles <> Some method'.ParameterRoles
                                        || Map.tryFind target functionDispositions
                                           <> Some(
                                               method'.TakeFailureDispositions
                                               |> List.map (fun (index, values) ->
                                                   index,
                                                   values
                                                   |> List.map (function
                                                       | Transferred typeId ->
                                                           Transferred(substituteType substitution typeId)
                                                       | value -> value))
                                           )
                                        || (effectiveMethodRelations conformance.AssociatedRelations method'
                                            |> Option.bind (fun expected ->
                                                match Map.tryFind target functionsById with
                                                | Some targetFunction when
                                                    method'.HasReceiver && not targetFunction.HasReceiver
                                                    ->
                                                    RelationDescriptor.receiverAsFirstParameter expected
                                                    |> Result.toOption
                                                | _ -> Some expected)
                                            |> Option.forall (fun expected ->
                                                Map.tryFind target functionRelations
                                                |> Option.exists (RelationDescriptor.refines expected)
                                                |> not))
                                        || ((method'.Pure || method'.NoAlloc)
                                            && not (effectFunctionSafe Set.empty target))
                                        || ((method'.NoPanic || method'.NoTrap)
                                            && not (cleanupFunctionSafe Set.empty target))
                                        || (match Map.tryFind target signatures with
                                            | Some(modes, parameters, result, failure) ->
                                                let expectedFailure =
                                                    method'.FailureType |> Option.map (substituteType substitution)

                                                modes <> method'.ParameterModes
                                                || parameters
                                                   <> (method'.ParameterTypes
                                                       |> List.map (substituteType substitution))
                                                || result <> substituteType substitution method'.ResultType
                                                || (failure <> expectedFailure
                                                    && not (
                                                        failure.IsNone
                                                        && expectedFailure
                                                           |> Option.exists (fun typeId ->
                                                               Map.tryFind typeId typeDefinitions
                                                               |> Option.exists (fun definition ->
                                                                   definition.Name = "Never"
                                                                   && definition.Kind = MirUnion
                                                                   && definition.Cases.IsEmpty))
                                                    ))
                                            | None -> true)
                                    | _ -> true))))

            let rec hasValueCycle visiting typeId =
                if Set.contains typeId visiting then
                    true
                else
                    match Map.tryFind typeId typeDefinitions with
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        hasValueCycle (Set.add typeId visiting) array.ElementTypeId
                    | None -> false
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> hasValueCycle (Set.add typeId visiting) field.Type)

            let rec containsBox visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ } -> true
                    | Some { Kind = MirSmallList(payload, _, _) } -> containsBox (Set.add typeId visiting) payload
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> containsBox (Set.add typeId visiting) field.Type)
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        array.Length <> 0UL && containsBox (Set.add typeId visiting) array.ElementTypeId
                    | None -> false

            let directContainer typeId =
                Map.tryFind typeId typeDefinitions
                |> Option.exists (fun definition ->
                    match definition.Kind with
                    | MirList _
                    | MirOwnedArray _
                    | MirSmallList _ -> true
                    | _ -> false)

            let rec ownsStorage visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId typeDefinitions with
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ } -> true
                    | Some { Kind = MirSmallList(payload, _, _) } -> ownsStorage (Set.add typeId visiting) payload
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> ownsStorage (Set.add typeId visiting) field.Type)
                    | None when fixedArrays.ContainsKey typeId ->
                        let array = fixedArrays[typeId]
                        array.Length <> 0UL && ownsStorage (Set.add typeId visiting) array.ElementTypeId
                    | None -> false

            if invalidTransferPlacement then
                Error "MIR056 invalid storage transfer placement"
            elif invalidTakeDispositions then
                Error "MIR057 invalid fallible Take disposition"
            elif invalidGenericMetadata then
                Error "MIR030 invalid generic application metadata"
            elif
                effectiveFunctions
                |> List.exists (fun function' ->
                    (function'.Pure && not function'.NoAlloc)
                    || ((function'.Pure || function'.NoAlloc)
                        && not (effectFunctionSafe Set.empty function'.FunctionId)))
            then
                let function' =
                    effectiveFunctions
                    |> List.find (fun function' ->
                        (function'.Pure && not function'.NoAlloc)
                        || ((function'.Pure || function'.NoAlloc)
                            && not (effectFunctionSafe Set.empty function'.FunctionId)))

                Error $"MIR059 function #{FunctionId.value function'.FunctionId} exceeds declared effect ceiling"
            elif
                typeDefinitions.Count <> effectiveTypes.Length
                || fixedArrays.Count <> body.FixedArrays.Length
                || (body.FixedArrays
                    |> List.map (fun array -> array.ElementTypeId, array.Length)
                    |> Set.ofList
                    |> Set.count)
                   <> body.FixedArrays.Length
                || (body.FixedArrays
                    |> List.exists (fun array ->
                        array.TypeId = array.ElementTypeId
                        || typeDefinitions.ContainsKey array.TypeId
                        || not (validTypes.Contains array.ElementTypeId)
                        || hasValueCycle Set.empty array.TypeId))
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        definition.TypeId = builtins.I32
                        || definition.TypeId = builtins.U8
                        || definition.TypeId = builtins.USize
                        || definition.TypeId = builtins.Bool
                        || definition.TypeId = builtins.Unit
                        || definition.TypeId = builtins.StringView
                        || definition.TypeId = builtins.Allocator
                        || definition.TypeId = builtins.Box
                        || definition.TypeId = builtins.AllocError
                        || definition.TypeId = builtins.View
                        || definition.TypeId = builtins.MutView
                        || definition.TypeId = builtins.Span
                        || definition.TypeId = builtins.MutableSpan
                        || definition.TypeId = builtins.List
                        || definition.TypeId = builtins.SmallList
                        || definition.TypeId = builtins.SmallListIterator
                        || definition.TypeId = builtins.OwnedArray))
                || cases.Count
                   <> (effectiveTypes |> List.sumBy (fun definition -> definition.Cases.Length))
                || fields.Count
                   <> (effectiveTypes
                       |> List.sumBy (fun definition ->
                           definition.Fields.Length
                           + (definition.Cases |> List.sumBy (fun case -> case.Fields.Length))))
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field ->
                            not (validTypes.Contains field.Type) || field.Type = builtins.Allocator)))
                || (effectiveTypes
                    |> List.exists (fun definition ->
                        match definition.Kind with
                        | MirStruct
                        | MirViewStruct -> not definition.Cases.IsEmpty
                        | MirEnum ->
                            not definition.Fields.IsEmpty
                            || definition.Cases.IsEmpty
                            || (definition.Cases |> List.exists (fun case -> not case.Fields.IsEmpty))
                        | MirFlagsEnum -> true
                        | MirUnion -> not definition.Fields.IsEmpty
                        | MirOpaque representation ->
                            if definition.Name = "<SmallList.IntoIter>" then
                                not definition.Fields.IsEmpty
                                || not definition.Cases.IsEmpty
                                || not (validTypes.Contains representation)
                            else
                                definition.Fields.Length <> 1
                                || definition.Fields.Head.Type <> representation
                                || not definition.Cases.IsEmpty
                        | MirErasedInterface _ -> not definition.Fields.IsEmpty || not definition.Cases.IsEmpty
                        | MirBox payload ->
                            not definition.Fields.IsEmpty
                            || not definition.Cases.IsEmpty
                            || not (validTypes.Contains payload)
                            || payload = builtins.Allocator
                            || containsBox Set.empty payload
                        | MirList payload
                        | MirOwnedArray payload ->
                            not definition.Fields.IsEmpty
                            || not definition.Cases.IsEmpty
                            || not (validTypes.Contains payload)
                            || payload = builtins.Allocator
                        | MirSmallList(payload, storage, capacity) ->
                            not definition.Fields.IsEmpty
                            || not definition.Cases.IsEmpty
                            || capacity = 0UL
                            || not (validTypes.Contains payload)
                            || not (fixedArrays.ContainsKey storage)
                            || fixedArrays[storage].ElementTypeId <> payload
                            || fixedArrays[storage].Length <> capacity
                            || payload = builtins.Allocator
                        | MirView payload
                        | MirMutView payload
                        | MirSpan payload
                        | MirMutableSpan payload ->
                            not definition.Fields.IsEmpty
                            || not definition.Cases.IsEmpty
                            || not (validTypes.Contains payload)
                            || payload = builtins.Allocator))
                || (effectiveTypes
                    |> List.exists (fun definition -> hasValueCycle Set.empty definition.TypeId))
            then
                Error "MIR019 invalid type definitions"
            elif invalidHiddenInterfaceMetadata then
                Error "MIR060 hidden type in interface or conformance metadata"
            elif invalidSourceMetadata.IsSome then
                Error $"MIR064 invalid source map metadata: {invalidSourceMetadata.Value}"
            elif invalidInterfaceMetadata then
                Error $"MIR027 invalid interface or conformance identity in {expectedPhase}"
            elif invalidOpaqueMetadata then
                Error "MIR058 invalid opaque static metadata"
            elif invalidOpaquePackOrigins then
                Error "MIR058 invalid opaque static pack origin"
            elif invalidOpaqueTypePositions then
                Error "MIR058 invalid opaque static type position"
            elif invalidErasedMetadata then
                Error "MIR060 invalid erased interface metadata"
            elif invalidErasedPackOrigins then
                Error "MIR060 invalid erased interface pack origin"
            elif invalidErasedTypePositions then
                Error "MIR060 invalid erased interface type position"
            elif
                invalidCleanupRoles
                || signatures.Count <> effectiveFunctions.Length + body.ImportedFunctions.Length
                || bodyIds.Count <> effectiveFunctions.Length
                || (localIds |> Set.ofList |> Set.count) <> localIds.Length
                || not (signatures.ContainsKey body.MainFunctionId)
                || (body.RequireExecutableEntry
                    && (match
                            Map.tryFind body.MainFunctionId signatures, Map.tryFind body.MainFunctionId functionRoles
                        with
                        | Some([], [], result, None), Some [] when result = builtins.I32 -> false
                        | Some([ Look ], [ allocator ], result, None), Some [ StorageDestination ] when
                            allocator = builtins.Allocator && result = builtins.I32
                            ->
                            false
                        | _ -> true))
            then
                Error "MIR009 invalid function identity"
            else
                let verifyFunction (function': MirFunction) =
                    let parameterLocals = function'.Parameters |> List.map _.LocalId |> Set.ofList

                    let borrowedStorageParameters =
                        function'.Parameters
                        |> List.choose (fun parameter ->
                            if parameter.Mode = Take then
                                None
                            else
                                Some parameter.LocalId)
                        |> Set.ofList

                    let provenanceTypes =
                        (function'.Parameters
                         |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
                        @ (function'.Blocks
                           |> List.collect (fun block ->
                               block.Instructions
                               |> List.choose (function
                                   | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                                   | _ -> None)))
                        |> Map.ofList

                    let rec containsLoad (value: MirValue) =
                        let any values = values |> List.exists containsLoad

                        match value.Kind with
                        | MirLoadLocal local ->
                            Map.tryFind local provenanceTypes |> Option.exists (isMustDrop Set.empty)
                        | MirCall(_, values)
                        | MirInterfaceCall(_, _, _, values)
                        | MirSumCase(_, _, values) -> any values
                        | MirPass(_, _, _, _, value)
                        | MirUnary(_, value)
                        | MirField(value, _)
                        | MirCaseTest(value, _)
                        | MirCasePayload(value, _, _) -> containsLoad value
                        | MirBinary(left, _, right) -> containsLoad left || containsLoad right
                        | MirProduct(_, fields) -> fields |> List.exists (snd >> containsLoad)
                        | MirFixedArrayValue values -> values |> List.exists containsLoad
                        | MirFixedArrayRepeat(value, _) -> containsLoad value
                        | _ -> false

                    let validOwnedLocal local typeId =
                        let stores =
                            function'.Blocks
                            |> List.collect (fun block ->
                                block.Instructions
                                |> List.choose (fun instruction ->
                                    match instruction with
                                    | MirStoreLocal(stored, value) when stored = local -> Some value
                                    | _ -> None))

                        not stores.IsEmpty && stores |> List.forall (fun value -> value.Type = typeId)

                    let validProvenanceInstruction (block: MirBlock) index instruction =
                        match instruction with
                        | MirDeclareLocal(local, false, typeId) when
                            isMustDrop Set.empty typeId && validOwnedLocal local typeId
                            ->
                            true
                        | MirDeclareLocal(local, mutable', typeId) when isMustDrop Set.empty typeId ->
                            match
                                block.Instructions |> List.tryItem (index + 1),
                                block.Instructions |> List.tryItem (index + 2)
                            with
                            | Some(MirStoreLocal(stored, value)),
                              Some(MirRegisterCleanup(_, MirStaticCleanup(owner, ownerType, _))) ->
                                stored = local
                                && owner = local
                                && ownerType = typeId
                                && value.Type = typeId
                                && (not (containsLoad value)
                                    || match value.Kind with
                                       | MirUnary(MirListIntoIter, { Kind = MirTransfer(true, _, _) })
                                       | MirUnary(MirSmallListIntoIter, { Kind = MirTransfer(true, _, _) })
                                       | MirUnary(MirOwnedArrayFromList,
                                                  { Kind = MirPass(_, Take, true, _, { Kind = MirLoadLocal _ }) }) ->
                                           true
                                       | _ -> false)
                            | Some(MirStoreLocal(stored, value)), _ ->
                                not mutable'
                                && stored = local
                                && value.Type = typeId
                                && validTransferValue true value
                                && (block.Instructions
                                    |> List.skip (index + 2)
                                    |> List.forall (function
                                        | MirRunCleanups _ -> true
                                        | _ -> false))
                                && (match block.Terminator with
                                    | Some(MirReturn { Kind = MirLoadLocal returned }) -> returned = local
                                    | _ -> false)
                            | _ -> false
                        | MirDeclareLocal(_, _, typeId) when isMustDrop Set.empty typeId -> false
                        | _ -> true

                    let validMustDropProvenance =
                        expectedPhase = Primitive
                        || expectedPhase = CodegenReady
                        || (function'.Blocks
                            |> List.forall (fun block ->
                                block.Instructions
                                |> List.indexed
                                |> List.forall (fun (index, instruction) ->
                                    validProvenanceInstruction block index instruction)))

                    if
                        not validMustDropProvenance
                        || parameterLocals.Count <> function'.Parameters.Length
                        || (function'.Parameters
                            |> List.exists (fun parameter ->
                                not (validTypes.Contains parameter.Type)
                                || (parameter.Role <> Ordinary && parameter.Mode <> Look)
                                || (parameter.Type = builtins.Allocator
                                    && (parameter.Role = UsingCapability || parameter.Mode <> Look))
                                || (Map.tryFind parameter.Type typeDefinitions
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirBox _ -> parameter.Mode <> Take
                                        | _ -> false))))
                    then
                        Error "MIR025 invalid parameters"
                    elif
                        not (validTypes.Contains function'.ResultType)
                        || function'.ResultType = builtins.Allocator
                    then
                        Error "MIR010 invalid result type"
                    elif
                        function'.IsCleanup
                        && (function'.OwnerTypeId.IsNone
                            || function'.Parameters.Length <> 1
                            || function'.Parameters.Head.Mode <> Take
                            || function'.Parameters.Head.Type <> function'.OwnerTypeId.Value
                            || function'.ResultType <> builtins.Unit
                            || function'.FailureType.IsSome)
                    then
                        Error "MIR053 invalid cleanup function"
                    elif function'.IsCleanup && not (cleanupFunctionSafe Set.empty function'.FunctionId) then
                        Error "MIR054 effectful cleanup function"
                    elif
                        function'.FailureType
                        |> Option.exists (fun typeId ->
                            not (validTypes.Contains typeId)
                            || typeId = builtins.Allocator
                            || (Map.tryFind typeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _
                                    | MirList _ -> true
                                    | _ -> false)))
                    then
                        Error "MIR036 invalid failure type"
                    elif function'.Blocks.IsEmpty then
                        Error "MIR011 function has no basic block"
                    else
                        let ids =
                            function'.Blocks |> List.map (fun block -> BlockId.value block.Id) |> Set.ofList

                        let declarations =
                            function'.Blocks
                            |> List.collect (fun block ->
                                block.Instructions
                                |> List.choose (function
                                    | MirDeclareLocal(local, mutable', type') -> Some(local, mutable', type')
                                    | _ -> None))

                        let localEntries =
                            (function'.Parameters
                             |> List.map (fun parameter -> parameter.LocalId, parameter.Mode = Change, parameter.Type))
                            @ declarations

                        let locals =
                            localEntries |> List.map (fun (local, _, type') -> local, type') |> Map.ofList

                        let mutableLocals =
                            localEntries
                            |> List.choose (fun (local, mutable', _) -> if mutable' then Some local else None)
                            |> Set.ofList

                        if
                            ids.Count <> function'.Blocks.Length
                            || locals.Count <> localEntries.Length
                            || (declarations
                                |> List.exists (fun (_, _, type') ->
                                    not (validTypes.Contains type') || type' = builtins.Allocator))
                        then
                            Error "MIR012 duplicate block identity"
                        else
                            let boundaryProblem, _ =
                                verifyBoundaryLoans
                                    builtins
                                    typeDefinitions
                                    fixedArrays
                                    functionsById
                                    (body.ImportedFunctions
                                     |> List.map (fun imported -> imported.FunctionId, imported)
                                     |> Map.ofList)
                                    interfaceMethods
                                    body.Conformances
                                    mutableLocals
                                    function'

                            let mutable problem = boundaryProblem

                            let blocks =
                                function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                            let rec validCleanupValue (value: MirValue) =
                                (value.Type = builtins.I32
                                 || value.Type = builtins.I64
                                 || value.Type = builtins.U8
                                 || value.Type = builtins.U16
                                 || value.Type = builtins.U32
                                 || value.Type = builtins.USize
                                 || value.Type = builtins.Bool)
                                && (match value.Kind with
                                    | MirInt32Constant _
                                    | MirInt64Constant _
                                    | MirUnsignedConstant _
                                    | MirBooleanConstant _
                                    | MirLoadLocal _ -> true
                                    | _ -> false)

                            let validStaticCleanupInstruction =
                                function
                                | MirEvaluate value ->
                                    match value.Kind with
                                    | MirCall(target, [ argument ]) when
                                        value.Type = builtins.Unit
                                        && ((Map.tryFind target functionsById |> Option.exists _.IsCleanup)
                                            || importedCleanup argument.Type target)
                                        ->
                                        match argument.Kind with
                                        | MirPass(0, Take, true, None, passed) ->
                                            match passed.Kind with
                                            | MirLoadLocal owner when argument.Type = passed.Type ->
                                                Map.tryFind owner locals = Some passed.Type
                                                && ((Map.tryFind target functionsById
                                                     |> Option.exists (fun cleanup ->
                                                         cleanup.IsCleanup
                                                         && cleanup.OwnerTypeId = Some passed.Type
                                                         && cleanup.Parameters.Length = 1
                                                         && cleanup.Parameters.Head.Mode = Take
                                                         && cleanup.Parameters.Head.Type = passed.Type
                                                         && cleanup.ResultType = builtins.Unit
                                                         && cleanup.FailureType.IsNone))
                                                    || importedCleanup passed.Type target)
                                            | _ -> false
                                        | _ -> false
                                    | MirCall(target, arguments) when value.Type = builtins.Unit ->
                                        Map.tryFind target functionsById
                                        |> Option.exists (fun deferred ->
                                            not deferred.IsCleanup
                                            && deferred.ResultType = builtins.Unit
                                            && deferred.FailureType.IsNone
                                            && cleanupFunctionSafe Set.empty target
                                            && deferred.Parameters.Length = arguments.Length
                                            && (List.zip deferred.Parameters arguments
                                                |> List.forall (fun (parameter, argument) ->
                                                    match argument.Kind with
                                                    | MirPass(_, mode, retires, None, { Kind = MirLoadLocal local }) ->
                                                        mode = parameter.Mode
                                                        && retires = (mode = Take)
                                                        && argument.Type = parameter.Type
                                                        && Map.tryFind local locals = Some parameter.Type
                                                    | _ -> false)))
                                    | _ -> false
                                | _ -> false

                            let panicContinuation target =
                                Map.tryFind target blocks
                                |> Option.exists (fun block ->
                                    block.Terminator = Some MirPanic
                                    && (if expectedPhase = Primitive || expectedPhase = CodegenReady then
                                            block.Instructions
                                            |> List.forall (function
                                                | MirStorageReclaim _ -> true
                                                | MirStoreLocal(local, value) ->
                                                    mutableLocals.Contains local
                                                    && Map.tryFind local locals = Some value.Type
                                                    && validCleanupValue value
                                                | MirStoreField(local, _, value) ->
                                                    mutableLocals.Contains local && validCleanupValue value
                                                | instruction -> validStaticCleanupInstruction instruction)
                                        else
                                            block.Instructions.IsEmpty))

                            let predecessors =
                                function'.Blocks
                                |> List.collect (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(_, _, success, failure))
                                    | Some(MirInterfaceInvoke(_, _, _, _, success, failure))
                                    | Some(MirBoxCreate(_, _, _, success, failure))
                                    | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                                    | Some(MirListReserve(_, _, success, failure))
                                    | Some(MirSystemListReserve(_, _, success, failure))
                                    | Some(MirSmallListAdd(_, _, success, failure))
                                    | Some(MirSmallListSet(_, _, _, success, failure))
                                    | Some(MirTryResult(_, _, success, _, failure))
                                    | Some(MirBranch(_, success, failure)) -> [ success, block.Id; failure, block.Id ]
                                    | Some(MirInvokePanic(_, _, success, panic)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirInvokeNoPanic(_, _, success)) -> [ success, block.Id ]
                                    | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) ->
                                        [ success, block.Id; panic, block.Id ]
                                    | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) ->
                                        [ success, block.Id; failure, block.Id; panic, block.Id ]
                                    | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic)) ->
                                        [ success, block.Id; failure, block.Id; panic, block.Id ]
                                    | Some(MirGoto target) -> [ target, block.Id ]
                                    | _ -> [])
                                |> List.groupBy fst
                                |> List.map (fun (target, entries) -> target, entries |> List.map snd |> Set.ofList)
                                |> Map.ofList

                            let entryBlock = function'.Blocks.Head.Id
                            let blockIds = function'.Blocks |> List.map _.Id |> Set.ofList
                            let mutable reachableBlocks = Set.singleton entryBlock
                            let mutable reachabilityChanged = true

                            while reachabilityChanged do
                                let next =
                                    blockIds
                                    |> Seq.fold
                                        (fun reachable block ->
                                            let incoming =
                                                Map.tryFind block predecessors |> Option.defaultValue Set.empty

                                            if not (Set.intersect incoming reachableBlocks |> Set.isEmpty) then
                                                Set.add block reachable
                                            else
                                                reachable)
                                        reachableBlocks

                                reachabilityChanged <- next <> reachableBlocks
                                reachableBlocks <- next

                            let mutable dominators =
                                blockIds
                                |> Seq.map (fun block ->
                                    block,
                                    if block = entryBlock then Set.singleton entryBlock
                                    elif reachableBlocks.Contains block then reachableBlocks
                                    else Set.empty)
                                |> Map.ofSeq

                            let mutable dominatorsChanged = true

                            while dominatorsChanged do
                                let next =
                                    blockIds
                                    |> Seq.map (fun block ->
                                        if block = entryBlock then
                                            block, Set.singleton entryBlock
                                        elif not (reachableBlocks.Contains block) then
                                            block, Set.empty
                                        else
                                            let incoming =
                                                Map.tryFind block predecessors |> Option.defaultValue Set.empty

                                            let shared =
                                                match incoming |> Set.toList with
                                                | [] -> Set.empty
                                                | first :: rest ->
                                                    rest
                                                    |> List.fold
                                                        (fun shared predecessor ->
                                                            Set.intersect shared dominators[predecessor])
                                                        dominators[first]

                                            block, Set.add block shared)
                                    |> Map.ofSeq

                                dominatorsChanged <- next <> dominators
                                dominators <- next

                            let dominates source target =
                                reachableBlocks.Contains source
                                && reachableBlocks.Contains target
                                && (Map.tryFind target dominators |> Option.exists (Set.contains source))

                            let dedicatedEdges predecessor success failure =
                                success <> failure
                                && Map.tryFind success predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind failure predecessors = Some(Set.singleton predecessor)

                            let dedicatedEdge predecessor successor =
                                Map.tryFind successor predecessors = Some(Set.singleton predecessor)

                            let dedicatedPanicEdges predecessor success failure panic =
                                success <> failure
                                && success <> panic
                                && failure <> panic
                                && Map.tryFind success predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind failure predecessors = Some(Set.singleton predecessor)
                                && Map.tryFind panic predecessors = Some(Set.singleton predecessor)

                            let invokeValues =
                                function'.Blocks
                                |> List.choose (fun block ->
                                    match block.Terminator with
                                    | Some(MirInvoke(target, _, success, failure)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, Some failureType) ->
                                            Some(block.Id, (successType, failureType, success, failure))
                                        | _ -> None
                                    | Some(MirInvokeFailurePanic(target, _, success, failure, _)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, Some failureType) ->
                                            Some(block.Id, (successType, failureType, success, failure))
                                        | _ -> None
                                    | Some(MirInterfaceInvoke(subject, interfaceId, slot, _, success, failure))
                                    | Some(MirInterfaceInvokeFailurePanic(subject,
                                                                          interfaceId,
                                                                          slot,
                                                                          _,
                                                                          success,
                                                                          failure,
                                                                          _)) ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(owner, interface', method') when owner = interfaceId ->
                                            let substitution = Map.ofList [ interface'.SelfTypeId, subject ]

                                            match method'.FailureType with
                                            | Some failureType ->
                                                Some(
                                                    block.Id,
                                                    (substituteType substitution method'.ResultType,
                                                     substituteType substitution failureType,
                                                     success,
                                                     failure)
                                                )
                                            | None -> None
                                        | _ -> None
                                    | Some(MirInvokePanic(target, _, success, _)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, None) ->
                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirInvokeNoPanic(target, _, success)) ->
                                        match Map.tryFind target signatures with
                                        | Some(_, _, successType, None) ->
                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, _, success, _)) ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(owner, interface', method') when
                                            owner = interfaceId && method'.FailureType.IsNone
                                            ->
                                            let successType =
                                                substituteType
                                                    (Map.ofList [ interface'.SelfTypeId, subject ])
                                                    method'.ResultType

                                            Some(block.Id, (successType, builtins.I32, success, success))
                                        | _ -> None
                                    | Some(MirBoxCreate(_, boxType, _, success, failure))
                                    | Some(MirSystemBoxAllocate(_, boxType, _, success, failure)) ->
                                        Some(block.Id, (boxType, builtins.AllocError, success, failure))
                                    | Some(MirListReserve(_, _, success, failure))
                                    | Some(MirSystemListReserve(_, _, success, failure)) ->
                                        Some(block.Id, (builtins.Unit, builtins.AllocError, success, failure))
                                    | Some(MirSmallListSet(receiver, _, _, success, failure)) ->
                                        match Map.tryFind receiver.Type typeDefinitions with
                                        | Some { Kind = MirSmallList(payload, _, _) }
                                        | Some { Kind = MirOwnedArray payload } ->
                                            Some(block.Id, (payload, builtins.I32, success, failure))
                                        | _ -> None
                                    | _ -> None)
                                |> Map.ofList

                            let incoming =
                                Dictionary<BlockId, Set<LocalId> * Set<LocalId> * Set<MirValue * CaseId>>()

                            let queue = Queue<BlockId>()
                            let reached = HashSet<BlockId>()

                            let storageAvailable available =
                                available
                                |> Set.filter (fun local ->
                                    Map.tryFind local locals
                                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                    |> Option.exists (fun definition ->
                                        match definition.Kind with
                                        | MirBox _
                                        | MirList _ -> true
                                        | _ -> false))

                            let merge target (assigned, available, facts) =
                                match incoming.TryGetValue target with
                                | true, (knownAssigned, knownAvailable, knownFacts) ->
                                    if storageAvailable knownAvailable <> storageAvailable available then
                                        problem <- Some "MIR043 storage ownership differs across control-flow join"
                                    else
                                        let next =
                                            Set.intersect knownAssigned assigned,
                                            Set.intersect knownAvailable available,
                                            Set.intersect knownFacts facts

                                        if next <> (knownAssigned, knownAvailable, knownFacts) then
                                            incoming[target] <- next
                                            queue.Enqueue target
                                | _ ->
                                    incoming.Add(target, (assigned, available, facts))
                                    queue.Enqueue target

                            let rec hasUnauthenticatedPanicCall (value: MirValue) =
                                let nested values =
                                    values |> List.exists hasUnauthenticatedPanicCall

                                match value.Kind with
                                | MirInterfaceCall(subject, interfaceId, slot, arguments) ->
                                    let panics =
                                        match expectedPhase with
                                        | SemanticGeneric -> panicInterfaceMethods.Contains slot
                                        | Instantiated ->
                                            body.Conformances
                                            |> List.tryFind (fun conformance ->
                                                conformance.TargetTypeId = subject
                                                && conformance.InterfaceId = interfaceId)
                                            |> Option.bind (fun conformance ->
                                                conformance.MethodBindings
                                                |> List.tryFind (fst >> (=) slot)
                                                |> Option.map snd)
                                            |> Option.exists panicFunctions.Contains
                                        | _ -> false

                                    panics || nested arguments
                                | MirCall(_, arguments)
                                | MirSumCase(_, _, arguments) -> nested arguments
                                | MirTransfer(_, _, operand)
                                | MirOpaquePack(_, operand)
                                | MirErasedPack(_, _, operand)
                                | MirPass(_, _, _, _, operand)
                                | MirUnary(_, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> hasUnauthenticatedPanicCall operand
                                | MirBinary(left, _, right) ->
                                    hasUnauthenticatedPanicCall left || hasUnauthenticatedPanicCall right
                                | MirProduct(_, fields) -> fields |> List.exists (snd >> hasUnauthenticatedPanicCall)
                                | MirFixedArrayValue values -> values |> List.exists hasUnauthenticatedPanicCall
                                | MirFixedArrayRepeat(value, _) -> hasUnauthenticatedPanicCall value
                                | _ -> false

                            let verify currentBlock assigned facts value =
                                if hasUnauthenticatedPanicCall value then
                                    Error "MIR039 panic-capable interface call requires a panic invoke"
                                else
                                    verifyValue
                                        builtins
                                        validTypes
                                        typeDefinitions
                                        fixedArrays
                                        fields
                                        cases
                                        nonPanicSignatures
                                        interfaceMethods
                                        opaqueTypes
                                        opaqueInterfaces
                                        substituteType
                                        (cleanupFunctionSafe Set.empty)
                                        (drainFunctionSafe Set.empty)
                                        locals
                                        mutableLocals
                                        assigned
                                        facts
                                        invokeValues
                                        dominates
                                        currentBlock
                                        value

                            let rec mutablePlace (candidate: MirValue) =
                                match candidate.Kind with
                                | MirLoadLocal local -> mutableLocals.Contains local
                                | MirField(receiver, _) -> mutablePlace receiver
                                | _ -> false

                            let verifyInvokeArguments
                                (currentBlock: BlockId)
                                (assigned: Set<LocalId>)
                                (facts: Set<MirValue * CaseId>)
                                (modes: PassingMode list)
                                (types: TypeId list)
                                (arguments: MirValue list)
                                =
                                if modes.Length <> arguments.Length || types.Length <> arguments.Length then
                                    Error "MIR002 call argument passing mode mismatch"
                                else
                                    arguments
                                    |> List.sortBy (fun argument ->
                                        match argument.Kind with
                                        | MirPass(index, _, _, _, _) -> index
                                        | _ -> -1)
                                    |> List.mapi (fun index argument ->
                                        let expectedMode = modes[index]
                                        let expectedType = types[index]

                                        match argument.Kind with
                                        | MirPass(parameterIndex, mode, retires, _, passed) when
                                            parameterIndex = index
                                            && mode = expectedMode
                                            && (mode = Take || not retires)
                                            && argument.Type = expectedType
                                            && passed.Type = expectedType
                                            && (mode <> Change || mutablePlace passed)
                                            ->
                                            verify currentBlock assigned facts passed
                                        | _ -> Error "MIR002 call argument passing mode mismatch")
                                    |> List.tryFind Result.isError
                                    |> Option.defaultValue (Ok())

                            let rec usesLocal local (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal candidate -> candidate = local
                                | MirCall(_, arguments)
                                | MirInterfaceCall(_, _, _, arguments)
                                | MirSumCase(_, _, arguments) -> arguments |> List.exists (usesLocal local)
                                | MirUnary(_, operand)
                                | MirTransfer(_, _, operand)
                                | MirOpaquePack(_, operand)
                                | MirErasedPack(_, _, operand)
                                | MirPass(_, _, _, _, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> usesLocal local operand
                                | MirBinary(left, _, right) -> usesLocal local left || usesLocal local right
                                | MirProduct(_, values) -> values |> List.exists (snd >> usesLocal local)
                                | MirFixedArrayValue values -> values |> List.exists (usesLocal local)
                                | MirFixedArrayRepeat(value, _) -> usesLocal local value
                                | _ -> false

                            let rec isCopy visiting typeId =
                                if
                                    typeId = builtins.I32
                                    || typeId = builtins.I64
                                    || typeId = builtins.U8
                                    || typeId = builtins.U16
                                    || typeId = builtins.U32
                                    || typeId = builtins.USize
                                    || typeId = builtins.Bool
                                    || typeId = builtins.Unit
                                    || typeId = builtins.AllocError
                                then
                                    true
                                elif Set.contains typeId visiting then
                                    true
                                else
                                    match Map.tryFind typeId typeDefinitions with
                                    | None when fixedArrays.ContainsKey typeId ->
                                        let array = fixedArrays[typeId]
                                        array.Length = 0UL || isCopy (Set.add typeId visiting) array.ElementTypeId
                                    | None -> false
                                    | Some definition ->
                                        match definition.Kind with
                                        | MirBox _
                                        | MirList _ -> false
                                        | MirErasedInterface _ -> false
                                        | _ when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                                        | _ ->
                                            (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                                            |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)

                            let isBox typeId =
                                Map.tryFind typeId typeDefinitions
                                |> Option.exists (fun definition ->
                                    match definition.Kind with
                                    | MirBox _
                                    | MirList _ -> true
                                    | _ -> false)

                            let rec storageOwners (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal local when isMustDrop Set.empty value.Type -> [ local ]
                                | MirTransfer(_, _, nested)
                                | MirOpaquePack(_, nested)
                                | MirErasedPack(_, _, nested) -> storageOwners nested
                                | MirProduct(_, fields) -> fields |> List.collect (snd >> storageOwners)
                                | MirFixedArrayValue values -> values |> List.collect storageOwners
                                | MirFixedArrayRepeat(value, _) -> storageOwners value
                                | MirSumCase(_, _, values) -> values |> List.collect storageOwners
                                | _ -> []

                            let callAuthority (arguments: MirValue list) =
                                let rec place projections (value: MirValue) =
                                    match value.Kind with
                                    | MirLoadLocal local ->
                                        Some
                                            { Root = local
                                              Projections = projections }
                                    | MirField(receiver, field) -> place (FieldProjection field :: projections) receiver
                                    | MirErasedPack(_, _, packed) -> place projections packed
                                    | _ -> None

                                let point = PointId.create 0

                                let facts =
                                    arguments
                                    |> List.mapi (fun index argument ->
                                        match argument.Kind with
                                        | MirPass(_, mode, _, _, passed) ->
                                            place [] passed
                                            |> Option.map (fun place ->
                                                LoanId.create (index + 1), mode, passed.Type, place)
                                        | _ -> None)
                                    |> List.choose id

                                let loans =
                                    facts
                                    |> List.choose (fun (loan, mode, typeId, place) ->
                                        if mode = Look && not (isCopy Set.empty typeId) then
                                            Some
                                                { Loan = loan
                                                  Origin = OriginId.create (LoanId.value loan)
                                                  Place = place
                                                  Kind = SharedLoan
                                                  Point = point }
                                        else
                                            None)

                                let reservations =
                                    facts
                                    |> List.choose (fun (loan, mode, _, place) ->
                                        if mode = Change then
                                            Some
                                                { Loan = loan
                                                  Place = place
                                                  ReservedAt = point
                                                  ActivatedAt = Some point
                                                  CompletedAt = None }
                                        else
                                            None)

                                let accesses =
                                    facts
                                    |> List.choose (fun (_, mode, typeId, place) ->
                                        if mode = Take && not (isCopy Set.empty typeId) then
                                            Some
                                                { Point = point
                                                  Place = place
                                                  Kind = MoveAccess }
                                        else
                                            None)

                                let solution =
                                    Relations.solve
                                        { Points = [ point ]
                                          Edges = []
                                          Loans = loans
                                          LoanUses = loans |> List.map (fun loan -> loan.Loan, point)
                                          LoanKills = []
                                          ChangeReservations = reservations
                                          Accesses = accesses
                                          Backings = []
                                          PlaceBackings = []
                                          Invalidations = []
                                          RegionChildren = []
                                          Marks = []
                                          BackingsAfterMarks = []
                                          Rewinds = [] }

                                if solution.Errors.IsEmpty then
                                    None
                                else
                                    Some "MIR033 conflicting call authority"

                            let singleFieldRoot (value: MirValue) =
                                match value.Kind with
                                | MirField({ Kind = MirLoadLocal owner
                                             Type = ownerType },
                                           field) ->
                                    Map.tryFind ownerType typeDefinitions
                                    |> Option.bind (fun definition ->
                                        definition.Fields
                                        |> List.tryFind (fun owned -> owned.FieldId = field)
                                        |> Option.filter (fun owned ->
                                            not (isCopy Set.empty owned.Type)
                                            && (definition.Fields
                                                |> List.filter (fun candidate -> candidate.FieldId <> field)
                                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type)))
                                        |> Option.map (fun _ -> owner))
                                | MirCasePayload({ Kind = MirLoadLocal owner
                                                   Type = ownerType },
                                                 caseId,
                                                 field) ->
                                    Map.tryFind ownerType typeDefinitions
                                    |> Option.bind (fun definition ->
                                        definition.Cases
                                        |> List.tryFind (fun case -> case.CaseId = caseId)
                                        |> Option.filter (fun case ->
                                            (case.Fields |> List.exists (fun candidate -> candidate.FieldId = field))
                                            && (case.Fields
                                                |> List.filter (fun candidate -> candidate.FieldId <> field)
                                                |> List.forall (fun candidate -> isCopy Set.empty candidate.Type))
                                            && (definition.Cases
                                                |> List.filter (fun candidate -> candidate.CaseId <> caseId)
                                                |> List.forall (fun candidate -> candidate.Fields.IsEmpty)))
                                        |> Option.map (fun _ -> owner))
                                | _ -> None

                            let rec mutablePlace (value: MirValue) =
                                match value.Kind with
                                | MirLoadLocal local -> mutableLocals.Contains local
                                | MirField(receiver, _) -> mutablePlace receiver
                                | _ -> false

                            let ownershipArguments
                                (ownership: Set<LocalId> -> MirValue -> Result<Set<LocalId>, string>)
                                (available: Set<LocalId>)
                                (values: MirValue list)
                                =
                                match callAuthority values with
                                | Some problem -> Error problem
                                | None ->
                                    values
                                    |> List.fold
                                        (fun state (argument: MirValue) ->
                                            state
                                            |> Result.bind (fun available ->
                                                match argument.Kind with
                                                | MirPass(_, mode, retires, _, passed) ->
                                                    ownership available passed
                                                    |> Result.bind (fun available ->
                                                        let retiringOwner =
                                                            match passed.Kind with
                                                            | MirLoadLocal local -> Some local
                                                            | _ -> singleFieldRoot passed

                                                        match mode, retires, passed.Kind, retiringOwner with
                                                        | Take, true, _, Some local -> Ok(Set.remove local available)
                                                        | Take, false, MirLoadLocal _, _ when
                                                            not (isCopy Set.empty passed.Type)
                                                            ->
                                                            Error "MIR032 implicit Take requires Copy"
                                                        | Take, _, MirField _, _ ->
                                                            Error "MIR032 field Take requires place analysis"
                                                        | Take, true, _, _ ->
                                                            Error "MIR032 retiring Take requires a local"
                                                        | Look, true, _, _
                                                        | Change, true, _, _ ->
                                                            Error "MIR032 non-Take argument retires"
                                                        | _ -> Ok available)
                                                | _ -> Error "MIR032 call argument has no passing form"))
                                        (Ok available)

                            let rec ownership (available: Set<LocalId>) (value: MirValue) =
                                let fold state (values: MirValue list) =
                                    values
                                    |> List.fold
                                        (fun state value ->
                                            state |> Result.bind (fun available -> ownership available value))
                                        state

                                match value.Kind with
                                | MirLoadLocal local when available.Contains local -> Ok available
                                | MirLoadLocal local -> Error $"MIR032 use of retired local {LocalId.value local}"
                                | MirTransfer(retires, _, transferred) ->
                                    ownership available transferred
                                    |> Result.bind (fun available ->
                                        match retires, transferred.Kind with
                                        | true, MirLoadLocal local -> Ok(Set.remove local available)
                                        | true, _ ->
                                            singleFieldRoot transferred
                                            |> Option.map (fun owner -> Ok(Set.remove owner available))
                                            |> Option.defaultValue (Error "MIR032 invalid storage transfer")
                                        | false, _ -> Ok available)
                                | MirOpaquePack(_, transferred) -> ownership available transferred
                                | MirErasedPack(_, _, transferred) -> ownership available transferred
                                | MirCall(_, values)
                                | MirInterfaceCall(_, _, _, values) -> ownershipArguments ownership available values
                                | MirInvokeSuccess _
                                | MirInvokeFailure _ -> Ok available
                                | MirUnary(MirOwnedArrayFromList, operand) ->
                                    ownershipArguments ownership available [ operand ]
                                | MirPass _ -> Error "MIR032 passing form outside call"
                                | MirUnary(_, operand)
                                | MirField(operand, _)
                                | MirCaseTest(operand, _)
                                | MirCasePayload(operand, _, _) -> ownership available operand
                                | MirBinary(left, MirListAddReserved, right) ->
                                    ownership available left
                                    |> Result.bind (fun available -> ownershipArguments ownership available [ right ])
                                | MirBinary(left, _, right) ->
                                    ownership available left
                                    |> Result.bind (fun available -> ownership available right)
                                | MirProduct(_, values) -> values |> List.map snd |> fold (Ok available)
                                | MirFixedArrayValue values -> values |> fold (Ok available)
                                | MirFixedArrayRepeat(value, _) -> ownership available value
                                | MirSumCase(_, _, values) -> values |> fold (Ok available)
                                | _ -> Ok available

                            let verifyStorageCreate blockId assigned facts available payloadType boxType arguments =
                                match typeDefinitions[boxType].Kind with
                                | MirBox _ ->
                                    verifyInvokeArguments
                                        blockId
                                        assigned
                                        facts
                                        [ Take; Look ]
                                        [ payloadType; builtins.Allocator ]
                                        arguments,
                                    ownership
                                        available
                                        { Kind = MirCall(function'.FunctionId, arguments)
                                          Type = boxType }
                                | MirList _ ->
                                    verifyInvokeArguments
                                        blockId
                                        assigned
                                        facts
                                        [ Look; Look; Look ]
                                        [ builtins.USize; builtins.Allocator; builtins.USize ]
                                        arguments,
                                    ownership
                                        available
                                        { Kind = MirCall(function'.FunctionId, arguments)
                                          Type = boxType }
                                | MirOwnedArray _ ->
                                    match arguments with
                                    | [ count
                                        allocator
                                        discharge
                                        ({ Kind = MirCall(target, captures) } as initialize) ] ->
                                        let callback =
                                            Map.tryFind target signatures
                                            |> Option.exists (fun (modes, types, result, failure) ->
                                                let captureModes =
                                                    captures
                                                    |> List.map (fun capture ->
                                                        match capture.Kind with
                                                        | MirPass(_, mode, _, _, _) -> mode
                                                        | _ -> Look)

                                                (modes = captureModes @ [ Take ] || modes = captureModes @ [ Look ])
                                                && types = (captures |> List.map _.Type) @ [ builtins.USize ]
                                                && result = payloadType
                                                && failure.IsNone)

                                        let captures =
                                            captures
                                            |> List.map (fun capture ->
                                                match capture.Kind with
                                                | MirPass(_, _, false, None, nested) ->
                                                    verify blockId assigned facts nested
                                                | _ -> Error "MIR037 invalid OwnedArray.Create capture")
                                            |> List.tryFind Result.isError
                                            |> Option.defaultValue (Ok())

                                        let verified =
                                            verifyInvokeArguments
                                                blockId
                                                assigned
                                                facts
                                                [ Look; Look; Look ]
                                                [ builtins.USize; builtins.Allocator; builtins.USize ]
                                                [ count; allocator; discharge ]
                                            |> Result.bind (fun () ->
                                                if callback then
                                                    captures
                                                else
                                                    Error "MIR037 invalid OwnedArray.Create callback")

                                        let owned =
                                            ownershipArguments ownership available [ count; allocator; discharge ]
                                            |> Result.bind (fun available -> ownership available initialize)

                                        verified, owned
                                    | _ ->
                                        Error "MIR037 invalid OwnedArray.Create arguments",
                                        Error "MIR032 invalid OwnedArray.Create ownership"
                                | _ -> invalidOp "unreachable storage owner"

                            let simulate propagate (block: MirBlock) initialAssigned initialAvailable initialFacts =
                                let mutable assigned = initialAssigned
                                let mutable available = initialAvailable
                                let mutable facts = initialFacts
                                let materializedBoxInvokes = HashSet<BlockId>()

                                let rec claimBoxInvokes (value: MirValue) =
                                    let all values = values |> List.forall claimBoxInvokes

                                    match value.Kind with
                                    | MirInvokeSuccess predecessor when isBox value.Type ->
                                        materializedBoxInvokes.Add predecessor
                                    | MirPass(_, _, _, _, operand)
                                    | MirUnary(_, operand)
                                    | MirField(operand, _)
                                    | MirCaseTest(operand, _)
                                    | MirCasePayload(operand, _, _) -> claimBoxInvokes operand
                                    | MirCall(_, arguments)
                                    | MirInterfaceCall(_, _, _, arguments)
                                    | MirSumCase(_, _, arguments) -> all arguments
                                    | MirBinary(left, _, right) -> claimBoxInvokes left && claimBoxInvokes right
                                    | MirProduct(_, values) -> values |> List.map snd |> all
                                    | MirFixedArrayValue values -> all values
                                    | MirFixedArrayRepeat(value, _) -> claimBoxInvokes value
                                    | _ -> true

                                for instruction in block.Instructions do
                                    if problem.IsNone then
                                        match instruction with
                                        | MirDeclareLocal(local, _, _) ->
                                            assigned <- Set.remove local assigned
                                            available <- Set.remove local available

                                            facts <-
                                                facts
                                                |> Set.filter (fun (receiver, _) -> not (usesLocal local receiver))
                                        | MirStoreLocal(local, value) when
                                            value.Type <> builtins.Allocator
                                            && Map.tryFind local locals = Some value.Type
                                            ->
                                            if not (claimBoxInvokes value) then
                                                problem <- Some "MIR046 Box invoke result is already materialized"
                                            elif
                                                isBox value.Type
                                                && (assigned.Contains local
                                                    || (match value.Kind with
                                                        | MirLoadLocal _ -> true
                                                        | _ -> false))
                                            then
                                                problem <- Some "MIR045 Box store requires a fresh owner"
                                            elif assigned.Contains local && not (mutableLocals.Contains local) then
                                                problem <- Some "MIR013 assignment requires mutable local"
                                            else
                                                match
                                                    verify block.Id assigned facts value, ownership available value
                                                with
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                                | Ok(), Ok nextAvailable ->
                                                    let nextAvailable =
                                                        storageOwners value
                                                        |> List.fold
                                                            (fun state owner -> Set.remove owner state)
                                                            nextAvailable

                                                    assigned <- Set.add local assigned
                                                    available <- Set.add local nextAvailable

                                                    facts <-
                                                        facts
                                                        |> Set.filter (fun (receiver, _) ->
                                                            not (usesLocal local receiver))
                                        | MirStoreField(local, path, value) ->
                                            let rec validPath current remaining =
                                                match remaining with
                                                | [] -> current = value.Type
                                                | (owner, field) :: rest ->
                                                    if current <> owner then
                                                        false
                                                    else
                                                        let fieldOwner =
                                                            Map.tryFind owner typeDefinitions
                                                            |> Option.bind (fun definition ->
                                                                match definition.Kind with
                                                                | MirStruct
                                                                | MirViewStruct
                                                                | MirOpaque _ -> Some owner
                                                                | MirMutView payload -> Some payload
                                                                | _ -> None)

                                                        match fieldOwner, Map.tryFind field fields with
                                                        | Some expectedOwner, Some(actualOwner, fieldType) when
                                                            actualOwner = expectedOwner
                                                            ->
                                                            validPath fieldType rest
                                                        | _ -> false

                                            if
                                                path.IsEmpty
                                                || not (assigned.Contains local)
                                                || not (available.Contains local)
                                                || (not (mutableLocals.Contains local)
                                                    && (Map.tryFind local locals
                                                        |> Option.bind (fun typeId ->
                                                            Map.tryFind typeId typeDefinitions)
                                                        |> Option.exists (fun definition ->
                                                            match definition.Kind with
                                                            | MirMutView _ -> true
                                                            | _ -> false)
                                                        |> not))
                                                || (Map.tryFind local locals
                                                    |> Option.exists (fun root -> validPath root path)
                                                    |> not)
                                                || value.Type = builtins.Allocator
                                                || not (isCopy Set.empty value.Type)
                                                || isBox value.Type
                                                || isMustDrop Set.empty value.Type
                                            then
                                                problem <- Some "MIR057 invalid field store"
                                            else
                                                match
                                                    verify block.Id assigned facts value, ownership available value
                                                with
                                                | Ok(), Ok nextAvailable ->
                                                    available <- nextAvailable

                                                    facts <-
                                                        facts
                                                        |> Set.filter (fun (receiver, _) ->
                                                            not (usesLocal local receiver))
                                                | Error value, _
                                                | _, Error value -> problem <- Some value
                                        | MirEvaluate value when not (claimBoxInvokes value) ->
                                            problem <- Some "MIR046 Box invoke result is already materialized"
                                        | MirEvaluate value when
                                            Map.tryFind value.Type typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirBox _
                                                | MirList _ -> true
                                                | _ -> false)
                                            ->
                                            problem <- Some "MIR044 owned Box value cannot be discarded"
                                        | MirEvaluate value ->
                                            match verify block.Id assigned facts value, ownership available value with
                                            | Ok(), Ok nextAvailable -> available <- nextAvailable
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | MirRegisterCleanup(_, MirDeferredThunk(target, captures)) when
                                            expectedPhase <> Primitive && expectedPhase <> CodegenReady
                                            ->
                                            match Map.tryFind target functionsById with
                                            | Some deferred when
                                                not deferred.IsCleanup
                                                && deferred.ResultType = builtins.Unit
                                                && deferred.FailureType.IsNone
                                                && cleanupFunctionSafe Set.empty target
                                                && deferred.Parameters.Length = captures.Length
                                                && (captures
                                                    |> List.map (fun (local, _, _, _) -> local)
                                                    |> Set.ofList
                                                    |> Set.count) = captures.Length
                                                && List.forall2
                                                    (fun parameter (local, mode, typeId, _) ->
                                                        parameter.Mode = mode
                                                        && parameter.Type = typeId
                                                        && Map.tryFind local locals = Some typeId
                                                        && assigned.Contains local
                                                        && available.Contains local
                                                        && (mode <> Change || mutableLocals.Contains local))
                                                    deferred.Parameters
                                                    captures
                                                ->
                                                ()
                                            | _ -> problem <- Some "MIR048 invalid deferred thunk"
                                        | MirRegisterCleanup(_, MirStaticCleanup(local, typeId, target)) when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && Map.tryFind local locals = Some typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            && isMustDrop Set.empty typeId
                                            && ((Map.tryFind target functionsById
                                                 |> Option.exists (fun cleanup ->
                                                     cleanup.IsCleanup
                                                     && cleanup.OwnerTypeId = Some typeId
                                                     && cleanup.Parameters.Length = 1
                                                     && cleanup.Parameters.Head.Mode = Take
                                                     && cleanup.Parameters.Head.Type = typeId
                                                     && cleanup.ResultType = builtins.Unit
                                                     && cleanup.FailureType.IsNone))
                                                || importedCleanup typeId target)
                                            ->
                                            ()
                                        | MirRunCleanups cleanupIds when
                                            expectedPhase <> Primitive
                                            && expectedPhase <> CodegenReady
                                            && not cleanupIds.IsEmpty
                                            ->
                                            ()
                                        | MirStorageReclaim(local, typeId) when
                                            (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                            && Map.tryFind local locals = Some typeId
                                            && ownsStorage Set.empty typeId
                                            && assigned.Contains local
                                            && available.Contains local
                                            ->
                                            available <- Set.remove local available
                                        | _ -> problem <- Some "MIR013 invalid local instruction"

                                if problem.IsNone then
                                    let terminatorValues =
                                        match block.Terminator with
                                        | Some(MirReturn value)
                                        | Some(MirFail value)
                                        | Some(MirTryResult(value, _, _, _, _))
                                        | Some(MirBranch(value, _, _)) -> [ value ]
                                        | Some(MirInvoke(_, arguments, _, _))
                                        | Some(MirInvokeNoPanic(_, arguments, _))
                                        | Some(MirInvokePanic(_, arguments, _, _))
                                        | Some(MirInvokeFailurePanic(_, arguments, _, _, _))
                                        | Some(MirInterfaceInvoke(_, _, _, arguments, _, _))
                                        | Some(MirInterfaceInvokePanic(_, _, _, arguments, _, _))
                                        | Some(MirInterfaceInvokeFailurePanic(_, _, _, arguments, _, _, _))
                                        | Some(MirBoxCreate(_, _, arguments, _, _))
                                        | Some(MirSystemBoxAllocate(_, _, arguments, _, _)) -> arguments
                                        | Some(MirListReserve(receiver, additional, _, _))
                                        | Some(MirSystemListReserve(receiver, additional, _, _))
                                        | Some(MirSmallListAdd(receiver, additional, _, _)) -> [ receiver; additional ]
                                        | Some(MirSmallListSet(receiver, index, value, _, _)) ->
                                            [ receiver; index; value ]
                                        | _ -> []

                                    if not (terminatorValues |> List.forall claimBoxInvokes) then
                                        problem <- Some "MIR046 Box invoke result is already materialized"

                                if problem.IsNone then
                                    let hasUnreclaimedStorage available =
                                        (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && (available
                                            |> Set.exists (fun local ->
                                                not (borrowedStorageParameters.Contains local)
                                                && (Map.tryFind local locals
                                                    |> Option.bind (fun typeId -> Map.tryFind typeId typeDefinitions)
                                                    |> Option.exists (fun definition ->
                                                        match definition.Kind with
                                                        | MirBox _
                                                        | MirList _ -> true
                                                        | _ -> false))))

                                    let hasUnresolvedOwner failureEdge (available: Set<LocalId>) =
                                        let hasLocalOwner =
                                            (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                            && (available
                                                |> Set.exists (fun local ->
                                                    not (borrowedStorageParameters.Contains local)
                                                    && (Map.tryFind local locals
                                                        |> Option.exists (isMustDrop Set.empty))))

                                        not function'.IsCleanup
                                        && ((function'.Parameters
                                             |> List.exists (fun parameter ->
                                                 parameter.Mode = Take
                                                 && (isMustDrop Set.empty parameter.Type
                                                     || (failureEdge
                                                         && function'.FailureType.IsSome
                                                         && not (dispositionCopy Set.empty parameter.Type)))
                                                 && available.Contains parameter.LocalId))
                                            || hasLocalOwner)

                                    match block.Terminator with
                                    | Some(MirReturn value) when value.Type = function'.ResultType ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok nextAvailable ->
                                            let nextAvailable =
                                                match value.Kind, Map.tryFind value.Type typeDefinitions with
                                                | MirLoadLocal local, Some { Kind = MirBox _ }
                                                | MirLoadLocal local, Some { Kind = MirList _ } ->
                                                    Set.remove local nextAvailable
                                                | _ -> nextAvailable

                                            let nextAvailable =
                                                storageOwners value
                                                |> List.fold (fun state owner -> Set.remove owner state) nextAvailable

                                            if hasUnreclaimedStorage nextAvailable then
                                                problem <- Some "MIR042 final storage owner was not reclaimed"
                                            elif hasUnresolvedOwner false nextAvailable then
                                                let owners =
                                                    nextAvailable
                                                    |> Seq.choose (fun local ->
                                                        Map.tryFind local locals
                                                        |> Option.filter (isMustDrop Set.empty)
                                                        |> Option.map (fun typeId ->
                                                            let name =
                                                                Map.tryFind typeId typeDefinitions
                                                                |> Option.map _.Name
                                                                |> Option.defaultValue (string (TypeId.value typeId))

                                                            $"{LocalId.value local}:{name}"))
                                                    |> String.concat ","

                                                problem <-
                                                    Some
                                                        $"MIR055 MustDrop owner escapes return from function {FunctionId.value function'.FunctionId} block {BlockId.value block.Id} ({owners})"
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirFail value) when function'.FailureType = Some value.Type ->
                                        match verify block.Id assigned facts value, ownership available value with
                                        | Ok(), Ok nextAvailable when hasUnreclaimedStorage nextAvailable ->
                                            problem <- Some "MIR042 final storage owner was not reclaimed"
                                        | Ok(), Ok nextAvailable when hasUnresolvedOwner true nextAvailable ->
                                            problem <- Some "MIR057 fallible Take owner escapes failure"
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some MirPanic when hasUnreclaimedStorage available ->
                                        problem <- Some "MIR042 final storage owner was not reclaimed"
                                    | Some MirPanic when hasUnresolvedOwner false available ->
                                        problem <- Some "MIR055 MustDrop parameter escapes panic"
                                    | Some MirPanic
                                    | Some MirTrap -> ()
                                    | Some(MirInvoke(target, arguments, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && not (panicFunctions.Contains target)
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, Some _) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR037 invoke requires a failing function"
                                    | Some(MirInterfaceInvoke(subject, interfaceId, slot, arguments, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && not (panicInterfaceMethods.Contains slot)
                                        ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(owner, interface', method') when
                                            owner = interfaceId && method'.FailureType.IsSome
                                            ->
                                            let substitution = Map.ofList [ interface'.SelfTypeId, subject ]
                                            let resultType = substituteType substitution method'.ResultType

                                            let parameterTypes =
                                                method'.ParameterTypes |> List.map (substituteType substitution)

                                            let callValue =
                                                { Kind = MirInterfaceCall(subject, interfaceId, slot, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    method'.ParameterModes
                                                    parameterTypes
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR037 interface invoke requires a failing method"
                                    | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure)) when
                                        expectedPhase <> Primitive
                                        && expectedPhase <> CodegenReady
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && (Map.tryFind boxType typeDefinitions
                                            |> Option.exists (fun definition ->
                                                definition.Kind = MirBox payloadType
                                                || definition.Kind = MirList payloadType
                                                || definition.Kind = MirOwnedArray payloadType))
                                        ->
                                        match
                                            verifyStorageCreate
                                                block.Id
                                                assigned
                                                facts
                                                available
                                                payloadType
                                                boxType
                                                arguments
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure)) when
                                        (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && (Map.tryFind boxType typeDefinitions
                                            |> Option.exists (fun definition ->
                                                definition.Kind = MirBox payloadType
                                                || definition.Kind = MirList payloadType
                                                || definition.Kind = MirOwnedArray payloadType))
                                        ->
                                        match
                                            verifyStorageCreate
                                                block.Id
                                                assigned
                                                facts
                                                available
                                                payloadType
                                                boxType
                                                arguments
                                        with
                                        | Ok(), Ok nextAvailable when propagate ->
                                            merge success (assigned, nextAvailable, facts)
                                            merge failure (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                    | Some(MirListReserve(receiver, additional, success, failure)) when
                                        expectedPhase <> Primitive
                                        && expectedPhase <> CodegenReady
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && additional.Type = builtins.USize
                                        && mutablePlace receiver
                                        && (Map.tryFind receiver.Type typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirList _ -> true
                                                | _ -> false))
                                        ->
                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts additional,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok nextAvailable ->
                                            match ownership nextAvailable additional with
                                            | Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok _ -> ()
                                            | Error value -> problem <- Some value
                                        | Error value, _, _
                                        | _, Error value, _
                                        | _, _, Error value -> problem <- Some value
                                    | Some(MirSystemListReserve(receiver, additional, success, failure)) when
                                        (expectedPhase = Primitive || expectedPhase = CodegenReady)
                                        && ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && additional.Type = builtins.USize
                                        && mutablePlace receiver
                                        && (Map.tryFind receiver.Type typeDefinitions
                                            |> Option.exists (fun definition ->
                                                match definition.Kind with
                                                | MirList _ -> true
                                                | _ -> false))
                                        ->
                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts additional,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok nextAvailable ->
                                            match ownership nextAvailable additional with
                                            | Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok _ -> ()
                                            | Error value -> problem <- Some value
                                        | Error value, _, _
                                        | _, Error value, _
                                        | _, _, Error value -> problem <- Some value
                                    | Some(MirSmallListAdd(receiver, added, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && mutablePlace receiver
                                        && (match Map.tryFind receiver.Type typeDefinitions, added.Kind with
                                            | Some { Kind = MirSmallList(payload, _, _) },
                                              MirPass(0, Take, _, _, passed) ->
                                                added.Type = payload && passed.Type = payload
                                            | _ -> false)
                                        ->
                                        let passed =
                                            match added.Kind with
                                            | MirPass(_, _, _, _, passed) -> passed
                                            | _ -> added

                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts passed,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok nextAvailable ->
                                            match ownershipArguments ownership nextAvailable [ added ] with
                                            | Ok successAvailable when propagate ->
                                                merge success (assigned, successAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                            | Ok _ -> ()
                                            | Error value -> problem <- Some value
                                        | Error value, _, _
                                        | _, Error value, _
                                        | _, _, Error value -> problem <- Some value
                                    | Some(MirSmallListSet(receiver, index, value, success, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        && mutablePlace receiver
                                        && index.Type = builtins.USize
                                        && (match Map.tryFind receiver.Type typeDefinitions, value.Kind with
                                            | Some { Kind = MirSmallList(payload, _, _) },
                                              MirPass(0, Take, _, _, passed)
                                            | Some { Kind = MirOwnedArray payload }, MirPass(0, Take, _, _, passed) ->
                                                value.Type = payload && passed.Type = payload
                                            | _ -> false)
                                        ->
                                        let passed =
                                            match value.Kind with
                                            | MirPass(_, _, _, _, passed) -> passed
                                            | _ -> value

                                        match
                                            verify block.Id assigned facts receiver,
                                            verify block.Id assigned facts index,
                                            verify block.Id assigned facts passed,
                                            ownership available receiver
                                        with
                                        | Ok(), Ok(), Ok(), Ok nextAvailable ->
                                            match ownership nextAvailable index with
                                            | Ok nextAvailable ->
                                                match ownershipArguments ownership nextAvailable [ value ] with
                                                | Ok successAvailable when propagate ->
                                                    merge success (assigned, successAvailable, facts)
                                                    merge failure (assigned, nextAvailable, facts)
                                                | Ok _ -> ()
                                                | Error error -> problem <- Some error
                                            | Error error -> problem <- Some error
                                        | Error error, _, _, _
                                        | _, Error error, _, _
                                        | _, _, Error error, _
                                        | _, _, _, Error error -> problem <- Some error
                                    | Some(MirInvokeNoPanic(target, arguments, success)) when
                                        ids.Contains(BlockId.value success)
                                        && dedicatedEdge block.Id success
                                        && not (panicFunctions.Contains target)
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, None) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR003 invalid non-panic invoke target or signature"
                                    | Some(MirInvokePanic(target, arguments, success, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && panicFunctions.Contains target
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, None) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR039 panic invoke requires a panic-capable function"
                                    | Some(MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedEdges block.Id success panic
                                        && panicInterfaceMethods.Contains slot
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(owner, interface', method') when
                                            owner = interfaceId && method'.FailureType.IsNone
                                            ->
                                            let resultType =
                                                substituteType
                                                    (Map.ofList [ interface'.SelfTypeId, subject ])
                                                    method'.ResultType

                                            let parameterTypes =
                                                method'.ParameterTypes
                                                |> List.map (
                                                    substituteType (Map.ofList [ interface'.SelfTypeId, subject ])
                                                )

                                            let callValue =
                                                { Kind = MirInterfaceCall(subject, interfaceId, slot, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    method'.ParameterModes
                                                    parameterTypes
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ ->
                                            problem <-
                                                Some "MIR039 panic invoke requires a panic-capable interface method"
                                    | Some(MirInterfaceInvokeFailurePanic(subject,
                                                                          interfaceId,
                                                                          slot,
                                                                          arguments,
                                                                          success,
                                                                          failure,
                                                                          panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedPanicEdges block.Id success failure panic
                                        && panicInterfaceMethods.Contains slot
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind slot interfaceMethods with
                                        | Some(owner, interface', method') when
                                            owner = interfaceId && method'.FailureType.IsSome
                                            ->
                                            let substitution = Map.ofList [ interface'.SelfTypeId, subject ]
                                            let resultType = substituteType substitution method'.ResultType

                                            let parameterTypes =
                                                method'.ParameterTypes |> List.map (substituteType substitution)

                                            let callValue =
                                                { Kind = MirInterfaceCall(subject, interfaceId, slot, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments
                                                    block.Id
                                                    assigned
                                                    facts
                                                    method'.ParameterModes
                                                    parameterTypes
                                                    arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ ->
                                            problem <-
                                                Some
                                                    "MIR039 panic invoke requires a failing panic-capable interface method"
                                    | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && ids.Contains(BlockId.value panic)
                                        && dedicatedPanicEdges block.Id success failure panic
                                        && panicFunctions.Contains target
                                        && panicContinuation panic
                                        ->
                                        match Map.tryFind target signatures with
                                        | Some(modes, types, resultType, Some _) ->
                                            let callValue =
                                                { Kind = MirCall(target, arguments)
                                                  Type = resultType }

                                            match
                                                verifyInvokeArguments block.Id assigned facts modes types arguments,
                                                ownership available callValue
                                            with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, facts)
                                                merge failure (assigned, nextAvailable, facts)
                                                merge panic (assigned, nextAvailable, facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ ->
                                            problem <-
                                                Some "MIR039 panic invoke requires a failing panic-capable function"
                                    | Some(MirTryResult(result, okCase, success, errorCase, failure)) when
                                        ids.Contains(BlockId.value success)
                                        && ids.Contains(BlockId.value failure)
                                        && dedicatedEdges block.Id success failure
                                        ->
                                        match Map.tryFind okCase cases, Map.tryFind errorCase cases with
                                        | Some(okOwner, ok), Some(errorOwner, error) when
                                            okOwner = result.Type
                                            && errorOwner = result.Type
                                            && okCase <> errorCase
                                            && (match result.Kind with
                                                | MirLoadLocal _ -> true
                                                | _ -> false)
                                            && (Map.tryFind result.Type typeDefinitions
                                                |> Option.exists (fun definition ->
                                                    validResultApplication result.Type
                                                    && definition.Kind = MirUnion
                                                    && ok.Fields.Length = 1
                                                    && error.Fields.Length = 1
                                                    && (definition.Cases |> List.map _.CaseId |> Set.ofList) = Set.ofList
                                                        [ okCase; errorCase ]))
                                            ->
                                            match verify block.Id assigned facts result, ownership available result with
                                            | Ok(), Ok nextAvailable when propagate ->
                                                merge success (assigned, nextAvailable, Set.add (result, okCase) facts)

                                                merge
                                                    failure
                                                    (assigned, nextAvailable, Set.add (result, errorCase) facts)
                                            | Ok(), Ok _ -> ()
                                            | Error value, _
                                            | _, Error value -> problem <- Some value
                                        | _ -> problem <- Some "MIR038 invalid try Result edges"
                                    | Some(MirGoto target) when ids.Contains(BlockId.value target) ->
                                        if propagate then
                                            merge target (assigned, available, facts)
                                    | Some(MirBranch(condition, whenTrue, whenFalse)) when
                                        condition.Type = builtins.Bool
                                        && ids.Contains(BlockId.value whenTrue)
                                        && ids.Contains(BlockId.value whenFalse)
                                        ->
                                        match
                                            verify block.Id assigned facts condition, ownership available condition
                                        with
                                        | Error value, _
                                        | _, Error value -> problem <- Some value
                                        | Ok(), Ok nextAvailable when propagate ->
                                            match condition.Kind with
                                            | MirCaseTest(receiver, caseId) ->
                                                merge
                                                    whenTrue
                                                    (assigned, nextAvailable, Set.add (receiver, caseId) facts)

                                                merge
                                                    whenFalse
                                                    (assigned, nextAvailable, Set.remove (receiver, caseId) facts)
                                            | _ ->
                                                merge whenTrue (assigned, nextAvailable, facts)
                                                merge whenFalse (assigned, nextAvailable, facts)
                                        | Ok(), Ok _ -> ()
                                    | Some MirUnreachable -> ()
                                    | None -> problem <- Some "MIR014 block has no terminator"
                                    | Some(MirInvoke(target, _, _, _)) ->
                                        let targetName =
                                            body.ImportedFunctions
                                            |> List.tryFind (fun function' -> function'.FunctionId = target)
                                            |> Option.map _.Name
                                            |> Option.defaultValue "<local>"

                                        problem <-
                                            Some
                                                $"MIR015 invalid {expectedPhase} failing invoke target {FunctionId.value target} {targetName} panic={panicFunctions.Contains target}"
                                    | _ ->
                                        problem <- Some $"MIR015 invalid {expectedPhase} terminator {block.Terminator}"

                            let parameterAssignments = parameterLocals

                            incoming.Add(
                                function'.Blocks.Head.Id,
                                (parameterAssignments, parameterAssignments, Set.empty)
                            )

                            queue.Enqueue function'.Blocks.Head.Id

                            while queue.Count > 0 && problem.IsNone do
                                let blockId = queue.Dequeue()
                                reached.Add blockId |> ignore
                                let assigned, available, facts = incoming[blockId]
                                simulate true blocks[blockId] assigned available facts

                            if problem.IsNone then
                                let allAssigned = locals |> Map.toSeq |> Seq.map fst |> Set.ofSeq

                                for block in function'.Blocks do
                                    if problem.IsNone && not (reached.Contains block.Id) then
                                        simulate false block allAssigned allAssigned Set.empty

                            match problem with
                            | Some value -> Error value
                            | None -> Ok()

                effectiveFunctions
                |> List.map verifyFunction
                |> List.tryFind Result.isError
                |> Option.defaultValue (Ok())
                |> Result.bind (fun () ->
                    effectiveFunctions
                    |> List.map verifyCleanupFlow
                    |> List.tryFind Result.isError
                    |> Option.defaultValue (Ok()))
                |> Result.map (fun () -> body)

    let private lowerFunction
        (builtins: BuiltinTypes)
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (fieldDefinitions: Map<FieldId, HirFieldDefinition>)
        (cases: Map<CaseId, HirCaseDefinition>)
        (panicFunctions: Set<FunctionId>)
        (panicInterfaceMethods: Set<FunctionId>)
        (carriesView: TypeId -> bool)
        (body: HirBody)
        =
        let drafts = ResizeArray<BlockDraft>()
        let sourcePoints = ResizeArray<MirSourcePoint>()

        let rec isCopy visiting typeId =
            if
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.StringView
                || typeId = builtins.AllocError
            then
                true
            elif Set.contains typeId visiting then
                true
            else
                match Map.tryFind typeId typeDefinitions with
                | Some definition when definition.MoveOnlyRoot || definition.MustDropRoot -> false
                | Some { Kind = HirBox _ }
                | Some { Kind = HirList _ }
                | Some { Kind = HirOwnedArray _ }
                | Some { Kind = HirMutView _ }
                | Some { Kind = HirMutableSpan _ } -> false
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.forall (fun field -> isCopy (Set.add typeId visiting) field.Type)
                | None -> false

        let createBlock () =
            let block =
                { Id = BlockId.create drafts.Count
                  Instructions = ResizeArray()
                  Terminator = None }

            drafts.Add block
            block

        let addSourcePoint origin (block: BlockDraft) =
            let index = block.Instructions.Count

            if
                sourcePoints
                |> Seq.exists (fun point -> point.BlockId = block.Id && point.Index = index)
                |> not
            then
                sourcePoints.Add
                    { FunctionId = body.FunctionId
                      BlockId = block.Id
                      Index = index
                      Origin = origin }

        let addSourceInstruction origin (block: BlockDraft) instruction =
            addSourcePoint origin block

            block.Instructions.Add instruction

        let boolValue value =
            { Kind = MirBooleanConstant value
              Type = builtins.Bool }

        let rec patternCondition subject pattern =
            match pattern with
            | HirWildcard
            | HirBinding _ -> boolValue true
            | HirInt32Pattern value ->
                { Kind =
                    MirBinary(
                        subject,
                        MirEqual,
                        { Kind = MirInt32Constant value
                          Type = builtins.I32 }
                    )
                  Type = builtins.Bool }
            | HirInt32RangePattern(lower, upper, inclusive) ->
                let constant value =
                    { Kind = MirInt32Constant value
                      Type = builtins.I32 }

                { Kind =
                    MirBinary(
                        { Kind = MirBinary(subject, MirGreaterEqual, constant lower)
                          Type = builtins.Bool },
                        MirAnd,
                        { Kind = MirBinary(subject, (if inclusive then MirLessEqual else MirLess), constant upper)
                          Type = builtins.Bool }
                    )
                  Type = builtins.Bool }
            | HirBooleanPattern value ->
                { Kind = MirBinary(subject, MirEqual, boolValue value)
                  Type = builtins.Bool }
            | HirCasePattern(_, caseId, _) ->
                { Kind = MirCaseTest(subject, caseId)
                  Type = builtins.Bool }
            | HirProductPattern _ -> boolValue true

        let rec bindPattern (block: BlockDraft) (subject: MirValue) (pattern: HirPattern) =
            match pattern with
            | HirWildcard
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ -> ()
            | HirBinding local ->
                let value =
                    match subject.Kind with
                    | MirCasePayload({ Type = ownerType }, caseId, _) when
                        not (isCopy Set.empty ownerType)
                        && (Map.tryFind ownerType typeDefinitions
                            |> Option.exists (fun definition ->
                                definition.Cases
                                |> List.filter (fun candidate -> candidate.CaseId <> caseId)
                                |> List.forall (fun candidate -> candidate.Fields.IsEmpty)))
                        ->
                        { Kind = MirTransfer(true, None, subject)
                          Type = subject.Type }
                    | _ -> subject

                block.Instructions.Add(MirDeclareLocal(local, false, subject.Type))
                block.Instructions.Add(MirStoreLocal(local, value))
            | HirCasePattern(_, caseId, payload) ->
                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.iter (fun (field, pattern) ->
                    bindPattern
                        block
                        { Kind = MirCasePayload(subject, caseId, field.FieldId)
                          Type = field.Type }
                        pattern)
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.iter (fun (fieldId, pattern) ->
                    bindPattern
                        block
                        { Kind = MirField(subject, fieldId)
                          Type = fieldDefinitions[fieldId].Type }
                        pattern)

        let consumesCaseOwner subjectType pattern =
            match Map.tryFind subjectType typeDefinitions, pattern with
            | Some definition, HirCasePattern(_, selectedCase, payload) when not (isCopy Set.empty subjectType) ->
                match definition.Cases |> List.tryFind (fun case -> case.CaseId = selectedCase) with
                | Some selected when selected.Fields.Length = payload.Length ->
                    List.zip selected.Fields payload
                    |> List.forall (fun (_, pattern) ->
                        match pattern with
                        | HirBinding _ -> true
                        | _ -> false)
                    && (definition.Cases
                        |> List.filter (fun case -> case.CaseId <> selectedCase)
                        |> List.forall (fun case -> case.Fields.IsEmpty))
                | _ -> false
            | _ -> false

        let rec branchPattern (block: BlockDraft) subject pattern success failure =
            match pattern with
            | HirWildcard
            | HirBinding _ -> block.Terminator <- Some(MirGoto success)
            | HirInt32Pattern _
            | HirInt32RangePattern _
            | HirBooleanPattern _ ->
                block.Terminator <- Some(MirBranch(patternCondition subject pattern, success, failure))
            | HirCasePattern(_, caseId, payload) ->
                let payloadBlock = createBlock ()

                block.Terminator <-
                    Some(
                        MirBranch(
                            { Kind = MirCaseTest(subject, caseId)
                              Type = builtins.Bool },
                            payloadBlock.Id,
                            failure
                        )
                    )

                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.map (fun (field, pattern) ->
                    { Kind = MirCasePayload(subject, caseId, field.FieldId)
                      Type = field.Type },
                    pattern)
                |> branchPatterns payloadBlock success failure
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.map (fun (fieldId, pattern) ->
                    { Kind = MirField(subject, fieldId)
                      Type = fieldDefinitions[fieldId].Type },
                    pattern)
                |> branchPatterns block success failure

        and branchPatterns (block: BlockDraft) success failure patterns =
            match patterns with
            | [] -> block.Terminator <- Some(MirGoto success)
            | [ subject, pattern ] -> branchPattern block subject pattern success failure
            | (subject, pattern) :: rest ->
                let next = createBlock ()
                branchPattern block subject pattern next.Id failure
                branchPatterns next success failure rest

        let mutable capturedFailureTarget: (LocalId * BlockId * TypeId) option = None

        let rec capturedFailures (expression: HirExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | HirCall(_, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
            | HirInterfaceCall(_, _, _, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
            | HirBoxCreate(_, HirCapture, arguments) -> builtins.AllocError :: many arguments
            | HirListReserve(receiver, additional, HirCapture) -> builtins.AllocError :: many [ receiver; additional ]
            | HirListAdd(_, receiver, value, rejectedType, _, _, HirCapture) -> rejectedType :: many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, rejectedType, _, _, HirCapture) ->
                rejectedType :: many [ receiver; index; value ]
            | HirFail(_, value, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirTryResult(value, _, _, _, _, _, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | HirPass(_, _, _, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _)
            | HirIs(operand, _, _, _) -> capturedFailures operand
            | HirBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | HirProduct(_, values) -> values |> List.collect (snd >> capturedFailures)
            | HirMatch(subject, _, arms, _) ->
                capturedFailures subject
                @ (arms
                   |> List.collect (fun arm ->
                       (arm.Condition |> Option.map capturedFailures |> Option.defaultValue [])
                       @ capturedFailures arm.Value))
            | HirCatch(_, _, handler, _) -> capturedFailures handler
            | HirAttempt _ -> []
            | _ -> []

        let capturedFailure expression =
            match capturedFailures expression |> List.distinct with
            | [ failureType ] -> Some failureType
            | _ -> None

        let lowerFailureConversion (block: BlockDraft) targetType failed conversion =
            match conversion with
            | HirFailureIdentity -> block, failed
            | HirFailureFrom functionId ->
                let arguments =
                    [ { Kind = MirPass(0, Look, false, None, failed)
                        Type = failed.Type } ]

                if panicFunctions.Contains functionId then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirInvokePanic(functionId, arguments, successBlock.Id, panicBlock.Id))
                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = targetType }
                else
                    block,
                    { Kind = MirCall(functionId, arguments)
                      Type = targetType }

        let rec lowerExpressions block expressions =
            match expressions with
            | [] -> block, []
            | expression :: rest ->
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    block, [ value ]
                else
                    let block, values = lowerExpressions block rest
                    block, value :: values

        and lowerExpression (block: BlockDraft) (expression: HirExpression) : BlockDraft * MirValue =
            let terminatedBefore =
                drafts |> Seq.filter _.Terminator.IsSome |> Seq.map _.Id |> Set.ofSeq

            let lowered = lowerExpressionRaw block expression

            drafts
            |> Seq.filter (fun draft -> draft.Terminator.IsSome && not (terminatedBefore.Contains draft.Id))
            |> Seq.iter (addSourcePoint expression.Origin)

            lowered

        and lowerExpressionRaw (block: BlockDraft) (expression: HirExpression) : BlockDraft * MirValue =
            let result kind =
                block, { Kind = kind; Type = expression.Type }

            let lowerBoxArguments block (arguments: HirExpression list) =
                match arguments with
                | [ count; allocator; discharge; ({ Kind = HirCall(_, None, None, _) } as initialize) ] ->
                    let block, values = lowerExpressions block [ count; allocator; discharge ]

                    if block.Terminator.IsSome then
                        block, values
                    else
                        match initialize.Kind with
                        | HirCall(target, None, None, captures) ->
                            let block, captures = lowerExpressions block captures

                            block,
                            values
                            @ [ { Kind = MirCall(target, captures)
                                  Type = initialize.Type } ]
                        | _ -> invalidOp "verified OwnedArray.Create initializer is not a direct callback"
                | _ -> lowerExpressions block arguments

            match expression.Kind with
            | HirInt32Constant value -> result (MirInt32Constant value)
            | HirInt64Constant value -> result (MirInt64Constant value)
            | HirUnsignedConstant value -> result (MirUnsignedConstant value)
            | HirStringConstant value -> result (MirStringConstant value)
            | HirBooleanConstant value -> result (MirBooleanConstant value)
            | HirUnitConstant -> result MirUnitConstant
            | HirPanic ->
                block.Terminator <- Some MirPanic
                result (MirInt32Constant 0)
            | HirTrap ->
                block.Terminator <- Some MirTrap
                result (MirInt32Constant 0)
            | HirLocal local -> result (MirLoadLocal local)
            | HirFunctionAddress target -> result (MirFunctionAddress target)
            | HirTransfer(retires, disarm, transferred) ->
                let block, transferred = lowerExpression block transferred

                block,
                { Kind = MirTransfer(retires, disarm, transferred)
                  Type = expression.Type }
            | HirPass(index, mode, retires, disarm, passed) ->
                let block, passed = lowerExpression block passed

                block,
                { Kind = MirPass(index, mode, retires, disarm, passed)
                  Type = expression.Type }
            | HirCall(target, None, None, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                elif panicFunctions.Contains target then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirInvokePanic(target, arguments, successBlock.Id, panicBlock.Id))
                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirCall(target, arguments)
                      Type = expression.Type }
            | HirBoxCreate(payloadType, HirPropagate conversion, arguments) ->
                let block, arguments = lowerBoxArguments block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirBoxCreate(payloadType, expression.Type, arguments, successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = builtins.AllocError }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue builtins.AllocError)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirBoxCreate(payloadType, HirCapture, arguments) ->
                let block, arguments = lowerBoxArguments block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = builtins.AllocError ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        block.Terminator <-
                            Some(
                                MirBoxCreate(payloadType, expression.Type, arguments, successBlock.Id, failureBlock.Id)
                            )

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = builtins.AllocError }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured Box allocation has the wrong boundary type"
                    | None -> invalidOp "captured Box allocation escaped catch/attempt HIR"
            | HirListReserve(receiver, additional, HirPropagate conversion) ->
                let block, values = lowerExpressions block [ receiver; additional ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(MirListReserve(values[0], values[1], successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = builtins.AllocError }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue builtins.AllocError)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirListReserve(receiver, additional, HirCapture) ->
                let block, values = lowerExpressions block [ receiver; additional ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = builtins.AllocError ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id
                        block.Terminator <- Some(MirListReserve(values[0], values[1], successBlock.Id, failureBlock.Id))

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = builtins.AllocError }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured List reservation has the wrong boundary type"
                    | None -> invalidOp "captured List reservation escaped catch/attempt HIR"
            | HirListAdd(smallList, receiver, value, rejectedType, valueField, errorField, failure) ->
                let block, values = lowerExpressions block [ receiver; value ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, operationFailureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    let receiver, value = values[0], values[1]

                    block.Terminator <-
                        if smallList then
                            Some(MirSmallListAdd(receiver, value, successBlock.Id, operationFailureBlock.Id))
                        else
                            Some(
                                MirListReserve(
                                    receiver,
                                    { Kind = MirUnsignedConstant 1UL
                                      Type = builtins.USize },
                                    successBlock.Id,
                                    operationFailureBlock.Id
                                )
                            )

                    if not smallList then
                        successBlock.Instructions.Add(
                            MirEvaluate
                                { Kind = MirBinary(receiver, MirListAddReserved, value)
                                  Type = builtins.Unit }
                        )

                    let returnedValue =
                        match value.Kind with
                        | MirPass(_, Take, false, None, passed) -> passed
                        | MirPass(_, Take, retires, cleanup, passed) ->
                            { Kind = MirTransfer(retires, cleanup, passed)
                              Type = passed.Type }
                        | _ -> invalidOp "verified List.Add value has no Take passing form"

                    let rejected =
                        { Kind =
                            MirProduct(
                                rejectedType,
                                [ valueField, returnedValue
                                  errorField,
                                  if smallList then
                                      let errorType = fieldDefinitions[errorField].Type
                                      let full = typeDefinitions[errorType].Cases.Head.CaseId

                                      { Kind = MirSumCase(errorType, full, [])
                                        Type = errorType }
                                  else
                                      { Kind = MirInvokeFailure predecessor
                                        Type = builtins.AllocError } ]
                            )
                          Type = rejectedType }

                    match failure with
                    | HirPropagate conversion ->
                        let failureEnd, failed =
                            lowerFailureConversion
                                operationFailureBlock
                                (body.FailureType |> Option.defaultValue rejectedType)
                                rejected
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | HirCapture ->
                        match capturedFailureTarget with
                        | Some(errorLocal, failureTarget, targetType) when targetType = rejectedType ->
                            operationFailureBlock.Instructions.Add(MirStoreLocal(errorLocal, rejected))
                            operationFailureBlock.Terminator <- Some(MirGoto failureTarget)
                        | Some _ -> invalidOp "captured List.Add has the wrong boundary type"
                        | None -> invalidOp "captured List.Add escaped catch/attempt HIR"

                    successBlock,
                    { Kind =
                        if smallList then
                            MirUnitConstant
                        else
                            MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure) ->
                let block, values = lowerExpressions block [ receiver; index; value ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, operationFailureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    let receiver, index, value = values[0], values[1], values[2]

                    block.Terminator <-
                        Some(MirSmallListSet(receiver, index, value, successBlock.Id, operationFailureBlock.Id))

                    let returnedValue =
                        match value.Kind with
                        | MirPass(_, Take, false, None, passed) -> passed
                        | MirPass(_, Take, retires, cleanup, passed) ->
                            { Kind = MirTransfer(retires, cleanup, passed)
                              Type = passed.Type }
                        | _ -> invalidOp "verified SmallList.Set value has no Take passing form"

                    let errorType = fieldDefinitions[errorField].Type
                    let outOfBounds = typeDefinitions[errorType].Cases.Head.CaseId

                    let rejected =
                        { Kind =
                            MirProduct(
                                rejectedType,
                                [ valueField, returnedValue
                                  errorField,
                                  { Kind = MirSumCase(errorType, outOfBounds, [])
                                    Type = errorType } ]
                            )
                          Type = rejectedType }

                    match failure with
                    | HirPropagate conversion ->
                        let failureEnd, failed =
                            lowerFailureConversion
                                operationFailureBlock
                                (body.FailureType |> Option.defaultValue rejectedType)
                                rejected
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | HirCapture ->
                        match capturedFailureTarget with
                        | Some(errorLocal, failureTarget, targetType) when targetType = rejectedType ->
                            operationFailureBlock.Instructions.Add(MirStoreLocal(errorLocal, rejected))
                            operationFailureBlock.Terminator <- Some(MirGoto failureTarget)
                        | Some _ -> invalidOp "captured SmallList.Set has the wrong boundary type"
                        | None -> invalidOp "captured SmallList.Set escaped catch/attempt HIR"

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCall(target, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    if panicFunctions.Contains target then
                        let panicBlock = createBlock ()

                        block.Terminator <-
                            Some(
                                MirInvokeFailurePanic(
                                    target,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id,
                                    panicBlock.Id
                                )
                            )

                        panicBlock.Terminator <- Some MirPanic
                    else
                        block.Terminator <- Some(MirInvoke(target, arguments, successBlock.Id, failureBlock.Id))

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = failureType }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue failureType)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCall(target, Some failureType, Some HirCapture, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        if panicFunctions.Contains target then
                            let panicBlock = createBlock ()

                            block.Terminator <-
                                Some(
                                    MirInvokeFailurePanic(
                                        target,
                                        arguments,
                                        successBlock.Id,
                                        failureBlock.Id,
                                        panicBlock.Id
                                    )
                                )

                            panicBlock.Terminator <- Some MirPanic
                        else
                            block.Terminator <- Some(MirInvoke(target, arguments, successBlock.Id, failureBlock.Id))

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = failureType }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured failure call has the wrong boundary type"
                    | None -> invalidOp "captured failure call escaped catch/attempt HIR"
            | HirCall _ -> invalidOp "malformed HIR call failure metadata"
            | HirInterfaceCall(subject, interfaceId, target, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    if panicInterfaceMethods.Contains target then
                        let panicBlock = createBlock ()

                        block.Terminator <-
                            Some(
                                MirInterfaceInvokeFailurePanic(
                                    subject,
                                    interfaceId,
                                    target,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id,
                                    panicBlock.Id
                                )
                            )

                        panicBlock.Terminator <- Some MirPanic
                    else
                        block.Terminator <-
                            Some(
                                MirInterfaceInvoke(
                                    subject,
                                    interfaceId,
                                    target,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id
                                )
                            )

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = failureType }

                    let failureEnd, failed =
                        lowerFailureConversion
                            failureBlock
                            (body.FailureType |> Option.defaultValue failureType)
                            failed
                            conversion

                    failureEnd.Terminator <- Some(MirFail failed)

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirInterfaceCall(subject, interfaceId, target, Some failureType, Some HirCapture, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        if panicInterfaceMethods.Contains target then
                            let panicBlock = createBlock ()

                            block.Terminator <-
                                Some(
                                    MirInterfaceInvokeFailurePanic(
                                        subject,
                                        interfaceId,
                                        target,
                                        arguments,
                                        successBlock.Id,
                                        failureBlock.Id,
                                        panicBlock.Id
                                    )
                                )

                            panicBlock.Terminator <- Some MirPanic
                        else
                            block.Terminator <-
                                Some(
                                    MirInterfaceInvoke(
                                        subject,
                                        interfaceId,
                                        target,
                                        arguments,
                                        successBlock.Id,
                                        failureBlock.Id
                                    )
                                )

                        failureBlock.Instructions.Add(
                            MirStoreLocal(
                                errorLocal,
                                { Kind = MirInvokeFailure predecessor
                                  Type = failureType }
                            )
                        )

                        failureBlock.Terminator <- Some(MirGoto failureTarget)

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | Some _ -> invalidOp "captured interface failure call has the wrong boundary type"
                    | None -> invalidOp "captured interface failure call escaped catch/attempt HIR"
            | HirInterfaceCall(subject, interfaceId, target, None, None, arguments) ->
                let block, arguments = lowerExpressions block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                elif panicInterfaceMethods.Contains target then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(
                            MirInterfaceInvokePanic(
                                subject,
                                interfaceId,
                                target,
                                arguments,
                                successBlock.Id,
                                panicBlock.Id
                            )
                        )

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirInterfaceCall(subject, interfaceId, target, arguments)
                      Type = expression.Type }
            | HirInterfaceCall _ -> invalidOp "malformed HIR interface call failure metadata"
            | HirOpaquePack(implementer, value) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirOpaquePack(implementer, value)
                  Type = expression.Type }
            | HirErasedPack(implementer, interfaceId, value) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirErasedPack(implementer, interfaceId, value)
                  Type = expression.Type }
            | HirUnary(HirNegate, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirNegate, operand)
                  Type = expression.Type }
            | HirUnary(HirNot, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirNot, operand)
                  Type = expression.Type }
            | HirUnary(HirUSizeFromU8, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirUSizeFromU8, operand)
                  Type = expression.Type }
            | HirUnary(HirViewRead, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirViewRead, operand)
                  Type = expression.Type }
            | HirUnary(HirStringByteCount, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirStringByteCount, operand)
                  Type = expression.Type }
            | HirUnary(HirBoxGet, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirBoxGet, operand)
                  Type = expression.Type }
            | HirUnary(HirBoxGetMut, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirBoxGetMut, operand)
                  Type = expression.Type }
            | HirUnary(HirSpanCount, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirSpanCount, operand)
                  Type = expression.Type }
            | HirUnary(HirMutableSpanCount, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirMutableSpanCount, operand)
                  Type = expression.Type }
            | HirUnary(HirMutableSpanAsSpan, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirMutableSpanAsSpan, operand)
                  Type = expression.Type }
            | HirUnary(HirSpanUtf8View, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirSpanUtf8View, operand)
                  Type = expression.Type }
            | HirUnary(HirStringAsBytes, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirStringAsBytes, operand)
                  Type = expression.Type }
            | HirUnary((HirFixedArrayCount | HirFixedArrayAsSpan | HirFixedArrayAsMutableSpan as operation), operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirFixedArrayCount -> MirFixedArrayCount
                    | HirFixedArrayAsSpan -> MirFixedArrayAsSpan
                    | HirFixedArrayAsMutableSpan -> MirFixedArrayAsMutableSpan
                    | _ -> invalidOp "unreachable fixed-array intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary((HirSpanIter | HirMutableSpanIter | HirMutableSpanMut | HirSpanNext | HirMutableSpanNext as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirSpanIter -> MirSpanIter
                    | HirMutableSpanIter -> MirMutableSpanIter
                    | HirMutableSpanMut -> MirMutableSpanMut
                    | HirSpanNext -> MirSpanNext
                    | HirMutableSpanNext -> MirMutableSpanNext
                    | _ -> invalidOp "unreachable span iterator intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary((HirListCount | HirListCapacity | HirListIsEmpty | HirListAsSpan | HirListAsMutableSpan | HirListIntoIter | HirListNext | HirListDischargeRemaining | HirOwnedArrayFromList | HirSmallListCreate | HirSmallListDischargeRemaining | HirSmallListCount | HirSmallListCapacity | HirSmallListClear | HirSmallListIntoIter | HirSmallListAsSpan | HirSmallListAsMutableSpan as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirListCount -> MirListCount
                    | HirListCapacity -> MirListCapacity
                    | HirListIsEmpty -> MirListIsEmpty
                    | HirListAsSpan -> MirListAsSpan
                    | HirListAsMutableSpan -> MirListAsMutableSpan
                    | HirListIntoIter -> MirListIntoIter
                    | HirListNext -> MirListNext
                    | HirListDischargeRemaining -> MirListDischargeRemaining
                    | HirOwnedArrayFromList -> MirOwnedArrayFromList
                    | HirSmallListCreate -> MirSmallListCreate
                    | HirSmallListDischargeRemaining -> MirSmallListDischargeRemaining
                    | HirSmallListCount -> MirSmallListCount
                    | HirSmallListCapacity -> MirSmallListCapacity
                    | HirSmallListClear -> MirSmallListClear
                    | HirSmallListIntoIter -> MirSmallListIntoIter
                    | HirSmallListAsSpan -> MirSmallListAsSpan
                    | HirSmallListAsMutableSpan -> MirSmallListAsMutableSpan
                    | _ -> invalidOp "unreachable list intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirBinary(left, operation, right) ->
                let block, left = lowerExpression block left

                let block, right =
                    if block.Terminator.IsSome then
                        block, left
                    else
                        lowerExpression block right

                let operation =
                    match operation with
                    | HirAdd -> MirAdd
                    | HirSubtract -> MirSubtract
                    | HirMultiply -> MirMultiply
                    | HirDivide -> MirDivide
                    | HirRemainder -> MirRemainder
                    | HirEqual -> MirEqual
                    | HirNotEqual -> MirNotEqual
                    | HirLess -> MirLess
                    | HirLessEqual -> MirLessEqual
                    | HirGreater -> MirGreater
                    | HirGreaterEqual -> MirGreaterEqual
                    | HirStringGetByteChecked -> MirStringGetByteChecked
                    | HirSpanPrefix -> MirSpanPrefix
                    | HirSpanGetChecked -> MirSpanGetChecked
                    | HirMutableSpanGetChecked -> MirMutableSpanGetChecked
                    | HirMutableSpanGetMutChecked -> MirMutableSpanGetMutChecked
                    | HirFixedArrayGetChecked -> MirFixedArrayGetChecked
                    | HirFixedArrayGetMutChecked -> MirFixedArrayGetMutChecked
                    | HirFixedArrayIndex -> MirFixedArrayIndex
                    | HirFixedArrayIntoIter -> MirFixedArrayIntoIter
                    | HirListGetChecked -> MirListGetChecked
                    | HirListAddReserved -> MirListAddReserved
                    | HirSmallListRemove -> MirSmallListRemove
                    | HirSmallListDrain -> MirSmallListDrain

                block,
                { Kind = MirBinary(left, operation, right)
                  Type = expression.Type }
            | HirProduct(typeId, fields) ->
                let block, values = lowerExpressions block (fields |> List.map snd)

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirProduct(typeId, List.zip (fields |> List.map fst) values)
                      Type = expression.Type }
            | HirFixedArray values ->
                let block, values = lowerExpressions block values

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirFixedArrayValue values
                      Type = expression.Type }
            | HirFixedArrayRepeat(value, length) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirFixedArrayRepeat(value, length)
                  Type = expression.Type }
            | HirField(receiver, field) ->
                let block, receiver = lowerExpression block receiver

                block,
                { Kind = MirField(receiver, field)
                  Type = expression.Type }
            | HirSumCase(typeId, caseId, payload) ->
                let block, payload = lowerExpressions block payload

                if block.Terminator.IsSome then
                    block,
                    { payload.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirSumCase(typeId, caseId, payload)
                      Type = expression.Type }
            | HirIs(subject, subjectLocal, pattern, resultLocal) ->
                let block, subject = lowerExpression block subject

                if block.Terminator.IsSome then
                    block, { subject with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                    block.Instructions.Add(MirStoreLocal(subjectLocal, subject))
                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, builtins.Bool))
                    let whenTrue, whenFalse, joinBlock = createBlock (), createBlock (), createBlock ()

                    branchPattern
                        block
                        { Kind = MirLoadLocal subjectLocal
                          Type = subject.Type }
                        pattern
                        whenTrue.Id
                        whenFalse.Id

                    whenTrue.Instructions.Add(MirStoreLocal(resultLocal, boolValue true))
                    whenTrue.Terminator <- Some(MirGoto joinBlock.Id)
                    whenFalse.Instructions.Add(MirStoreLocal(resultLocal, boolValue false))
                    whenFalse.Terminator <- Some(MirGoto joinBlock.Id)

                    joinBlock,
                    { Kind = MirLoadLocal resultLocal
                      Type = builtins.Bool }
            | HirFail(failureLocal, value, failureType, failure) ->
                let block, value = lowerExpression block value

                if block.Terminator.IsSome then
                    block, { value with Type = expression.Type }
                else
                    match failure, capturedFailureTarget with
                    | HirCapture, Some(errorLocal, failureTarget, targetType) when
                        failureType = value.Type && targetType = failureType
                        ->
                        block.Instructions.Add(MirStoreLocal(errorLocal, value))
                        block.Terminator <- Some(MirGoto failureTarget)
                        block, { value with Type = expression.Type }
                    | HirPropagate conversion, _ ->
                        let failureEnd, value = lowerFailureConversion block failureType value conversion
                        failureEnd.Instructions.Add(MirDeclareLocal(failureLocal, false, value.Type))
                        failureEnd.Instructions.Add(MirStoreLocal(failureLocal, value))

                        failureEnd.Terminator <-
                            Some(
                                MirFail
                                    { Kind = MirLoadLocal failureLocal
                                      Type = value.Type }
                            )

                        failureEnd, { value with Type = expression.Type }
                    | _ -> invalidOp "captured fail escaped its boundary"
            | HirCatch(value, errorLocal, handler, resultLocal) ->
                let failureType =
                    match capturedFailure value with
                    | Some value -> value
                    | None -> invalidOp "catch HIR has no stable captured failure type"

                block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                block.Instructions.Add(MirDeclareLocal(errorLocal, false, failureType))
                let failureBlock, joinBlock = createBlock (), createBlock ()
                let previousCapture = capturedFailureTarget
                capturedFailureTarget <- Some(errorLocal, failureBlock.Id, failureType)
                let successEnd, succeeded = lowerExpression block value
                capturedFailureTarget <- previousCapture
                let mutable hasSuccess = false

                if successEnd.Terminator.IsNone then
                    hasSuccess <- true
                    successEnd.Instructions.Add(MirStoreLocal(resultLocal, succeeded))
                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                let handlerEnd, handled = lowerExpression failureBlock handler

                if handlerEnd.Terminator.IsNone then
                    hasSuccess <- true
                    handlerEnd.Instructions.Add(MirStoreLocal(resultLocal, handled))
                    handlerEnd.Terminator <- Some(MirGoto joinBlock.Id)

                if not hasSuccess then
                    joinBlock.Terminator <- Some MirUnreachable

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | HirAttempt(value, okCase, errorCase, resultLocal, errorLocal) ->
                let failureType =
                    match capturedFailure value with
                    | Some value -> value
                    | None -> invalidOp "attempt HIR has no stable captured failure type"

                block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                block.Instructions.Add(MirDeclareLocal(errorLocal, false, failureType))
                let failureBlock, joinBlock = createBlock (), createBlock ()
                let previousCapture = capturedFailureTarget
                capturedFailureTarget <- Some(errorLocal, failureBlock.Id, failureType)
                let successEnd, succeeded = lowerExpression block value
                capturedFailureTarget <- previousCapture

                if successEnd.Terminator.IsNone then
                    successEnd.Instructions.Add(
                        MirStoreLocal(
                            resultLocal,
                            { Kind = MirSumCase(expression.Type, okCase, [ succeeded ])
                              Type = expression.Type }
                        )
                    )

                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                failureBlock.Instructions.Add(
                    MirStoreLocal(
                        resultLocal,
                        { Kind =
                            MirSumCase(
                                expression.Type,
                                errorCase,
                                [ { Kind = MirLoadLocal errorLocal
                                    Type = failureType } ]
                            )
                          Type = expression.Type }
                    )
                )

                failureBlock.Terminator <- Some(MirGoto joinBlock.Id)

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | HirTryResult(value, okCase, okField, errorCase, errorField, resultLocal, failureType, failure) ->
                let block, value = lowerExpression block value

                if block.Terminator.IsSome then
                    block, { value with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, value.Type))
                    block.Instructions.Add(MirStoreLocal(resultLocal, value))

                    let value =
                        { Kind = MirLoadLocal resultLocal
                          Type = value.Type }

                    let successBlock, failureBlock = createBlock (), createBlock ()
                    block.Terminator <- Some(MirTryResult(value, okCase, successBlock.Id, errorCase, failureBlock.Id))

                    let failed =
                        { Kind = MirCasePayload(value, errorCase, errorField)
                          Type = fieldDefinitions[errorField].Type }

                    match failure, capturedFailureTarget with
                    | HirCapture, Some(errorLocal, failureTarget, targetType) when targetType = failureType ->
                        failureBlock.Instructions.Add(MirStoreLocal(errorLocal, failed))
                        failureBlock.Terminator <- Some(MirGoto failureTarget)
                    | HirPropagate conversion, _ ->
                        let failureEnd, failed =
                            lowerFailureConversion
                                failureBlock
                                (body.FailureType |> Option.defaultValue failed.Type)
                                failed
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | _ -> invalidOp "captured try escaped its boundary"

                    successBlock,
                    { Kind = MirCasePayload(value, okCase, okField)
                      Type = expression.Type }
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                let block, subject = lowerExpression block subject

                if block.Terminator.IsSome then
                    block, { subject with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                    block.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                    let subject =
                        { Kind = MirLoadLocal subjectLocal
                          Type = subject.Type }

                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                    let joinBlock = createBlock ()
                    let mutable testBlock = block
                    let mutable hasSuccess = false

                    for arm in arms do
                        let armBlock = createBlock ()
                        let nextTest = createBlock ()

                        branchPattern testBlock subject arm.Pattern armBlock.Id nextTest.Id
                        bindPattern armBlock subject arm.Pattern

                        let valueStart =
                            match arm.Condition with
                            | None -> armBlock
                            | Some conditionExpression ->
                                let valueBlock = createBlock ()

                                match conditionExpression.Kind with
                                | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                                    let conditionEnd, conditionSubject = lowerExpression armBlock subjectExpression

                                    if conditionEnd.Terminator.IsNone then
                                        conditionEnd.Instructions.Add(
                                            MirDeclareLocal(subjectLocal, false, conditionSubject.Type)
                                        )

                                        conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, conditionSubject))

                                        let conditionSubject =
                                            { Kind = MirLoadLocal subjectLocal
                                              Type = conditionSubject.Type }

                                        branchPattern conditionEnd conditionSubject pattern valueBlock.Id nextTest.Id
                                        bindPattern valueBlock conditionSubject pattern
                                    else
                                        valueBlock.Terminator <- Some MirUnreachable
                                | _ ->
                                    let conditionEnd, condition = lowerExpression armBlock conditionExpression

                                    if conditionEnd.Terminator.IsNone then
                                        conditionEnd.Terminator <-
                                            Some(MirBranch(condition, valueBlock.Id, nextTest.Id))
                                    else
                                        valueBlock.Terminator <- Some MirUnreachable

                                valueBlock

                        if valueStart.Terminator.IsNone then
                            let valueEnd, value = lowerExpression valueStart arm.Value

                            if valueEnd.Terminator.IsNone then
                                hasSuccess <- true
                                valueEnd.Instructions.Add(MirStoreLocal(resultLocal, value))
                                valueEnd.Terminator <- Some(MirGoto joinBlock.Id)

                        testBlock <- nextTest

                    testBlock.Terminator <- Some MirUnreachable

                    if not hasSuccess then
                        joinBlock.Terminator <- Some MirUnreachable

                    joinBlock,
                    { Kind = MirLoadLocal resultLocal
                      Type = expression.Type }

        let runDefers (block: BlockDraft) targetDepth active =
            let count = List.length active - targetDepth
            let cleanupIds = List.take count active

            if not cleanupIds.IsEmpty then
                block.Instructions.Add(MirRunCleanups cleanupIds)

            List.skip count active

        let rec disarmedCleanups (expression: HirExpression) =
            let many values = values |> List.collect disarmedCleanups

            match expression.Kind with
            | HirTransfer(_, cleanup, nested)
            | HirPass(_, _, _, cleanup, nested) -> (cleanup |> Option.toList) @ disarmedCleanups nested
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values)
            | HirSumCase(_, _, values) -> many values
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _) -> disarmedCleanups nested
            | HirBinary(left, _, right) -> disarmedCleanups left @ disarmedCleanups right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> disarmedCleanups)
            | HirMatch(subject, _, arms, _) -> disarmedCleanups subject
            | HirFail(_, value, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _)
            | HirAttempt(value, _, _, _, _) -> disarmedCleanups value
            | HirCatch(value, _, _, _) -> disarmedCleanups value
            | _ -> []

        let afterExpression active expression =
            let disarmed = disarmedCleanups expression |> Set.ofList
            active |> List.filter (disarmed.Contains >> not)

        let rec containsBreakForCurrentLoop statement =
            match statement with
            | HirBreak _ -> true
            | HirIf(_, yes, no, _) -> (yes @ no) |> List.exists containsBreakForCurrentLoop
            | HirWhile(_, body, _)
            | HirBlock(body, _) -> body |> List.exists containsBreakForCurrentLoop
            | HirLoop _ -> false
            | _ -> false

        let rec lowerStatements (current: BlockDraft option) breakTarget continueTarget scopeDepth active statements =
            match current, statements with
            | Some block, [] -> Some block, runDefers block scopeDepth active
            | None, _ -> None, active
            | Some block, statement :: rest ->
                let next, nextActive =
                    match statement with
                    | HirLocalDeclaration(local, mutable', expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsSome then
                            None, nextActive
                        else
                            addSourceInstruction origin block (MirDeclareLocal(local, mutable', value.Type))
                            addSourceInstruction origin block (MirStoreLocal(local, value))
                            Some block, nextActive
                    | HirAssignment(local, expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsSome then
                            None, nextActive
                        else
                            addSourceInstruction origin block (MirStoreLocal(local, value))
                            Some block, nextActive
                    | HirFieldAssignment(target, expression, origin) ->
                        let rec place path (target: HirExpression) =
                            match target.Kind with
                            | HirLocal local -> Some(local, path)
                            | HirField(receiver, field) -> place ((receiver.Type, field) :: path) receiver
                            | _ -> None

                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        match block.Terminator, place [] target with
                        | Some _, _ -> None, nextActive
                        | None, Some(local, path) ->
                            addSourceInstruction origin block (MirStoreField(local, path, value))
                            Some block, nextActive
                        | None, None -> invalidOp "verified HIR field assignment has no local place root"
                    | HirExpressionStatement(expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsSome then
                            None, nextActive
                        else
                            addSourceInstruction origin block (MirEvaluate value)
                            Some block, nextActive
                    | HirReturn(returnLocal, expression, origin) ->
                        let nextActive = afterExpression active expression
                        let block, value = lowerExpression block expression

                        if block.Terminator.IsNone then
                            if carriesView value.Type && nextActive.IsEmpty then
                                block.Terminator <- Some(MirReturn value)
                            else
                                addSourceInstruction origin block (MirDeclareLocal(returnLocal, false, value.Type))
                                addSourceInstruction origin block (MirStoreLocal(returnLocal, value))
                                runDefers block 0 nextActive |> ignore

                                block.Terminator <-
                                    Some(
                                        MirReturn
                                            { Kind = MirLoadLocal returnLocal
                                              Type = value.Type }
                                    )

                            addSourcePoint origin block

                        None, active
                    | HirIf(condition, whenTrue, whenFalse, _) ->
                        let conditionExpression = condition
                        let conditionActive = afterExpression active conditionExpression

                        let trueBlock, falseBlock, joinBlock =
                            createBlock (), createBlock (), createBlock ()

                        let mutable conditionContinues = true

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression block subjectExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                                conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                                let subject =
                                    { Kind = MirLoadLocal subjectLocal
                                      Type = subject.Type }

                                branchPattern conditionEnd subject pattern trueBlock.Id falseBlock.Id
                                bindPattern trueBlock subject pattern

                                if consumesCaseOwner subject.Type pattern then
                                    falseBlock.Instructions.Add(
                                        MirEvaluate
                                            { Kind = MirTransfer(true, None, subject)
                                              Type = subject.Type }
                                    )
                        | _ ->
                            let conditionEnd, condition = lowerExpression block conditionExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Terminator <- Some(MirBranch(condition, trueBlock.Id, falseBlock.Id))

                        if not conditionContinues then
                            trueBlock.Terminator <- Some MirUnreachable
                            falseBlock.Terminator <- Some MirUnreachable
                            joinBlock.Terminator <- Some MirUnreachable
                            None, active
                        else
                            let trueEnd, _ =
                                lowerStatements
                                    (Some trueBlock)
                                    breakTarget
                                    continueTarget
                                    conditionActive.Length
                                    conditionActive
                                    whenTrue

                            let falseEnd, _ =
                                lowerStatements
                                    (Some falseBlock)
                                    breakTarget
                                    continueTarget
                                    conditionActive.Length
                                    conditionActive
                                    whenFalse

                            for ending in [ trueEnd; falseEnd ] do
                                match ending with
                                | Some value -> value.Terminator <- Some(MirGoto joinBlock.Id)
                                | None -> ()

                            if trueEnd.IsNone && falseEnd.IsNone then
                                joinBlock.Terminator <- Some MirUnreachable
                                None, conditionActive
                            else
                                Some joinBlock, conditionActive
                    | HirWhile(condition, body, _) ->
                        let conditionExpression = condition

                        let conditionBlock, bodyBlock, exitBlock =
                            createBlock (), createBlock (), createBlock ()

                        block.Terminator <- Some(MirGoto conditionBlock.Id)

                        let mutable conditionContinues = true

                        match conditionExpression.Kind with
                        | HirIs(subjectExpression, subjectLocal, pattern, _) ->
                            let conditionEnd, subject = lowerExpression conditionBlock subjectExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Instructions.Add(MirDeclareLocal(subjectLocal, false, subject.Type))
                                conditionEnd.Instructions.Add(MirStoreLocal(subjectLocal, subject))

                                let subject =
                                    { Kind = MirLoadLocal subjectLocal
                                      Type = subject.Type }

                                if consumesCaseOwner subject.Type pattern then
                                    let emptyBlock = createBlock ()
                                    branchPattern conditionEnd subject pattern bodyBlock.Id emptyBlock.Id
                                    bindPattern bodyBlock subject pattern

                                    emptyBlock.Instructions.Add(
                                        MirEvaluate
                                            { Kind = MirTransfer(true, None, subject)
                                              Type = subject.Type }
                                    )

                                    emptyBlock.Terminator <- Some(MirGoto exitBlock.Id)
                                else
                                    branchPattern conditionEnd subject pattern bodyBlock.Id exitBlock.Id
                                    bindPattern bodyBlock subject pattern
                        | _ ->
                            let conditionEnd, condition = lowerExpression conditionBlock conditionExpression

                            if conditionEnd.Terminator.IsSome then
                                conditionContinues <- false
                            else
                                conditionEnd.Terminator <- Some(MirBranch(condition, bodyBlock.Id, exitBlock.Id))

                        if not conditionContinues then
                            bodyBlock.Terminator <- Some MirUnreachable
                            exitBlock.Terminator <- Some MirUnreachable
                            None, active
                        else
                            match
                                lowerStatements
                                    (Some bodyBlock)
                                    (Some(exitBlock.Id, active.Length))
                                    (Some(conditionBlock.Id, active.Length))
                                    active.Length
                                    active
                                    body
                                |> fst
                            with
                            | Some ending -> ending.Terminator <- Some(MirGoto conditionBlock.Id)
                            | None -> ()

                            Some exitBlock, active
                    | HirLoop(body, _) ->
                        let bodyBlock, exitBlock = createBlock (), createBlock ()
                        let exits = body |> List.exists containsBreakForCurrentLoop
                        block.Terminator <- Some(MirGoto bodyBlock.Id)

                        match
                            lowerStatements
                                (Some bodyBlock)
                                (Some(exitBlock.Id, active.Length))
                                (Some(bodyBlock.Id, active.Length))
                                active.Length
                                active
                                body
                            |> fst
                        with
                        | Some ending -> ending.Terminator <- Some(MirGoto bodyBlock.Id)
                        | None -> ()

                        if exits then
                            Some exitBlock, active
                        else
                            exitBlock.Terminator <- Some MirUnreachable
                            None, active
                    | HirBreak _ ->
                        match breakTarget with
                        | Some(target, targetDepth) ->
                            runDefers block targetDepth active |> ignore
                            block.Terminator <- Some(MirGoto target)
                            None, active
                        | None -> None, active
                    | HirContinue _ ->
                        match continueTarget with
                        | Some(target, targetDepth) ->
                            runDefers block targetDepth active |> ignore
                            block.Terminator <- Some(MirGoto target)
                            None, active
                        | None -> None, active
                    | HirDefer(cleanupId, target, captures, _) ->
                        block.Instructions.Add(MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)))
                        Some block, cleanupId :: active
                    | HirUse(cleanupId, local, target, expression, _) ->
                        let nextActive = afterExpression active expression
                        let actionBlock, value = lowerExpression block expression

                        if actionBlock.Terminator.IsSome then
                            None, nextActive
                        else
                            actionBlock.Instructions.Add(MirDeclareLocal(local, true, value.Type))
                            actionBlock.Instructions.Add(MirStoreLocal(local, value))

                            actionBlock.Instructions.Add(
                                MirRegisterCleanup(cleanupId, MirStaticCleanup(local, value.Type, target))
                            )

                            Some actionBlock, cleanupId :: nextActive
                    | HirBlock(statements, _) ->
                        lowerStatements (Some block) breakTarget continueTarget active.Length active statements

                lowerStatements next breakTarget continueTarget scopeDepth nextActive rest

        let entry = createBlock ()
        lowerStatements (Some entry) None None 0 [] body.Statements |> ignore

        { FunctionId = body.FunctionId
          BodyId = body.BodyId
          OwnerTypeId = body.OwnerTypeId
          HasReceiver = body.HasReceiver
          IsCleanup = body.IsCleanup
          Pure = body.Pure
          NoAlloc = body.NoAlloc
          Relations = body.Relations
          Parameters =
            body.Parameters
            |> List.map (fun parameter ->
                { LocalId = parameter.LocalId
                  Role = parameter.Role
                  Mode = parameter.Mode
                  Type = parameter.Type })
          TakeFailureDispositions = body.TakeFailureDispositions
          ResultType = body.ResultType
          FailureType = body.FailureType
          Blocks =
            drafts
            |> Seq.map (fun (block: BlockDraft) ->
                ({ Id = block.Id
                   Instructions = block.Instructions |> Seq.toList
                   Terminator = block.Terminator }
                : MirBlock))
            |> Seq.toList },
        (sourcePoints |> Seq.toList)

    let lower builtins (verifiedHir: VerifiedHir) =
        let hir = Hir.value verifiedHir

        let panicFunctions, _ = Hir.exitFacts verifiedHir

        let panicInterfaceMethods =
            hir.Conformances
            |> List.collect _.MethodBindings
            |> List.choose (fun (slot, target) -> if panicFunctions.Contains target then Some slot else None)
            |> Set.ofList

        let templates =
            hir.TypeTemplates
            |> List.map (fun template -> template.Definition.TypeId, template)
            |> Map.ofList

        let applications =
            hir.TypeApplications
            |> List.map (fun application -> application.TypeId, application)
            |> Map.ofList

        let applicationsByKey =
            hir.TypeApplications
            |> List.map (fun application -> (application.TemplateTypeId, application.Arguments), application)
            |> Map.ofList

        let fixedArrays =
            hir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let fixedArraysByKey =
            hir.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let substitute substitution root =
            let resolved = Dictionary<TypeId, TypeId>()
            let active = HashSet<TypeId>()
            let pending = Stack<TypeId * bool>()
            pending.Push(root, false)

            let value typeId =
                match resolved.TryGetValue typeId with
                | true, replacement -> replacement
                | false, _ -> typeId

            while pending.Count > 0 do
                let typeId, expanded = pending.Pop()

                match Map.tryFind typeId substitution with
                | Some replacement -> resolved[typeId] <- replacement
                | None when resolved.ContainsKey typeId -> ()
                | None when expanded ->
                    active.Remove typeId |> ignore

                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | None, None -> resolved[typeId] <- typeId
                    | None, Some array ->
                        let element = value array.ElementTypeId

                        resolved[typeId] <-
                            Map.tryFind (element, array.Length) fixedArraysByKey
                            |> Option.defaultValue typeId
                    | Some application, _ ->
                        let arguments = application.Arguments |> List.map value

                        resolved[typeId] <-
                            applicationsByKey
                            |> Map.tryFind (application.TemplateTypeId, arguments)
                            |> Option.map _.TypeId
                            |> Option.defaultValue typeId
                | None when active.Add typeId ->
                    pending.Push(typeId, true)

                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | Some application, _ ->
                        application.Arguments
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, Some array -> pending.Push(array.ElementTypeId, false)
                    | _ -> ()
                | None -> resolved[typeId] <- typeId

            value root

        let materializedApplications =
            hir.TypeApplications
            |> List.choose (fun application ->
                templates
                |> Map.tryFind application.TemplateTypeId
                |> Option.map (fun template ->
                    let substitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    let fieldIds = application.FieldIds |> Map.ofList
                    let caseIds = application.CaseIds |> Map.ofList

                    let lowerField (field: HirFieldDefinition) =
                        { field with
                            FieldId = fieldIds[field.FieldId]
                            Type = substitute substitution field.Type }

                    { template.Definition with
                        TypeId = application.TypeId
                        Kind =
                            match template.Definition.Kind with
                            | HirOpaque representation -> HirOpaque(substitute substitution representation)
                            | kind -> kind
                        Fields = template.Definition.Fields |> List.map lowerField
                        Cases =
                            template.Definition.Cases
                            |> List.map (fun case ->
                                { case with
                                    CaseId = caseIds[case.CaseId]
                                    Fields = case.Fields |> List.map lowerField }) }))

        let allTypes = hir.Types @ materializedApplications

        let typeDefinitions =
            allTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rec carriesView visiting typeId =
            if typeId = builtins.StringView then
                true
            elif
                typeId = builtins.I32
                || typeId = builtins.I64
                || typeId = builtins.U8
                || typeId = builtins.U16
                || typeId = builtins.U32
                || typeId = builtins.USize
                || typeId = builtins.Bool
                || typeId = builtins.Unit
                || typeId = builtins.Allocator
                || typeId = builtins.AllocError
            then
                false
            elif Set.contains typeId visiting then
                false
            else
                match Map.tryFind typeId typeDefinitions with
                | None when fixedArrays.ContainsKey typeId ->
                    let array = fixedArrays[typeId]
                    array.Length <> 0UL && carriesView (Set.add typeId visiting) array.ElementTypeId
                | None -> true
                | Some definition when
                    definition.Kind = HirViewStruct
                    || (match definition.Kind with
                        | HirView _
                        | HirMutView _
                        | HirSpan _
                        | HirMutableSpan _ -> true
                        | _ -> false)
                    ->
                    true
                | Some { Kind = HirOpaque representation } -> carriesView (Set.add typeId visiting) representation
                | Some definition ->
                    (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                    |> List.exists (fun field -> carriesView (Set.add typeId visiting) field.Type)

        let carriesView = carriesView Set.empty

        let cases =
            allTypes
            |> List.collect _.Cases
            |> List.map (fun case -> case.CaseId, case)
            |> Map.ofList

        let fieldDefinitions =
            allTypes
            |> List.collect (fun definition -> definition.Fields @ (definition.Cases |> List.collect _.Fields))
            |> List.map (fun field -> field.FieldId, field)
            |> Map.ofList

        let lowerField (field: HirFieldDefinition) : MirFieldDefinition =
            { FieldId = field.FieldId
              Name = field.Name
              Type = field.Type }

        let lowerConstant (value: HirExpression) =
            match value.Kind with
            | HirInt32Constant number ->
                { Kind = MirInt32Constant number
                  Type = value.Type }
            | HirInt64Constant number ->
                { Kind = MirInt64Constant number
                  Type = value.Type }
            | HirUnsignedConstant number ->
                { Kind = MirUnsignedConstant number
                  Type = value.Type }
            | HirBooleanConstant boolean ->
                { Kind = MirBooleanConstant boolean
                  Type = value.Type }
            | _ -> failwith "verified associated const is not primitive"

        let lowerBody =
            lowerFunction
                builtins
                typeDefinitions
                fieldDefinitions
                cases
                panicFunctions
                panicInterfaceMethods
                carriesView

        let loweredTemplates =
            hir.FunctionTemplates
            |> List.map (fun template -> template, lowerBody template.Body)

        let loweredBodies = hir.Bodies |> List.map (fun body -> body, lowerBody body)

        let rec localOrigins functionId statement =
            match statement with
            | HirLocalDeclaration(local, _, _, origin)
            | HirUse(_, local, _, _, origin) ->
                [ { FunctionId = functionId
                    LocalId = local
                    Origin = origin } ]
            | HirIf(_, yes, no, _) -> (yes @ no) |> List.collect (localOrigins functionId)
            | HirWhile(_, body, _)
            | HirLoop(body, _)
            | HirBlock(body, _) -> body |> List.collect (localOrigins functionId)
            | _ -> []

        let sourceBlocks =
            (loweredTemplates |> List.map (fun (_, (function', _)) -> function'))
            @ (loweredBodies |> List.map (fun (_, (function', _)) -> function'))
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.map (fun block -> function'.FunctionId, block.Id, block.Instructions.Length))

        let sourceLocals =
            ((hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies)
            |> List.collect (fun body ->
                (body.Parameters
                 |> List.map (fun parameter -> body.FunctionId, parameter.LocalId))
                @ (body.Statements
                   |> List.collect (localOrigins body.FunctionId)
                   |> List.map (fun origin -> origin.FunctionId, origin.LocalId)))
            |> List.distinct

        let sourcePoints =
            (loweredTemplates |> List.collect (fun (_, (_, points)) -> points))
            @ (loweredBodies |> List.collect (fun (_, (_, points)) -> points))

        let functionOrigins =
            (hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies
            |> List.map (fun body ->
                { FunctionId = body.FunctionId
                  Origin = body.Origin })

        let sourceLocalOrigins =
            ((hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies)
            |> List.collect (fun body ->
                (body.Parameters
                 |> List.map (fun parameter ->
                     { FunctionId = body.FunctionId
                       LocalId = parameter.LocalId
                       Origin = parameter.Origin }))
                @ (body.Statements |> List.collect (localOrigins body.FunctionId)))

        let lowered =
            { Phase = SemanticGeneric
              ModuleName = hir.ModuleName
              MainFunctionId = hir.MainFunctionId
              RequireExecutableEntry = Hir.requiresExecutableEntry verifiedHir
              Types =
                hir.Types
                |> List.map (fun definition ->
                    { TypeId = definition.TypeId
                      Name = definition.Name
                      MoveOnlyRoot = definition.MoveOnlyRoot
                      MustDropRoot = definition.MustDropRoot
                      Kind =
                        match definition.Kind with
                        | HirStruct -> MirStruct
                        | HirViewStruct -> MirViewStruct
                        | HirEnum -> MirEnum
                        | HirFlagsEnum -> MirFlagsEnum
                        | HirUnion -> MirUnion
                        | HirOpaque representation -> MirOpaque representation
                        | HirErasedInterface interfaceId -> MirErasedInterface interfaceId
                        | HirBox payload -> MirBox payload
                        | HirView payload -> MirView payload
                        | HirMutView payload -> MirMutView payload
                        | HirSpan payload -> MirSpan payload
                        | HirMutableSpan payload -> MirMutableSpan payload
                        | HirList payload -> MirList payload
                        | HirSmallList(payload, storage, capacity) -> MirSmallList(payload, storage, capacity)
                        | HirOwnedArray payload -> MirOwnedArray payload
                      Fields = definition.Fields |> List.map lowerField
                      Cases =
                        definition.Cases
                        |> List.map (fun case ->
                            { CaseId = case.CaseId
                              Name = case.Name
                              Fields = case.Fields |> List.map lowerField }) })
              TypeTemplates =
                hir.TypeTemplates
                |> List.map (fun template ->
                    { Definition =
                        { TypeId = template.Definition.TypeId
                          Name = template.Definition.Name
                          MoveOnlyRoot = template.Definition.MoveOnlyRoot
                          MustDropRoot = template.Definition.MustDropRoot
                          Kind =
                            match template.Definition.Kind with
                            | HirStruct -> MirStruct
                            | HirViewStruct -> MirViewStruct
                            | HirEnum -> MirEnum
                            | HirFlagsEnum -> MirFlagsEnum
                            | HirUnion -> MirUnion
                            | HirOpaque representation -> MirOpaque representation
                            | HirErasedInterface interfaceId -> MirErasedInterface interfaceId
                            | HirBox payload -> MirBox payload
                            | HirView payload -> MirView payload
                            | HirMutView payload -> MirMutView payload
                            | HirSpan payload -> MirSpan payload
                            | HirMutableSpan payload -> MirMutableSpan payload
                            | HirList payload -> MirList payload
                            | HirSmallList(payload, storage, capacity) -> MirSmallList(payload, storage, capacity)
                            | HirOwnedArray payload -> MirOwnedArray payload
                          Fields = template.Definition.Fields |> List.map lowerField
                          Cases =
                            template.Definition.Cases
                            |> List.map (fun case ->
                                { CaseId = case.CaseId
                                  Name = case.Name
                                  Fields = case.Fields |> List.map lowerField }) }
                      Parameters = template.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId }) })
              TypeApplications =
                hir.TypeApplications
                |> List.map (fun application ->
                    { TypeId = application.TypeId
                      TemplateTypeId = application.TemplateTypeId
                      Arguments = application.Arguments
                      FieldIds = application.FieldIds
                      CaseIds = application.CaseIds
                      Concrete = application.Concrete })
              FixedArrays =
                hir.FixedArrays
                |> List.map (fun array ->
                    { TypeId = array.TypeId
                      ElementTypeId = array.ElementTypeId
                      Length = array.Length })
              FunctionTemplates =
                loweredTemplates
                |> List.map (fun (template, (function', _)) ->
                    { Function = function'
                      Parameters = template.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId }) })
              FunctionApplications =
                hir.FunctionApplications
                |> List.map (fun application ->
                    { FunctionId = application.FunctionId
                      BodyId = application.BodyId
                      TemplateFunctionId = application.TemplateFunctionId
                      Arguments = application.Arguments
                      LocalIds = application.LocalIds
                      Concrete = application.Concrete })
              ImportedFunctions =
                hir.ImportedFunctions
                |> List.map (fun imported ->
                    { FunctionId = imported.FunctionId
                      Name = imported.Name
                      LinkName = imported.LinkName
                      OwnerTypeId = imported.OwnerTypeId
                      IsCleanup = imported.IsCleanup
                      HasReceiver = imported.HasReceiver
                      ParameterRoles = imported.ParameterRoles
                      ParameterModes = imported.ParameterModes
                      ParameterTypes = imported.ParameterTypes
                      TakeFailureDispositions = imported.TakeFailureDispositions
                      ResultType = imported.ResultType
                      FailureType = imported.FailureType
                      NoAlloc = imported.NoAlloc
                      MayPanic = imported.MayPanic
                      MayTrap = imported.MayTrap
                      Relations = imported.Relations })
              Interfaces =
                hir.Interfaces
                |> List.map (fun interface' ->
                    { InterfaceId = interface'.InterfaceId
                      SelfTypeId = interface'.SelfTypeId
                      FailureConversion = interface'.FailureConversion
                      Parameters =
                        interface'.Parameters
                        |> List.map (fun parameter -> { TypeId = parameter.TypeId })
                      Constraints =
                        interface'.Constraints
                        |> List.map (fun constraint' ->
                            { Subject = constraint'.Subject
                              InterfaceId = constraint'.InterfaceId
                              Arguments = constraint'.Arguments })
                      AssociatedTypes = interface'.AssociatedTypes
                      AssociatedConsts =
                        interface'.AssociatedConsts
                        |> List.map (fun (typeId, value) -> typeId, (value |> Option.map lowerConstant))
                      AssociatedRelations = interface'.AssociatedRelations
                      Methods =
                        interface'.Methods
                        |> List.map (fun method' ->
                            { FunctionId = method'.FunctionId
                              HasReceiver = method'.HasReceiver
                              Parameters =
                                method'.Parameters |> List.map (fun parameter -> { TypeId = parameter.TypeId })
                              ParameterNames = method'.ParameterNames
                              ParameterRoles = method'.ParameterRoles
                              ParameterModes = method'.ParameterModes
                              ParameterTypes = method'.ParameterTypes
                              TakeFailureDispositions = method'.TakeFailureDispositions
                              ResultType = method'.ResultType
                              FailureType = method'.FailureType
                              Pure = method'.Pure
                              NoAlloc = method'.NoAlloc
                              NoPanic = method'.NoPanic
                              NoTrap = method'.NoTrap
                              Relations = method'.Relations
                              RelationApplications = method'.RelationApplications
                              HasDefault = method'.HasDefault }) })
              Conformances =
                hir.Conformances
                |> List.map (fun conformance ->
                    { ConformanceId = conformance.ConformanceId
                      TargetTypeId = conformance.TargetTypeId
                      InterfaceId = conformance.InterfaceId
                      InterfaceArguments = conformance.InterfaceArguments
                      AssociatedTypes = conformance.AssociatedTypes
                      AssociatedConsts = conformance.AssociatedConsts |> List.map lowerConstant
                      AssociatedRelations = conformance.AssociatedRelations
                      MethodBindings = conformance.MethodBindings })
              OpaqueInterfaces =
                hir.OpaqueInterfaces
                |> List.map (fun opaque ->
                    { TypeId = opaque.TypeId
                      FunctionId = opaque.FunctionId
                      InterfaceId = opaque.InterfaceId
                      InterfaceArguments = opaque.InterfaceArguments
                      ImplementerTypeId = opaque.ImplementerTypeId })
              ErasedInterfaces =
                hir.ErasedInterfaces
                |> List.map (fun erased ->
                    { TypeId = erased.TypeId
                      InterfaceId = erased.InterfaceId
                      InterfaceArguments = erased.InterfaceArguments })
              SourceMapProof =
                SourceMapProof(sourceBlocks, sourceLocals, sourcePoints, functionOrigins, sourceLocalOrigins)
              SourceBlocks = sourceBlocks
              SourceLocals = sourceLocals
              SourcePoints = sourcePoints
              FunctionOrigins = functionOrigins
              LocalOrigins = sourceLocalOrigins
              Functions = loweredBodies |> List.map (fun (_, (function', _)) -> function') }

        MirBody(builtins, captureEventEffectAuthority lowered, lowered)

    let private transition expected next (MirBody(builtins, authority, body)) =
        verifyEventEffectAuthority authority body
        |> Result.bind (verifyUnchecked expected builtins)
        |> Result.bind (fun _ ->
            let nextBody = { body with Phase = next } in

            verifyEventEffectAuthority authority nextBody
            |> Result.bind (verifyUnchecked next builtins)
            |> Result.map (fun verified -> MirBody(builtins, authority, verified)))

    let private resolveInterfaceCalls (body: UncheckedMir) =
        let conformances =
            body.Conformances
            |> List.map (fun conformance -> (conformance.TargetTypeId, conformance.InterfaceId), conformance)
            |> Map.ofList

        let opaqueTypes =
            body.OpaqueInterfaces
            |> List.map (fun opaque -> opaque.TypeId, opaque.ImplementerTypeId)
            |> Map.ofList

        let erasedTypes = body.ErasedInterfaces |> List.map _.TypeId |> Set.ofList

        let eraseType typeId =
            Map.tryFind typeId opaqueTypes |> Option.defaultValue typeId

        let rec mapResults transform values =
            match values with
            | [] -> Ok []
            | value :: rest ->
                transform value
                |> Result.bind (fun transformed ->
                    mapResults transform rest
                    |> Result.map (fun transformedRest -> transformed :: transformedRest))

        let rec value (input: MirValue) =
            let result kind =
                Ok
                    { input with
                        Kind = kind
                        Type = eraseType input.Type }

            match input.Kind with
            | MirTransfer(retires, cleanup, transferred) ->
                value transferred
                |> Result.bind (fun transferred -> result (MirTransfer(retires, cleanup, transferred)))
            | MirPass(index, mode, retires, disarm, passed) ->
                value passed
                |> Result.bind (fun passed -> result (MirPass(index, mode, retires, disarm, passed)))
            | MirInterfaceCall(subject, interfaceId, slot, arguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    if erasedTypes.Contains subject then
                        result (MirInterfaceCall(subject, interfaceId, slot, arguments))
                    else
                        let implementer = eraseType subject

                        match Map.tryFind (implementer, interfaceId) conformances with
                        | None ->
                            Error(
                                $"MIR028 no exact conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
                            )
                        | Some conformance ->
                            match conformance.MethodBindings |> List.tryFind (fst >> (=) slot) with
                            | Some(_, target) -> result (MirCall(target, arguments))
                            | None -> Error $"MIR029 conformance has no binding for method #{FunctionId.value slot}")
            | MirOpaquePack(_, nested) -> value nested
            | MirErasedPack(implementer, interfaceId, nested) ->
                value nested
                |> Result.bind (fun nested -> result (MirErasedPack(implementer, interfaceId, nested)))
            | MirCall(target, arguments) ->
                mapResults value arguments
                |> Result.bind (fun arguments -> result (MirCall(target, arguments)))
            | MirUnary(operation, operand) ->
                value operand
                |> Result.bind (fun operand -> result (MirUnary(operation, operand)))
            | MirBinary(left, operation, right) ->
                value left
                |> Result.bind (fun left ->
                    value right
                    |> Result.bind (fun right -> result (MirBinary(left, operation, right))))
            | MirProduct(typeId, fields) ->
                fields
                |> mapResults (fun (fieldId, fieldValue) ->
                    value fieldValue |> Result.map (fun fieldValue -> fieldId, fieldValue))
                |> Result.bind (fun fields -> result (MirProduct(typeId, fields)))
            | MirFixedArrayValue values ->
                mapResults value values
                |> Result.bind (fun values -> result (MirFixedArrayValue values))
            | MirFixedArrayRepeat(value', length) ->
                value value'
                |> Result.bind (fun value' -> result (MirFixedArrayRepeat(value', length)))
            | MirField(receiver, fieldId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirField(receiver, fieldId)))
            | MirSumCase(typeId, caseId, payload) ->
                mapResults value payload
                |> Result.bind (fun payload -> result (MirSumCase(typeId, caseId, payload)))
            | MirCaseTest(receiver, caseId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirCaseTest(receiver, caseId)))
            | MirCasePayload(receiver, caseId, fieldId) ->
                value receiver
                |> Result.bind (fun receiver -> result (MirCasePayload(receiver, caseId, fieldId)))
            | _ ->
                Ok
                    { input with
                        Type = eraseType input.Type }

        let instruction =
            function
            | MirDeclareLocal(local, mutable', typeId) -> Ok(MirDeclareLocal(local, mutable', eraseType typeId))
            | MirStoreLocal(local, stored) -> value stored |> Result.map (fun stored -> MirStoreLocal(local, stored))
            | MirStoreField(local, path, stored) ->
                value stored
                |> Result.map (fun stored ->
                    MirStoreField(local, path |> List.map (fun (owner, field) -> eraseType owner, field), stored))
            | MirEvaluate evaluated -> value evaluated |> Result.map MirEvaluate
            | MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)) ->
                Ok(
                    MirRegisterCleanup(
                        cleanupId,
                        MirDeferredThunk(
                            target,
                            captures
                            |> List.map (fun (local, mode, typeId, cleanup) -> local, mode, eraseType typeId, cleanup)
                        )
                    )
                )
            | MirRegisterCleanup(cleanupId, MirStaticCleanup(local, typeId, target)) ->
                Ok(MirRegisterCleanup(cleanupId, MirStaticCleanup(local, eraseType typeId, target)))
            | MirStorageReclaim(local, typeId) -> Ok(MirStorageReclaim(local, eraseType typeId))
            | declaration -> Ok declaration

        let interfaceTarget subject interfaceId slot =
            let implementer = eraseType subject

            match Map.tryFind (implementer, interfaceId) conformances with
            | None ->
                Error(
                    $"MIR028 no exact conformance for type #{TypeId.value implementer} and interface #{InterfaceId.value interfaceId}"
                )
            | Some conformance ->
                match conformance.MethodBindings |> List.tryFind (fst >> (=) slot) with
                | Some(_, target) -> Ok target
                | None -> Error $"MIR029 conformance has no binding for method #{FunctionId.value slot}"

        let terminator =
            function
            | MirReturn returned -> value returned |> Result.map MirReturn
            | MirFail failed -> value failed |> Result.map MirFail
            | MirInvoke(target, arguments, success, failure) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvoke(target, arguments, success, failure))
            | MirInvokeNoPanic(target, arguments, success) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokeNoPanic(target, arguments, success))
            | MirInvokePanic(target, arguments, success, panic) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokePanic(target, arguments, success, panic))
            | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                mapResults value arguments
                |> Result.map (fun arguments -> MirInvokeFailurePanic(target, arguments, success, failure, panic))
            | MirInterfaceInvoke(subject, interfaceId, slot, arguments, success, failure) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    interfaceTarget subject interfaceId slot
                    |> Result.map (fun target -> MirInvoke(target, arguments, success, failure)))
            | MirInterfaceInvokePanic(subject, interfaceId, slot, arguments, success, panic) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    interfaceTarget subject interfaceId slot
                    |> Result.map (fun target -> MirInvokePanic(target, arguments, success, panic)))
            | MirInterfaceInvokeFailurePanic(subject, interfaceId, slot, arguments, success, failure, panic) ->
                mapResults value arguments
                |> Result.bind (fun arguments ->
                    interfaceTarget subject interfaceId slot
                    |> Result.map (fun target -> MirInvokeFailurePanic(target, arguments, success, failure, panic)))
            | MirTryResult(result, okCase, success, errorCase, failure) ->
                value result
                |> Result.map (fun result -> MirTryResult(result, okCase, success, errorCase, failure))
            | MirBranch(condition, yes, no) ->
                value condition |> Result.map (fun condition -> MirBranch(condition, yes, no))
            | other -> Ok other

        body.Functions
        |> mapResults (fun function' ->
            function'.Blocks
            |> mapResults (fun block ->
                mapResults instruction block.Instructions
                |> Result.bind (fun instructions ->
                    match block.Terminator with
                    | None ->
                        Ok
                            { block with
                                Instructions = instructions }
                    | Some current ->
                        terminator current
                        |> Result.map (fun current ->
                            { block with
                                Instructions = instructions
                                Terminator = Some current })))
            |> Result.map (fun blocks ->
                { function' with
                    Parameters =
                        function'.Parameters
                        |> List.map (fun parameter ->
                            { parameter with
                                Type = eraseType parameter.Type })
                    ResultType = eraseType function'.ResultType
                    FailureType = function'.FailureType |> Option.map eraseType
                    Blocks = blocks }))
        |> Result.map (fun functions ->
            let reachesPanic (panicFunctions: Set<FunctionId>) (function': MirFunction) =
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let pending = Queue<BlockId>()
                let reached = HashSet<BlockId>()
                let mutable panics = function'.Blocks |> List.exists blockHasCheckedIndex
                pending.Enqueue function'.Blocks.Head.Id

                let enqueue target =
                    if reached.Add target then
                        pending.Enqueue target

                while pending.Count > 0 && not panics do
                    let block = blocks[pending.Dequeue()]

                    match block.Terminator with
                    | Some MirPanic -> panics <- true
                    | Some(MirInvoke(_, _, success, failure)) ->
                        enqueue success
                        enqueue failure
                    | Some(MirBoxCreate(_, _, arguments, success, failure))
                    | Some(MirSystemBoxAllocate(_, _, arguments, success, failure)) ->
                        if
                            arguments
                            |> List.exists (fun argument ->
                                match argument.Kind with
                                | MirCall(target, _) -> panicFunctions.Contains target
                                | _ -> false)
                        then
                            panics <- true
                        else
                            enqueue success
                            enqueue failure
                    | Some(MirListReserve(_, _, success, failure))
                    | Some(MirSystemListReserve(_, _, success, failure))
                    | Some(MirSmallListAdd(_, _, success, failure)) ->
                        enqueue success
                        enqueue failure
                    | Some(MirSmallListSet(_, _, _, success, failure)) ->
                        enqueue success
                        enqueue failure
                    | Some(MirInvokeNoPanic(_, _, success)) -> enqueue success
                    | Some(MirInvokePanic(target, _, success, panic)) ->
                        enqueue success

                        if panicFunctions.Contains target then
                            enqueue panic
                    | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                        enqueue success
                        enqueue failure

                        if panicFunctions.Contains target then
                            enqueue panic
                    | Some(MirTryResult(_, _, success, _, failure))
                    | Some(MirBranch(_, success, failure)) ->
                        enqueue success
                        enqueue failure
                    | Some(MirGoto target) -> enqueue target
                    | _ -> ()

                panics

            let mutable panicFunctions =
                body.ImportedFunctions
                |> List.choose (fun function' ->
                    if function'.MayPanic then
                        Some function'.FunctionId
                    else
                        None)
                |> Set.ofList

            let mutable changed = true

            while changed do
                let next =
                    functions
                    |> List.fold
                        (fun state function' ->
                            if reachesPanic panicFunctions function' then
                                Set.add function'.FunctionId state
                            else
                                state)
                        panicFunctions

                changed <- next <> panicFunctions
                panicFunctions <- next

            functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block ->
                        let terminator =
                            match block.Terminator with
                            | Some(MirInvokePanic(target, arguments, success, _)) when
                                not (panicFunctions.Contains target)
                                ->
                                Some(MirInvokeNoPanic(target, arguments, success))
                            | Some(MirInvokeFailurePanic(target, arguments, success, failure, _)) when
                                not (panicFunctions.Contains target)
                                ->
                                Some(MirInvoke(target, arguments, success, failure))
                            | current -> current

                        { block with Terminator = terminator })

                let byId = blocks |> List.map (fun block -> block.Id, block) |> Map.ofList
                let pending = Queue<BlockId>()
                let reached = HashSet<BlockId>()
                pending.Enqueue blocks.Head.Id

                while pending.Count > 0 do
                    let target = pending.Dequeue()

                    if reached.Add target then
                        match byId[target].Terminator with
                        | Some(MirInvoke(_, _, success, failure))
                        | Some(MirBoxCreate(_, _, _, success, failure))
                        | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                        | Some(MirListReserve(_, _, success, failure))
                        | Some(MirSystemListReserve(_, _, success, failure))
                        | Some(MirSmallListAdd(_, _, success, failure))
                        | Some(MirSmallListSet(_, _, _, success, failure))
                        | Some(MirTryResult(_, _, success, _, failure))
                        | Some(MirBranch(_, success, failure)) ->
                            pending.Enqueue success
                            pending.Enqueue failure
                        | Some(MirInvokeNoPanic(_, _, success)) -> pending.Enqueue success
                        | Some(MirInvokePanic(_, _, success, panic)) ->
                            pending.Enqueue success
                            pending.Enqueue panic
                        | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) ->
                            pending.Enqueue success
                            pending.Enqueue failure
                            pending.Enqueue panic
                        | Some(MirGoto successor) -> pending.Enqueue successor
                        | _ -> ()

                { function' with
                    Blocks = blocks |> List.filter (fun block -> reached.Contains block.Id) }))

    let instantiate body : Result<MirBody<InstantiatedState>, string> =
        let (MirBody(builtins, authority, generic)) = body

        verifyEventEffectAuthority authority generic
        |> Result.bind (verifyUnchecked SemanticGeneric builtins)
        |> Result.bind (fun _ ->
            let types = generic.Types @ materializeApplications builtins true generic

            let functions =
                materializeFunctions builtins true generic
                |> inferMaterializedRelations
                    builtins
                    (types |> List.map (fun value -> value.TypeId, value) |> Map.ofList)
                    generic

            let instantiated =
                { generic with
                    Phase = Instantiated
                    Types = types
                    Functions = generic.Functions @ functions
                    FunctionTemplates = []
                    FunctionApplications = [] }

            verifyEventEffectAuthority authority instantiated
            |> Result.bind (verifyUnchecked Instantiated builtins)
            |> Result.map (fun verified -> MirBody(builtins, authority, verified)))

    let specialize body : Result<MirBody<SpecializedState>, string> =
        let (MirBody(builtins, authority, instantiated)) = body

        verifyEventEffectAuthority authority instantiated
        |> Result.bind (verifyUnchecked Instantiated builtins)
        |> Result.bind (fun _ ->
            resolveInterfaceCalls instantiated
            |> Result.bind (fun functions ->
                let erasedInterfaceIds =
                    instantiated.ErasedInterfaces |> List.map _.InterfaceId |> Set.ofList

                let specialized =
                    { instantiated with
                        Phase = Specialized
                        Interfaces =
                            instantiated.Interfaces
                            |> List.filter (fun interface' -> erasedInterfaceIds.Contains interface'.InterfaceId)
                        Conformances =
                            instantiated.Conformances
                            |> List.filter (fun conformance -> erasedInterfaceIds.Contains conformance.InterfaceId)
                        OpaqueInterfaces = []
                        Functions = functions }

                verifyEventEffectAuthority authority specialized
                |> Result.bind (verifyUnchecked Specialized builtins)
                |> Result.map (fun verified -> MirBody(builtins, authority, verified))))

    let primitive (MirBody(builtins, authority, body)) : Result<MirBody<PrimitiveState>, string> =
        verifyEventEffectAuthority authority body
        |> Result.bind (verifyUnchecked Specialized builtins)
        |> Result.bind (fun _ ->
            let definitions =
                body.Types
                |> List.map (fun definition -> definition.TypeId, definition)
                |> Map.ofList

            let fixedArrays =
                body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

            let rec ownsStorage visiting typeId =
                if Set.contains typeId visiting then
                    false
                else
                    match Map.tryFind typeId definitions with
                    | Some { Kind = MirBox _ }
                    | Some { Kind = MirList _ }
                    | Some { Kind = MirOwnedArray _ } -> true
                    | Some { Kind = MirSmallList(payload, _, _) } -> ownsStorage (Set.add typeId visiting) payload
                    | Some definition ->
                        (definition.Fields @ (definition.Cases |> List.collect _.Fields))
                        |> List.exists (fun field -> ownsStorage (Set.add typeId visiting) field.Type)
                    | None ->
                        fixedArrays
                        |> Map.tryFind typeId
                        |> Option.exists (fun array -> ownsStorage (Set.add typeId visiting) array.ElementTypeId)

            let boxTypes =
                (body.Types |> List.map _.TypeId) @ (body.FixedArrays |> List.map _.TypeId)
                |> List.filter (ownsStorage Set.empty)
                |> Set.ofList

            let retirements available (value: MirValue) =
                let rec visit available (value: MirValue) =
                    match value.Kind with
                    | MirTransfer(true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
                    | MirTransfer(true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) ->
                        Set.remove local available
                    | MirTransfer(_, _, nested) -> visit available nested
                    | MirOpaquePack(_, nested) -> visit available nested
                    | MirErasedPack(_, _, nested) -> visit available nested
                    | MirPass(_, Take, true, _, { Kind = MirLoadLocal local }) -> Set.remove local available
                    | MirPass(_, Take, true, _, { Kind = MirField({ Kind = MirLoadLocal local }, _) }) ->
                        Set.remove local available
                    | MirPass(_, _, _, _, nested)
                    | MirUnary(_, nested)
                    | MirField(nested, _)
                    | MirCaseTest(nested, _)
                    | MirCasePayload(nested, _, _) -> visit available nested
                    | MirCall(_, values)
                    | MirInterfaceCall(_, _, _, values)
                    | MirSumCase(_, _, values) -> List.fold visit available values
                    | MirBinary(left, _, right) -> visit (visit available left) right
                    | MirProduct(_, values) -> values |> List.map snd |> List.fold visit available
                    | MirFixedArrayValue values -> values |> List.fold visit available
                    | MirFixedArrayRepeat(value, _) -> visit available value
                    | _ -> available

                visit available value

            let retireArguments available arguments =
                arguments |> List.fold retirements available

            let rec storageOwners (value: MirValue) =
                match value.Kind with
                | MirLoadLocal local when ownsStorage Set.empty value.Type -> [ local ]
                | MirTransfer(_, _, nested)
                | MirOpaquePack(_, nested)
                | MirErasedPack(_, _, nested) -> storageOwners nested
                | MirProduct(_, fields) -> fields |> List.collect (snd >> storageOwners)
                | MirFixedArrayValue values -> values |> List.collect storageOwners
                | MirFixedArrayRepeat(value, _) -> storageOwners value
                | MirSumCase(_, _, values) -> values |> List.collect storageOwners
                | _ -> []

            let expandDefers (function': MirFunction) =
                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let incoming = Dictionary<BlockId, (CleanupId * MirCleanupAction) list>()
                let rewritten = Dictionary<BlockId, MirBlock>()
                let queue = Queue<BlockId>()
                let mutable problem = None

                let merge target stack =
                    match incoming.TryGetValue target with
                    | true, known when known <> stack -> problem <- Some "MIR049 defer stack mismatch"
                    | true, _ -> ()
                    | _ ->
                        incoming[target] <- stack
                        queue.Enqueue target

                let disarm stack cleanupId =
                    if stack |> List.exists (fun (id, _) -> id = cleanupId) then
                        stack |> List.filter (fun (id, _) -> id <> cleanupId)
                    else
                        problem <- Some "MIR052 invalid cleanup disarm"
                        stack

                let rec rewriteValue preserveTransfers stack (value: MirValue) =
                    let rewriteMany stack (values: MirValue list) =
                        values
                        |> List.fold
                            (fun (stack, values) value ->
                                let stack, value = rewriteValue preserveTransfers stack value
                                stack, value :: values)
                            (stack, [])
                        |> fun (stack, values) -> stack, List.rev values

                    let rewriteArguments stack (arguments: MirValue list) =
                        arguments
                        |> List.fold
                            (fun (stack, values) (argument: MirValue) ->
                                match argument.Kind with
                                | MirPass(index, mode, retires, cleanup, passed) ->
                                    let stack, passed = rewriteValue false stack passed
                                    let stack = cleanup |> Option.map (disarm stack) |> Option.defaultValue stack

                                    stack,
                                    { argument with
                                        Kind = MirPass(index, mode, retires, None, passed) }
                                    :: values
                                | _ ->
                                    problem <- Some "MIR019 defer-expansion call argument has no passing form"
                                    stack, argument :: values)
                            (stack, [])
                        |> fun (stack, values) -> stack, List.rev values

                    match value.Kind with
                    | MirCall(target, arguments) ->
                        let stack, arguments = rewriteArguments stack arguments

                        stack,
                        { value with
                            Kind = MirCall(target, arguments) }
                    | MirInterfaceCall(subject, interfaceId, target, arguments) ->
                        let stack, arguments = rewriteArguments stack arguments

                        stack,
                        { value with
                            Kind = MirInterfaceCall(subject, interfaceId, target, arguments) }
                    | MirTransfer(retires, cleanup, nested) ->
                        let stack, nested = rewriteValue preserveTransfers stack nested
                        let stack = cleanup |> Option.map (disarm stack) |> Option.defaultValue stack

                        if preserveTransfers then
                            stack,
                            { value with
                                Kind = MirTransfer(retires, None, nested) }
                        else
                            stack, nested
                    | MirPass(index, mode, retires, cleanup, nested) ->
                        let stack, nested = rewriteValue preserveTransfers stack nested
                        let stack = cleanup |> Option.map (disarm stack) |> Option.defaultValue stack

                        stack,
                        { value with
                            Kind = MirPass(index, mode, retires, None, nested) }
                    | MirUnary((MirListIntoIter | MirSmallListIntoIter as operation), nested) ->
                        let stack, nested = rewriteValue true stack nested

                        stack,
                        { value with
                            Kind = MirUnary(operation, nested) }
                    | MirUnary(operation, nested) ->
                        let stack, nested = rewriteValue preserveTransfers stack nested

                        stack,
                        { value with
                            Kind = MirUnary(operation, nested) }
                    | MirField(nested, field) ->
                        let stack, nested = rewriteValue preserveTransfers stack nested

                        stack,
                        { value with
                            Kind = MirField(nested, field) }
                    | MirCaseTest(nested, caseId) ->
                        let stack, nested = rewriteValue preserveTransfers stack nested

                        stack,
                        { value with
                            Kind = MirCaseTest(nested, caseId) }
                    | MirCasePayload(nested, caseId, fieldId) ->
                        let stack, nested = rewriteValue preserveTransfers stack nested

                        stack,
                        { value with
                            Kind = MirCasePayload(nested, caseId, fieldId) }
                    | MirSumCase(typeId, caseId, values) ->
                        let stack, values = rewriteMany stack values

                        stack,
                        { value with
                            Kind = MirSumCase(typeId, caseId, values) }
                    | MirBinary(left, MirListAddReserved, right) ->
                        let stack, left = rewriteValue false stack left
                        let stack, right = rewriteValue true stack right

                        stack,
                        { value with
                            Kind = MirBinary(left, MirListAddReserved, right) }
                    | MirBinary(left, MirFixedArrayIntoIter, right) ->
                        let stack, left = rewriteValue true stack left
                        let stack, right = rewriteValue false stack right

                        stack,
                        { value with
                            Kind = MirBinary(left, MirFixedArrayIntoIter, right) }
                    | MirBinary(left, operation, right) ->
                        let stack, left = rewriteValue preserveTransfers stack left
                        let stack, right = rewriteValue preserveTransfers stack right

                        stack,
                        { value with
                            Kind = MirBinary(left, operation, right) }
                    | MirProduct(typeId, fields) ->
                        let stack, fields =
                            fields
                            |> List.fold
                                (fun (stack, fields) (field, value) ->
                                    let stack, value = rewriteValue preserveTransfers stack value
                                    stack, (field, value) :: fields)
                                (stack, [])

                        stack,
                        { value with
                            Kind = MirProduct(typeId, List.rev fields) }
                    | MirFixedArrayValue values ->
                        let stack, values = rewriteMany stack values

                        stack,
                        { value with
                            Kind = MirFixedArrayValue values }
                    | MirFixedArrayRepeat(item, length) ->
                        let stack, item = rewriteValue preserveTransfers stack item

                        stack,
                        { value with
                            Kind = MirFixedArrayRepeat(item, length) }
                    | _ -> stack, value

                let rewriteArguments stack arguments =
                    rewriteValue
                        false
                        stack
                        { Kind = MirCall(function'.FunctionId, arguments)
                          Type = builtins.Unit }
                    |> fun (stack, value) ->
                        match value.Kind with
                        | MirCall(_, arguments) -> stack, arguments
                        | _ -> stack, arguments

                let rewriteStorageArguments stack _boxType (arguments: MirValue list) =
                    match arguments with
                    | [ count; allocator; discharge; ({ Kind = MirCall _ } as initialize) ] ->
                        let stack, arguments = rewriteArguments stack [ count; allocator; discharge ]
                        let stack, initialize = rewriteValue false stack initialize
                        stack, arguments @ [ initialize ]
                    | _ -> rewriteArguments stack arguments

                let rewriteTerminator stack =
                    function
                    | Some(MirReturn value) ->
                        let stack, value = rewriteValue true stack value
                        stack, Some(MirReturn value)
                    | Some(MirFail value) ->
                        let stack, value = rewriteValue true stack value
                        stack, Some(MirFail value)
                    | Some(MirInvoke(target, arguments, success, failure)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInvoke(target, arguments, success, failure))
                    | Some(MirInvokeNoPanic(target, arguments, success)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInvokeNoPanic(target, arguments, success))
                    | Some(MirInvokePanic(target, arguments, success, panic)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInvokePanic(target, arguments, success, panic))
                    | Some(MirInvokeFailurePanic(target, arguments, success, failure, panic)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInvokeFailurePanic(target, arguments, success, failure, panic))
                    | Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, success, failure)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInterfaceInvoke(subject, interfaceId, target, arguments, success, failure))
                    | Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, success, panic)) ->
                        let stack, arguments = rewriteArguments stack arguments
                        stack, Some(MirInterfaceInvokePanic(subject, interfaceId, target, arguments, success, panic))
                    | Some(MirInterfaceInvokeFailurePanic(subject,
                                                          interfaceId,
                                                          target,
                                                          arguments,
                                                          success,
                                                          failure,
                                                          panic)) ->
                        let stack, arguments = rewriteArguments stack arguments

                        stack,
                        Some(
                            MirInterfaceInvokeFailurePanic(
                                subject,
                                interfaceId,
                                target,
                                arguments,
                                success,
                                failure,
                                panic
                            )
                        )
                    | Some(MirBoxCreate(payloadType, boxType, arguments, success, failure)) ->
                        let stack, arguments = rewriteStorageArguments stack boxType arguments
                        stack, Some(MirBoxCreate(payloadType, boxType, arguments, success, failure))
                    | Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure)) ->
                        let stack, arguments = rewriteStorageArguments stack boxType arguments
                        stack, Some(MirSystemBoxAllocate(payloadType, boxType, arguments, success, failure))
                    | Some(MirListReserve(receiver, additional, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, additional = rewriteValue false stack additional
                        stack, Some(MirListReserve(receiver, additional, success, failure))
                    | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, additional = rewriteValue false stack additional
                        stack, Some(MirSystemListReserve(receiver, additional, success, failure))
                    | Some(MirSmallListAdd(receiver, added, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, added = rewriteValue true stack added
                        stack, Some(MirSmallListAdd(receiver, added, success, failure))
                    | Some(MirSmallListSet(receiver, index, value, success, failure)) ->
                        let stack, receiver = rewriteValue false stack receiver
                        let stack, index = rewriteValue false stack index
                        let stack, value = rewriteValue true stack value
                        stack, Some(MirSmallListSet(receiver, index, value, success, failure))
                    | Some(MirTryResult(value, okCase, success, errorCase, failure)) ->
                        let stack, value = rewriteValue false stack value
                        stack, Some(MirTryResult(value, okCase, success, errorCase, failure))
                    | Some(MirBranch(condition, yes, no)) ->
                        let stack, condition = rewriteValue false stack condition
                        stack, Some(MirBranch(condition, yes, no))
                    | terminator -> stack, terminator

                let processSeed seed =
                    if not (incoming.ContainsKey seed) then
                        incoming[seed] <- []
                        queue.Enqueue seed

                    while queue.Count > 0 && problem.IsNone do
                        let block = blocks[queue.Dequeue()]

                        let failurePayloadLocal =
                            match block.Terminator with
                            | Some(MirFail { Kind = MirLoadLocal local }) -> Some local
                            | _ -> None

                        let mutable stack = incoming[block.Id]
                        let instructions = ResizeArray<MirInstruction>()
                        let mutable cleanupDisarmed = Set.empty<CleanupId>

                        let emitCleanup action =
                            match action with
                            | MirDeferredThunk(target, captures) ->
                                let arguments =
                                    captures
                                    |> List.mapi (fun index (local, mode, typeId, cleanup) ->
                                        cleanup
                                        |> Option.iter (fun cleanupId ->
                                            cleanupDisarmed <- Set.add cleanupId cleanupDisarmed)

                                        stack <- cleanup |> Option.map (disarm stack) |> Option.defaultValue stack
                                        let retires = mode = Take

                                        { Kind =
                                            MirPass(
                                                index,
                                                mode,
                                                retires,
                                                None,
                                                { Kind = MirLoadLocal local
                                                  Type = typeId }
                                            )
                                          Type = typeId })

                                instructions.Add(
                                    MirEvaluate
                                        { Kind = MirCall(target, arguments)
                                          Type = builtins.Unit }
                                )
                            | MirStaticCleanup(owner, ownerType, target) ->
                                instructions.Add(
                                    MirEvaluate
                                        { Kind =
                                            MirCall(
                                                target,
                                                [ { Kind =
                                                      MirPass(
                                                          0,
                                                          Take,
                                                          true,
                                                          None,
                                                          { Kind = MirLoadLocal owner
                                                            Type = ownerType }
                                                      )
                                                    Type = ownerType } ]
                                            )
                                          Type = builtins.Unit }
                                )

                        for instruction in block.Instructions do
                            match instruction with
                            | MirRegisterCleanup(cleanupId, action) -> stack <- (cleanupId, action) :: stack
                            | MirRunCleanups cleanupIds when cleanupIds.Length <= stack.Length ->
                                for cleanupId in cleanupIds do
                                    if cleanupDisarmed.Contains cleanupId then
                                        cleanupDisarmed <- Set.remove cleanupId cleanupDisarmed
                                    else
                                        match stack with
                                        | (registered, action) :: rest when registered = cleanupId ->
                                            stack <- rest
                                            emitCleanup action
                                        | _ -> problem <- Some "MIR049 defer run is not exact LIFO"
                            | MirRunCleanups _ -> problem <- Some "MIR049 cleanup run exceeds active stack"
                            | MirStoreLocal(local, value) ->
                                let preserveTransfer =
                                    failurePayloadLocal = Some local
                                    || match value.Kind with
                                       | MirTransfer(true, None, { Kind = MirCasePayload _ }) -> true
                                       | _ -> false

                                let next, value = rewriteValue preserveTransfer stack value
                                stack <- next
                                instructions.Add(MirStoreLocal(local, value))
                            | MirStoreField(local, path, value) ->
                                let next, value = rewriteValue false stack value
                                stack <- next
                                instructions.Add(MirStoreField(local, path, value))
                            | MirEvaluate value ->
                                let preserveTransfer =
                                    match value.Kind with
                                    | MirTransfer(true, None, { Kind = MirLoadLocal _ }) -> true
                                    | _ -> false

                                let next, value = rewriteValue preserveTransfer stack value
                                stack <- next
                                instructions.Add(MirEvaluate value)
                            | other -> instructions.Add other

                        let nextStack, terminator = rewriteTerminator stack block.Terminator
                        stack <- nextStack

                        match terminator with
                        | Some(MirReturn _) when not stack.IsEmpty ->
                            problem <- Some "MIR049 return bypasses active defer"
                        | Some(MirFail _)
                        | Some MirPanic ->
                            while not stack.IsEmpty do
                                let _, action = stack.Head
                                stack <- stack.Tail
                                emitCleanup action
                        | _ -> ()

                        rewritten[block.Id] <-
                            { block with
                                Instructions = instructions |> Seq.toList
                                Terminator = terminator }

                        let successors =
                            match terminator with
                            | Some(MirInvoke(_, _, success, failure))
                            | Some(MirInterfaceInvoke(_, _, _, _, success, failure))
                            | Some(MirBoxCreate(_, _, _, success, failure))
                            | Some(MirSystemBoxAllocate(_, _, _, success, failure))
                            | Some(MirListReserve(_, _, success, failure))
                            | Some(MirSystemListReserve(_, _, success, failure))
                            | Some(MirSmallListAdd(_, _, success, failure))
                            | Some(MirSmallListSet(_, _, _, success, failure))
                            | Some(MirTryResult(_, _, success, _, failure))
                            | Some(MirBranch(_, success, failure)) -> [ success; failure ]
                            | Some(MirInvokeNoPanic(_, _, success)) -> [ success ]
                            | Some(MirInvokePanic(_, _, success, panic))
                            | Some(MirInterfaceInvokePanic(_, _, _, _, success, panic)) -> [ success; panic ]
                            | Some(MirInvokeFailurePanic(_, _, success, failure, panic)) -> [ success; failure; panic ]
                            | Some(MirInterfaceInvokeFailurePanic(_, _, _, _, success, failure, panic)) ->
                                [ success; failure; panic ]
                            | Some(MirGoto target) -> [ target ]
                            | _ -> []

                        successors |> List.iter (fun target -> merge target stack)

                processSeed function'.Blocks.Head.Id

                for block in function'.Blocks do
                    processSeed block.Id

                match problem with
                | Some value -> Error value
                | None ->
                    Ok
                        { function' with
                            Blocks = function'.Blocks |> List.map (fun block -> rewritten[block.Id]) }

            let addReclaims (function': MirFunction) =
                let localTypes =
                    (function'.Parameters
                     |> List.map (fun parameter -> parameter.LocalId, parameter.Type))
                    @ (function'.Blocks
                       |> List.collect _.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                           | _ -> None))
                    |> Map.ofList

                let order =
                    (function'.Parameters |> List.map _.LocalId)
                    @ (function'.Blocks
                       |> List.collect _.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, _, _) -> Some local
                           | _ -> None))

                let incoming = Dictionary<BlockId, Set<LocalId>>()
                let beforeTerminator = Dictionary<BlockId, Set<LocalId>>()
                let queue = Queue<BlockId>()
                let entry = function'.Blocks.Head.Id

                incoming[entry] <-
                    function'.Parameters
                    |> List.choose (fun parameter ->
                        if parameter.Mode = Take && boxTypes.Contains parameter.Type then
                            Some parameter.LocalId
                        else
                            None)
                    |> Set.ofList

                queue.Enqueue entry

                let blocks =
                    function'.Blocks |> List.map (fun block -> block.Id, block) |> Map.ofList

                let merge target available =
                    match incoming.TryGetValue target with
                    | true, known ->
                        let next = Set.intersect known available

                        if next <> known then
                            incoming[target] <- next
                            queue.Enqueue target
                    | _ ->
                        incoming[target] <- available
                        queue.Enqueue target

                while queue.Count > 0 do
                    let block = blocks[queue.Dequeue()]
                    let mutable available = incoming[block.Id]

                    for instruction in block.Instructions do
                        match instruction with
                        | MirDeclareLocal(local, _, _) -> available <- Set.remove local available
                        | MirStoreLocal(local, value) ->
                            available <- retirements available value

                            available <-
                                storageOwners value
                                |> List.fold (fun state owner -> Set.remove owner state) available

                            if Map.tryFind local localTypes |> Option.exists boxTypes.Contains then
                                available <- Set.add local available
                        | MirStoreField(_, _, value) -> available <- retirements available value
                        | MirEvaluate value -> available <- retirements available value
                        | MirStorageReclaim(local, _) -> available <- Set.remove local available
                        | MirRegisterCleanup _
                        | MirRunCleanups _ -> ()

                    beforeTerminator[block.Id] <- available

                    let propagate targets value =
                        let next = retirements available value
                        targets |> List.iter (fun target -> merge target next)

                    match block.Terminator with
                    | Some(MirInvoke(_, arguments, success, failure))
                    | Some(MirBoxCreate(_, _, arguments, success, failure))
                    | Some(MirSystemBoxAllocate(_, _, arguments, success, failure)) ->
                        let next = retireArguments available arguments
                        [ success; failure ] |> List.iter (fun target -> merge target next)
                    | Some(MirListReserve(receiver, additional, success, failure))
                    | Some(MirSystemListReserve(receiver, additional, success, failure)) ->
                        let next = retirements (retirements available receiver) additional
                        [ success; failure ] |> List.iter (fun target -> merge target next)
                    | Some(MirSmallListAdd(receiver, added, success, failure)) ->
                        let next = retirements available receiver
                        merge success (retirements next added)
                        merge failure next
                    | Some(MirSmallListSet(receiver, index, value, success, failure)) ->
                        let next = retirements (retirements available receiver) index
                        merge success (retirements next value)
                        merge failure next
                    | Some(MirInvokeNoPanic(_, arguments, success)) ->
                        merge success (retireArguments available arguments)
                    | Some(MirInvokePanic(_, arguments, success, panic)) ->
                        let next = retireArguments available arguments
                        [ success; panic ] |> List.iter (fun target -> merge target next)
                    | Some(MirInvokeFailurePanic(_, arguments, success, failure, panic)) ->
                        let next = retireArguments available arguments
                        [ success; failure; panic ] |> List.iter (fun target -> merge target next)
                    | Some(MirTryResult(value, _, success, _, failure)) -> propagate [ success; failure ] value
                    | Some(MirBranch(value, yes, no)) -> propagate [ yes; no ] value
                    | Some(MirGoto target) -> merge target available
                    | _ -> ()

                { function' with
                    Blocks =
                        function'.Blocks
                        |> List.map (fun block ->
                            match block.Terminator with
                            | Some(MirReturn value) ->
                                let available = retirements beforeTerminator[block.Id] value

                                let available =
                                    match value.Kind with
                                    | MirLoadLocal local when boxTypes.Contains value.Type ->
                                        Set.remove local available
                                    | _ -> available

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if available.Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some(MirFail value) ->
                                let available = retirements beforeTerminator[block.Id] value

                                let available =
                                    match value.Kind with
                                    | MirLoadLocal local when boxTypes.Contains value.Type ->
                                        Set.remove local available
                                    | _ -> available

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if available.Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some MirPanic ->
                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if beforeTerminator[block.Id].Contains local then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some(MirGoto target) ->
                                let retained = incoming[target]

                                { block with
                                    Instructions =
                                        block.Instructions
                                        @ (order
                                           |> List.rev
                                           |> List.choose (fun local ->
                                               if
                                                   beforeTerminator[block.Id].Contains local
                                                   && not (retained.Contains local)
                                               then
                                                   Some(MirStorageReclaim(local, localTypes[local]))
                                               else
                                                   None)) }
                            | Some MirTrap -> block
                            | _ -> block) }

            let specializedFunctions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Terminator =
                                        block.Terminator
                                        |> Option.map (function
                                            | MirBoxCreate(payloadType, boxType, arguments, success, failure) ->
                                                MirSystemBoxAllocate(
                                                    payloadType,
                                                    boxType,
                                                    arguments,
                                                    success,
                                                    failure
                                                )
                                            | MirListReserve(receiver, additional, success, failure) ->
                                                MirSystemListReserve(receiver, additional, success, failure)
                                            | other -> other) }) })

            specializedFunctions
            |> List.map expandDefers
            |> List.fold
                (fun state next ->
                    state
                    |> Result.bind (fun values -> next |> Result.map (fun value -> value :: values)))
                (Ok [])
            |> Result.bind (fun functions ->
                let primitive =
                    { body with
                        Phase = Primitive
                        Functions = functions |> List.rev |> List.map addReclaims }

                verifyEventEffectAuthority authority primitive
                |> Result.bind (verifyUnchecked Primitive builtins)
                |> Result.map (fun verified -> MirBody(builtins, authority, verified))))

    let codegenReady body =
        transition Primitive CodegenReady body
        |> Result.map (fun verified -> VerifiedCodegenReady verified)

    let value (VerifiedCodegenReady(MirBody(_, _, body))) = body
    let builtins (VerifiedCodegenReady(MirBody(builtins, _, _))) = builtins

    let fingerprint (MirBody(_, _, body)) =
        ContentHash.ofString (sprintf "%A" body)

    let dump (VerifiedCodegenReady(MirBody(_, _, body))) =
        let value (value: MirValue) = sprintf "%A" value.Kind

        let terminator =
            function
            | Some(MirReturn result) -> $"return {value result}"
            | Some(MirFail result) -> $"fail {value result}"
            | Some(MirInvoke(target, _, success, failure)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirInvokeNoPanic(target, _, success)) ->
                $"invoke-no-panic func#{FunctionId.value target} bb{BlockId.value success}"
            | Some(MirInvokePanic(target, _, success, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirInvokeFailurePanic(target, _, success, failure, panic)) ->
                $"invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure} panic bb{BlockId.value panic}"
            | Some(MirInterfaceInvoke(_, _, target, _, success, failure)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirInterfaceInvokePanic(_, _, target, _, success, panic)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} panic bb{BlockId.value panic}"
            | Some(MirInterfaceInvokeFailurePanic(_, _, target, _, success, failure, panic)) ->
                $"interface-invoke func#{FunctionId.value target} bb{BlockId.value success} fail bb{BlockId.value failure} panic bb{BlockId.value panic}"
            | Some(MirBoxCreate(_, _, _, success, failure)) ->
                $"box-create bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSystemBoxAllocate(_, _, _, success, failure)) ->
                $"system-box-allocate bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirListReserve(_, _, success, failure)) ->
                $"list-reserve bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSystemListReserve(_, _, success, failure)) ->
                $"system-list-reserve bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSmallListAdd(_, _, success, failure)) ->
                $"small-list-add bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirSmallListSet(_, _, _, success, failure)) ->
                $"small-list-set bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some(MirTryResult(_, _, success, _, failure)) ->
                $"try-result bb{BlockId.value success} fail bb{BlockId.value failure}"
            | Some MirPanic -> "panic"
            | Some MirTrap -> "trap"
            | Some(MirGoto target) -> $"goto bb{BlockId.value target}"
            | Some(MirBranch(condition, yes, no)) ->
                $"branch {value condition} bb{BlockId.value yes} bb{BlockId.value no}"
            | Some MirUnreachable -> "unreachable"
            | None -> "invalid"

        let functions =
            body.Functions
            |> List.map (fun function' ->
                let blocks =
                    function'.Blocks
                    |> List.map (fun block -> $"bb{BlockId.value block.Id}: {terminator block.Terminator}")
                    |> String.concat "\n" in

                $"func#{FunctionId.value function'.FunctionId}\n{blocks}\n")
            |> String.concat ""

        $"mir CodegenReady {body.ModuleName}\n{functions}"

    let borrowConflicts (MirBody(builtins, _, body): MirBody<SemanticGenericState>) =
        let effectiveTypes = body.Types @ materializeApplications builtins false body

        let typeDefinitions =
            effectiveTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let applications =
            materializeFunctions builtins false body
            |> inferMaterializedRelations builtins typeDefinitions body

        let functions =
            body.Functions @ (body.FunctionTemplates |> List.map _.Function) @ applications

        let functionsById =
            functions
            |> List.map (fun function' -> function'.FunctionId, function')
            |> Map.ofList

        let interfaceMethods =
            body.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

        functions
        |> List.collect (fun function' ->
            let mutableLocals =
                (function'.Parameters
                 |> List.choose (fun parameter ->
                     if parameter.Mode = Change then
                         Some parameter.LocalId
                     else
                         None))
                @ (function'.Blocks
                   |> List.collect (fun block ->
                       block.Instructions
                       |> List.choose (function
                           | MirDeclareLocal(local, true, _) -> Some local
                           | _ -> None)))
                |> Set.ofList

            verifyBoundaryLoans
                builtins
                typeDefinitions
                (body.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList)
                functionsById
                (body.ImportedFunctions
                 |> List.map (fun imported -> imported.FunctionId, imported)
                 |> Map.ofList)
                interfaceMethods
                body.Conformances
                mutableLocals
                function'
            |> snd)

    let borrowRelationExplanations (MirBody(_, _, body): MirBody<SemanticGenericState>) =
        let associated =
            body.Conformances
            |> List.collect _.AssociatedRelations
            |> List.choose (fun (name, value) ->
                match value with
                | ExactRelation descriptor ->
                    let normalized =
                        if descriptor = RelationDescriptor.independent then
                            ".Independent"
                        elif descriptor = RelationDescriptor.stableShared then
                            ".StableShared"
                        elif descriptor = RelationDescriptor.sharedLend then
                            ".SharedLend"
                        elif descriptor = RelationDescriptor.exclusiveLend then
                            ".ExclusiveLend"
                        else
                            ".Forwarded (normalized exact)"

                    let expansion =
                        match RelationDescriptor.relations descriptor with
                        | [] -> "Independent"
                        | relations -> relations |> List.map string |> String.concat "; "

                    Some $"{name} = {normalized}; expansion = {expansion}"
                | ForwardedRelation -> None)

        let place value =
            let root =
                match value.Root with
                | ReceiverRoot -> "self"
                | ParameterRoot index -> $"parameter[{index}]"
                | ResultRoot -> "result"

            root + (value.Path |> List.map (fun name -> "." + name) |> String.concat "")

        let presentation descriptor =
            let relations = RelationDescriptor.relations descriptor

            let exact expected =
                RelationDescriptor.create expected |> Result.exists ((=) descriptor)

            let borrowed =
                relations
                |> List.tryPick (function
                    | SharedBorrow(target, [ source ]) -> Some(target, source, false)
                    | ExclusiveBorrow(target, source) -> Some(target, source, true)
                    | _ -> None)

            match borrowed with
            | Some(target, source, exclusive) ->
                let facts =
                    [ if exclusive then
                          ExclusiveBorrow(target, source)
                      else
                          SharedBorrow(target, [ source ])
                      BackedBy(target, [ source ]) ]

                let untilChange = facts @ [ InvalidatedBy(target, NextChange source) ]
                let authority = if exclusive then "Exclusive" else "Shared"

                if exact untilChange then
                    Some($"{place target} = .{authority}UntilChange({place source})")
                elif exact facts then
                    Some($"{place target} = .{authority}From({place source})")
                else
                    None
            | None ->
                match relations with
                | [ RetainedUntil(target, Release owner) ] -> Some($"{place target} = .RetainedBy({place owner})")
                | _ -> None

        let explain sourceRequirement label descriptor =
            presentation descriptor
            |> Option.map (fun normal ->
                let facts =
                    RelationDescriptor.relations descriptor
                    |> List.map (fun relation -> $"  {relation}")
                    |> String.concat "\n"

                $"{label}\ninferred presentation:\n  {normal}\nnormalized truth:\n{facts}\nsource requirement:\n  {sourceRequirement}")

        let boundaries =
            (body.Functions
             |> List.choose (fun function' ->
                 explain "none # body-bearing" $"function {function'.FunctionId}" function'.Relations))
            @ (body.Interfaces
               |> List.collect _.Methods
               |> List.choose (fun method' ->
                   explain
                       "finite presentation or exact atoms # bodyless"
                       $"interface method {method'.FunctionId}"
                       method'.Relations))

        (associated @ boundaries) |> List.distinct

    let borrowConflictOrigins (MirBody(_, _, body): MirBody<SemanticGenericState>) conflict =
        let sourceFunction, localMap =
            body.FunctionApplications
            |> List.tryFind (fun application -> application.FunctionId = conflict.FunctionId)
            |> Option.map (fun application -> application.TemplateFunctionId, application.LocalIds |> Map.ofList)
            |> Option.defaultValue (conflict.FunctionId, Map.empty)

        let sourceLocal local =
            localMap
            |> Map.tryFindKey (fun _ materialized -> materialized = local)
            |> Option.defaultValue local

        let sourcePoint includeCurrent (blockId, index) =
            body.SourcePoints
            |> List.filter (fun point ->
                point.FunctionId = sourceFunction
                && point.BlockId = blockId
                && (if includeCurrent then
                        point.Index <= index
                    else
                        point.Index < index))
            |> List.sortByDescending _.Index
            |> List.tryHead
            |> Option.map _.Origin

        let localOrigin local =
            body.LocalOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction && entry.LocalId = sourceLocal local)
            |> Option.map _.Origin

        let sourceOrigin =
            conflict.SourceParameterIndex
            |> Option.bind (fun index ->
                body.LocalOrigins
                |> List.filter (fun entry -> entry.FunctionId = sourceFunction)
                |> List.tryItem index
                |> Option.map _.Origin)
            |> Option.orElseWith (fun () -> localOrigin conflict.Source.Root)

        { FunctionOrigin =
            body.FunctionOrigins
            |> List.tryFind (fun entry -> entry.FunctionId = sourceFunction)
            |> Option.map _.Origin
          SourceOrigin = sourceOrigin
          BackingOrigins = conflict.Backings |> List.map (fun (backing, _) -> localOrigin backing.Root)
          ItemOrigin =
            localOrigin conflict.Item.Root
            |> Option.orElseWith (fun () -> sourcePoint false conflict.IssuedLocation)
          IssuedOrigin = sourcePoint false conflict.IssuedLocation
          WitnessUseOrigin = conflict.WitnessUseLocation |> Option.bind (sourcePoint true)
          ConflictOrigin = sourcePoint true conflict.ConflictLocation }

    let tryAdmitUnchecked builtins body =
        verifyUnchecked CodegenReady builtins body
        |> Result.bind (fun _ -> Error "MIR064 unchecked CodegenReady admission requires verified authority")

    let tryAdmitSemanticGenericUnchecked forge (MirBody(builtins, authority, body): MirBody<SemanticGenericState>) =
        let forged = forge body

        verifyEventEffectAuthority authority forged
        |> Result.bind (verifyUnchecked SemanticGeneric builtins)
        |> Result.map ignore
