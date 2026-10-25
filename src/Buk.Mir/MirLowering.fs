// What this file is:
// MirLowering owns verified HIR to raw SemanticGeneric lowering.
// What it does:
// Preserves ordered operand evaluation, local allocation and source correspondence.
// Why and how:
// Mutable drafts remain invocation-local. Each lowered function numbers its locals in
// its own space (LocalNumbering, PERF-IDENTITY-001 T4.5), so a body's lowering is the
// MirLowered(function) query product of its HIR body and the lowering environment (T4.8),
// reused wherever other bodies moved; source authentication, summaries and admission still
// run fresh.
namespace Buk.Mir

open System.Collections.Generic
open Buk.Base
open Buk.Semantics

type private BlockDraft =
    { Id: BlockId
      Instructions: ResizeArray<MirInstruction>
      mutable Terminator: MirTerminator option }

// A lowered function's locals in its own numbering (PERF-IDENTITY-001 T4.5): its HIR locals
// take 1..h in ascending HIR id (binder order within the body), and the temporaries lowering
// allocates take h + 1, ... in allocation order. That is the relative order these locals had
// in the former package-wide numbering (temporaries were allocated above every HIR local), so
// each LocalId-ordered use inside one function keeps its order, and the numbering depends only
// on the function's own body. While a body lowers, its temporaries are drawn above
// `temporaryBase`, disjoint from every binder id; `local` renames both into the function's
// space and fails closed on a HIR local of another body.
type private LocalNumbering =
    { NumberedFunction: FunctionId
      Ranks: Map<LocalId, LocalId>
      HirCount: int }

module private LocalNumbering =
    let temporaryBase = 1 <<< 30

    // The HIR locals a lowered body names: parameters, declarations, operands and every
    // pattern binding (an alternative's members included).
    let ofBody (body: HirBody) =
        let locals =
            Hir.bodyLocals body
            @ Hir.bodyPatternLocals body
            @ (Hir.bodyPatternOrigins body |> List.map fst)
            |> List.distinct
            |> List.sort

        match List.tryLast locals with
        | Some last when LocalId.value last >= temporaryBase ->
            invalidOp $"HIR local #{LocalId.value last} reaches the lowering temporary range"
        | _ -> ()

        { NumberedFunction = body.FunctionId
          Ranks =
            locals
            |> List.mapi (fun index local -> local, LocalId.create (index + 1))
            |> Map.ofList
          HirCount = locals.Length }

    // The function-local identity of a HIR local or a raw temporary of this body.
    let local numbering (raw: LocalId) =
        match Map.tryFind raw numbering.Ranks with
        | Some local -> local
        | None when LocalId.value raw >= temporaryBase ->
            LocalId.create (numbering.HirCount + 1 + LocalId.value raw - temporaryBase)
        | None ->
            invalidOp
                $"function #{FunctionId.value numbering.NumberedFunction} lowered HIR local #{LocalId.value raw} outside its body"

    // The application copies' numbering: the HIR copies in ascending HIR id, then the
    // snapshot copies in order (they were allocated above every HIR local, in that order).
    let applicationCopies (hirCopies: LocalId list) =
        hirCopies
        |> List.distinct
        |> List.sort
        |> List.mapi (fun index local -> local, LocalId.create (index + 1))
        |> Map.ofList


module internal MirLowering =
    open MirFacts
    open MirRelationInference

    // Only these interface facts reach lowerFunction's slot-passing and failure conversion
    // helpers. Their lending callback reads the complete type/array/parameter tables below.
    type private LoweringInterfaceInput =
        { Self: TypeId
          Parameters: TypeId list
          FailureConversion: bool
          HasReceiver: bool
          Modes: PassingMode list
          Types: TypeId list
          Relations: RelationDescriptor }

    // Complete retained read projection. Lists preserve actual table iteration/selection
    // order; normalizing keys must not silently sort a first/candidate lookup differently.
    type private LoweringEnvironment =
        { UnresolvedTypes: TypeId list
          CopyBound: CopyBounds<TypeId>
          Builtins: (BuiltinTypeIdentity * TypeId) list
          NeverType: TypeId option
          StableTypeKeys: (TypeId * string) list
          FixedArrays: (TypeId * HirFixedArray) list
          Types: (TypeId * HirTypeDefinition) list
          Applications: (TypeId * HirTypeApplication) list
          ApplicationsByKey: ((TypeId * TypeId list) * HirTypeApplication) list
          Fields: (FieldId * HirFieldDefinition) list
          Cases: (CaseId * HirCaseDefinition) list
          ExactCleanupOwners: TypeId list
          CleanupFunctions: (TypeId * FunctionId) list
          TypeParameters: TypeId list
          InterfaceParameters: TypeId list
          FunctionPassing: (FunctionId * MirParameterPassing list) list
          PanicFunctions: FunctionId list
          PanicInterfaceMethods: FunctionId list
          InterfaceMethods: (FunctionId * (InterfaceId * LoweringInterfaceInput)) list
          ViewTypeIds: TypeId list
          ViewTypes: TypeId list
          RuntimeHostRoles: (FunctionId * RuntimeHostSemanticRoles) list }

    let private rewriteEnvironment (mapping: IdentityMapping) (value: LoweringEnvironment) =
        let typeRows rewrite =
            List.map (fun (identity, value) -> mapping.Type identity, rewrite value)

        let functionRows rewrite =
            List.map (fun (identity, value) -> mapping.Function identity, rewrite value)

        { UnresolvedTypes = List.map mapping.Type value.UnresolvedTypes
          CopyBound = CopyBounds.map mapping.Type value.CopyBound
          Builtins =
            value.Builtins
            |> List.map (fun (identity, typeId) -> identity, mapping.Type typeId)
          NeverType = Option.map mapping.Type value.NeverType
          StableTypeKeys = typeRows id value.StableTypeKeys
          FixedArrays = typeRows (HirIdentityRewrite.fixedArray mapping) value.FixedArrays
          Types = typeRows (HirIdentityRewrite.typeDefinition mapping) value.Types
          Applications = typeRows (HirIdentityRewrite.typeApplication mapping) value.Applications
          ApplicationsByKey =
            value.ApplicationsByKey
            |> List.map (fun ((template, arguments), application) ->
                (mapping.Type template, List.map mapping.Type arguments),
                HirIdentityRewrite.typeApplication mapping application)
          Fields =
            value.Fields
            |> List.map (fun (identity, field) ->
                mapping.Field identity, HirIdentityRewrite.fieldDefinition mapping field)
          Cases =
            value.Cases
            |> List.map (fun (identity, case) -> mapping.Case identity, HirIdentityRewrite.caseDefinition mapping case)
          ExactCleanupOwners = List.map mapping.Type value.ExactCleanupOwners
          CleanupFunctions = typeRows mapping.Function value.CleanupFunctions
          TypeParameters = List.map mapping.Type value.TypeParameters
          InterfaceParameters = List.map mapping.Type value.InterfaceParameters
          FunctionPassing = functionRows id value.FunctionPassing
          PanicFunctions = List.map mapping.Function value.PanicFunctions
          PanicInterfaceMethods = List.map mapping.Function value.PanicInterfaceMethods
          InterfaceMethods =
            functionRows
                (fun (interfaceId, signature) ->
                    mapping.Interface interfaceId,
                    { signature with
                        Self = mapping.Type signature.Self
                        Parameters = List.map mapping.Type signature.Parameters
                        Types = List.map mapping.Type signature.Types })
                value.InterfaceMethods
          ViewTypeIds = List.map mapping.Type value.ViewTypeIds
          ViewTypes = List.map mapping.Type value.ViewTypes
          RuntimeHostRoles = functionRows (MirIdentityRename.runtimeHost mapping) value.RuntimeHostRoles }

    type private LoweredBodyProduct =
        | FreshLoweredBody of (MirFunction * (MirSourcePoint list * MirOperandOrigin list))
        | RetainedLoweredBody of
            input: ContentHash *
            locals: (LocalId * IdentityLocalDeclaration) list *
            blocks: BlockId list *
            references: HirIdentityCatalog.ObservedReferences *
            normalized: (MirFunction * (MirSourcePoint list * MirOperandOrigin list)) *
            fingerprint: ContentHash

    // Numeric locals/blocks belong to the explicit output function. The complete normalized
    // input includes LocalNumbering.Ranks, so a current hit cannot infer MIR ranks from HIR slots.
    let private outputDeclarations (function': MirFunction) (points: MirSourcePoint list) =
        let facts = (MirFacts.functionStructures ()) function'

        let locals =
            facts.LocalEntries
            |> List.mapi (fun index (local, _, _) ->
                local,
                if index < function'.Parameters.Length then
                    IdentityLocalDeclaration.ParameterValue
                else
                    IdentityLocalDeclaration.DefinedValue)

        let blocks = function'.Blocks |> List.map _.Id
        let localIds = locals |> List.map fst |> Set.ofList
        let blockIds = Set.ofList blocks
        let mutable valid = localIds.Count = locals.Length && blockIds.Count = blocks.Length

        let local identity =
            valid <- valid && localIds.Contains identity
            identity

        let block identity =
            valid <- valid && blockIds.Contains identity
            identity

        let cloned =
            MirIdentityRename.function'
                { BoundRewrite.identity with
                    Local = local }
                block
                function'

        for point in points do
            valid <- valid && point.FunctionId = function'.FunctionId

            match Map.tryFind point.BlockId facts.BlocksById with
            | Some owner -> valid <- valid && point.Index >= 0 && point.Index <= owner.Instructions.Length
            | None -> valid <- false

        // The first product refuses sharing. The ordinary producer already clones value roots;
        // comparing the sole sharing owner also covers aliases crossing roots within the body.
        valid <-
            valid
            && MirFacts.sharingDigest [ function' ] = MirFacts.sharingDigest [ cloned ]

        if valid then Some(locals, blocks) else None

    let private rewriteLowered mapping (function', (points, operands: MirOperandOrigin list)) =
        MirIdentityRename.functionWithSharing mapping id function',
        (points |> List.map (MirIdentityRename.sourcePoint mapping id),
         operands
         |> List.map (fun operand ->
             { operand with
                 Point = MirIdentityRename.sourcePoint mapping id operand.Point }))

    // The local at the root of a place expression (fields and fixed-array elements).
    let rec private placeRoot (expression: HirExpression) =
        match expression.Kind with
        | HirLocal local -> Some local
        | HirField(owner, _)
        | HirBinary(owner, HirFixedArrayIndex, _) -> placeRoot owner
        | _ -> None

    // Whether evaluating `expression` may write storage rooted at `root`. A Look pass,
    // a field read and an element read of a place rooted there only read it (their
    // indices are still evaluated); any other use of the root (a Change or Take pass,
    // a closure capture, a mutating operator, a copy into an operator) may write it.
    let rec private mentionsRoot root (expression: HirExpression) =
        match expression.Kind with
        | HirLocal local -> local = root
        | _ -> HirExpression.children expression |> List.exists (mentionsRoot root)

    // The locals an expression reads anywhere (a store target's root and the holders of
    // any MutView carrier it reads through).
    let rec private mentionedLocals (expression: HirExpression) =
        match expression.Kind with
        | HirLocal local -> Set.singleton local
        | _ -> HirExpression.children expression |> List.map mentionedLocals |> Set.unionMany

    let rec private mayWriteRoot root (expression: HirExpression) =
        let rec placeIndices (place: HirExpression) =
            match place.Kind with
            | HirField(owner, _) -> placeIndices owner
            | HirBinary(owner, HirFixedArrayIndex, index) -> placeIndices owner || mayWriteRoot root index
            | _ -> false

        match expression.Kind with
        | HirPass(_, Look, _, _, place) when placeRoot place = Some root -> placeIndices place
        // A Change or Take pass of the root or of any field or element of it (also through
        // an element address) writes the root (RR-06c), even though the place it names is
        // read like a projection; one that only mentions the root is taken as a write too.
        | HirPass(_, (Change | Take), _, _, place) when mentionsRoot root place -> true
        | HirField _
        | HirBinary(_, HirFixedArrayIndex, _) when placeRoot expression = Some root -> placeIndices expression
        | HirLocal local -> local = root
        | HirBlockValue(statements, tail) ->
            List.exists (statementMayWriteRoot root) statements || mayWriteRoot root tail
        | _ -> HirExpression.children expression |> List.exists (mayWriteRoot root)

    // A statement of a value block writes the root by assigning it or a place rooted
    // there, by capturing it in a defer, or through its operands.
    and private statementMayWriteRoot root statement =
        match statement with
        | HirAssignment(local, _, _) when local = root -> true
        | HirFieldAssignment(target, _, _) when placeRoot target = Some root -> true
        | HirDefer(_, _, captures, _) when captures |> List.exists (fun (local, _, _, _) -> local = root) -> true
        | _ ->
            HirExpression.statementParts statement
            |> List.exists (function
                | HirPart.Expression value -> mayWriteRoot root value
                | HirPart.Statement nested -> statementMayWriteRoot root nested)

    // Whether evaluating an operand may run code (a call, a closure, a control-flow form),
    // rather than only read a constant or a place.
    let rec private runsCode (expression: HirExpression) =
        match expression.Kind with
        | HirFloatConstant _
        | HirInt32Constant _
        | HirInt64Constant _
        | HirUnsignedConstant _
        | HirBooleanConstant _
        | HirStringConstant _
        | HirLocal _ -> false
        | HirField(owner, _)
        | HirPass(_, Look, _, _, owner) -> runsCode owner
        | _ -> true

    let private lowerFunction
        (checkWork: unit -> unit)
        (numbering: LocalNumbering)
        (unresolvedTypes: Set<TypeId>)
        (copyBound: CopyBounds<TypeId>)
        (builtins: BuiltinTypes)
        (isNeverType: TypeId -> bool)
        (failureCatalog: SemanticTypeCatalog.Catalog)
        (fixedArrays: Map<TypeId, HirFixedArray>)
        (typeDefinitions: Map<TypeId, HirTypeDefinition>)
        (typeApplications: Map<TypeId, HirTypeApplication>)
        (typeApplicationsByKey: Map<TypeId * TypeId list, HirTypeApplication>)
        (fieldDefinitions: Map<FieldId, HirFieldDefinition>)
        (cases: Map<CaseId, HirCaseDefinition>)
        (exactCleanupOwners: Set<TypeId>)
        (cleanupFunctions: Map<TypeId, FunctionId>)
        (lendCapable: TypeId -> bool)
        (functionPassing: Map<FunctionId, MirParameterPassing list>)
        (panicFunctions: Set<FunctionId>)
        (panicInterfaceMethods: Set<FunctionId>)
        (interfaceMethods: Map<FunctionId, InterfaceId * HirInterface * HirInterfaceMethod>)
        (carriesView: TypeId -> bool)
        (runtimeHostRoles: Map<FunctionId, RuntimeHostSemanticRoles>)
        (body: HirBody)
        =
        // This body's temporaries, drawn above every binder id and renamed into the function's
        // own numbering when the function is complete (LocalNumbering).
        let mutable nextTemporary = LocalNumbering.temporaryBase

        let allocateLocal () =
            let local = LocalId.create nextTemporary
            nextTemporary <- nextTemporary + 1
            local

        let drafts = ResizeArray<BlockDraft>()
        let sourcePoints = ResizeArray<MirSourcePoint>()
        // The source range of each value-level call this body lowers, by reference (IO-1): the
        // innermost expression that produced the value names it (MirOperandOrigins.record).
        let operandCalls = Dictionary<MirValue, TextRange>(HashIdentity.Reference)
        // The position of the first source point at each (block, instruction index), so
        // recording a point is a lookup rather than a scan of every earlier point (T1.10).
        // Rebuilt whenever sourcePoints is rewritten.
        let sourcePointAt = Dictionary<BlockId * int, int>(HashIdentity.Structural)
        // The statement being lowered, and the one each block was created under: a block's
        // instructions before its first source point are located at that statement (below).
        let mutable loweringStatement: TextRange option = None
        let blockStatements = Dictionary<BlockId, TextRange>()
        // Each `defer` statement's range, by its cleanup: a scope exit that runs a deferred
        // body is located at that `defer`, not at the last statement before the exit
        // (BORROW-CLOSEOUT-002 C9, census row diagnostic/defer-reset-primary-span).
        let deferOrigins = Dictionary<CleanupId, TextRange>()

        // A builtin application lowered without a definition, by its template's identity;
        // its first type argument is its payload (the SmallList capacity is not a member).
        let builtinApplication typeId =
            Map.tryFind typeId typeApplications
            |> Option.bind (fun application ->
                BuiltinTypes.tryIdentity builtins application.TemplateTypeId
                |> Option.map (fun identity -> BuiltinRepresentation(identity, List.truncate 1 application.Arguments)))

        // Lowering reads HIR's catalog through HIR's adapter. A type parameter a
        // `requires T: Copy` bound proves Copy is copied, not moved (GC4).
        let copyShape typeId =
            match Map.tryFind typeId typeDefinitions with
            | Some definition -> Some(HirTypeDefinition.copyShape definition)
            | None ->
                match builtinApplication typeId with
                | Some representation -> Some(OwnershipObligations.copyShape false false [] representation)
                | None ->
                    Map.tryFind typeId fixedArrays
                    |> Option.map (fun array ->
                        OwnershipObligations.fixedArrayCopyShape array.Length array.ElementTypeId)

        let isCopy typeId =
            OwnershipObligations.isDispositionCopy
                copyBound
                (OwnershipObligations.isCopyScalar builtins)
                copyShape
                typeId

        // An unresolved application is not necessarily conditionally Copy: a known
        // MoveOnly/storage root, including every write token, can never need a Copy
        // snapshot. Keep its place and the ordinary argument reservation instead.
        let needsDeferredCopySnapshot typeId =
            unresolvedTypes.Contains typeId
            && not (OwnershipObligations.hasNonCopyRoot copyShape typeId)

        // A builtin view application (`View`, `MutView`, `Span`, `MutableSpan`): it borrows
        // its referent and owns nothing.
        let isBuiltinView typeId =
            Map.tryFind typeId typeApplications
            |> Option.exists (fun application ->
                application.TemplateTypeId = builtins.View
                || application.TemplateTypeId = builtins.MutView
                || application.TemplateTypeId = builtins.Span
                || application.TemplateTypeId = builtins.MutableSpan)

        // Lowering's unknown policy: an unresolved or undefined type requires cleanup,
        // unless it is Copy (a scalar, a Copy builtin application, a Copy-bounded parameter)
        // or, when `viewsOwnNothing`, a builtin view application.
        let requiresCleanupWith viewsOwnNothing typeId =
            let ownsNothing typeId = viewsOwnNothing && isBuiltinView typeId

            unresolvedTypes.Contains typeId
            || (not (Map.containsKey typeId typeDefinitions)
                && not (Map.containsKey typeId fixedArrays)
                && not (ownsNothing typeId))
            || OwnershipObligations.requiresCleanup
                UnknownRequiresCleanup
                (OwnershipObligations.isCopyScalar builtins)
                (fun typeId ->
                    match Map.tryFind typeId typeDefinitions with
                    | Some definition -> Some(HirTypeDefinition.cleanupShape definition)
                    | None ->
                        match Map.tryFind typeId fixedArrays with
                        | Some array ->
                            Some(OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)
                        | None when isCopy typeId || ownsNothing typeId -> Some(CleanupAggregate(false, []))
                        | None -> None)
                typeId

        let requiresCleanup = requiresCleanupWith false

        let isBorrowedType typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(HirView _)
            | Some(HirMutView _) -> true
            | _ -> not (isCopy typeId)

        let validCaseFieldCleanup fieldType =
            isCopy fieldType
            || Map.containsKey fieldType cleanupFunctions
            || not (requiresCleanup fieldType)

        // A value block's result local is written once, by the synthetic assignment of
        // its tail: that write initializes it (PR66 initialize versus overwrite).
        let blockResultLocals = HashSet<LocalId>()

        let mutable borrowedPatternLocals =
            HirBorrowedFacts.borrowedPatternLocals
                unresolvedTypes
                copyBound
                builtins
                fixedArrays
                typeDefinitions
                typeApplications
                isNeverType
                body

        let directPassing target =
            Map.tryFind target functionPassing |> Option.defaultValue []

        // An interface slot's signature names Self and the interface parameters; the
        // call's subject and interface arguments decide what its arguments can lend.
        let interfacePassing target subject (interfaceArguments: TypeId list) =
            interfaceMethods
            |> Map.tryFind target
            |> Option.map (fun (_, interface', method') ->
                let substitution =
                    Seq.zip (interface'.Parameters |> List.map _.TypeId) interfaceArguments
                    |> Map.ofSeq
                    |> Map.add interface'.SelfTypeId subject

                MirParameterPassing.ofSignature
                    lendCapable
                    method'.HasReceiver
                    method'.ParameterModes
                    (method'.ParameterTypes
                     |> List.map (fun typeId -> Map.tryFind typeId substitution |> Option.defaultValue typeId))
                    method'.Relations)
            |> Option.defaultValue []

        let callablePassing (callable: HirExpression) =
            match Map.tryFind callable.Type typeDefinitions with
            | Some { Kind = HirCallable contract } -> MirParameterPassing.ofCallable lendCapable contract
            | _ -> []

        // The arguments a callable call lends (OD1). Its by-address ABI is no lending: a
        // Look argument is lent only when the result facts name it, or, for a contract
        // with no result fact, when the result can carry a borrow at all.
        let callableLending (callable: HirExpression) =
            match Map.tryFind callable.Type typeDefinitions with
            | Some { Kind = HirCallable contract } ->
                let named =
                    if CallableContract.hasResultFact contract then
                        RelationDescriptor.relations contract.Relations
                        |> List.collect (function
                            | SharedBorrow({ Root = ResultRoot }, sources)
                            | ExclusiveBorrow({ Root = ResultRoot }, sources)
                            | BackedBy({ Root = ResultRoot }, sources) -> sources |> List.map _.Root
                            | _ -> [])
                        |> Set.ofList
                        |> Some
                    else
                        None

                List.zip (callablePassing callable) (List.indexed contract.ParameterModes)
                |> List.map (fun (passing, (index, _)) ->
                    let lent =
                        match named with
                        | Some roots -> roots.Contains(ParameterRoot index)
                        | None -> carriesView contract.ResultType

                    if lent then passing else PassByValue)
            | _ -> []

        let rec intrinsicCleanup visiting typeId =
            if Set.contains typeId visiting then
                None
            else
                match Map.tryFind typeId typeDefinitions with
                | Some { Kind = HirList _ }
                | Some { Kind = HirOwnedArray _ } -> Some MirListDischargeRemaining
                | Some { Kind = HirSmallList _ } -> Some MirSmallListDischargeRemaining
                | Some { Kind = HirShared _ } -> Some MirSharedRelease
                | Some { Kind = HirWeak _ } -> Some MirWeakRelease
                | Some { Kind = HirSmallListIterator _ } -> Some MirSmallListDischargeRemaining
                | _ ->
                    Map.tryFind typeId typeApplications
                    |> Option.bind (fun application ->
                        intrinsicCleanup (Set.add typeId visiting) application.TemplateTypeId)

        let statementOrigin statement =
            match statement with
            | HirLocalDeclaration(_, _, _, origin)
            | HirAssignment(_, _, origin)
            | HirFieldAssignment(_, _, origin)
            | HirExpressionStatement(_, origin)
            | HirReturn(_, _, origin)
            | HirIf(_, _, _, origin)
            | HirWhile(_, _, origin)
            | HirLoop(_, origin)
            | HirBreak origin
            | HirContinue origin
            | HirDefer(_, _, _, origin)
            | HirUse(_, _, _, _, origin)
            | HirAwaitFor(_, origin)
            | HirBlock(_, origin) -> origin

        let createBlock () =
            let block =
                { Id = BlockId.create drafts.Count
                  Instructions = ResizeArray()
                  Terminator = None }

            drafts.Add block

            loweringStatement
            |> Option.iter (fun origin -> blockStatements[block.Id] <- origin)

            block

        // The indexes of drafts not yet seen terminated, in creation order, and the draft
        // count they cover. A terminator, once set, is never cleared, so a terminated draft
        // leaves this list for good; it keeps lowerExpression's "newly terminated" check
        // proportional to the open drafts rather than to every draft of the body (T1.10).
        let openDraftIndexes = ResizeArray<int>()
        let mutable openDraftsCovered = 0

        let openDrafts () =
            for index in openDraftsCovered .. drafts.Count - 1 do
                openDraftIndexes.Add index

            openDraftsCovered <- drafts.Count

            openDraftIndexes.RemoveAll(fun index -> drafts[index].Terminator.IsSome)
            |> ignore

            openDraftIndexes.ToArray()

        // Guard copies (one per later binding variant) whose cleanups still need fresh
        // identities; they are numbered past every cleanup of the function at its end.
        let guardCopyBlocks = ResizeArray<BlockDraft list>()

        let renameBlocks (blocks: BlockDraft list) local cleanup =
            let mapping =
                { BoundRewrite.identity with
                    Local = local
                    Cleanup = cleanup }

            for block in blocks do
                for index in 0 .. block.Instructions.Count - 1 do
                    block.Instructions[index] <- MirIdentityRename.instruction mapping id block.Instructions[index]

                block.Terminator <- block.Terminator |> Option.map (MirIdentityRename.terminator mapping id)

        // Gives a later guard copy fresh locals for everything it declares; returns the
        // original local -> (copy, type) map so the caller can join its pattern bindings.
        let renameGuardCopy (blocks: BlockDraft list) =
            let renamed =
                blocks
                |> List.collect (fun block ->
                    block.Instructions
                    |> Seq.choose (function
                        | MirDeclareLocal(local, _, typeId) -> Some(local, typeId)
                        | _ -> None)
                    |> List.ofSeq)
                |> List.distinctBy fst
                |> List.map (fun (local, typeId) -> local, (allocateLocal (), typeId))
                |> Map.ofList

            let local original =
                Map.tryFind original renamed |> Option.map fst |> Option.defaultValue original

            renameBlocks blocks local id
            guardCopyBlocks.Add blocks
            renamed

        // Each later guard copy registers its own cleanups: fresh identities past every
        // cleanup the function names, assigned in copy order.
        let renameGuardCopyCleanups () =
            if guardCopyBlocks.Count > 0 then
                let registered (block: BlockDraft) =
                    block.Instructions
                    |> Seq.choose (function
                        | MirRegisterCleanup(cleanup, _) -> Some cleanup
                        | _ -> None)
                    |> List.ofSeq

                let mutable next =
                    drafts
                    |> Seq.collect (fun block ->
                        block.Instructions
                        |> Seq.collect (function
                            | MirRegisterCleanup(cleanup, _) -> [ cleanup ]
                            | MirRunCleanups cleanups -> cleanups
                            | _ -> []))
                    |> Seq.map CleanupId.value
                    |> Seq.fold max 0

                for blocks in guardCopyBlocks do
                    let fresh =
                        blocks
                        |> List.collect registered
                        |> List.distinct
                        |> List.map (fun cleanup ->
                            next <- next + 1
                            cleanup, CleanupId.create next)
                        |> Map.ofList

                    if not fresh.IsEmpty then
                        renameBlocks blocks id (fun cleanup -> Map.tryFind cleanup fresh |> Option.defaultValue cleanup)

        let addSourcePoint origin (block: BlockDraft) =
            let index = block.Instructions.Count

            match sourcePointAt.TryGetValue((block.Id, index)) with
            | true, existing when body.UnsafeCalls |> List.exists (fun site -> site.Origin = origin) ->
                sourcePoints[existing] <-
                    { FunctionId = body.FunctionId
                      BlockId = block.Id
                      Index = index
                      Origin = origin }
            | true, _ -> ()
            | false, _ ->
                sourcePointAt[(block.Id, index)] <- sourcePoints.Count

                sourcePoints.Add
                    { FunctionId = body.FunctionId
                      BlockId = block.Id
                      Index = index
                      Origin = origin }

        let addSourceInstruction origin (block: BlockDraft) instruction =
            addSourcePoint origin block

            block.Instructions.Add instruction

        // Takes back one instruction; later source points shift with it. Equal
        // boundary observations may then coincide: coalesce exact duplicates while
        // preserving distinct origins at the same point (including unsafe evidence).
        let retractInstruction (block: BlockDraft) index =
            block.Instructions.RemoveAt index

            let shifted =
                sourcePoints
                |> Seq.map (fun current ->
                    if current.BlockId = block.Id && current.Index > index then
                        { current with
                            Index = current.Index - 1 }
                    else
                        current)
                |> Seq.distinct
                |> Seq.toArray

            sourcePoints.Clear()
            sourcePoints.AddRange shifted
            sourcePointAt.Clear()

            shifted
            |> Array.iteri (fun position point ->
                sourcePointAt.TryAdd((point.BlockId, point.Index), position) |> ignore)

        // A join result local (of a match or catch) is declared before its arms are
        // lowered; when no arm reaches the join, the local is never stored, so its
        // declaration is taken back: an owned or MustDrop result that no path produces
        // has no owner to account for.
        let retractJoinDeclaration (block: BlockDraft) index local =
            match block.Instructions[index] with
            | MirDeclareLocal(declared, _, _) when declared = local -> retractInstruction block index
            | _ -> invalidOp "join result declaration moved before its retraction"

        let boolValue value =
            { Kind = MirBooleanConstant value
              Type = builtins.Bool }

        let rec stablePlace (value: MirValue) =
            match value.Kind with
            | MirLoadLocal _ -> true
            | MirField(receiver, _)
            | MirCasePayload(receiver, _, _, _) -> stablePlace receiver
            | _ -> false

        let rec patternCondition subject pattern =
            match pattern with
            | HirWildcard
            | HirBinding _ -> boolValue true
            | HirScalarPattern(typeId, lower, upper) ->
                // Constants take the subject type, so the comparison order (signed for
                // signed integers, unsigned for unsigned integers and Rune) follows it.
                let constant bound =
                    { Kind =
                        match bound with
                        | SignedPatternValue value when typeId = builtins.I32 -> MirInt32Constant(int32 value)
                        | SignedPatternValue value -> MirInt64Constant value
                        | UnsignedPatternValue value -> MirUnsignedConstant value
                      Type = typeId }

                let compare operation bound =
                    { Kind = MirBinary(subject, operation, constant bound)
                      Type = builtins.Bool }

                if lower = upper then
                    compare MirEqual lower
                else
                    { Kind = MirBinary(compare MirGreaterEqual lower, MirAnd, compare MirLessEqual upper)
                      Type = builtins.Bool }
            | HirBooleanPattern value ->
                { Kind = MirBinary(subject, MirEqual, boolValue value)
                  Type = builtins.Bool }
            | HirCasePattern(_, caseId, _) ->
                { Kind = MirCaseTest(subject, caseId)
                  Type = builtins.Bool }
            | HirProductPattern _ -> boolValue true
            | HirAlternativePattern members ->
                let negate value =
                    { Kind = MirUnary(MirNot, value)
                      Type = builtins.Bool }

                members
                |> List.map (patternCondition subject >> negate)
                |> List.reduce (fun left right ->
                    { Kind = MirBinary(left, MirAnd, right)
                      Type = builtins.Bool })
                |> negate

        // A field below a View or MutView subject is lent: its projection has the view of the
        // field type, or None when that application is missing.
        let tryProjectedType subjectType fieldType =
            let template =
                match Map.tryFind subjectType typeDefinitions |> Option.map _.Kind with
                | Some(HirView _) -> Some builtins.View
                | Some(HirMutView _) -> Some builtins.MutView
                | _ -> Map.tryFind subjectType typeApplications |> Option.map _.TemplateTypeId

            match template with
            | Some template when template = builtins.View || template = builtins.MutView ->
                Map.tryFind (template, [ fieldType ]) typeApplicationsByKey
                |> Option.map _.TypeId
            | _ -> Some fieldType

        // Shape queries (pattern space, Copy and cleanup questions) also ask about fields no
        // pattern names; those keep the field type when no lent view was requested.
        let projectedType subjectType fieldType =
            tryProjectedType subjectType fieldType |> Option.defaultValue fieldType

        // The type of a projection a pattern reads (a binding, a nested test). The
        // binder lends it and declaration completion demands it for every instantiation
        // (ExecutionBodyDependencies.PatternProjections), so a miss is a lowering invariant
        // failure, never a fallback to the unlent field type (MIR022, TV-19).
        // A wildcard reads nothing, so its (unused) projection keeps the shape-query type.
        let patternProjectionType pattern subjectType fieldType =
            match pattern, tryProjectedType subjectType fieldType with
            | _, Some typeId -> typeId
            | HirWildcard, None -> fieldType
            | _, None -> invalidOp "pattern projection below a view has no lent view application"

        let isBorrowingView typeId =
            match Map.tryFind typeId typeDefinitions |> Option.map _.Kind with
            | Some(HirView _)
            | Some(HirMutView _) -> true
            | _ ->
                Map.tryFind typeId typeApplications
                |> Option.exists (fun application ->
                    application.TemplateTypeId = builtins.View
                    || application.TemplateTypeId = builtins.MutView)

        let isProtectedAggregate typeId =
            Map.tryFind typeId typeDefinitions
            |> Option.exists (fun definition ->
                definition.Sealed
                || match definition.Kind with
                   | HirOpaque _ -> true
                   | _ -> false)

        let rec patternBindings (subject: MirValue) (pattern: HirPattern) =
            match pattern with
            | HirWildcard
            | HirScalarPattern _
            | HirBooleanPattern _ -> []
            | HirBinding(local, take, _) -> [ local, subject, take ]
            | HirAlternativePattern members -> patternBindings subject (List.head members)
            | HirCasePattern(_, caseId, payload) ->
                let definition = cases[caseId]

                List.zip definition.Fields payload
                |> List.collect (fun (field, pattern) ->
                    patternBindings
                        { Kind = MirCasePayload(subject, caseId, field.FieldId, false)
                          Type = patternProjectionType pattern subject.Type field.Type }
                        pattern)
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.collect (fun (fieldId, pattern) ->
                    patternBindings
                        { Kind = MirField(subject, fieldId)
                          Type = patternProjectionType pattern subject.Type fieldDefinitions[fieldId].Type }
                        pattern)

        // The locals each enclosing scope declares: a nested statement list, a
        // match arm, or the branch that a condition's pattern bindings dominate.
        // Their storage ends where control leaves the scope: at its fall-through
        // end and at every break or continue out of it. A loop target records the
        // scope count at its body, so a jump ends every scope inside the loop.
        let scopes = ResizeArray<ResizeArray<LocalId>>()
        let operandScopes = HashSet<ResizeArray<LocalId>>(HashIdentity.Reference)
        let iterationScopes = HashSet<ResizeArray<LocalId>>(HashIdentity.Reference)
        let mutable copyArgumentCollector: ResizeArray<LocalId> option = None

        let declarePatternInScope local =
            scopes
            |> Seq.rev
            |> Seq.tryFind (fun frame -> not (operandScopes.Contains frame))
            |> Option.iter (fun frame -> frame.Add local)

        let declareInScope local =
            if scopes.Count > 0 then
                scopes[scopes.Count - 1].Add local

        let endLocals origin (block: BlockDraft) (locals: LocalId seq) =
            for local in Seq.rev locals do
                addSourceInstruction origin block (MirStorageDead local)

        let endScopes origin (block: BlockDraft) depth =
            for index in scopes.Count - 1 .. -1 .. depth do
                endLocals origin block scopes[index]

        let popScope () =
            let frame = scopes[scopes.Count - 1]
            scopes.RemoveAt(scopes.Count - 1)
            operandScopes.Remove frame |> ignore
            iterationScopes.Remove frame |> ignore
            frame

        // A statement's frame holds the hidden locals of the temporaries its expressions
        // store (materializeOwnedTemporary). It ends in the block that completes the
        // statement, after the statement's result is stored, so a view of a temporary lives
        // at most to the end of its statement; a statement that leaves the function has its
        // temporaries reclaimed by the storage-reclaim pass on that exit.
        let beginStatement () = scopes.Add(ResizeArray())

        // A computed Copy argument lent by address remains in caller-owned storage
        // beyond its statement and nested blocks (ownership.md). A loop iteration
        // ends its backing before reusing that storage; outside a loop it remains
        // live until the caller returns.
        let declareCopyArgument local =
            match copyArgumentCollector with
            | Some collector -> collector.Add local
            | None ->
                scopes
                |> Seq.rev
                |> Seq.tryFind iterationScopes.Contains
                |> Option.iter (fun frame -> frame.Add local)

        // The checked element views of fixed-array indexes a Look pass reads through
        // (`arr[i].L`): a place read through one is the element's place in the array.
        let elementViews = HashSet<MirValue>()

        let endStatement origin (block: BlockDraft option) =
            let frame = popScope ()
            block |> Option.iter (fun block -> endLocals origin block frame)

        // Where pattern bindings are recorded while they are made: the scope of a
        // match arm's own pattern, or of the branch a statement condition guards.
        // A named binding belongs to its enclosing source scope, never the temporary
        // scope of a short-circuit operand. Impossible ends are omitted using
        // MirFacts' settled possible activations; valid ends stay at their lexical boundary.
        let mutable bindingCollector: ResizeArray<LocalId> option = None

        let collecting collector lower =
            let previous = bindingCollector
            bindingCollector <- collector

            try
                lower ()
            finally
                bindingCollector <- previous

        // Whether every pattern binding of a condition is bound on its success edge,
        // so the branch it guards is the bindings' whole scope. Negated tests and
        // `or` bind on other edges; their bindings stay in the enclosing scope.
        let rec patternBinds =
            function
            | HirBinding _ -> true
            | HirCasePattern(_, _, patterns) -> List.exists patternBinds patterns
            | HirAlternativePattern members -> List.exists patternBinds members
            | HirProductPattern(_, fields) -> fields |> List.exists (snd >> patternBinds)
            | HirWildcard
            | HirScalarPattern _
            | HirBooleanPattern _ -> false

        // Only alternatives that bind need branch-local projections moved into one
        // set of shared logical locals; every other pattern binds its locals in place.
        let rec hasBindingAlternative =
            function
            | HirAlternativePattern _ as pattern -> patternBinds pattern
            | HirCasePattern(_, _, patterns) -> List.exists hasBindingAlternative patterns
            | HirProductPattern(_, fields) -> fields |> List.exists (snd >> hasBindingAlternative)
            | HirBinding _
            | HirWildcard
            | HirScalarPattern _
            | HirBooleanPattern _ -> false

        let rec conditionBinds (expression: HirExpression) =
            match expression.Kind with
            | HirBinary(left, (HirAnd | HirOr), right) -> conditionBinds left || conditionBinds right
            | HirUnary(HirNot, operand) -> conditionBinds operand
            | HirIs(_, _, pattern, _, _) -> patternBinds pattern
            | _ -> false

        let rec bindsOnSuccess (expression: HirExpression) =
            match expression.Kind with
            | HirBinary(left, HirAnd, right) -> bindsOnSuccess left && bindsOnSuccess right
            | HirIs(_, _, pattern, _, negated) -> not negated || not (patternBinds pattern)
            | _ -> not (conditionBinds expression)

        let declarePattern (block: BlockDraft) subject pattern =
            patternBindings subject pattern
            |> List.iter (fun (local, value, _) ->
                block.Instructions.Add(MirDeclareLocal(local, false, value.Type))

                match bindingCollector with
                | Some collector -> collector.Add local
                | None -> declarePatternInScope local)

        // Each projection's declaration and store are adjacent: retirement
        // verification reconstructs this exact cover before authenticating moves.
        let bindPattern consuming retiringAggregate (block: BlockDraft) (subject: MirValue) (pattern: HirPattern) =
            patternBindings subject pattern
            |> List.iter (fun (local, subject, take) ->
                let transferOwnerType =
                    match subject.Kind with
                    | MirCasePayload(receiver, _, _, _) -> receiver.Type
                    | _ -> subject.Type

                let value =
                    match subject.Kind with
                    | MirCasePayload(receiver, caseId, fieldId, _) when
                        (retiringAggregate || take)
                        && not (isBorrowingView transferOwnerType)
                        && isCopy transferOwnerType
                        && isProtectedAggregate transferOwnerType
                        ->
                        { subject with
                            Kind = MirCasePayload(receiver, caseId, fieldId, true) }
                    | MirCasePayload _ when
                        (retiringAggregate || take)
                        && not (isBorrowingView transferOwnerType)
                        && not (isCopy transferOwnerType)
                        && (take || not (isCopy subject.Type))
                        ->
                        { Kind = MirTransfer(true, None, subject)
                          Type = subject.Type }
                    | MirLoadLocal _ when
                        (consuming || take)
                        && not retiringAggregate
                        && not (isBorrowingView transferOwnerType)
                        && not (isCopy transferOwnerType)
                        ->
                        { Kind = MirTransfer(true, None, subject)
                          Type = subject.Type }
                    | _ -> subject

                block.Instructions.Add(MirDeclareLocal(local, false, subject.Type))
                block.Instructions.Add(MirInitializeLocal(local, value))

                match bindingCollector with
                | Some collector -> collector.Add local
                | None -> declarePatternInScope local)

        let rec consumesWholeOwner subjectType pattern =
            match pattern with
            | HirBinding _ -> true
            | HirAlternativePattern members -> List.forall (consumesWholeOwner subjectType) members
            | HirWildcard
            | HirScalarPattern _
            | HirBooleanPattern _ -> isCopy subjectType
            | HirProductPattern(_, patternFields) ->
                match Map.tryFind subjectType typeDefinitions with
                | Some definition when
                    (definition.Kind = HirStruct
                     // A view struct owns its descriptors like a struct: a field binding of a
                     // fresh one moves that descriptor out (BP-R113, `Make(change s, a).B`).
                     || definition.Kind = HirViewStruct
                     || (match definition.Kind with
                         | HirTuple _ -> true
                         | HirOpaque _ -> definition.InlineOpaque
                         | _ -> false))
                    && not definition.Fields.IsEmpty
                    ->
                    let byField = patternFields |> Map.ofList

                    byField.Count = patternFields.Length
                    && (definition.Fields
                        |> List.forall (fun field ->
                            let fieldType = projectedType subjectType field.Type

                            match Map.tryFind field.FieldId byField with
                            | Some nested -> consumesWholeOwner fieldType nested
                            | None -> isCopy fieldType))
                | _ -> false
            | HirCasePattern(_, caseId, payload) ->
                match Map.tryFind subjectType typeDefinitions with
                | Some definition when HirTypeKind.isUnion definition.Kind ->
                    definition.Cases
                    |> List.tryFind (fun case -> case.CaseId = caseId)
                    |> Option.exists (fun case ->
                        (case.Fields
                         |> List.forall (fun field -> isCopy (projectedType subjectType field.Type)))
                        || (payload.Length = case.Fields.Length
                            && List.forall2
                                (fun (field: HirFieldDefinition) (nested: HirPattern) ->
                                    consumesWholeOwner (projectedType subjectType field.Type) nested)
                                case.Fields
                                payload))
                | _ -> false

        let decomposesWholeOwner subjectType pattern =
            not (isCopy subjectType)
            && (match pattern with
                | HirProductPattern _
                | HirCasePattern _
                | HirAlternativePattern _ -> consumesWholeOwner subjectType pattern
                | _ -> false)

        let retirePatternOwner (block: BlockDraft) (subject: MirValue) (pattern: HirPattern) =
            if decomposesWholeOwner subject.Type pattern then
                match subject.Kind with
                | MirLoadLocal local -> block.Instructions.Add(MirRetireLocal(local, subject.Type))
                | _ -> invalidOp "consuming pattern has no local owner"

        // Branch-local projections retain the adjacent declaration/store proof that
        // aggregate retirement authenticates. After the owner is retired, they move
        // into the one set of logical arm bindings shared by the alternatives. A
        // pattern without binding alternatives binds its own locals directly.
        let storeSelectedPattern shared consuming retiringAggregate (block: BlockDraft) subject pattern =
            if not shared then
                bindPattern consuming retiringAggregate block subject pattern

                if retiringAggregate then
                    retirePatternOwner block subject pattern
            else
                let bindings = patternBindings subject pattern

                let replacements =
                    bindings
                    |> List.map (fun (local, _, _) -> local, allocateLocal ())
                    |> Map.ofList

                let rec replace =
                    function
                    | HirBinding(local, take, origin) -> HirBinding(replacements[local], take, origin)
                    | HirCasePattern(owner, case, children) -> HirCasePattern(owner, case, List.map replace children)
                    | HirProductPattern(owner, fields) ->
                        HirProductPattern(owner, fields |> List.map (fun (field, child) -> field, replace child))
                    | HirAlternativePattern members -> HirAlternativePattern(List.map replace members)
                    | pattern -> pattern

                for KeyValue(logical, selected) in replacements do
                    if borrowedPatternLocals.Contains logical then
                        borrowedPatternLocals <- Set.add selected borrowedPatternLocals

                bindPattern consuming retiringAggregate block subject (replace pattern)

                if retiringAggregate then
                    retirePatternOwner block subject pattern

                for logical, value, _ in bindings do
                    let selected = replacements[logical]

                    let value =
                        { Kind = MirLoadLocal selected
                          Type = value.Type }

                    let value =
                        if not (isCopy value.Type) && not (borrowedPatternLocals.Contains selected) then
                            { Kind = MirTransfer(true, None, value)
                              Type = value.Type }
                        else
                            value

                    block.Instructions.Add(MirInitializeLocal(logical, value))

        // A non-retiring transfer of a value produced in place (`return Make()` of a MustDrop
        // result) moves no binding: the store holds the fresh value itself, so the spill is
        // a plain store that any cleanup run may follow (MIR056).
        let transferOwnedLocal (value: MirValue) =
            match value.Kind with
            | MirTransfer(false, None, produced) when MirValue.isProducedInPlace produced -> produced
            | MirLoadLocal local when not (isCopy value.Type) && not (borrowedPatternLocals.Contains local) ->
                { Kind = MirTransfer(true, None, value)
                  Type = value.Type }
            | MirTransfer(false, origin, ({ Kind = MirLoadLocal source } as local)) when
                not (isCopy value.Type) && not (borrowedPatternLocals.Contains source)
                ->
                { value with
                    Kind = MirTransfer(true, origin, local) }
            | _ -> value

        // A store's value is complete before the store begins: the storage-reclaim pass
        // reclaims the destination's old owner immediately before a store (MirTransforms
        // addReclaims), so a value that still reads a destination root inside the store
        // instruction (`chain = Bump(take chain)` or `x = Pick(x, take y)` lowered inline,
        // `h.L = Sum(h.L, take y)`) would observe reclaimed storage. Such a value with a
        // cleanup obligation is evaluated into a hidden local of the statement first; the
        // store then transfers that local, after the value retired or released the old owner.
        let completedStoreValue origin (block: BlockDraft) (roots: Set<LocalId>) (value: MirValue) =
            if
                not (isCopy value.Type)
                && requiresCleanupWith true value.Type
                && (roots |> Set.exists (fun root -> MirValue.readsLocal root value))
            then
                let local = allocateLocal ()
                addSourceInstruction origin block (MirDeclareLocal(local, false, value.Type))
                addSourceInstruction origin block (MirInitializeLocal(local, value))
                declareInScope local

                { Kind =
                    MirTransfer(
                        true,
                        None,
                        { Kind = MirLoadLocal local
                          Type = value.Type }
                    )
                  Type = value.Type }
            else
                value

        // An owned temporary (a call result or an aggregate formed in place) that a
        // non-consuming use observes, a Look argument or a field read, is stored in a hidden
        // local of the innermost scope, which is its statement's own frame (or the condition's
        // or `and`/`or` operand's): MIR gives every owned value one immediate disposition
        // (MIR046), and the storage-reclaim pass reclaims the hidden local where that frame
        // ends, at the end of the statement (ownership.md: a computed non-Copy argument lends
        // within its call statement). A view of it kept past the statement is a live loan at
        // that scope end, reported as SEM354 (the source binds it first to keep a view); no
        // temporary is extended. The binder rejects observing a MustDrop temporary (SEM166),
        // whose obligation no scope end discharges. Returns the load of the hidden local, or
        // None when no materialization is needed. A fresh product decomposed by a token
        // projection is stored whether or not it needs cleanup (anyOwned,
        // materializeFreshTokenProjection); every other owned temporary is stored only when
        // its scope end must clean it up. Readonly address capture also requests a tracked
        // place for a computed Copy or non-owning value (requirePlace); it uses this same
        // local and statement scope, never a backend-only alloca.
        let materializeTemporary anyOwned requirePlace origin (block: BlockDraft) (value: MirValue) =
            if
                block.Terminator.IsNone
                && ((requirePlace
                     && not (MirFacts.heldPlace value)
                     && not (MirValue.isViewRead value))
                    || (MirValue.isProducedInPlace value
                        && not (isCopy value.Type)
                        && (anyOwned || requiresCleanupWith true value.Type)))
            then
                let local = allocateLocal ()
                addSourceInstruction origin block (MirDeclareLocal(local, false, value.Type))
                addSourceInstruction origin block (MirInitializeLocal(local, value))
                declareInScope local

                Some
                    { Kind = MirLoadLocal local
                      Type = value.Type }
            else
                None

        let materializeOwnedTemporary requirePlace origin block value =
            materializeTemporary false requirePlace origin block value

        // An observed field of an owned temporary (`View(Box2 { V: Mk() }.V)`) is read from
        // the temporary stored in its statement's hidden local, so the observation is a
        // place the borrow solve sees end with the statement.
        let rec materializeObservedTemporary requirePlace origin (block: BlockDraft) (value: MirValue) =
            match value.Kind with
            | MirField(receiver, field) ->
                materializeObservedTemporary requirePlace origin block receiver
                |> Option.map (fun stored ->
                    { value with
                        Kind = MirField(stored, field) })
            | _ -> materializeOwnedTemporary requirePlace origin block value

        // A fresh product has no held descriptor to reborrow. Decompose it through
        // the ordinary exact-cover pattern owner: the selected token moves, while
        // sibling storage locals end in the statement frame and reclaim normally.
        // Semantic obligations still require the source's explicit disposition.
        let materializeFreshTokenProjection origin block (value: MirValue) =
            let semanticObligation =
                OwnershipObligations.requiresCleanup UnknownRequiresCleanup isCopy (fun typeId ->
                    Map.tryFind typeId typeDefinitions
                    |> Option.map HirTypeDefinition.cleanupShape
                    |> Option.orElseWith (fun () ->
                        builtinApplication typeId
                        |> Option.map (OwnershipObligations.cleanupShape false []))
                    |> Option.orElseWith (fun () ->
                        Map.tryFind typeId fixedArrays
                        |> Option.map (fun array ->
                            OwnershipObligations.fixedArrayCleanupShape array.Length array.ElementTypeId)))

            let rec rootAndFields (value: MirValue) fields =
                match value.Kind with
                | MirField(receiver, field) -> rootAndFields receiver (field :: fields)
                | _ -> value, fields

            let root, fields = rootAndFields value []

            let rec project (subject: MirValue) fields =
                match fields with
                | [] -> subject
                | selected :: rest ->
                    let definition = typeDefinitions[subject.Type]

                    let bindings =
                        definition.Fields |> List.map (fun field -> field.FieldId, allocateLocal ())

                    let pattern =
                        HirProductPattern(
                            subject.Type,
                            bindings
                            |> List.map (fun (field, local) -> field, HirBinding(local, false, origin))
                        )

                    bindPattern true true block subject pattern
                    retirePatternOwner block subject pattern
                    let local = bindings |> List.find (fst >> (=) selected) |> snd

                    project
                        { Kind = MirLoadLocal local
                          Type = fieldDefinitions[selected].Type }
                        rest

            // A root that is itself a view (the element view a checked variable index
            // yields, a view returned by a call) is a held descriptor: the projection
            // reborrows through it like the unchecked constant index, never decomposes it
            // (ERA1 FR2 R2-1: `change arr[j].Box` was CMP001 here).
            // Every level of the path is an exact-cover product the pattern owner decomposes
            // (consumesWholeOwner's product kinds). A level it cannot decompose (an opaque
            // that is not inline) is read in place from the stored temporary instead, as a
            // bound local's path is (`let p = Make(); p.Value.B`): no level is read out of
            // an owner without its retirement (MIR056, BP-R113).
            let rec decomposable (subjectType: TypeId) fields =
                match fields with
                | [] -> true
                | selected :: rest ->
                    match Map.tryFind subjectType typeDefinitions with
                    | Some definition when
                        definition.Kind = HirStruct
                        || (match definition.Kind with
                            | HirTuple _ -> true
                            | HirOpaque _ -> definition.InlineOpaque
                            | _ -> false)
                        ->
                        decomposable fieldDefinitions[selected].Type rest
                    | _ -> false

            let rec readInPlace (subject: MirValue) fields =
                match fields with
                | [] -> subject
                | selected :: rest ->
                    readInPlace
                        { Kind = MirField(subject, selected)
                          Type = fieldDefinitions[selected].Type }
                        rest

            match builtinApplication value.Type with
            | Some(BuiltinRepresentation(identity, _)) when
                OwnershipObligations.builtinOwnership identity = BuiltinOwnership.WriteToken
                && MirValue.isProducedInPlace root
                && not (isBorrowingView root.Type)
                && not (semanticObligation root.Type)
                ->
                materializeTemporary true false origin block root
                |> Option.map (fun stored ->
                    if decomposable root.Type fields then
                        project stored fields
                    else
                        readInPlace stored fields)
            | _ -> None

        // A subject that is not a stable place is stored once. The store is a source
        // point of the subject, so a conflict of a subject that moves (a field taken out
        // of its holder) is reported at the subject.
        let observePatternSubject origin (block: BlockDraft) local (subject: MirValue) =
            if stablePlace subject then
                subject
            else
                addSourceInstruction origin block (MirDeclareLocal(local, false, subject.Type))
                addSourceInstruction origin block (MirInitializeLocal(local, transferOwnedLocal subject))

                { Kind = MirLoadLocal local
                  Type = subject.Type }

        // Whether `branchPattern` gives the pattern a failure edge. A test chain stops at
        // the first member that cannot fail: a block after it would never be entered, yet
        // its jump into live code would join that code with an empty defer stack (MIR049).
        let rec patternCanFail =
            function
            | HirWildcard
            | HirBinding _ -> false
            | HirProductPattern(_, fields) -> fields |> List.exists (snd >> patternCanFail)
            | HirAlternativePattern members -> members |> List.forall patternCanFail
            | HirScalarPattern _
            | HirBooleanPattern _
            | HirCasePattern _ -> true

        let rec branchPattern (block: BlockDraft) (subject: MirValue) pattern success failure =
            match pattern with
            | HirAlternativePattern members ->
                let rec alternatives (current: BlockDraft) =
                    function
                    | [] -> current.Terminator <- Some(MirGoto failure)
                    | [ member' ] -> branchPattern current subject member' success failure
                    | member' :: _ when not (patternCanFail member') ->
                        branchPattern current subject member' success failure
                    | member' :: rest ->
                        let next = createBlock ()
                        branchPattern current subject member' success next.Id
                        alternatives next rest

                alternatives block members
            | HirWildcard
            | HirBinding _ -> block.Terminator <- Some(MirGoto success)
            | HirScalarPattern _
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
                    { Kind = MirCasePayload(subject, caseId, field.FieldId, false)
                      Type = patternProjectionType pattern subject.Type field.Type },
                    pattern)
                |> branchPatterns payloadBlock success failure
            | HirProductPattern(_, patternFields) ->
                patternFields
                |> List.map (fun (fieldId, pattern) ->
                    { Kind = MirField(subject, fieldId)
                      Type = patternProjectionType pattern subject.Type fieldDefinitions[fieldId].Type },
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

        // A successful alternative chooses its binding projections before its guard.
        // Variants are visited lazily; the subject remains the one observed place.
        // Plain alternatives without bindings retain the linear branch tree above.
        let rec patternVariants pattern =
            seq {
                checkWork ()

                match pattern with
                | HirAlternativePattern members when patternBinds pattern ->
                    for member' in members do
                        yield! patternVariants member'
                | HirCasePattern(owner, caseId, children) ->
                    for children in childVariants children do
                        yield HirCasePattern(owner, caseId, children)
                | HirProductPattern(owner, fields) ->
                    for children in childVariants (List.map snd fields) do
                        yield HirProductPattern(owner, List.map2 (fun (field, _) child -> field, child) fields children)
                | _ -> yield pattern
            }

        and childVariants children =
            seq {
                checkWork ()

                match children with
                | [] -> yield []
                | first :: rest ->
                    for first in patternVariants first do
                        for rest in childVariants rest do
                            yield first :: rest
            }

        // Tests the binding variants of a pattern in order, each on the previous variant's
        // failure edge, and hands every selected block to `selected`. The last variant, or
        // one that cannot fail, fails to `failure` directly and ends the chain, so no
        // never-entered test block jumps into the arm or the next test. Returns whether
        // the chain enters `failure` at all.
        let branchVariants (start: BlockDraft) subject pattern failure selected =
            use variants = (patternVariants pattern).GetEnumerator()
            let mutable current = start
            let mutable pending = variants.MoveNext()
            let mutable failed = false

            while pending do
                let variant = variants.Current
                let selectedBlock = createBlock ()

                if patternCanFail variant && variants.MoveNext() then
                    let next = createBlock ()
                    branchPattern current subject variant selectedBlock.Id next.Id
                    current <- next
                else
                    branchPattern current subject variant selectedBlock.Id failure
                    failed <- patternCanFail variant
                    pending <- false

                selected selectedBlock variant

            failed

        let mutable capturedFailureTarget: (LocalId * BlockId * TypeId) option = None

        let rec capturedFailures (expression: HirExpression) =
            let many values = values |> List.collect capturedFailures

            match expression.Kind with
            | HirBlockValue(statements, tail) -> many (List.collect HirExpression.statementRoots statements @ [ tail ])
            | HirCall(_, Some failureType, Some HirCapture, arguments) -> failureType :: many arguments
            | HirInterfaceCall(_, _, _, Some failureType, Some HirCapture, arguments, _) ->
                failureType :: many arguments
            | HirCallableCall(callable, Some failureType, Some HirCapture, arguments) ->
                failureType :: many (callable :: arguments)
            | HirBoxCreate(_, HirCapture, arguments) -> builtins.AllocError :: many arguments
            | HirListReserve(receiver, additional, HirCapture) -> builtins.AllocError :: many [ receiver; additional ]
            | HirListAdd(_, receiver, value, rejectedType, _, _, HirCapture) -> rejectedType :: many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, rejectedType, _, _, HirCapture) ->
                rejectedType :: many [ receiver; index; value ]
            | HirMutableSpanGetDisjointMutChecked(left, right, failureType, _, _, HirCapture) ->
                failureType :: many [ left; right ]
            | HirFail(_, value, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirTryResult(value, _, _, _, _, _, failureType, HirCapture) -> failureType :: capturedFailures value
            | HirCall(_, _, _, arguments)
            | HirBoxCreate(_, _, arguments)
            | HirInterfaceCall(_, _, _, _, _, arguments, _)
            | HirSumCase(_, _, arguments) -> many arguments
            | HirCallableCall(callable, _, _, arguments) -> many (callable :: arguments)
            | HirListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | HirTransfer(_, _, operand)
            | HirPass(_, _, _, _, operand)
            | HirOpaquePack(_, operand)
            | HirErasedPack(_, _, operand)
            | HirUnary(_, operand)
            | HirField(operand, _)
            | HirIs(operand, _, _, _, _)
            | HirAwait(_, operand) -> capturedFailures operand
            | HirBinary(left, _, right) -> capturedFailures left @ capturedFailures right
            | HirMutableSpanGetDisjointMutChecked(left, right, _, _, _, _) ->
                capturedFailures left @ capturedFailures right
            | HirProduct(_, values) -> values |> List.collect (snd >> capturedFailures)
            | HirFixedArray values -> many values
            | HirFixedArrayRepeat(value, _) -> capturedFailures value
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
            match capturedFailures expression with
            | [] -> None
            | members ->
                let never =
                    typeDefinitions
                    |> Map.toSeq
                    |> Seq.tryPick (fun (identity, _) -> if isNeverType identity then Some identity else None)

                SemanticTypeCatalog.tryNormalizedFailureType failureCatalog never members

        let mutable patternPreview = Map.empty<LocalId, MirValue>
        let mutable argumentWindows = 0

        let rec lowerFailureConversionWithRetirement
            retires
            (block: BlockDraft)
            targetType
            (failed: MirValue)
            conversion
            =
            match conversion with
            | HirFailureIdentity -> block, failed
            | HirFailureFrom functionId ->
                let arguments =
                    [ { Kind = MirPass(0, Take, retires, None, failed)
                        Type = failed.Type } ]

                match Map.tryFind functionId interfaceMethods with
                | Some(interfaceId, interface', _) when interface'.FailureConversion ->
                    block,
                    { Kind = MirInterfaceCall(targetType, interfaceId, functionId, arguments, [ failed.Type ])
                      Type = targetType }
                | _ ->
                    block,
                    { Kind = MirCall(functionId, arguments)
                      Type = targetType }
            | HirFailureSetConversion(source, target, members) ->
                if source <> failed.Type || target <> targetType then
                    invalidOp "failure-set conversion has inconsistent endpoint types"

                let injectRetiring retiring (block: BlockDraft) member' failed conversion =
                    let targetSet =
                        Map.tryFind targetType typeDefinitions
                        |> Option.filter (fun definition ->
                            match definition.Kind with
                            | HirFailureSet _ -> true
                            | _ -> false)

                    let payloadType = if targetSet.IsSome then member' else targetType

                    let conversion =
                        conversion
                        |> Option.map HirFailureFrom
                        |> Option.defaultValue HirFailureIdentity

                    let block, payload =
                        lowerFailureConversionWithRetirement retiring block payloadType failed conversion

                    match targetSet with
                    | None -> block, payload
                    | Some definition ->
                        let case =
                            definition.Cases
                            |> List.find (fun case -> case.Fields |> List.map _.Type = [ member' ])

                        block,
                        { Kind = MirSumCase(targetType, case.CaseId, [ payload ])
                          Type = targetType }

                let inject = injectRetiring retires

                let identityOnly = members |> List.forall (snd >> Option.isNone)

                let targetIsSet =
                    Map.tryFind targetType typeDefinitions
                    |> Option.exists (fun definition ->
                        match definition.Kind with
                        | HirFailureSet _ -> true
                        | _ -> false)

                match Map.tryFind source typeDefinitions with
                // Identity-member subset widening between sets is the one set cast, so a
                // generic member later substituted by a set keeps the same route (IT1).
                | Some { Kind = HirFailureSet _ } when identityOnly && targetIsSet ->
                    block,
                    { Kind = MirUnary(MirFailureSetCast, failed)
                      Type = targetType }
                | Some { Kind = HirFailureSet _
                         Cases = cases } ->
                    let resultLocal = allocateLocal ()
                    addSourceInstruction body.Origin block (MirDeclareLocal(resultLocal, false, targetType))

                    // An owned set is held in a local so each selected member moves out of
                    // it as an ordinary pattern projection and retires the set owner.
                    let owner =
                        if isCopy source then
                            None
                        else
                            let ownerLocal = allocateLocal ()
                            addSourceInstruction body.Origin block (MirDeclareLocal(ownerLocal, false, source))
                            addSourceInstruction body.Origin block (MirInitializeLocal(ownerLocal, failed))
                            Some ownerLocal

                    let subject =
                        match owner with
                        | Some ownerLocal ->
                            { Kind = MirLoadLocal ownerLocal
                              Type = source }
                        | None -> failed

                    let joined = createBlock ()
                    let mutable next = block

                    for member', conversion in members do
                        let case =
                            cases |> List.find (fun case -> case.Fields |> List.map _.Type = [ member' ])

                        let selected, remaining = createBlock (), createBlock ()

                        next.Terminator <-
                            Some(
                                MirBranch(
                                    { Kind = MirCaseTest(subject, case.CaseId)
                                      Type = builtins.Bool },
                                    selected.Id,
                                    remaining.Id
                                )
                            )

                        next <- remaining

                        let projection =
                            { Kind = MirCasePayload(subject, case.CaseId, case.Fields.Head.FieldId, false)
                              Type = member' }

                        let payload =
                            match owner with
                            | None -> projection
                            | Some ownerLocal ->
                                let payloadLocal = allocateLocal ()

                                addSourceInstruction
                                    body.Origin
                                    selected
                                    (MirDeclareLocal(payloadLocal, false, member'))

                                addSourceInstruction
                                    body.Origin
                                    selected
                                    (MirInitializeLocal(
                                        payloadLocal,
                                        { Kind = MirTransfer(true, None, projection)
                                          Type = member' }
                                    ))

                                addSourceInstruction body.Origin selected (MirRetireLocal(ownerLocal, source))

                                let moved =
                                    { Kind = MirLoadLocal payloadLocal
                                      Type = member' }

                                // An identity member moves on; a From argument retires its pass.
                                match conversion with
                                | None ->
                                    { Kind = MirTransfer(true, None, moved)
                                      Type = member' }
                                | Some _ -> moved

                        // The moved member is a retiring owner of its own.
                        let selected, result =
                            injectRetiring owner.IsSome selected member' payload conversion

                        addSourceInstruction body.Origin selected (MirInitializeLocal(resultLocal, result))
                        selected.Terminator <- Some(MirGoto joined.Id)

                    next.Terminator <- Some MirUnreachable

                    joined,
                    { Kind = MirLoadLocal resultLocal
                      Type = targetType }
                | _ ->
                    match members with
                    | [ member', conversion ] when member' = source -> inject block member' failed conversion
                    | _ -> invalidOp "scalar failure-set conversion has no unique member"

        let lowerFailureConversion = lowerFailureConversionWithRetirement false

        let captureFailure block errorLocal failureTarget targetType (failed: MirValue) =
            let conversion =
                if failed.Type = targetType then
                    HirFailureIdentity
                else
                    let members =
                        SemanticTypeCatalog.tryFailureSet failureCatalog failed.Type
                        |> Option.defaultValue [ failed.Type ]

                    match SemanticTypeCatalog.tryFailureSet failureCatalog targetType with
                    | Some targetMembers when
                        members |> List.forall (fun member' -> List.contains member' targetMembers)
                        ->
                        HirFailureSetConversion(
                            failed.Type,
                            targetType,
                            List.map (fun member' -> member', None) members
                        )
                    | _ -> invalidOp "captured failure is not a subset of its normalized boundary"

            let finished, failed = lowerFailureConversion block targetType failed conversion
            finished.Instructions.Add(MirInitializeLocal(errorLocal, failed))
            finished.Terminator <- Some(MirGoto failureTarget)
            finished

        // A MoveOnly value that carries a borrow and has no disposal obligation (an exclusive
        // view, or a type whose parts are views and Copy values): moving it into a carrier
        // that a Look consumer leaves behind drops nothing. A type with an owning part, or
        // whose cleanup is unknown (an application without a definition), gets no carrier.
        let borrowedMoveOnly typeId =
            not (isCopy typeId)
            && carriesView typeId
            && not (requiresCleanupWith true typeId)

        // The number of borrowed MoveOnly results moved into a carrier so far; an operand
        // that raised it was moved into one.
        let mutable resultCarriers = 0

        // Earlier operands snapshot ordinary Copy values for sequencing and move
        // borrowed MoveOnly results into a carrier; a final operand only fills the
        // carrier gap for an already evaluated Copy checked result, unless it follows
        // a carrier (then `lowerOperands` sequences it in full).
        let rec snapshotValue sequenceOrdinary origin (block: BlockDraft) (value: MirValue) =
            match value.Kind with
            | MirPass(index, (Look | Take as mode), false, None, passed) when isCopy passed.Type ->
                { value with
                    Kind = MirPass(index, mode, false, None, snapshotValue sequenceOrdinary origin block passed) }
            | MirTransfer(false, cleanup, nested) when isCopy value.Type && carriesView value.Type ->
                { value with
                    Kind = MirTransfer(false, cleanup, snapshotValue sequenceOrdinary origin block nested) }
            | MirPass _
            | MirTransfer _
            | MirFloatConstant _
            | MirInt32Constant _
            | MirInt64Constant _
            | MirUnsignedConstant _
            | MirBooleanConstant _
            | MirStringConstant _
            // A selected static method has no evaluation or mutable state to
            // snapshot. Keep its identity visible to primitive admission.
            | MirInterfaceMethodAddress _
            | MirSumCase(_, _, [])
            | MirUnitConstant -> value
            // A checked result is already evaluated, but a borrowed result needs a
            // carrier so its backing stays live through later operands: a Copy one is
            // snapshotted below, a MoveOnly one (an exclusive `MutableSpan`) is moved
            // into a temporary that the consumer then takes.
            | MirInvokeSuccess _ when borrowedMoveOnly value.Type ->
                resultCarriers <- resultCarriers + 1
                let local = allocateLocal ()
                addSourceInstruction origin block (MirDeclareLocal(local, false, value.Type))
                addSourceInstruction origin block (MirInitializeLocal(local, value))

                { Kind = MirLoadLocal local
                  Type = value.Type }
            // A sequenced checked result that later operands outlive (an await among them)
            // is a frame value of its own: it is snapshotted below, so liveness and the
            // suspension plan see the result, not the inputs that produced it.
            | MirInvokeSuccess _ when not sequenceOrdinary && not (isCopy value.Type && carriesView value.Type) -> value
            | _ when
                isCopy value.Type
                && value.Type <> builtins.Allocator
                && (sequenceOrdinary
                    || (match value.Kind with
                        | MirInvokeSuccess _ -> true
                        | _ -> false))
                ->
                let local = allocateLocal ()
                addSourceInstruction origin block (MirDeclareLocal(local, false, value.Type))
                addSourceInstruction origin block (MirSnapshotLocal(local, value))

                { Kind = MirLoadLocal local
                  Type = value.Type }
            | MirLoadLocal _ when sequenceOrdinary && needsDeferredCopySnapshot value.Type ->
                let local = allocateLocal ()
                addSourceInstruction origin block (MirDeclareLocal(local, false, value.Type))
                addSourceInstruction origin block (MirSnapshotLocal(local, value))

                { Kind = MirLoadLocal local
                  Type = value.Type }
            | _ -> value

        let snapshotCopyCaptures origin block (captures: MirValue list) =
            captures
            |> List.map (fun capture ->
                match capture.Kind with
                | MirPass(_, Take, false, None, _) -> snapshotValue true origin block capture
                | _ -> capture)

        // A consumed Take argument becomes the existing storage-transfer form.
        // Keep explicit retirement and cleanup, including a marked Copy argument.
        let transferredArgument (value: MirValue) =
            match value.Kind with
            | MirPass(_, Take, false, None, passed) -> passed
            | MirPass(_, Take, retires, cleanup, passed) ->
                { Kind = MirTransfer(retires, cleanup, passed)
                  Type = passed.Type }
            | _ -> invalidOp "verified Take argument has no passing form"

        // A container operation consumes its Take value one terminator after the value was
        // evaluated (List.Add reserves capacity first) or hands it back on rejection
        // (List.Add, SmallList.Add, SmallList.Set). A value that holds an invoke result
        // (`take Leaf { Children: try List[i32].Create(0) }`) is first moved into a
        // temporary: an owned result has its one immediate disposition there, and the
        // operation and its rejection take the temporary (A17; FR1 C4 for SmallList).
        let containerOperand origin block (value: MirValue) =
            let rec holdsInvokeResult (value: MirValue) =
                match value.Kind with
                | MirInvokeSuccess _
                | MirInvokeFailure _ -> true
                | _ -> MirValue.children value |> List.exists holdsInvokeResult

            match value.Kind with
            | MirPass(index, Take, false, cleanup, passed) when holdsInvokeResult passed ->
                let local = allocateLocal ()
                addSourceInstruction origin block (MirDeclareLocal(local, false, passed.Type))
                addSourceInstruction origin block (MirInitializeLocal(local, passed))

                { value with
                    Kind =
                        MirPass(
                            index,
                            Take,
                            true,
                            cleanup,
                            { Kind = MirLoadLocal local
                              Type = passed.Type }
                        ) }
            | _ -> value

        let rec sequenceValue origin (block: BlockDraft) (value: MirValue) =
            let sequence values =
                let values, block =
                    values
                    |> List.mapFold
                        (fun block value ->
                            let block, value = sequenceValue origin block value
                            // Sequencing can materialize a fresh result in a carrier.
                            // The enclosing constructor takes that named owner.
                            transferOwnedLocal value, block)
                        block

                block, values

            match value.Kind with
            | MirPass(index, (Look | Take as mode), false, None, passed) ->
                let carriersBefore = resultCarriers
                let block, (sequenced: MirValue) = sequenceValue origin block passed

                // A Take of the carrier this operand's result was just moved into retires it.
                let retires =
                    mode = Take
                    && resultCarriers > carriersBefore
                    && (match passed.Kind, sequenced.Kind with
                        | MirLoadLocal _, _ -> false
                        | _, MirLoadLocal _ -> true
                        | _ -> false)

                block,
                { value with
                    Kind = MirPass(index, mode, retires, None, sequenced) }
            | MirProduct(typeId, fields) when not (isCopy value.Type) ->
                let block, values = sequence (fields |> List.map snd)

                block,
                { value with
                    Kind = MirProduct(typeId, List.zip (fields |> List.map fst) values) }
            | MirFixedArrayValue values when not (isCopy value.Type) ->
                let block, values = sequence values

                block,
                { value with
                    Kind = MirFixedArrayValue values }
            | MirSumCase(typeId, caseId, values) when not (isCopy value.Type) ->
                let block, values = sequence values

                block,
                { value with
                    Kind = MirSumCase(typeId, caseId, values) }
            | MirOpaquePack(typeId, nested) ->
                let block, nested = sequenceValue origin block nested

                block,
                { value with
                    Kind = MirOpaquePack(typeId, nested) }
            | MirErasedPack _ -> block, value
            | MirField(receiver, field) when not (isCopy value.Type) ->
                let block, receiver = sequenceValue origin block receiver

                block,
                { value with
                    Kind = MirField(receiver, field) }
            | MirCasePayload(receiver, caseId, field, consuming) when not (isCopy value.Type) ->
                let block, receiver = sequenceValue origin block receiver

                block,
                { value with
                    Kind = MirCasePayload(receiver, caseId, field, consuming) }
            | MirUnary(MirViewRead, receiver) when not (isCopy value.Type) ->
                let block, receiver = sequenceValue origin block receiver

                block,
                { value with
                    Kind = MirUnary(MirViewRead, receiver) }
            | MirCall(target, arguments) when not (isCopy value.Type) ->
                let success = createBlock ()
                block.Terminator <- Some(MirInvokeNoPanic(target, arguments, success.Id))

                success,
                snapshotValue
                    true
                    origin
                    success
                    { Kind = MirInvokeSuccess block.Id
                      Type = value.Type }
            | MirCallableCall(callable, arguments) when not (isCopy value.Type) ->
                let success = createBlock ()
                block.Terminator <- Some(MirCallableInvoke(callable, arguments, success.Id, None, None))

                success,
                snapshotValue
                    true
                    origin
                    success
                    { Kind = MirInvokeSuccess block.Id
                      Type = value.Type }
            | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) when not (isCopy value.Type) ->
                let success = createBlock ()

                block.Terminator <-
                    Some(
                        MirInterfaceInvokeNoPanic(
                            subject,
                            interfaceId,
                            target,
                            arguments,
                            success.Id,
                            interfaceArguments
                        )
                    )

                success,
                snapshotValue
                    true
                    origin
                    success
                    { Kind = MirInvokeSuccess block.Id
                      Type = value.Type }
            | _ -> block, snapshotValue true origin block value

        let runDefers (block: BlockDraft) targetDepth active =
            let count = max 0 (List.length active - targetDepth)
            let cleanupIds = List.take count active

            if not cleanupIds.IsEmpty then
                block.Instructions.Add(MirRunCleanups cleanupIds)

            List.skip count active

        let rec disarmedCleanups (expression: HirExpression) =
            let many values = values |> List.collect disarmedCleanups

            match expression.Kind with
            | HirBlockValue(statements, tail) -> sequenceDisarmed statements @ disarmedCleanups tail
            | HirTransfer(_, cleanup, nested)
            | HirPass(_, _, _, cleanup, nested) -> (cleanup |> Option.toList) @ disarmedCleanups nested
            | HirAwait(_, nested) -> disarmedCleanups nested
            | HirCall(_, _, _, values)
            | HirBoxCreate(_, _, values)
            | HirInterfaceCall(_, _, _, _, _, values, _)
            | HirAtomicOperation(_, _, values)
            | HirFloatOperation(_, values)
            | HirIntegerNamed(_, values)
            | HirFixedArray values
            | HirSumCase(_, _, values) -> many values
            | HirCallableCall(callable, _, _, values) -> many (callable :: values)
            | HirClosedThunk(_, captures, _, _) -> captures |> List.collect (snd >> disarmedCleanups)
            | HirListReserve(receiver, additional, _) -> many [ receiver; additional ]
            | HirListAdd(_, receiver, value, _, _, _, _) -> many [ receiver; value ]
            | HirSmallListSet(receiver, index, value, _, _, _, _) -> many [ receiver; index; value ]
            | HirOpaquePack(_, nested)
            | HirErasedPack(_, _, nested)
            | HirUnary(_, nested)
            | HirField(nested, _)
            | HirIs(nested, _, _, _, _)
            | HirFixedArrayRepeat(nested, _) -> disarmedCleanups nested
            | HirBinary(left, (HirAnd | HirOr), _) -> disarmedCleanups left
            | HirBinary(left, _, right) -> disarmedCleanups left @ disarmedCleanups right
            | HirProduct(_, fields) -> fields |> List.collect (snd >> disarmedCleanups)
            | HirMatch(subject, _, arms, _) ->
                // A value `if` condition runs on every path, so its disarms count.
                disarmedCleanups subject
                @ (HirValueIf.tryParts subject arms
                   |> Option.map (fun (condition, _, _) -> disarmedCleanups condition)
                   |> Option.defaultValue [])
                @ (arms
                   |> List.filter (fun arm ->
                       not (Hir.expressionStops arm.Value)
                       && not (arm.Condition |> Option.exists Hir.expressionStops))
                   |> List.collect (fun arm -> disarmedCleanups arm.Value))
            | HirFail(_, value, _, _)
            | HirTryResult(value, _, _, _, _, _, _, _)
            | HirAttempt(value, _, _, _, _) -> disarmedCleanups value
            | HirCatch(value, _, _, _) -> disarmedCleanups value
            | _ -> []

        // The cleanups a value block's statements disarm on its fall-through path:
        // a branch or nested statement that never falls through disarms nothing
        // there, as a stopping match arm does above; loop bodies may not retire an
        // outer owner (SEM123).
        and statementDisarmed statement =
            match statement with
            | HirIf(condition, yes, no, _) -> disarmedCleanups condition @ sequenceDisarmed yes @ sequenceDisarmed no
            | HirWhile(condition, _, _) -> disarmedCleanups condition
            | HirLoop _
            | HirAwaitFor _ -> []
            | HirBlock(body, _) -> sequenceDisarmed body
            | HirLocalDeclaration _
            | HirAssignment _
            | HirFieldAssignment _
            | HirExpressionStatement _
            | HirReturn _
            | HirUse _
            | HirBreak _
            | HirContinue _
            | HirDefer _ -> HirExpression.statementRoots statement |> List.collect disarmedCleanups

        and sequenceDisarmed statements =
            if List.exists Hir.statementDiverges statements then
                []
            else
                List.collect statementDisarmed statements

        let afterExpression active expression =
            let disarmed = disarmedCleanups expression |> Set.ofList
            active |> List.filter (disarmed.Contains >> not)

        let containsBreakForCurrentLoop = Hir.containsBreakForCurrentLoop

        // Lowers a statement condition and returns the pattern bindings it made that
        // belong to the guarded branch; bindings on other edges join the enclosing scope.
        // The condition is a statement of its own: its temporaries end on both of its
        // edges, in `success` and `failure`, fresh blocks that only the condition enters.
        let mutable expressionControl
            : (BlockId * int * int) option * (BlockId * int * int) option * int * CleanupId list =
            None, None, 0, []

        // Whether a lowered operand is the designated MIR local a HIR expression moved its
        // fresh owner into: a match, catch or attempt result local, a Result re-entry, or
        // the selected token an exact-cover decomposition placed in its own local. A
        // consuming transfer or Take pass of it must retire that local (one final owner).
        let freshResultOwner (source: HirExpression) (lowered: MirValue) =
            not (isCopy lowered.Type)
            && match source.Kind, lowered.Kind with
               | HirMatch(_, _, _, resultLocal), MirLoadLocal local
               | HirCatch(_, _, _, resultLocal), MirLoadLocal local
               | HirAttempt(_, _, _, resultLocal, _), MirLoadLocal local -> local = resultLocal
               | HirTryResult _, MirLoadLocal _
               | HirField _, MirLoadLocal _
               // MutView.Replace moves the old payload into its own carrier (TM-34).
               | HirBinary(_, HirViewReplace, _), MirLoadLocal _ -> true
               | _ -> false

        let rec lowerExpressions block expressions =
            lowerExpressionsWithPassing false [] block expressions

        and lowerExpressionsWithPassing stores passing block expressions =
            lowerExpressionsWithLending stores passing passing block expressions

        // `passing` is the call ABI; `lending` marks, as PassByAddress, the Look arguments
        // the call lends. Operands are evaluated in order. A lent argument keeps its place
        // unless a later argument names its root in a way that may write it (then it is
        // sequenced by snapshot, so the callee sees the value evaluated here); every other
        // Copy operand is sequenced by snapshot. An operand that still names a place (a
        // Change pass, a kept lent place, a non-Copy place, or the source of a non-Copy
        // view formed at the consumer, such as `a.AsMutableSpan()`) is read there, so
        // when later operands run code it opens an argument window (BR-60): the borrow
        // solve holds the place shared until they are evaluated, so a later operand may
        // read it (FR-08) but writing, moving or exclusively borrowing it there, through
        // any alias, is a conflict. `mayWriteRoot` only chooses the snapshot; the window
        // is what makes a kept place sound.
        and lowerExpressionsWithLending stores passing lending block expressions =
            lowerOperands stores passing lending false block expressions

        // `sequenceFinal`: the consumer reads an earlier retained destination after
        // its operands, or an earlier result was moved into a carrier it takes. Sequence
        // the final operand before that consumer: reservations cover its actual evaluation,
        // and transfers follow every operand that can exit (MIR056/SEM173).
        // `stores`: an owned temporary (or a field of one) that a Look argument observes is
        // stored in a hidden local of its statement (materializeObservedTemporary); a view
        // the consumer's result keeps past the statement is SEM354 at the statement's end.
        // Closure captures do not store (the environment lends the captured place).
        and lowerOperands stores passing lending sequenceFinal block expressions =
            let rec addressable (value: MirValue) =
                match value.Kind with
                | MirLoadLocal _ -> true
                // A read through an indexed element's view is that element's place.
                | MirUnary(MirViewRead, ({ Kind = MirInvokeSuccess _ | MirBinary _ } as view))
                | MirField(({ Kind = MirInvokeSuccess _ | MirBinary _ } as view), _) -> elementViews.Contains view
                | MirField(receiver, _)
                | MirCasePayload(receiver, _, _, _) -> addressable receiver
                | _ -> false

            // The places an unsequenced operand still reads at the consumer: the place it
            // names, the source of a compiler-known view formed there (a non-Copy
            // `a.AsMutableSpan()` is formed at the consumer, so its window holds `a`), and
            // those of the payloads of an aggregate or pack formed there. Only the loan's
            // presence is read, which needs no MIR type definitions (a fixed-array index,
            // whose loan depends on its result type, names a place and is found first).
            let rec reservedPlaces (value: MirValue) =
                if (MirValue.argumentWindowRoot value).IsSome then
                    [ value ]
                else
                    match value.Kind with
                    | MirPass(_, _, _, _, nested)
                    | MirOpaquePack(_, nested)
                    | MirErasedPack(_, _, nested) -> reservedPlaces nested
                    | MirProduct(_, fields) -> fields |> List.collect (snd >> reservedPlaces)
                    | MirSumCase(_, _, items)
                    | MirFixedArrayValue items -> items |> List.collect reservedPlaces
                    | _ ->
                        MirOperation.valueClassification Map.empty value
                        |> Option.filter _.Classification.Loan.IsSome
                        |> Option.map (fun viewed -> reservedPlaces viewed.Operand)
                        |> Option.defaultValue []

            match expressions with
            | [] -> block, []
            | expression :: rest ->
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    block, [ value ]
                else
                    let value =
                        match value.Kind with
                        | MirPass(index, Look, false, None, passed) when
                            List.tryItem index passing = Some PassByAddress
                            && not (addressable passed)
                            && isCopy passed.Type
                            && not (MirValue.isStaticConstant passed)
                            ->
                            let local = allocateLocal ()
                            addSourceInstruction expression.Origin block (MirDeclareLocal(local, false, passed.Type))
                            addSourceInstruction expression.Origin block (MirInitializeLocal(local, passed))
                            declareCopyArgument local

                            { value with
                                Kind =
                                    MirPass(
                                        index,
                                        Look,
                                        false,
                                        None,
                                        { Kind = MirLoadLocal local
                                          Type = passed.Type }
                                    ) }
                        | MirPass(index, Look, false, None, passed) when stores && not (addressable passed) ->
                            // An unchanged operand keeps its identity: its source point and the
                            // argument facts are keyed by the value itself.
                            match materializeObservedTemporary false expression.Origin block passed with
                            | Some stored ->
                                { value with
                                    Kind = MirPass(index, Look, false, None, stored) }
                            | None -> value
                        | _ -> value

                    let keepLentPlace =
                        match expression.Kind, value.Kind with
                        | HirPass(index, Look, _, _, place), MirPass(_, Look, _, _, passed) ->
                            List.tryItem index lending = Some PassByAddress
                            && addressable passed
                            && (match placeRoot place with
                                | Some root -> not (rest |> List.exists (mayWriteRoot root))
                                | None -> true)
                        | _ -> false

                    let carriersBefore = resultCarriers

                    // A completed computation has its own point. A closure literal only
                    // captures places; its callee reads them through the literal's
                    // environment (callable result backing), so it stays inline.
                    let rec closureLiteral (expression: HirExpression) =
                        match expression.Kind with
                        | HirClosedThunk _ -> true
                        | HirPass(_, _, _, _, inner) -> closureLiteral inner
                        | _ -> false

                    // A compiler-known view or conversion of a place (`a.AsSpan()`) runs
                    // no code: its loan is the argument's own lend, as an inline operand.
                    let rec placeOperation (expression: HirExpression) =
                        match expression.Kind with
                        | HirUnary(_, operand) -> not (runsCode operand)
                        | HirPass(_, _, _, _, inner) -> placeOperation inner
                        | _ -> false

                    // An aggregate constructor computes nothing of its own: it is a
                    // computation only when one of its parts runs code, so a constant
                    // literal, or one of places passed whole (`take Carrier { Target:
                    // first, ... }`), stays inline and gets no sequenced point of its own.
                    // A pass of a place itself still copies it there.
                    let rec computesValue (expression: HirExpression) =
                        match expression.Kind with
                        | HirPass(_,
                                  _,
                                  _,
                                  _,
                                  ({ Kind = HirProduct _ | HirFixedArray _ | HirFixedArrayRepeat _ | HirSumCase _ } as inner)) ->
                            computesValue inner
                        | HirProduct _
                        | HirFixedArray _
                        | HirFixedArrayRepeat _
                        | HirSumCase _ -> HirExpression.children expression |> List.exists computesValue
                        | _ -> runsCode expression

                    let computed expression =
                        computesValue expression
                        && not (closureLiteral expression)
                        && not (placeOperation expression)

                    let block, sequenced =
                        if rest.IsEmpty && sequenceFinal && not keepLentPlace then
                            sequenceValue expression.Origin block value
                        elif rest.IsEmpty && not keepLentPlace && isCopy value.Type && carriesView value.Type then
                            // A checked result needs a carrier at call entry. Ordinary
                            // operands already expose their existing loan facts.
                            block, snapshotValue (computed expression) expression.Origin block value
                        elif rest.IsEmpty && not keepLentPlace && isCopy value.Type && computed expression then
                            // A completed argument computation has its own point:
                            // input loans end before the consumer's call accesses.
                            sequenceValue expression.Origin block value
                        elif rest.IsEmpty || keepLentPlace then
                            block, value
                        else
                            sequenceValue expression.Origin block value

                    // One window per reserved place, reserved here in order.
                    let windows =
                        if sequenced = value && List.exists runsCode rest then
                            reservedPlaces value
                            |> List.map (fun reserved ->
                                argumentWindows <- argumentWindows + 1
                                block.Instructions.Add(MirReserveArgument(argumentWindows, reserved))
                                argumentWindows)
                        else
                            []

                    let reservedAt = block.Instructions.Count

                    let restBlock, values =
                        lowerOperands
                            stores
                            passing
                            lending
                            (sequenceFinal || resultCarriers > carriersBefore)
                            block
                            rest

                    if not windows.IsEmpty then
                        if
                            obj.ReferenceEquals(restBlock, block)
                            && restBlock.Instructions.Count = reservedAt
                            && restBlock.Terminator.IsNone
                        then
                            // The later operands ran no code of their own here: no window.
                            for index in reservedAt - 1 .. -1 .. reservedAt - windows.Length do
                                retractInstruction block index
                        elif restBlock.Terminator.IsNone then
                            for id in windows do
                                restBlock.Instructions.Add(MirReleaseArgument id)
                    // A later operand diverged: the consumer is never reached, and the
                    // windows have no release, so they hold nothing.

                    restBlock, sequenced :: values

        and lowerPlaceOperands block receiver operands =
            let block, receiver = lowerExpression block receiver

            if block.Terminator.IsSome then
                block, [ receiver ]
            else
                let block, operands = lowerExpressions block operands
                block, receiver :: operands

        and lowerExpression (block: BlockDraft) (expression: HirExpression) : BlockDraft * MirValue =
            let openBefore = openDrafts ()
            let countBefore = drafts.Count

            if body.UnsafeCalls |> List.exists (fun site -> site.Origin = expression.Origin) then
                addSourcePoint expression.Origin block

            let loweredBlock, loweredValue = lowerExpressionRaw block expression

            let lowered =
                match loweredValue.Kind with
                | MirInvokeSuccess _ when
                    loweredBlock.Terminator.IsNone
                    && ((Map.tryFind loweredValue.Type typeDefinitions
                         |> Option.exists (fun definition ->
                             match definition.Kind with
                             | HirOwnedArray _ -> true
                             | _ -> false))
                        || (Map.tryFind loweredValue.Type typeApplications
                            |> Option.exists (fun application -> application.TemplateTypeId = builtins.OwnedArray)))
                    ->
                    let local = allocateLocal ()

                    addSourceInstruction
                        expression.Origin
                        loweredBlock
                        (MirDeclareLocal(local, false, loweredValue.Type))

                    addSourceInstruction
                        expression.Origin
                        loweredBlock
                        (MirInitializeLocal(local, transferOwnedLocal loweredValue))

                    loweredBlock,
                    { Kind = MirLoadLocal local
                      Type = loweredValue.Type }
                | _ -> loweredBlock, loweredValue

            if
                MirOperandOrigins.isCall (snd lowered)
                && not (Buk.SourceSyntax.SyntheticOrigin.isSynthetic expression.Origin)
            then
                operandCalls.TryAdd(snd lowered, expression.Origin) |> ignore

            // Every draft this expression terminated, in creation order: an open draft from
            // before it, then one created while it was lowered.
            for index in Seq.append openBefore (seq { countBefore .. drafts.Count - 1 }) do
                if drafts[index].Terminator.IsSome then
                    addSourcePoint expression.Origin drafts[index]

            lowered

        and lowerCondition (block: BlockDraft) (expression: HirExpression) success failure =
            match expression.Kind with
            | HirBinary(left, (HirAnd | HirOr as operation), right) ->
                let next = createBlock ()

                let leftTrue, leftFalse =
                    if operation = HirAnd then
                        lowerCondition block left next.Id failure
                    else
                        lowerCondition block left success next.Id

                let rightTrue, rightFalse =
                    if (if operation = HirAnd then leftTrue else leftFalse) then
                        lowerConditionalOperand next right success failure
                    else
                        next.Terminator <- Some MirUnreachable
                        false, false

                if operation = HirAnd then
                    rightTrue, (leftFalse || rightFalse)
                else
                    (leftTrue || rightTrue), rightFalse
            | HirUnary(HirNot, operand) ->
                let yes, no = lowerCondition block operand failure success
                no, yes
            | HirIs(subjectExpression, subjectLocal, pattern, _, negated) ->
                let ending, subject =
                    collecting None (fun () -> lowerExpression block subjectExpression)

                if ending.Terminator.IsSome then
                    false, false
                else
                    let fresh =
                        match subjectExpression.Kind with
                        | HirLocal _
                        | HirField _ -> false
                        | _ -> not (isBorrowingView subject.Type)

                    let rec subjectRoot (expression: HirExpression) =
                        match expression.Kind with
                        | HirLocal local -> Some local
                        | HirField(receiver, _) -> subjectRoot receiver
                        | HirBinary(receiver, HirFixedArrayIndex, _) -> subjectRoot receiver
                        | HirTransfer(false, _, nested)
                        | HirPass(_, _, false, _, nested)
                        | HirUnary(HirViewRead, nested) -> subjectRoot nested
                        | _ -> None

                    let subjectBorrowed =
                        isBorrowingView subject.Type
                        || (isBorrowedType subject.Type
                            && subjectRoot subjectExpression |> Option.exists borrowedPatternLocals.Contains)

                    let subject =
                        observePatternSubject subjectExpression.Origin ending subjectLocal subject

                    let matched = createBlock ()

                    let space = Hir.patternSpace builtins typeDefinitions projectedType

                    let remaining =
                        let retireUnmatched =
                            negated
                            && not subjectBorrowed
                            && Hir.patternResidueFree builtins typeDefinitions isCopy subject.Type pattern
                            && (match subjectExpression.Kind with
                                | HirLocal _ -> true
                                | _ -> false)

                        match fresh || retireUnmatched, Map.tryFind subject.Type typeDefinitions with
                        | true, Some definition when
                            not (isCopy subject.Type)
                            && not subjectBorrowed
                            && (negated || not definition.MustDropRoot)
                            && not (exactCleanupOwners.Contains subject.Type)
                            ->
                            let other =
                                definition.Cases
                                |> List.filter (fun case ->
                                    PatternCoverage.reachable
                                        checkWork
                                        space
                                        subject.Type
                                        [ HirPattern.coverage pattern ]
                                        (CoverCase(case.CaseId, case.Fields |> List.map (fun _ -> CoverAny))))

                            if
                                other
                                |> List.forall (fun case ->
                                    case.Fields
                                    |> List.forall (fun field ->
                                        validCaseFieldCleanup (projectedType subject.Type field.Type)))
                            then
                                Some other
                            else
                                None
                        | _ -> None

                    let originalSuccess, originalFailure = success, failure

                    let makeCaseCleanupPattern (case: HirCaseDefinition) =
                        HirCasePattern(
                            subject.Type,
                            case.CaseId,
                            case.Fields
                            |> List.map (fun field ->
                                let fieldType = projectedType subject.Type field.Type

                                if isCopy fieldType then
                                    HirWildcard
                                else
                                    HirBinding(allocateLocal (), false, subjectExpression.Origin))
                        )

                    let addCaseCleanup (block: BlockDraft) (cleanupPattern: HirPattern) =
                        let cleanupBindings =
                            patternBindings subject cleanupPattern
                            |> List.map (fun (local, value, _) -> local, value.Type)

                        bindPattern true true block subject cleanupPattern
                        retirePatternOwner block subject cleanupPattern

                        for local, typeId in cleanupBindings do
                            match Map.tryFind typeId cleanupFunctions with
                            | Some target ->
                                block.Instructions.Add(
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
                                                          { Kind = MirLoadLocal local
                                                            Type = typeId }
                                                      )
                                                    Type = typeId } ]
                                            )
                                          Type = builtins.Unit }
                                )
                            | None -> ()

                    let cleanupCases =
                        match remaining with
                        | Some _ -> remaining
                        | None ->
                            match fresh, pattern, Map.tryFind subject.Type typeDefinitions with
                            | true, HirCasePattern _, Some definition when
                                not (isCopy subject.Type)
                                && not subjectBorrowed
                                && not (exactCleanupOwners.Contains subject.Type)
                                && (definition.Cases
                                    |> List.forall (fun case ->
                                        case.Fields |> List.forall (fun field -> validCaseFieldCleanup field.Type)))
                                ->
                                Some definition.Cases
                            | _ -> None

                    let remainingFailure =
                        match cleanupCases with
                        | None -> None
                        | Some remaining ->
                            let first = createBlock ()
                            let mutable current = first

                            for case in remaining do
                                let retired = createBlock ()
                                let next = createBlock ()

                                let cleanupPattern = makeCaseCleanupPattern case

                                branchPattern current subject cleanupPattern retired.Id next.Id
                                addCaseCleanup retired cleanupPattern

                                retired.Terminator <-
                                    Some(MirGoto(if negated then originalSuccess else originalFailure))

                                current <- next

                            current.Terminator <- Some MirUnreachable
                            Some first.Id

                    let selectedCleanup =
                        match fresh, pattern, Map.tryFind subject.Type typeDefinitions with
                        | true, HirCasePattern(_, selected, _), Some definition when
                            patternBindings subject pattern |> List.isEmpty
                            && not (isCopy subject.Type)
                            && not subjectBorrowed
                            && not (exactCleanupOwners.Contains subject.Type)
                            && (definition.Cases
                                |> List.tryFind (fun case -> case.CaseId = selected)
                                |> Option.exists (fun case ->
                                    case.Fields
                                    |> List.forall (fun field ->
                                        let fieldType = projectedType subject.Type field.Type
                                        validCaseFieldCleanup fieldType)))
                            ->
                            definition.Cases |> List.tryFind (fun case -> case.CaseId = selected)
                        | _ -> None

                    let unmatchedTarget =
                        remainingFailure
                        |> Option.defaultValue (if negated then originalSuccess else originalFailure)

                    let matchedTarget, mismatchTarget =
                        if negated then
                            originalFailure, unmatchedTarget
                        else
                            originalSuccess, unmatchedTarget

                    let retireMatchedOwner =
                        not subjectBorrowed
                        && not (patternBindings subject pattern).IsEmpty
                        && decomposesWholeOwner subject.Type pattern
                        && (fresh
                            || (match subject.Kind with
                                | MirLoadLocal local ->
                                    body.Parameters
                                    |> List.exists (fun parameter -> parameter.LocalId = local && parameter.Mode = Look)
                                    |> not
                                | _ -> false))

                    let shared = hasBindingAlternative pattern

                    if shared then
                        declarePattern ending subject pattern

                    branchVariants ending subject pattern mismatchTarget (fun selected variant ->
                        storeSelectedPattern shared (not subjectBorrowed) retireMatchedOwner selected subject variant

                        selectedCleanup
                        |> Option.iter (fun case -> addCaseCleanup selected (makeCaseCleanupPattern case))

                        selected.Terminator <- Some(MirGoto matched.Id))
                    |> ignore

                    matched.Terminator <- Some(MirGoto matchedTarget)

                    true, patternCanFail pattern
            | _ ->
                let ending, condition = collecting None (fun () -> lowerExpression block expression)

                if ending.Terminator.IsSome then
                    false, false
                else
                    ending.Terminator <- Some(MirBranch(condition, success, failure))
                    true, true

        // The right operand of `and`/`or` runs on one path only, so the hidden locals it
        // declares (materialized temporaries) get their own scope, ended on its two exits
        // before control joins the paths that skipped it.
        and lowerConditionalOperand (block: BlockDraft) (expression: HirExpression) success failure =
            let frame = ResizeArray()
            scopes.Add frame
            operandScopes.Add frame |> ignore
            let yes, no = createBlock (), createBlock ()
            let mayTrue, mayFalse = lowerCondition block expression yes.Id no.Id
            let frame = popScope ()

            let leave (exit: BlockDraft) reachable target =
                if reachable then
                    endLocals expression.Origin exit frame
                    exit.Terminator <- Some(MirGoto target)
                else
                    exit.Terminator <- Some MirUnreachable

            leave yes mayTrue success
            leave no mayFalse failure
            mayTrue, mayFalse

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
                            let captures = snapshotCopyCaptures initialize.Origin block captures

                            block,
                            values
                            @ [ { Kind = MirCall(target, captures)
                                  Type = initialize.Type } ]
                        | _ -> invalidOp "verified OwnedArray.Create initializer is not a direct callback"
                | _ -> lowerExpressions block arguments

            let initializationPlan (arguments: MirValue list) =
                let initializesElements =
                    (Map.tryFind expression.Type typeDefinitions
                     |> Option.exists (fun definition ->
                         match definition.Kind with
                         | HirOwnedArray _ -> true
                         | _ -> false))
                    || (Map.tryFind expression.Type typeApplications
                        |> Option.exists (fun application -> application.TemplateTypeId = builtins.OwnedArray))

                match initializesElements, arguments with
                | true, [ _; _; _; { Kind = MirCall(target, _) } ] ->
                    let panic =
                        if panicFunctions.Contains target then
                            let continuation = createBlock ()
                            continuation.Terminator <- Some MirPanic
                            Some continuation.Id
                        else
                            None

                    Some { Initializer = target; Panic = panic }
                | true, _ -> invalidOp "verified initialization lacks callback"
                | _ -> None

            match expression.Kind with
            | HirInt32Constant value -> result (MirInt32Constant value)
            | HirFloatConstant bits -> result (MirFloatConstant bits)
            | HirInt64Constant value -> result (MirInt64Constant value)
            | HirUnsignedConstant value -> result (MirUnsignedConstant value)
            | HirConstantParameter parameter -> result (MirConstantParameter parameter)
            | HirAssociatedConstant selection ->
                result (
                    MirScalarConstantRecipe
                        { ValueType = expression.Type
                          Expression = ScalarAssociatedConstant selection }
                )
            | HirStringConstant value -> result (MirStringConstant value)
            | HirBooleanConstant value -> result (MirBooleanConstant value)
            | HirUnitConstant -> result MirUnitConstant
            | HirPanic ->
                block.Terminator <- Some MirPanic
                result (MirInt32Constant 0)
            | HirTrap ->
                block.Terminator <- Some MirTrap
                result (MirInt32Constant 0)
            | HirLocal local ->
                patternPreview
                |> Map.tryFind local
                |> Option.map (fun value -> block, value)
                |> Option.defaultWith (fun () -> result (MirLoadLocal local))
            | HirFunctionAddress target -> result (MirFunctionAddress target)
            | HirInterfaceMethodAddress(subject, interfaceId, target, arguments) ->
                result (MirInterfaceMethodAddress(subject, interfaceId, target, arguments))
            | HirTransfer(retires, disarm, transferred) ->
                let source = transferred
                let block, transferred = lowerExpression block transferred

                let retires =
                    match retires, disarm with
                    | false, None -> freshResultOwner source transferred
                    | _ -> retires

                block,
                { Kind = MirTransfer(retires, disarm, transferred)
                  Type = expression.Type }
            | HirPass(index, mode, retires, disarm, passed) ->
                let source = passed
                let block, passed = lowerExpression block passed

                // Retain the checked address once before later arguments. The
                // borrow owner authenticates this immutable carrier's consumer
                // and reserves its backing until actual call entry.
                let passed =
                    match mode, passed.Kind with
                    | Change, MirUnary(MirViewRead, ({ Kind = MirInvokeSuccess _ } as address)) when
                        block.Terminator.IsNone
                        ->
                        let local = allocateLocal ()
                        addSourceInstruction source.Origin block (MirDeclareLocal(local, false, address.Type))
                        addSourceInstruction source.Origin block (MirInitializeLocal(local, transferOwnedLocal address))

                        { passed with
                            Kind =
                                MirUnary(
                                    MirViewRead,
                                    { Kind = MirLoadLocal local
                                      Type = address.Type }
                                ) }
                    | _ -> passed

                // A Look pass of an indexed element place (`arr[i]`, `arr[i].L`, which the
                // binder reads through the element view) names the element's place, as
                // the in-place `arr[i].L.A.AsSpan()` does: its element view is recorded,
                // so `lowerOperands` lends that place instead of a copy. `place` is the
                // HIR the value lowered from: only a fixed-array index's view counts.
                let rec elementPlace (place: HirExpression) (value: MirValue) =
                    match place.Kind, value.Kind with
                    | HirField(placeReceiver, _), MirField(receiver, _)
                    | HirUnary(HirViewRead, placeReceiver), MirUnary(MirViewRead, receiver) ->
                        elementPlace placeReceiver receiver
                    | HirBinary(_, HirFixedArrayIndex, _), (MirInvokeSuccess _ | MirBinary(_, MirFixedArrayIndex, _)) when
                        isBorrowingView value.Type
                        ->
                        elementViews.Add value |> ignore
                    | _ -> ()

                if mode = Look then
                    elementPlace source passed

                // These HIR expressions move their result into a designated MIR local.
                // Take must retire that fresh owner, without changing source-local authority.
                let retires =
                    match mode, retires, disarm with
                    | Take, false, None -> freshResultOwner source passed
                    | _ -> retires

                block,
                { Kind = MirPass(index, mode, retires, disarm, passed)
                  Type = expression.Type }
            | HirScratchAllocator(local, capacity) ->
                block,
                { Kind = MirScratchAllocator(local, capacity)
                  Type = expression.Type }
            | HirAwait(_, awaited) ->
                let block, awaited = lowerExpression block awaited

                let suspendInvoke terminator =
                    let success = createBlock ()
                    let predecessor = block.Id
                    block.Terminator <- Some(terminator success.Id)

                    success,
                    { Kind =
                        MirAwait
                            { Kind = MirInvokeSuccess predecessor
                              Type = expression.Type }
                      Type = expression.Type }

                // Cancellation at the suspension returns a Take argument's ownership, which
                // needs a rollback place (MIR052): an owned temporary taken by the suspending
                // call moves out of a hidden local, as a named `take` argument does.
                let retireTemporaries (arguments: MirValue list) =
                    arguments
                    |> List.map (fun argument ->
                        match argument.Kind with
                        | MirPass(index, Take, false, None, passed) ->
                            match materializeOwnedTemporary false expression.Origin block passed with
                            | Some stored ->
                                { argument with
                                    Kind = MirPass(index, Take, true, None, stored) }
                            | None -> argument
                        | _ -> argument)

                match awaited.Kind with
                | MirCall(target, arguments) ->
                    let arguments = retireTemporaries arguments
                    suspendInvoke (fun success -> MirInvokeNoPanic(target, arguments, success))
                | MirCallableCall(callable, arguments) ->
                    let arguments = retireTemporaries arguments
                    suspendInvoke (fun success -> MirCallableInvoke(callable, arguments, success, None, None))
                | MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments) ->
                    let arguments = retireTemporaries arguments

                    suspendInvoke (fun success ->
                        MirInterfaceInvokeNoPanic(subject, interfaceId, target, arguments, success, interfaceArguments))
                | _ ->
                    block,
                    { Kind = MirAwait awaited
                      Type = expression.Type }
            | HirClosedThunk(target, captures, resultType, failureType) ->
                // Every Look capture is lent: the environment holds the captured place's
                // address and the body receives it (MirParameterPassing.ofClosureBody). A
                // sequencing snapshot would be a local of this frame, which a Thread Scope
                // body leaves before the Scope joins a child that captured it.
                let block, values =
                    lowerExpressionsWithLending
                        false
                        []
                        (captures |> List.map (fun _ -> PassByAddress))
                        block
                        (captures |> List.map snd)

                block,
                { Kind =
                    MirClosedThunk(
                        target,
                        List.zip (captures |> List.map fst) values,
                        resultType,
                        failureType,
                        { Origins = []
                          Actions = []
                          Reclaims = [] }
                    )
                  Type = expression.Type }
            | HirCall(target, None, None, arguments) ->
                let block, arguments =
                    lowerExpressionsWithPassing true (directPassing target) block arguments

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
            | HirCallableCall(callable, None, None, arguments) ->
                let block, values =
                    lowerExpressionsWithLending
                        true
                        (callablePassing callable)
                        (callableLending callable)
                        block
                        (callable :: arguments)

                let contract =
                    match typeDefinitions[values.Head.Type].Kind with
                    | HirCallable contract -> contract
                    | _ -> invalidOp "verified callable invocation has no callable contract"

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                elif contract.NoPanic then
                    block,
                    { Kind = MirCallableCall(values.Head, values.Tail)
                      Type = expression.Type }
                else
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirCallableInvoke(values.Head, values.Tail, successBlock.Id, None, Some panicBlock.Id))

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCallableCall(callable, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, values =
                    lowerExpressionsWithLending
                        true
                        (callablePassing callable)
                        (callableLending callable)
                        block
                        (callable :: arguments)

                let contract =
                    match typeDefinitions[values.Head.Type].Kind with
                    | HirCallable contract -> contract
                    | _ -> invalidOp "verified callable invocation has no callable contract"

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let panicBlock = if contract.NoPanic then None else Some(createBlock ())
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(
                            MirCallableInvoke(
                                values.Head,
                                values.Tail,
                                successBlock.Id,
                                Some failureBlock.Id,
                                panicBlock |> Option.map _.Id
                            )
                        )

                    panicBlock |> Option.iter (fun panic -> panic.Terminator <- Some MirPanic)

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
            | HirCallableCall(callable, Some failureType, Some HirCapture, arguments) ->
                let block, values =
                    lowerExpressionsWithLending
                        true
                        (callablePassing callable)
                        (callableLending callable)
                        block
                        (callable :: arguments)

                let contract =
                    match typeDefinitions[values.Head.Type].Kind with
                    | HirCallable contract -> contract
                    | _ -> invalidOp "verified callable invocation has no callable contract"

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let panicBlock = if contract.NoPanic then None else Some(createBlock ())
                        let predecessor = block.Id

                        block.Terminator <-
                            Some(
                                MirCallableInvoke(
                                    values.Head,
                                    values.Tail,
                                    successBlock.Id,
                                    Some failureBlock.Id,
                                    panicBlock |> Option.map _.Id
                                )
                            )

                        panicBlock |> Option.iter (fun panic -> panic.Terminator <- Some MirPanic)

                        captureFailure
                            failureBlock
                            errorLocal
                            failureTarget
                            targetType
                            { Kind = MirInvokeFailure predecessor
                              Type = failureType }
                        |> ignore

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | None -> invalidOp "captured callable failure escaped catch/attempt HIR"
            | HirCallableCall _ -> invalidOp "malformed callable failure metadata"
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
                        Some(
                            MirBoxCreate(
                                payloadType,
                                expression.Type,
                                arguments,
                                successBlock.Id,
                                failureBlock.Id,
                                initializationPlan arguments
                            )
                        )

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
                    | Some(errorLocal, failureTarget, targetType) ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id

                        block.Terminator <-
                            Some(
                                MirBoxCreate(
                                    payloadType,
                                    expression.Type,
                                    arguments,
                                    successBlock.Id,
                                    failureBlock.Id,
                                    initializationPlan arguments
                                )
                            )

                        captureFailure
                            failureBlock
                            errorLocal
                            failureTarget
                            targetType
                            { Kind = MirInvokeFailure predecessor
                              Type = builtins.AllocError }
                        |> ignore

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | None -> invalidOp "captured Box allocation escaped catch/attempt HIR"
            | HirListReserve(receiver, additional, HirPropagate conversion) ->
                let block, values = lowerPlaceOperands block receiver [ additional ]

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
                let block, values = lowerPlaceOperands block receiver [ additional ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) ->
                        let successBlock, failureBlock = createBlock (), createBlock ()
                        let predecessor = block.Id
                        block.Terminator <- Some(MirListReserve(values[0], values[1], successBlock.Id, failureBlock.Id))

                        captureFailure
                            failureBlock
                            errorLocal
                            failureTarget
                            targetType
                            { Kind = MirInvokeFailure predecessor
                              Type = builtins.AllocError }
                        |> ignore

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | None -> invalidOp "captured List reservation escaped catch/attempt HIR"
            | HirListAdd(smallList, receiver, value, rejectedType, valueField, errorField, failure) ->
                let valueOrigin = value.Origin
                let block, values = lowerPlaceOperands block receiver [ value ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let block, value = sequenceValue valueOrigin block values[1]
                    let value = containerOperand valueOrigin block value

                    let successBlock, operationFailureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    let receiver = values[0]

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

                    let successEnd =
                        if smallList then
                            successBlock
                        else
                            let appended, panic = createBlock (), createBlock ()

                            successBlock.Terminator <-
                                Some(
                                    MirCheckedBinary(
                                        receiver,
                                        MirListAddReserved,
                                        value,
                                        builtins.Unit,
                                        appended.Id,
                                        panic.Id
                                    )
                                )

                            panic.Terminator <- Some MirPanic
                            appended

                    let returnedValue = transferredArgument value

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
                        | Some(errorLocal, failureTarget, targetType) ->
                            captureFailure operationFailureBlock errorLocal failureTarget targetType rejected
                            |> ignore
                        | None -> invalidOp "captured List.Add escaped catch/attempt HIR"

                    successEnd,
                    { Kind = MirUnitConstant
                      Type = expression.Type }
            | HirSmallListSet(receiver, index, value, rejectedType, valueField, errorField, failure) ->
                let valueOrigin = value.Origin
                let block, values = lowerPlaceOperands block receiver [ index; value ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let block, value = sequenceValue valueOrigin block values[2]
                    let value = containerOperand valueOrigin block value
                    let successBlock, operationFailureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id
                    let receiver, index = values[0], values[1]

                    block.Terminator <-
                        Some(MirSmallListSet(receiver, index, value, successBlock.Id, operationFailureBlock.Id))

                    let returnedValue = transferredArgument value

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
                        | Some(errorLocal, failureTarget, targetType) ->
                            captureFailure operationFailureBlock errorLocal failureTarget targetType rejected
                            |> ignore
                        | None -> invalidOp "captured SmallList.Set escaped catch/attempt HIR"

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirCall(target, Some failureType, Some(HirPropagate conversion), arguments) ->
                let block, arguments =
                    lowerExpressionsWithPassing true (directPassing target) block arguments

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
                let block, arguments =
                    lowerExpressionsWithPassing true (directPassing target) block arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) ->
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

                        captureFailure
                            failureBlock
                            errorLocal
                            failureTarget
                            targetType
                            { Kind = MirInvokeFailure predecessor
                              Type = failureType }
                        |> ignore

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | None -> invalidOp "captured failure call escaped catch/attempt HIR"
            | HirCall _ -> invalidOp "malformed HIR call failure metadata"
            | HirInterfaceCall(subject,
                               interfaceId,
                               target,
                               Some failureType,
                               Some(HirPropagate conversion),
                               arguments,
                               interfaceArguments) ->
                let block, arguments =
                    lowerExpressionsWithPassing
                        true
                        (interfacePassing target subject interfaceArguments)
                        block
                        arguments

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
                                    panicBlock.Id,
                                    interfaceArguments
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
                                    failureBlock.Id,
                                    interfaceArguments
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
            | HirInterfaceCall(subject,
                               interfaceId,
                               target,
                               Some failureType,
                               Some HirCapture,
                               arguments,
                               interfaceArguments) ->
                let block, arguments =
                    lowerExpressionsWithPassing
                        true
                        (interfacePassing target subject interfaceArguments)
                        block
                        arguments

                if block.Terminator.IsSome then
                    block,
                    { arguments.Head with
                        Type = expression.Type }
                else
                    match capturedFailureTarget with
                    | Some(errorLocal, failureTarget, targetType) ->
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
                                        panicBlock.Id,
                                        interfaceArguments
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
                                        failureBlock.Id,
                                        interfaceArguments
                                    )
                                )

                        captureFailure
                            failureBlock
                            errorLocal
                            failureTarget
                            targetType
                            { Kind = MirInvokeFailure predecessor
                              Type = failureType }
                        |> ignore

                        successBlock,
                        { Kind = MirInvokeSuccess predecessor
                          Type = expression.Type }
                    | None -> invalidOp "captured interface failure call escaped catch/attempt HIR"
            | HirInterfaceCall(subject, interfaceId, target, None, None, arguments, interfaceArguments) ->
                let block, arguments =
                    lowerExpressionsWithPassing
                        true
                        (interfacePassing target subject interfaceArguments)
                        block
                        arguments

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
                                panicBlock.Id,
                                interfaceArguments
                            )
                        )

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirInterfaceCall(subject, interfaceId, target, arguments, interfaceArguments)
                      Type = expression.Type }
            | HirInterfaceCall _ -> invalidOp "malformed HIR interface call failure metadata"
            | HirOpaquePack(implementer, value) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirOpaquePack(implementer, transferOwnedLocal value)
                  Type = expression.Type }
            | HirErasedPack(implementer, interfaceId, value) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirErasedPack(implementer, interfaceId, value)
                  Type = expression.Type }
            | HirUnary(HirNegate, operand) ->
                let block, operand = lowerExpression block operand

                if block.Terminator.IsSome then
                    block,
                    { Kind = MirUnary(MirNegate, operand)
                      Type = expression.Type }
                else
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    let zero =
                        { Kind =
                            if expression.Type = builtins.I32 then
                                MirInt32Constant 0
                            else
                                MirInt64Constant 0L
                          Type = expression.Type }

                    block.Terminator <-
                        Some(
                            MirCheckedBinary(
                                zero,
                                MirSubtract,
                                operand,
                                expression.Type,
                                successBlock.Id,
                                panicBlock.Id
                            )
                        )

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirUnary(HirNot, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirNot, operand)
                  Type = expression.Type }
            | HirUnary(HirBitNot, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirBitNot, operand)
                  Type = expression.Type }
            | HirUnary((HirIntegerConvert _ | HirNullPointer | HirPointerNullable | HirPointerIsNotNull as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirIntegerConvert mode -> MirIntegerConvert mode
                    | HirNullPointer -> MirNullPointer
                    | HirPointerNullable -> MirPointerNullable
                    | HirPointerIsNotNull -> MirPointerIsNotNull
                    | _ -> invalidOp "unreachable scalar conversion"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary(HirViewRead, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirViewRead, operand)
                  Type = expression.Type }
            | HirUnary((HirViewFromRaw evidence | HirMutViewFromRaw evidence as operation), operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind =
                    MirUnary(
                        (match operation with
                         | HirViewFromRaw _ -> MirViewFromRaw evidence
                         | HirMutViewFromRaw _ -> MirMutViewFromRaw evidence
                         | _ -> invalidOp "unreachable raw reconstruction"),
                        operand
                    )
                  Type = expression.Type }
            | HirUnary((HirPointerRead | HirPointerTake | HirOwnedArrayAsPointer | HirPointerReinterpret | HirAssumeNonNull | HirOutTake | HirAssumeInit | HirUninitCreate as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirPointerRead -> MirPointerRead
                    | HirPointerTake -> MirPointerTake
                    | HirOwnedArrayAsPointer -> MirOwnedArrayAsPointer
                    | HirPointerReinterpret -> MirPointerReinterpret
                    | HirAssumeNonNull -> MirAssumeNonNull
                    | HirOutTake -> MirOutTake
                    | HirAssumeInit -> MirAssumeInit
                    | HirUninitCreate -> MirUninitCreate
                    | _ -> invalidOp "unreachable raw pointer intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary(HirStringByteCount, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirStringByteCount, operand)
                  Type = expression.Type }
            | HirUnary(HirBorrowPlace, operand) ->
                // The temporary's own expression locates its store (BP-R108).
                let operandOrigin = operand.Origin
                let block, operand = lowerExpression block operand

                let operand =
                    materializeObservedTemporary true operandOrigin block operand
                    |> Option.defaultValue operand

                block,
                { Kind = MirUnary(MirBorrowPlace, operand)
                  Type = expression.Type }
            | HirUnary((HirBoxGet | HirBoxGetMut as operation), operand) ->
                // The temporary's own expression locates its store (BP-R108).
                let operandOrigin = operand.Origin
                let block, operand = lowerExpression block operand
                let operation = if operation = HirBoxGet then MirBoxGet else MirBoxGetMut
                // Observing a fresh owner uses the ordinary statement-local disposition;
                // a borrowed element/field stays its original place, never a second owner.
                let operand =
                    materializeObservedTemporary false operandOrigin block operand
                    |> Option.defaultValue operand

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            // The operand is the retiring transfer of the Box binding; the payload is a
            // fresh owner (MirValue.isProducedInPlace).
            | HirUnary(HirBoxIntoInner, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirBoxIntoInner, operand)
                  Type = expression.Type }
            | HirUnary((HirSharedGet | HirSharedRetain | HirSharedDowngrade | HirSharedRelease | HirWeakUpgrade | HirWeakRelease as operation),
                       operand) ->
                // The temporary's own expression locates its store (BP-R108).
                let operandOrigin = operand.Origin
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirSharedGet -> MirSharedGet
                    | HirSharedRetain -> MirSharedRetain
                    | HirSharedDowngrade -> MirSharedDowngrade
                    | HirSharedRelease -> MirSharedRelease
                    | HirWeakUpgrade -> MirWeakUpgrade
                    | HirWeakRelease -> MirWeakRelease
                    | _ -> invalidOp "unreachable shared ownership intrinsic"

                // A Get, Retain, Downgrade or Upgrade of a temporary observes it; a Release consumes it.
                let operand =
                    match operation with
                    | MirSharedRelease
                    | MirWeakRelease -> operand
                    | _ when carriesView expression.Type -> operand
                    | _ ->
                        materializeOwnedTemporary false operandOrigin block operand
                        |> Option.defaultValue operand

                if
                    block.Terminator.IsNone
                    && (operation = MirSharedRetain
                        || operation = MirSharedDowngrade
                        || operation = MirWeakUpgrade)
                then
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirCheckedRefCount(operation, operand, expression.Type, successBlock.Id, panicBlock.Id))

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
                else
                    block,
                    { Kind = MirUnary(operation, operand)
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
            | HirUnary(HirSpanAsPointer, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirSpanAsPointer, operand)
                  Type = expression.Type }
            | HirUnary(HirMutableSpanAsPointer, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirMutableSpanAsPointer, operand)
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
            | HirUnary((HirSpanIter | HirMutableSpanIter | HirMutableSpanMut | HirSpanNext | HirMutableSpanNext | HirRangeIsEmpty | HirRangeTryLength | HirRangeIter | HirRangeIterNext | HirRangeIterRev as operation),
                       operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirSpanIter -> MirSpanIter
                    | HirMutableSpanIter -> MirMutableSpanIter
                    | HirMutableSpanMut -> MirMutableSpanMut
                    | HirSpanNext -> MirSpanNext
                    | HirMutableSpanNext -> MirMutableSpanNext
                    | HirRangeIsEmpty -> MirRangeIsEmpty
                    | HirRangeTryLength -> MirRangeTryLength
                    | HirRangeIter -> MirRangeIter
                    | HirRangeIterNext -> MirRangeIterNext
                    | HirRangeIterRev -> MirRangeIterRev
                    | _ -> invalidOp "unreachable span iterator intrinsic"

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary((HirListCount | HirListCapacity | HirListIsEmpty | HirListAsSpan | HirListAsMutableSpan | HirListIntoIter | HirListNext | HirListDischargeRemaining | HirOwnedArrayFromList | HirSmallListCreate | HirSmallListDischargeRemaining | HirSmallListCount | HirSmallListCapacity | HirSmallListClear | HirSmallListIntoIter | HirSmallListAsSpan | HirSmallListAsMutableSpan as operation),
                       operand) ->
                // The temporary's own expression locates its store (BP-R108).
                let operandOrigin = operand.Origin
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

                // A Copy read of a list temporary (`MakeL().Count()`) observes it, and so does
                // a shared view of it (`MakeL().AsSpan()`), which ends with its statement.
                let operand =
                    match operation with
                    | MirListCount
                    | MirListCapacity
                    | MirListIsEmpty
                    | MirListAsSpan
                    | MirSmallListCount
                    | MirSmallListCapacity
                    | MirSmallListAsSpan ->
                        materializeOwnedTemporary false operandOrigin block operand
                        |> Option.defaultValue operand
                    | _ -> operand

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirUnary(HirRetainedCallbackFinish target, operand) ->
                let block, operand = lowerExpression block operand

                block,
                { Kind = MirUnary(MirRetainedCallbackFinish target, operand)
                  Type = expression.Type }
            | HirUnary(((HirProcessArgumentCount target | HirProcessArgument target) as operation), operand) ->
                let block, operand = lowerExpression block operand

                let operation =
                    match operation with
                    | HirProcessArgumentCount _ -> MirProcessArgumentCount target
                    | _ -> MirProcessArgument target

                block,
                { Kind = MirUnary(operation, operand)
                  Type = expression.Type }
            | HirAtomicOperation(operation, plan, operands) ->
                let block, operands = lowerExpressions block operands

                block,
                { Kind = MirAtomicOperation(operation, plan, operands)
                  Type = expression.Type }
            | HirIntegerNamed(operation, operands) ->
                let block, operands = lowerExpressions block operands

                block,
                { Kind = MirIntegerNamed(operation, operands)
                  Type = expression.Type }
            | HirFloatOperation(operation, operands) ->
                let block, operands = lowerExpressions block operands

                block,
                { Kind = MirFloatOperation(operation, operands)
                  Type = expression.Type }
            | HirStructuredCallbackScope(target, operands) ->
                let block, operands = lowerExpressions block operands

                block,
                { Kind = MirStructuredCallbackScope(target, operands)
                  Type = expression.Type }
            | HirMutableSpanGetDisjointMutChecked(left, right, errorType, outOfBounds, duplicate, failure) ->
                let block, values = lowerPlaceOperands block left [ right ]

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let receiver, indices = values[0], values[1]
                    let successBlock, failureBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(
                            MirCheckedBinaryFailure(
                                receiver,
                                MirMutableSpanGetDisjointMut,
                                indices,
                                expression.Type,
                                errorType,
                                outOfBounds,
                                duplicate,
                                successBlock.Id,
                                failureBlock.Id,
                                None,
                                None
                            )
                        )

                    let failed =
                        { Kind = MirInvokeFailure predecessor
                          Type = errorType }

                    match failure with
                    | HirPropagate conversion ->
                        let failureEnd, failed =
                            lowerFailureConversion
                                failureBlock
                                (body.FailureType |> Option.defaultValue errorType)
                                failed
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | HirCapture ->
                        match capturedFailureTarget with
                        | Some(errorLocal, failureTarget, targetType) ->
                            captureFailure failureBlock errorLocal failureTarget targetType failed |> ignore
                        | None -> invalidOp "captured MutableSpan.GetDisjointMut escaped its boundary"

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirBinary(_, (HirAnd | HirOr), _) ->
                let local = allocateLocal ()
                addSourceInstruction expression.Origin block (MirDeclareLocal(local, false, builtins.Bool))
                let yes, no, joined = createBlock (), createBlock (), createBlock ()

                let mayTrue, mayFalse = lowerCondition block expression yes.Id no.Id

                if mayTrue then
                    addSourceInstruction expression.Origin yes (MirInitializeLocal(local, boolValue true))
                    yes.Terminator <- Some(MirGoto joined.Id)
                else
                    yes.Terminator <- Some MirUnreachable

                if mayFalse then
                    addSourceInstruction expression.Origin no (MirInitializeLocal(local, boolValue false))
                    no.Terminator <- Some(MirGoto joined.Id)
                else
                    no.Terminator <- Some MirUnreachable

                if not mayTrue && not mayFalse then
                    joined.Terminator <- Some MirUnreachable

                joined,
                { Kind = MirLoadLocal local
                  Type = builtins.Bool }
            | HirBinary(receiver, (HirViewSet | HirViewReplace as operation), value) ->
                let block, operands =
                    lowerOperands true [] [] (operation = HirViewSet) block [ receiver; value ]

                if block.Terminator.IsSome then
                    block,
                    { operands.Head with
                        Type = expression.Type }
                else
                    // A nested exchange's old payload (`a.Replace(b.Replace(take e))`) is a fresh
                    // result owner (freshResultOwner, TM-34), so its carrier moves like any other.
                    let stored = transferredArgument operands[1]

                    let address = operands[0]

                    if operation = HirViewReplace then
                        // The old payload has its own carrier, independent of the descriptor.
                        let local = allocateLocal ()
                        addSourceInstruction expression.Origin block (MirDeclareLocal(local, false, expression.Type))

                        addSourceInstruction
                            expression.Origin
                            block
                            (MirInitializeLocal(
                                local,
                                { Kind = MirBinary(address, MirViewReplace, stored)
                                  Type = expression.Type }
                            ))

                        declareInScope local

                        block,
                        { Kind = MirLoadLocal local
                          Type = expression.Type }
                    else
                        let local =
                            match address.Kind with
                            | MirLoadLocal local -> local
                            | _ ->
                                let local = allocateLocal ()

                                addSourceInstruction
                                    expression.Origin
                                    block
                                    (MirDeclareLocal(local, false, address.Type))

                                addSourceInstruction
                                    expression.Origin
                                    block
                                    (MirInitializeLocal(local, transferOwnedLocal address))

                                local

                        addSourceInstruction
                            expression.Origin
                            block
                            (MirStoreField(local, [], transferOwnedLocal stored))

                        block,
                        { Kind = MirUnitConstant
                          Type = builtins.Unit }
            | HirBinary(left, operation, right) ->
                let leftOrigin = left.Origin
                let block, left = lowerExpression block left

                // Computed array backing lasts for the statement; local/field places
                // retain their existing owner so their views stay attached.
                let left =
                    if operation = HirFixedArrayIndex && block.Terminator.IsNone then
                        let rec materializePlace (value: MirValue) =
                            match value.Kind with
                            | MirLoadLocal _ -> value
                            | MirField(receiver, field) ->
                                { value with
                                    Kind = MirField(materializePlace receiver, field) }
                            | _ ->
                                let local = allocateLocal ()
                                addSourceInstruction leftOrigin block (MirDeclareLocal(local, false, value.Type))

                                addSourceInstruction
                                    leftOrigin
                                    block
                                    (MirInitializeLocal(local, transferOwnedLocal value))

                                declareInScope local

                                { Kind = MirLoadLocal local
                                  Type = value.Type }

                        materializePlace left
                    else
                        left

                let left =
                    match operation with
                    | HirAdd
                    | HirSubtract
                    | HirMultiply
                    | HirDivide
                    | HirRemainder
                    | HirEqual
                    | HirNotEqual
                    | HirLess
                    | HirLessEqual
                    | HirGreater
                    | HirGreaterEqual
                    | HirPointerWrite
                    | HirPointerOffset
                    | HirStringGetByteChecked
                    | HirSpanPrefix
                    | HirSpanSuffix
                    | HirRangeContains
                    | HirRangeIterStepBy
                    | HirSpanSlice
                    | HirMutableSpanSlice
                    | HirSpanFromRaw _
                    | HirMutableSpanFromRaw _
                    | HirSpanGetChecked when not block.Terminator.IsSome -> snapshotValue true leftOrigin block left
                    | _ -> left

                let block, right =
                    if block.Terminator.IsSome then
                        block, left
                    else
                        lowerExpression block right

                let right =
                    match operation, right.Kind with
                    | HirSmallListDrain, MirCall(target, captures) when not block.Terminator.IsSome ->
                        { right with
                            Kind = MirCall(target, snapshotCopyCaptures expression.Origin block captures) }
                    | _ -> right

                let operation =
                    match operation with
                    | HirAnd
                    | HirOr -> invalidOp "short-circuit operation escaped condition lowering"
                    | HirViewSet
                    | HirViewReplace -> invalidOp "MutView write escaped operand lowering"
                    | HirAdd -> MirAdd
                    | HirSubtract -> MirSubtract
                    | HirMultiply -> MirMultiply
                    | HirDivide -> MirDivide
                    | HirRemainder -> MirRemainder
                    | HirBitAnd -> MirBitAnd
                    | HirBitOr -> MirBitOr
                    | HirBitXor -> MirBitXor
                    | HirShiftLeft -> MirShiftLeft
                    | HirShiftRight -> MirShiftRight
                    | HirEqual -> MirEqual
                    | HirNotEqual -> MirNotEqual
                    | HirLess -> MirLess
                    | HirLessEqual -> MirLessEqual
                    | HirGreater -> MirGreater
                    | HirGreaterEqual -> MirGreaterEqual
                    | HirPointerWrite -> MirPointerWrite
                    | HirPointerOffset -> MirPointerOffset
                    | HirStringGetByteChecked -> MirStringGetByteChecked
                    | HirSpanPrefix -> MirSpanPrefix
                    | HirSpanSuffix -> MirSpanSuffix
                    | HirMutableSpanSplitAt -> MirMutableSpanSplitAt
                    | HirMutableSpanGetDisjointMut -> MirMutableSpanGetDisjointMut
                    | HirSpanFromRaw evidence -> MirSpanFromRaw evidence
                    | HirMutableSpanFromRaw evidence -> MirMutableSpanFromRaw evidence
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
                    | HirRetainedCallbackStart target -> MirRetainedCallbackStart target
                    | HirScopeSpawn target -> MirScopeSpawn target
                    | HirStructuredChildStart target -> MirStructuredChildStart target
                    | HirRangeContains -> MirRangeContains
                    | HirRangeIterStepBy -> MirRangeIterStepBy
                    | HirSpanSlice -> MirSpanSlice
                    | HirMutableSpanSlice -> MirMutableSpanSlice

                if
                    block.Terminator.IsSome
                    || not (
                        MirOperation.valueEffect
                            (fun typeId ->
                                Map.tryFind typeId fixedArrays
                                |> Option.bind (fun array -> ConstantExtent.tryValue array.Length))
                            (MirBinary(left, operation, right))
                        |> Option.exists PrimitiveEffect.mayPanic
                    )
                then
                    block,
                    { Kind = MirBinary(left, operation, right)
                      Type = expression.Type }
                else
                    let successBlock, panicBlock = createBlock (), createBlock ()
                    let predecessor = block.Id

                    block.Terminator <-
                        Some(MirCheckedBinary(left, operation, right, expression.Type, successBlock.Id, panicBlock.Id))

                    panicBlock.Terminator <- Some MirPanic

                    successBlock,
                    { Kind = MirInvokeSuccess predecessor
                      Type = expression.Type }
            | HirProduct(typeId, fields) ->
                let block, values = lowerExpressions block (fields |> List.map snd)

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    let values = values |> List.map transferOwnedLocal
                    // All source-ordered effects have been materialized above.
                    // Only these completed values move into declaration layout.
                    let byField = List.zip (fields |> List.map fst) values |> Map.ofList

                    let fields =
                        typeDefinitions[typeId].Fields
                        |> List.map (fun field -> field.FieldId, byField[field.FieldId])

                    block,
                    { Kind = MirProduct(typeId, fields)
                      Type = expression.Type }
            | HirFixedArray values ->
                let block, values = lowerExpressions block values

                if block.Terminator.IsSome then
                    block,
                    { values.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirFixedArrayValue(values |> List.map transferOwnedLocal)
                      Type = expression.Type }
            | HirFixedArrayRepeat(value, length) ->
                let block, value = lowerExpression block value

                block,
                { Kind = MirFixedArrayRepeat(value, length)
                  Type = expression.Type }
            | HirField(receiver, field) ->
                // The temporary's own expression locates its store (BP-R108).
                let receiverOrigin = receiver.Origin
                let block, receiver = lowerExpression block receiver
                // Only a Copy read that holds no view may store the temporary for the scope; a
                // read that can carry a loan of it keeps the statement's temporary (SEM354).
                let receiver =
                    if isCopy expression.Type && not (carriesView expression.Type) then
                        materializeOwnedTemporary false receiverOrigin block receiver
                        |> Option.defaultValue receiver
                    else
                        receiver

                let projected =
                    { Kind = MirField(receiver, field)
                      Type = expression.Type }

                block,
                materializeFreshTokenProjection expression.Origin block projected
                |> Option.defaultValue projected
            | HirSumCase(typeId, caseId, payload) ->
                let block, payload = lowerExpressions block payload

                if block.Terminator.IsSome then
                    block,
                    { payload.Head with
                        Type = expression.Type }
                else
                    block,
                    { Kind = MirSumCase(typeId, caseId, payload |> List.map transferOwnedLocal)
                      Type = expression.Type }
            | HirBlockValue(statements, tail) ->
                let resultLocal = allocateLocal ()

                let borrowed =
                    HirBorrowedFacts.valueIsBorrowed
                        builtins
                        typeDefinitions
                        typeApplications
                        borrowedPatternLocals
                        tail

                lowerValueStatements
                    block
                    expression
                    resultLocal
                    borrowed
                    (statements @ [ HirAssignment(resultLocal, tail, tail.Origin) ])
            // A value `if` lowers through the statement-`if` condition path: its condition
            // is an ordinary condition whose retirements and ends apply to both edges.
            // HirBorrowedFacts already classifies its result local as a match result.
            | HirMatch(subject, _, arms, resultLocal) when (HirValueIf.tryParts subject arms).IsSome ->
                let condition, yes, no = (HirValueIf.tryParts subject arms).Value

                lowerValueStatements
                    block
                    expression
                    resultLocal
                    false
                    [ HirIf(
                          condition,
                          [ HirAssignment(resultLocal, yes.Value, yes.Origin) ],
                          [ HirAssignment(resultLocal, no.Value, no.Origin) ],
                          expression.Origin
                      ) ]
            | HirIs(subject, subjectLocal, pattern, resultLocal, negated) ->
                let block, subject = lowerExpression block subject

                if block.Terminator.IsSome then
                    block, { subject with Type = expression.Type }
                else
                    let subject = observePatternSubject expression.Origin block subjectLocal subject

                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, builtins.Bool))
                    let whenTrue, whenFalse, joinBlock = createBlock (), createBlock (), createBlock ()

                    branchPattern block subject pattern whenTrue.Id whenFalse.Id

                    whenTrue.Instructions.Add(MirInitializeLocal(resultLocal, boolValue (not negated)))
                    whenTrue.Terminator <- Some(MirGoto joinBlock.Id)
                    whenFalse.Instructions.Add(MirInitializeLocal(resultLocal, boolValue negated))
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
                    | HirCapture, Some(errorLocal, failureTarget, targetType) when failureType = value.Type ->
                        let finished =
                            captureFailure block errorLocal failureTarget targetType (transferOwnedLocal value)

                        finished, { value with Type = expression.Type }
                    | HirPropagate conversion, _ ->
                        let failureEnd, value = lowerFailureConversion block failureType value conversion
                        failureEnd.Instructions.Add(MirDeclareLocal(failureLocal, false, value.Type))
                        failureEnd.Instructions.Add(MirInitializeLocal(failureLocal, transferOwnedLocal value))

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

                let resultDeclaration = block.Instructions.Count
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
                    successEnd.Instructions.Add(MirInitializeLocal(resultLocal, transferOwnedLocal succeeded))
                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                let handlerEnd, handled = lowerExpression failureBlock handler

                if handlerEnd.Terminator.IsNone then
                    hasSuccess <- true
                    handlerEnd.Instructions.Add(MirInitializeLocal(resultLocal, transferOwnedLocal handled))
                    handlerEnd.Terminator <- Some(MirGoto joinBlock.Id)

                if not hasSuccess then
                    retractJoinDeclaration block resultDeclaration resultLocal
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
                        MirInitializeLocal(
                            resultLocal,
                            { Kind = MirSumCase(expression.Type, okCase, [ transferOwnedLocal succeeded ])
                              Type = expression.Type }
                        )
                    )

                    successEnd.Terminator <- Some(MirGoto joinBlock.Id)

                failureBlock.Instructions.Add(
                    MirInitializeLocal(
                        resultLocal,
                        { Kind =
                            MirSumCase(
                                expression.Type,
                                errorCase,
                                [ transferOwnedLocal
                                      { Kind = MirLoadLocal errorLocal
                                        Type = failureType } ]
                            )
                          Type = expression.Type }
                    )
                )

                failureBlock.Terminator <- Some(MirGoto joinBlock.Id)

                joinBlock,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | HirTryResult(value, okCase, _, errorCase, errorField, resultLocal, _failureType, failure) ->
                let block, value = lowerExpression block value

                if block.Terminator.IsSome then
                    block, { value with Type = expression.Type }
                else
                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, value.Type))
                    block.Instructions.Add(MirInitializeLocal(resultLocal, transferOwnedLocal value))

                    let value =
                        { Kind = MirLoadLocal resultLocal
                          Type = value.Type }

                    let successBlock, failureBlock = createBlock (), createBlock ()
                    block.Terminator <- Some(MirTryResult(value, okCase, successBlock.Id, errorCase, failureBlock.Id))

                    // `try` consumes its Result. Use the same exact active-case
                    // decomposition and retirement as a consuming sum pattern.
                    let extractPayload block caseId payloadType =
                        let local = allocateLocal ()

                        let pattern =
                            HirCasePattern(value.Type, caseId, [ HirBinding(local, false, expression.Origin) ])

                        bindPattern true true block value pattern
                        retirePatternOwner block value pattern

                        { Kind = MirLoadLocal local
                          Type = payloadType }

                    let failed = extractPayload failureBlock errorCase fieldDefinitions[errorField].Type

                    match failure, capturedFailureTarget with
                    | HirCapture, Some(errorLocal, failureTarget, targetType) ->
                        captureFailure failureBlock errorLocal failureTarget targetType (transferOwnedLocal failed)
                        |> ignore
                    | HirPropagate conversion, _ ->
                        let failureEnd, failed =
                            lowerFailureConversionWithRetirement
                                (not (isCopy failed.Type))
                                failureBlock
                                (body.FailureType |> Option.defaultValue failed.Type)
                                failed
                                conversion

                        failureEnd.Terminator <- Some(MirFail failed)
                    | _ -> invalidOp "captured try escaped its boundary"

                    successBlock, extractPayload successBlock okCase expression.Type
            | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                let deferredTransfer, subjectExpression =
                    match subject.Kind with
                    | HirTransfer(true, cleanup, nested) -> Some cleanup, nested
                    | _ -> None, subject

                let block, observedSubject = lowerExpression block subjectExpression

                if block.Terminator.IsSome then
                    block,
                    { observedSubject with
                        Type = expression.Type }
                else
                    let observesOwner =
                        deferredTransfer.IsNone
                        && stablePlace observedSubject
                        && not (isCopy observedSubject.Type)
                        // A view local (a BA10 exclusive alias among them) is matched in
                        // place, as `is` observes it: its bindings are lent out of the
                        // viewed place and the view stays (HirOwnershipVerification). A
                        // view formed from a field for this match is still stored once. A
                        // field place is never moved by a match (its moving spelling is a
                        // field transfer first); write tokens bound out of it reborrow (OD2b).
                        // A subject rooted in a borrowed pattern local is matched in place.
                        && ((placeRoot subjectExpression |> Option.exists borrowedPatternLocals.Contains)
                            || (observedSubject.Kind.IsMirLoadLocal && isBorrowingView observedSubject.Type)
                            || not (observedSubject.Kind.IsMirLoadLocal || isBorrowingView observedSubject.Type)
                            || (match Map.tryFind observedSubject.Type typeDefinitions with
                                | Some definition ->
                                    let consumedByEveryArm =
                                        arms
                                        |> List.forall (fun arm -> consumesWholeOwner observedSubject.Type arm.Pattern)

                                    match definition.Kind with
                                    | HirStruct
                                    | HirUnion
                                    | HirTuple _ -> not consumedByEveryArm
                                    // A caught failure's typed arm moves its member out while a
                                    // wildcard keeps the others (FR1 C5): the match owns the
                                    // value, and the residual is reclaimed where it stays.
                                    | HirFailureSet _ ->
                                        not consumedByEveryArm
                                        && not (
                                            arms
                                            |> List.exists (fun arm ->
                                                patternBindings observedSubject arm.Pattern
                                                |> List.exists (fun (_, value, _) -> not (isCopy value.Type)))
                                        )
                                    | _ -> false
                                | None -> false))

                    let temporaryOwner =
                        deferredTransfer.IsNone
                        && not observesOwner
                        && not (isCopy observedSubject.Type)

                    // An observed owner is matched in place: the subject local would be a
                    // second, never-stored owner of its type (MIR025 for a MustDrop owner).
                    // The subject's store is the subject's own operation: a loan its value
                    // issues there (an inline call's result) is located at the subject, not
                    // at an earlier statement or the function's start (DIAG-INLINE-ORIGIN-001 4).
                    if not observesOwner then
                        addSourceInstruction
                            subjectExpression.Origin
                            block
                            (MirDeclareLocal(subjectLocal, false, observedSubject.Type))

                    let observedSubject =
                        match deferredTransfer with
                        | Some _ -> observedSubject
                        | None when observesOwner -> observedSubject
                        | None ->
                            block.Instructions.Add(MirInitializeLocal(subjectLocal, transferOwnedLocal observedSubject))

                            { Kind = MirLoadLocal subjectLocal
                              Type = observedSubject.Type }

                    let resultDeclaration = block.Instructions.Count
                    block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
                    let joinBlock = createBlock ()
                    let mutable testBlock = block
                    let mutable hasSuccess = false

                    let commitPattern shared (target: BlockDraft) pattern =
                        let owner =
                            match deferredTransfer with
                            | Some cleanup ->
                                target.Instructions.Add(
                                    MirInitializeLocal(
                                        subjectLocal,
                                        { Kind = MirTransfer(true, cleanup, observedSubject)
                                          Type = observedSubject.Type }
                                    )
                                )

                                { Kind = MirLoadLocal subjectLocal
                                  Type = observedSubject.Type }
                            | None -> observedSubject

                        let retireOwner =
                            (deferredTransfer.IsSome || temporaryOwner)
                            && decomposesWholeOwner owner.Type pattern

                        storeSelectedPattern shared true retireOwner target owner pattern

                    let lowerPreview preview target value success failure =
                        let previous = patternPreview

                        patternPreview <-
                            preview
                            |> Map.fold (fun state local projected -> Map.add local projected state) previous

                        try
                            lowerCondition target value success failure
                        finally
                            patternPreview <- previous

                    // Once no test edge reaches an arm's successor test (an irrefutable
                    // pattern whose guard cannot fail), the remaining arms are never
                    // entered and are not lowered: their blocks would join live code.
                    let testEntered = ref true

                    for arm in arms |> Seq.takeWhile (fun _ -> testEntered.Value) do
                        let armBlock = createBlock ()
                        let nextTest = createBlock ()
                        // The guard's bindings join the arm on success and end on the
                        // failed guard paths where they were actually initialized.
                        let armLocals = ResizeArray<LocalId>()
                        let guardLocals = ResizeArray<LocalId>()
                        scopes.Add armLocals

                        let shared = hasBindingAlternative arm.Pattern

                        if shared then
                            collecting (Some armLocals) (fun () -> declarePattern testBlock observedSubject arm.Pattern)

                        let valueStart = armBlock
                        // The arm value is lowered only where some variant's guard can succeed;
                        // the next test only where a pattern or guard can fail.
                        let valueEntered = ref false
                        let guardFails = ref false
                        // Every binding variant lowers the guard on its own path. The first copy keeps
                        // the guard's HIR identities; a later copy gets fresh locals and cleanups for
                        // what the guard declares, and hands its pattern bindings to the arm's.
                        let guardCopies = ref 0

                        let patternFails =
                            branchVariants testBlock observedSubject arm.Pattern nextTest.Id (fun selected variant ->
                                let preview =
                                    patternBindings observedSubject variant
                                    |> List.map (fun (local, projected, _) -> local, projected)
                                    |> Map.ofList

                                let commit =
                                    match arm.Condition with
                                    | None -> selected
                                    | Some conditionExpression ->
                                        let guarded = createBlock ()
                                        let copy = guardCopies.Value
                                        guardCopies.Value <- copy + 1
                                        let failure = if copy = 0 then nextTest else createBlock ()
                                        let firstGuardBlock = drafts.Count
                                        let copyBindings = ResizeArray<LocalId>()

                                        let succeeds, fails =
                                            collecting (Some copyBindings) (fun () ->
                                                lowerPreview
                                                    preview
                                                    selected
                                                    conditionExpression
                                                    guarded.Id
                                                    failure.Id)

                                        guardLocals.AddRange copyBindings

                                        if copy > 0 then
                                            let blocks = selected :: (Seq.skip firstGuardBlock drafts |> List.ofSeq)

                                            let renamed = renameGuardCopy blocks
                                            let bindings = copyBindings |> Seq.distinct |> List.ofSeq

                                            for binding in bindings do
                                                match Map.tryFind binding renamed with
                                                | Some(copied, typeId) ->
                                                    guarded.Instructions.Add(
                                                        MirInitializeLocal(
                                                            binding,
                                                            transferOwnedLocal
                                                                { Kind = MirLoadLocal copied
                                                                  Type = typeId }
                                                        )
                                                    )
                                                | None -> ()

                                            if fails then
                                                bindings
                                                |> List.choose (fun binding ->
                                                    Map.tryFind binding renamed |> Option.map fst)
                                                |> endLocals arm.Origin failure

                                                failure.Terminator <- Some(MirGoto nextTest.Id)
                                            else
                                                failure.Terminator <- Some MirUnreachable

                                        if fails then
                                            guardFails.Value <- true

                                        if not succeeds then
                                            guarded.Terminator <- Some MirUnreachable

                                        guarded

                                if commit.Terminator.IsNone then
                                    collecting (Some armLocals) (fun () -> commitPattern shared commit variant)
                                    commit.Terminator <- Some(MirGoto valueStart.Id)
                                    valueEntered.Value <- true)

                        if not valueEntered.Value then
                            valueStart.Terminator <- Some MirUnreachable

                        testEntered.Value <- patternFails || guardFails.Value

                        // Every alternative lowers the guard once on its own path; its
                        // binding locals are shared, so each ends once at the arm's exits.
                        let distinctGuardLocals = guardLocals |> Seq.distinct |> List.ofSeq
                        guardLocals.Clear()
                        guardLocals.AddRange distinctGuardLocals
                        armLocals.AddRange guardLocals

                        if valueStart.Terminator.IsNone then
                            // An arm's value expression is located at itself, not at the
                            // statement that holds the match or catch: an inline call in it has
                            // no point of its own (BORROW-CLOSEOUT-002 C9, census row
                            // diagnostic/g4b2b3-fail-change-param-aggregate-unlocated). A block
                            // value keeps its statements' points.
                            match arm.Value.Kind with
                            | HirBlockValue _ -> ()
                            | _ when Buk.SourceSyntax.SyntheticOrigin.isSynthetic arm.Value.Origin -> ()
                            | _ -> addSourcePoint arm.Value.Origin valueStart

                            let valueEnd, value =
                                collecting None (fun () -> lowerExpression valueStart arm.Value)

                            if valueEnd.Terminator.IsNone && isNeverType arm.Value.Type then
                                valueEnd.Instructions.Add(MirEvaluate value)
                                valueEnd.Terminator <- Some MirUnreachable

                            if valueEnd.Terminator.IsNone then
                                hasSuccess <- true
                                valueEnd.Instructions.Add(MirInitializeLocal(resultLocal, transferOwnedLocal value))
                                endLocals arm.Origin valueEnd armLocals
                                valueEnd.Terminator <- Some(MirGoto joinBlock.Id)

                        endLocals arm.Origin nextTest guardLocals
                        popScope () |> ignore
                        testBlock <- nextTest

                    testBlock.Terminator <- Some MirUnreachable

                    if not hasSuccess then
                        retractJoinDeclaration block resultDeclaration resultLocal
                        joinBlock.Terminator <- Some MirUnreachable

                    joinBlock,
                    { Kind = MirLoadLocal resultLocal
                      Type = expression.Type }

        // A value block or value `if`: statements that initialize the result local once on
        // each path that completes (blockResultLocals), lowered as a nested scope.
        and lowerValueStatements block (expression: HirExpression) resultLocal borrowed statements =
            let declaration = block.Instructions.Count
            block.Instructions.Add(MirDeclareLocal(resultLocal, false, expression.Type))
            blockResultLocals.Add resultLocal |> ignore
            let breakTarget, continueTarget, _, active = expressionControl

            let ending, _ =
                lowerScope expression.Origin (Some block) breakTarget continueTarget active.Length active statements

            match ending with
            | Some ending ->
                if borrowed then
                    borrowedPatternLocals <- Set.add resultLocal borrowedPatternLocals

                ending,
                { Kind = MirLoadLocal resultLocal
                  Type = expression.Type }
            | None ->
                retractJoinDeclaration block declaration resultLocal
                let terminal = createBlock ()
                terminal.Terminator <- Some MirUnreachable

                terminal,
                { Kind = MirUnitConstant
                  Type = expression.Type }

        // Lowers a statement condition and returns the pattern bindings it made that
        // belong to the guarded branch; bindings on other edges join the enclosing scope.
        // The condition is a statement of its own: its temporaries end on both of its
        // edges, in `success` and `failure`, fresh blocks that only the condition enters.
        and lowerGuard iteration block (condition: HirExpression) (success: BlockDraft) (failure: BlockDraft) =
            let bound = ResizeArray<LocalId>()
            let copyArguments = ResizeArray<LocalId>()
            let previousCopies = copyArgumentCollector
            beginStatement ()

            if iteration then
                copyArgumentCollector <- Some copyArguments

            let outcome =
                try
                    collecting (Some bound) (fun () -> lowerCondition block condition success.Id failure.Id)
                finally
                    copyArgumentCollector <- previousCopies

            let frame = popScope ()
            endLocals condition.Origin success frame
            endLocals condition.Origin failure frame
            // A loop condition's retained Copy backing lasts through its body. Its
            // false edge and every body exit end this iteration before storage reuse.
            endLocals condition.Origin failure copyArguments
            let onSuccess = bindsOnSuccess condition

            if not onSuccess then
                bound |> Seq.iter declareInScope

            outcome, (if onSuccess then List.ofSeq bound else []) @ List.ofSeq copyArguments

        // A statement sequence is one loop over its statements: the current block and the
        // active cleanups are the loop state, so the stack depth does not grow with the
        // statement count (T1.10). Each statement sees the expression control of its own
        // active cleanups; nested scopes set and restore their own, and the caller's is
        // restored when the sequence ends, normally or by an exception.
        and lowerStatements (current: BlockDraft option) breakTarget continueTarget scopeDepth active statements =
            let previous = expressionControl
            // The registrations the sequence finds armed: its own registrations sit above
            // them, and a `take` in the sequence may disarm any of them, so the sequence
            // end runs exactly the registrations not among them (an outer owner taken here
            // leaves the stack shorter than `scopeDepth`, CLEANUP-JOIN-TAKE-001).
            let entered = Set.ofList active
            let mutable current = current
            let mutable active = active
            let mutable remaining = statements
            let mutable ending = None

            try
                while ending.IsNone do
                    expressionControl <- breakTarget, continueTarget, scopeDepth, active

                    match current, remaining with
                    | Some block, [] ->
                        let outer = active |> List.filter entered.Contains |> List.length

                        // The scope's end runs its deferred bodies there, the latest first: that
                        // run is located at the `defer` it starts with (an exit statement such as
                        // a `return` or `break` keeps its own point).
                        match List.tryHead active with
                        | Some cleanup when List.length active > outer ->
                            match deferOrigins.TryGetValue cleanup with
                            | true, origin when not (Buk.SourceSyntax.SyntheticOrigin.isSynthetic origin) ->
                                addSourcePoint origin block
                            | _ -> ()
                        | _ -> ()

                        ending <- Some(Some block, runDefers block outer active)
                    | None, _ -> ending <- Some(None, active)
                    | Some block, statement :: rest ->
                        let outer = loweringStatement
                        loweringStatement <- Some(statementOrigin statement)

                        let next, nextActive =
                            try
                                lowerStatement block breakTarget continueTarget active statement
                            finally
                                loweringStatement <- outer

                        current <- next
                        active <- nextActive
                        remaining <- rest

                ending.Value
            finally
                expressionControl <- previous

        // One statement of a sequence, lowered into `block`: the block that continues
        // after it (None when it ends control flow) and the cleanups active after it.
        and lowerStatement
            (block: BlockDraft)
            breakTarget
            continueTarget
            active
            (statement: HirStatement)
            : BlockDraft option * CleanupId list =
            match statement with
            | HirLocalDeclaration(local, mutable', expression, origin) ->
                let nextActive = afterExpression active expression
                beginStatement ()
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    endStatement origin None
                    None, nextActive
                else
                    // A local bound to a borrowed root is its borrowed alias (D-4,
                    // GC4): the store reads the root instead of retiring it. A
                    // local that is borrowed only through a later assignment
                    // (`var w = <owned token>; w = h.Slot`) still moves an owned
                    // initializer local in: only a borrowed source stays in place.
                    addSourceInstruction origin block (MirDeclareLocal(local, mutable', value.Type))
                    addSourceInstruction origin block (MirInitializeLocal(local, transferOwnedLocal value))
                    endStatement origin (Some block)
                    declareInScope local

                    // A Never initializer never produced a value: the rest is dead.
                    if isNeverType value.Type then
                        block.Terminator <- Some MirUnreachable
                        None, nextActive
                    else
                        Some block, nextActive
            | HirAssignment(local, expression, origin) ->
                let nextActive = afterExpression active expression
                beginStatement ()
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    endStatement origin None
                    None, nextActive
                else
                    let value =
                        completedStoreValue origin block (Set.singleton local) (transferOwnedLocal value)

                    let write =
                        if blockResultLocals.Contains local then
                            MirInitializeLocal(local, value)
                        else
                            MirStoreLocal(local, value)

                    addSourceInstruction origin block write
                    endStatement origin (Some block)
                    Some block, nextActive
            | HirFieldAssignment(target, expression, origin) ->
                // Prepare checked addresses before the RHS. Static fields
                // remain paths; an indexed root is retained as its MutView
                // local, whose empty store path means the exact payload.
                let isMutView typeId =
                    (Map.tryFind typeId typeDefinitions
                     |> Option.exists (fun definition ->
                         match definition.Kind with
                         | HirMutView _ -> true
                         | _ -> false))
                    || (Map.tryFind typeId typeApplications
                        |> Option.exists (fun application -> application.TemplateTypeId = builtins.MutView))

                // A MutView the store path reads through is materialized as the
                // store's root carrier (an empty store path means its payload).
                let carrier (block: BlockDraft) (address: HirExpression) =
                    let block, address = lowerExpression block address

                    if block.Terminator.IsSome then
                        block, None
                    else
                        let local = allocateLocal ()
                        addSourceInstruction origin block (MirDeclareLocal(local, false, address.Type))

                        addSourceInstruction origin block (MirInitializeLocal(local, transferOwnedLocal address))

                        block, Some local

                // A store through a MutView writes its referent: a MutView read out
                // of any holder (not only a MutView local) is the store's root, so
                // the write is a use of that token (OD2b).
                let rec place (block: BlockDraft) path (target: HirExpression) =
                    match target.Kind with
                    | HirLocal local -> block, Some(local, path)
                    | HirField(receiver, field) when
                        isMutView receiver.Type
                        && (match receiver.Kind with
                            | HirLocal _ -> false
                            | _ -> true)
                        ->
                        let block, root = carrier block receiver
                        block, root |> Option.map (fun local -> local, (receiver.Type, field) :: path)
                    | HirField(receiver, field) -> place block ((receiver.Type, field) :: path) receiver
                    | _ when isMutView target.Type ->
                        let block, root = carrier block target
                        block, root |> Option.map (fun local -> local, path)
                    | _ -> block, None

                let afterTarget = afterExpression active target
                beginStatement ()
                let block, destination = place block [] target
                let nextActive = afterExpression afterTarget expression

                let block, value =
                    if block.Terminator.IsSome then
                        block,
                        { Kind = MirUnitConstant
                          Type = builtins.Unit }
                    else
                        lowerExpression block expression

                match block.Terminator, destination with
                | Some _, _ ->
                    endStatement origin None
                    None, nextActive
                | None, Some(local, path) ->
                    let value =
                        completedStoreValue
                            origin
                            block
                            (mentionedLocals target |> Set.add local)
                            (transferOwnedLocal value)

                    addSourceInstruction origin block (MirStoreField(local, path, value))
                    endStatement origin (Some block)
                    Some block, nextActive
                | None, None -> invalidOp "verified HIR field assignment has no local place root"
            | HirExpressionStatement(expression, origin) ->
                let nextActive = afterExpression active expression
                beginStatement ()
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    endStatement origin None
                    None, nextActive
                else
                    match expression.Kind with
                    | HirTransfer(true, None, { Kind = HirLocal local }) ->
                        addSourceInstruction origin block (MirRetireLocal(local, expression.Type))
                    | _ ->
                        // A discarded owned temporary is stored in the statement's hidden
                        // local and reclaimed where the statement ends, like an observed
                        // one: a generic result that is a storage owner only in this
                        // instance (decision BF-G3: an unbounded T carries no cleanup
                        // obligation, so its discard is an implicit drop). The binder
                        // rejects every discard whose obligation no scope end discharges.
                        match materializeOwnedTemporary false origin block value with
                        | Some _ -> ()
                        | None -> addSourceInstruction origin block (MirEvaluate value)

                    endStatement origin (Some block)

                    // A statement of type Never (a call that does not return, or a
                    // match whose arms all diverge) ends its block: the code after
                    // it is unreachable, as the binder and HIR already treat it.
                    if isNeverType expression.Type then
                        block.Terminator <- Some MirUnreachable
                        None, nextActive
                    else
                        Some block, nextActive
            | HirReturn(returnLocal, expression, origin) ->
                let nextActive = afterExpression active expression
                beginStatement ()
                let block, value = lowerExpression block expression

                if block.Terminator.IsSome then
                    endStatement origin None
                // A materialized token must reach the return spill before its
                // statement frame ends; a direct view return has no such locals.
                else if
                    carriesView value.Type
                    && nextActive.IsEmpty
                    && scopes[scopes.Count - 1].Count = 0
                then
                    endStatement origin (Some block)
                    block.Terminator <- Some(MirReturn value)
                    addSourcePoint origin block
                else
                    addSourceInstruction origin block (MirDeclareLocal(returnLocal, false, value.Type))

                    addSourceInstruction origin block (MirInitializeLocal(returnLocal, transferOwnedLocal value))
                    // Only cleanups follow the return spill (MIR056); the statement's
                    // temporaries are reclaimed on this exit like every scope's.
                    endStatement origin None
                    runDefers block 0 nextActive |> ignore

                    block.Terminator <-
                        Some(
                            MirReturn
                                { Kind = MirLoadLocal returnLocal
                                  Type = value.Type }
                        )

                    addSourcePoint origin block

                None, active
            | HirIf(condition, whenTrue, whenFalse, ifOrigin) ->
                let conditionExpression = condition
                let conditionActive = afterExpression active conditionExpression

                let trueBlock, falseBlock, joinBlock =
                    createBlock (), createBlock (), createBlock ()

                let (mayTrue, mayFalse), guardBound =
                    lowerGuard false block conditionExpression trueBlock falseBlock

                if not mayTrue then
                    trueBlock.Terminator <- Some MirUnreachable

                if not mayFalse then
                    falseBlock.Terminator <- Some MirUnreachable

                if not mayTrue && not mayFalse then
                    trueBlock.Terminator <- Some MirUnreachable
                    falseBlock.Terminator <- Some MirUnreachable
                    joinBlock.Terminator <- Some MirUnreachable
                    None, active
                else
                    let trueEnd, trueActive =
                        lowerScopeWith
                            guardBound
                            ifOrigin
                            (if mayTrue then Some trueBlock else None)
                            breakTarget
                            continueTarget
                            conditionActive.Length
                            conditionActive
                            whenTrue

                    let falseEnd, falseActive =
                        lowerScope
                            ifOrigin
                            (if mayFalse then Some falseBlock else None)
                            breakTarget
                            continueTarget
                            conditionActive.Length
                            conditionActive
                            whenFalse

                    for ending in [ trueEnd; falseEnd ] do
                        match ending with
                        | Some value -> value.Terminator <- Some(MirGoto joinBlock.Id)
                        | None -> ()

                    // The join continues with the registrations every falling-through
                    // branch left armed: a `take` in a branch disarms its owner on that path
                    // (CLEANUP-JOIN-TAKE-001), and the binder makes the branches agree on
                    // MustDrop and resource ownership at the join (SEM169), so both end stacks
                    // are the same.
                    match trueEnd, falseEnd with
                    | None, None ->
                        joinBlock.Terminator <- Some MirUnreachable
                        None, conditionActive
                    | Some _, None -> Some joinBlock, trueActive
                    | None, Some _ -> Some joinBlock, falseActive
                    | Some _, Some _ when trueActive = falseActive -> Some joinBlock, trueActive
                    | Some _, Some _ ->
                        invalidOp
                            $"if branches leave different cleanups armed at the join: {trueActive.Length} and {falseActive.Length} registrations"
            | HirWhile(condition, body, whileOrigin) ->
                let conditionExpression = condition

                let conditionBlock, bodyBlock, exitBlock =
                    createBlock (), createBlock (), createBlock ()

                block.Terminator <- Some(MirGoto conditionBlock.Id)

                let (mayTrue, mayFalse), guardBound =
                    match conditionExpression.Kind with
                    | HirBooleanConstant true ->
                        // Match binding's terminal-while rule without pruning
                        // Boolean expression or conditional effect paths.
                        conditionBlock.Terminator <- Some(MirGoto bodyBlock.Id)
                        (true, false), []
                    | _ ->
                        // The condition's own exit edge, apart from the breaks that
                        // also reach the loop's exit, ends its temporaries.
                        let conditionExit = createBlock ()

                        let guard =
                            lowerGuard true conditionBlock conditionExpression bodyBlock conditionExit

                        let (_, mayFalse), _ = guard

                        conditionExit.Terminator <- Some(if mayFalse then MirGoto exitBlock.Id else MirUnreachable)

                        guard

                if not mayTrue then
                    bodyBlock.Terminator <- Some MirUnreachable

                let mayExit = mayFalse || (mayTrue && List.exists containsBreakForCurrentLoop body)

                if not mayExit then
                    exitBlock.Terminator <- Some MirUnreachable

                if not mayTrue && not mayFalse then
                    bodyBlock.Terminator <- Some MirUnreachable
                    exitBlock.Terminator <- Some MirUnreachable
                    None, active
                else
                    match
                        lowerScopeWith
                            guardBound
                            whileOrigin
                            (if mayTrue then Some bodyBlock else None)
                            (Some(exitBlock.Id, active.Length, scopes.Count))
                            (Some(conditionBlock.Id, active.Length, scopes.Count))
                            active.Length
                            active
                            body
                        |> fst
                    with
                    | Some ending -> ending.Terminator <- Some(MirGoto conditionBlock.Id)
                    | None -> ()

                    (if mayExit then Some exitBlock else None), active
            | HirLoop(body, loopOrigin) ->
                let bodyBlock, exitBlock = createBlock (), createBlock ()
                let exits = body |> List.exists containsBreakForCurrentLoop
                block.Terminator <- Some(MirGoto bodyBlock.Id)

                match
                    lowerScope
                        loopOrigin
                        (Some bodyBlock)
                        (Some(exitBlock.Id, active.Length, scopes.Count))
                        (Some(bodyBlock.Id, active.Length, scopes.Count))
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
            | HirBreak origin ->
                match breakTarget with
                | Some(target, targetDepth, targetScopes) ->
                    runDefers block targetDepth active |> ignore
                    endScopes origin block targetScopes
                    block.Terminator <- Some(MirGoto target)
                    None, active
                | None -> None, active
            | HirContinue origin ->
                match continueTarget with
                | Some(target, targetDepth, targetScopes) ->
                    runDefers block targetDepth active |> ignore
                    endScopes origin block targetScopes
                    block.Terminator <- Some(MirGoto target)
                    None, active
                | None -> None, active
            | HirDefer(cleanupId, target, captures, origin) ->
                deferOrigins[cleanupId] <- origin
                block.Instructions.Add(MirRegisterCleanup(cleanupId, MirDeferredThunk(target, captures)))
                Some block, cleanupId :: active
            | HirUse(cleanupId, local, target, expression, origin) ->
                let nextActive = afterExpression active expression
                beginStatement ()
                let actionBlock, value = lowerExpression block expression

                if actionBlock.Terminator.IsSome then
                    endStatement origin None
                    None, nextActive
                else
                    actionBlock.Instructions.Add(MirDeclareLocal(local, true, value.Type))
                    actionBlock.Instructions.Add(MirInitializeLocal(local, transferOwnedLocal value))

                    let cleanup =
                        match target with
                        | CallableEnvironmentCleanupTarget typeId -> MirCallableCleanup(local, typeId)
                        | StaticCleanupTarget target ->
                            intrinsicCleanup Set.empty value.Type
                            |> Option.map (fun operation -> MirIntrinsicCleanup(local, value.Type, operation))
                            |> Option.defaultValue (MirStaticCleanup(local, value.Type, target))

                    // The cleanup registers right after the store (MIR025 provenance);
                    // the statement's temporaries end after it.
                    actionBlock.Instructions.Add(MirRegisterCleanup(cleanupId, cleanup))
                    endStatement origin (Some actionBlock)
                    declareInScope local

                    Some actionBlock, cleanupId :: nextActive
            | HirAwaitFor(statements, origin)
            | HirBlock(statements, origin) ->
                lowerScope origin (Some block) breakTarget continueTarget active.Length active statements

        and lowerScope origin current breakTarget continueTarget scopeDepth active statements =
            lowerScopeWith [] origin current breakTarget continueTarget scopeDepth active statements

        // A scope that starts with the pattern bindings its guarding condition made.
        and lowerScopeWith
            (bound: LocalId list)
            origin
            current
            breakTarget
            continueTarget
            scopeDepth
            active
            statements
            =
            let iteration =
                continueTarget
                |> Option.exists (fun (_, _, targetScopes) -> targetScopes = scopes.Count)

            let frame = ResizeArray bound
            scopes.Add frame

            if iteration then
                iterationScopes.Add frame |> ignore

            let ending, nextActive =
                lowerStatements current breakTarget continueTarget scopeDepth active statements

            ending |> Option.iter (fun block -> endScopes origin block (scopes.Count - 1))
            popScope () |> ignore
            ending, nextActive

        let entry = createBlock ()
        lowerStatements (Some entry) None None 0 [] body.Statements |> ignore
        renameGuardCopyCleanups ()

        // A block's instructions before its first real source point (a pattern binding's
        // store, an arm's planned cleanup or reclaim, a branch on a condition) had no point
        // at or before them, so their diagnostics fell back to the function's head. They are
        // located at the statement the block was created for: the scope exit of an `if` or a
        // `match` arm, the condition's statement (PLANNED-SITE-ORIGIN-001,
        // DIAG-INLINE-ORIGIN-001 item 4). A block with a real point at its start keeps it.
        let locatedAt =
            sourcePoints
            |> Seq.filter (fun point -> not (Buk.SourceSyntax.SyntheticOrigin.isSynthetic point.Origin))
            |> Seq.groupBy _.BlockId
            |> Seq.map (fun (blockId, points) -> blockId, points |> Seq.map _.Index |> Seq.min)
            |> dict

        for draft in drafts do
            match blockStatements.TryGetValue draft.Id with
            | true, origin when
                (match locatedAt.TryGetValue draft.Id with
                 | true, first -> first > 0
                 | false, _ -> true)
                && not (sourcePointAt.ContainsKey((draft.Id, 0)))
                ->
                sourcePointAt[(draft.Id, 0)] <- sourcePoints.Count

                sourcePoints.Add
                    { FunctionId = body.FunctionId
                      BlockId = draft.Id
                      Index = 0
                      Origin = origin }
            | _ -> ()

        let function' =
            { FunctionId = body.FunctionId
              StableKey = body.StableKey
              BodyId = body.BodyId
              OwnerTypeId = body.OwnerTypeId
              HasReceiver = body.HasReceiver
              IsCleanup = body.IsCleanup
              UnsafeCallerObligation = body.UnsafeCallerObligation
              Pure = body.Pure
              NoAlloc = body.NoAlloc
              NonBlocking = body.NonBlocking
              Effects = body.Effects
              Blocking = body.Blocking
              CompilerPrimitive = body.CompilerPrimitive
              ConcurrencyPrimitive = body.ConcurrencyPrimitive
              RuntimeHostRoles = Map.tryFind body.FunctionId runtimeHostRoles
              RuntimeLinkRole = body.RuntimeLinkRole
              Execution = body.ActualExecution
              PublishedExecution = body.PublishedExecution
              PublishedPanic = false
              AwaitPlan = []
              ExitSpills = []
              Relations = body.Relations
              AccessSummary = body.AccessSummary
              Parameters =
                body.Parameters
                |> List.map (fun parameter ->
                    { LocalId = parameter.LocalId
                      Role = parameter.Role
                      Mode = parameter.Mode
                      Type = parameter.Type })
              TakeFailureDispositions = body.TakeFailureDispositions
              TakeRetentions = body.TakeRetentions
              ResultType = body.ResultType
              FailureType = body.FailureType
              Blocks =
                drafts
                |> Seq.map (fun (block: BlockDraft) ->
                    ({ Id = block.Id
                       Instructions = block.Instructions |> Seq.toList
                       Terminator = block.Terminator }
                    : MirBlock))
                |> Seq.toList }

        // Keep ends at their real lexical boundary. An exit reached only by paths
        // that skipped a local's activation needs no marker; omitting it changes
        // no storage fact. Use the same settled product that admission consumes.
        let activations =
            (MirFacts.functionStructures () function').StorageActivations.Value

        for draft in drafts do
            for index in draft.Instructions.Count - 1 .. -1 .. 0 do
                match MirInstruction.storageEnd draft.Instructions[index] with
                | Some local when not (activations[(draft.Id, index)].Contains local) -> retractInstruction draft index
                | _ -> ()

        // The complete function in its own local numbering (T4.5).
        let mapping =
            { BoundRewrite.identity with
                Local = LocalNumbering.local numbering }

        let blocks =
            drafts
            |> Seq.map (fun draft ->
                ({ Id = draft.Id
                   Instructions = List.ofSeq draft.Instructions
                   Terminator = draft.Terminator }
                : MirBlock))
            |> Seq.toList

        { function' with Blocks = blocks } |> MirIdentityRename.function' mapping id,
        (sourcePoints |> Seq.toList, MirOperandOrigins.record body.FunctionId blocks operandCalls)

    let lowerWithWork (recorder: MirWorkRecorder) builtins (verifiedHir: VerifiedHir) =
        let hir = Hir.value verifiedHir
        let checkWork = (MirWork.work recorder).Check

        let canonicalDisjointFunctionId = hir.CanonicalDisjointFunctionId

        let panicFunctions, _ = Hir.exitFacts verifiedHir

        // A generic interface method is invoked through a specialized
        // application of its slot; that application is the same method, so it
        // shares the slot's panic classification.
        let panicInterfaceMethods =
            let slots =
                hir.Conformances
                |> List.collect _.MethodBindings
                |> List.choose (fun { Slot = slot; Target = target } ->
                    if panicFunctions.Contains target then Some slot else None)
                |> Set.ofList

            hir.FunctionApplications
            |> List.choose (fun application ->
                if slots.Contains application.TemplateFunctionId then
                    Some application.FunctionId
                else
                    None)
            |> Set.ofList
            |> Set.union slots

        let interfaceMethods =
            hir.Interfaces
            |> List.collect (fun interface' ->
                interface'.Methods
                |> List.map (fun method' -> method'.FunctionId, (interface'.InterfaceId, interface', method')))
            |> Map.ofList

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

        let associatedSlots =
            hir.Interfaces
            |> List.collect (fun interface' ->
                interface'.AssociatedTypes
                |> List.indexed
                |> List.map (fun (index, (slot, _)) -> slot, (interface', index)))
            |> Map.ofList

        let aliasParameters =
            hir.TypeAliases
            |> List.collect (fun alias -> alias.Parameters |> List.map _.TypeId)
            |> Set.ofList

        let fixedArrays =
            hir.FixedArrays |> List.map (fun array -> array.TypeId, array) |> Map.ofList

        let structuralTypes =
            hir.Types
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let rec aliasDependent visiting typeId =
            aliasParameters.Contains typeId
            || (not (Set.contains typeId visiting)
                && (let visiting = Set.add typeId visiting
                    let dependent = aliasDependent visiting

                    (Map.tryFind typeId applications
                     |> Option.exists (fun application -> application.Arguments |> List.exists dependent))
                    || (Map.tryFind typeId fixedArrays
                        |> Option.exists (fun array -> dependent array.ElementTypeId))
                    || (Map.tryFind typeId structuralTypes
                        |> Option.exists (fun definition ->
                            match definition.Kind with
                            | HirTuple elements -> elements |> List.exists dependent
                            | HirCallable contract ->
                                [ yield! contract.ParameterTypes
                                  yield contract.ResultType
                                  yield! contract.FailureType |> Option.toList ]
                                |> List.exists dependent
                            | _ -> false))))

        let fixedArraysByKey =
            hir.FixedArrays
            |> List.map (fun array -> (array.ElementTypeId, array.Length), array.TypeId)
            |> Map.ofList

        let callables =
            hir.Types
            |> List.choose (fun (definition: HirTypeDefinition) ->
                match definition.Kind with
                | HirCallable contract -> Some(definition.TypeId, contract)
                | _ -> None)
            |> Map.ofList

        let callablesByContract =
            callables
            |> Map.toList
            |> List.map (fun (typeId, contract) -> contract, typeId)
            |> Map.ofList

        // A tuple is structural, interned by its elements: substituting a template's
        // `(List[T], i32)` yields the instance's `(List[i32], i32)`, the type its field
        // projections and patterns carry, exactly as an application or a callable.
        let tuples =
            hir.Types
            |> List.choose (fun (definition: HirTypeDefinition) ->
                match definition.Kind with
                | HirTuple elements -> Some(definition.TypeId, elements)
                | _ -> None)
            |> Map.ofList

        let tuplesByElements =
            tuples
            |> Map.toList
            |> List.map (fun (typeId, elements) -> elements, typeId)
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

                    match
                        Map.tryFind typeId callables, Map.tryFind typeId applications, Map.tryFind typeId fixedArrays
                    with
                    | None, None, None when tuples.ContainsKey typeId ->
                        let elements = tuples[typeId] |> List.map value

                        resolved[typeId] <-
                            if elements = tuples[typeId] then
                                typeId
                            else
                                Map.tryFind elements tuplesByElements |> Option.defaultValue typeId
                    | Some contract, _, _ ->
                        let replacement: CallableContract =
                            { contract with
                                ParameterTypes = contract.ParameterTypes |> List.map value
                                ResultType = value contract.ResultType
                                FailureType = contract.FailureType |> Option.map value }

                        resolved[typeId] <-
                            if replacement = contract then
                                typeId
                            else
                                Map.tryFind replacement callablesByContract |> Option.defaultValue typeId
                    | None, None, None -> resolved[typeId] <- typeId
                    | None, None, Some array ->
                        let element = value array.ElementTypeId

                        resolved[typeId] <-
                            if element = array.ElementTypeId then
                                typeId
                            else
                                Map.tryFind (element, array.Length) fixedArraysByKey
                                |> Option.defaultValue typeId
                    | None, Some application, _ ->
                        let arguments = application.Arguments |> List.map value

                        let symbolic =
                            match Map.tryFind application.TemplateTypeId associatedSlots, arguments with
                            | Some(interface', _), subject :: interfaceArguments ->
                                hir.FunctionTemplates
                                |> List.exists (fun functionTemplate ->
                                    functionTemplate.Parameters
                                    |> List.exists (fun parameter -> parameter.TypeId = application.TemplateTypeId)
                                    && functionTemplate.Constraints
                                       |> List.exists (fun constraint' ->
                                           constraint'.Subject = subject
                                           && constraint'.InterfaceId = interface'.InterfaceId
                                           && constraint'.Arguments = interfaceArguments))
                            | _ -> false

                        resolved[typeId] <-
                            if symbolic then
                                applicationsByKey
                                |> Map.tryFind (application.TemplateTypeId, arguments)
                                |> Option.map _.TypeId
                                |> Option.defaultValue typeId
                            elif arguments = application.Arguments then
                                typeId
                            else
                                applicationsByKey
                                |> Map.tryFind (application.TemplateTypeId, arguments)
                                |> Option.map _.TypeId
                                |> Option.defaultValue typeId
                | None when active.Add typeId ->
                    pending.Push(typeId, true)

                    match
                        Map.tryFind typeId callables, Map.tryFind typeId applications, Map.tryFind typeId fixedArrays
                    with
                    | Some contract, _, _ ->
                        [ yield! contract.ParameterTypes
                          yield contract.ResultType
                          yield! contract.FailureType |> Option.toList ]
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, Some application, _ ->
                        application.Arguments
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, None, None when tuples.ContainsKey typeId ->
                        tuples[typeId]
                        |> List.rev
                        |> List.iter (fun dependency -> pending.Push(dependency, false))
                    | None, None, Some array -> pending.Push(array.ElementTypeId, false)
                    | _ -> ()
                | None -> ()

            value root

        let materializedApplications =
            hir.TypeApplications
            |> List.filter (fun application -> not (aliasDependent Set.empty application.TypeId))
            |> List.choose (fun application ->
                templates
                |> Map.tryFind application.TemplateTypeId
                |> Option.map (fun template ->
                    let directSubstitution =
                        List.zip template.Parameters application.Arguments
                        |> List.map (fun (parameter, argument) -> parameter.TypeId, argument)
                        |> Map.ofList

                    let structuralSubstitution =
                        hir.TypeApplications
                        |> List.fold
                            (fun substitution typeApplication ->
                                let replacement = substitute directSubstitution typeApplication.TypeId

                                if replacement = typeApplication.TypeId then
                                    substitution
                                else
                                    Map.add typeApplication.TypeId replacement substitution)
                            directSubstitution

                    let substitution =
                        template.Constraints
                        |> List.fold
                            (fun substitution constraint' ->
                                match
                                    hir.Interfaces
                                    |> List.tryFind (fun interface' ->
                                        interface'.InterfaceId = constraint'.InterfaceId)
                                with
                                | Some interface' ->
                                    let arguments =
                                        substitute directSubstitution constraint'.Subject
                                        :: (constraint'.Arguments |> List.map (substitute directSubstitution))

                                    let genericArguments =
                                        interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId)

                                    interface'.AssociatedTypes
                                    |> List.fold
                                        (fun substitution (slot, _) ->
                                            match applicationsByKey |> Map.tryFind (slot, arguments) with
                                            | None -> substitution
                                            | Some associated ->
                                                let substitution = Map.add slot associated.TypeId substitution

                                                match applicationsByKey |> Map.tryFind (slot, genericArguments) with
                                                | Some generic when generic.TypeId <> associated.TypeId ->
                                                    Map.add generic.TypeId associated.TypeId substitution
                                                | _ -> substitution)
                                        substitution
                                | None -> substitution)
                            structuralSubstitution

                    let fieldIds = application.FieldIds |> Map.ofList
                    let caseIds = application.CaseIds |> Map.ofList

                    let lowerField (field: HirFieldDefinition) =
                        let fieldType = substitute substitution field.Type

                        { field with
                            FieldId = fieldIds[field.FieldId]
                            Type = fieldType }

                    let kind =
                        match template.Definition.Kind with
                        | HirTuple elements -> HirTuple(elements |> List.map (substitute substitution))
                        | HirOpaque payload -> HirOpaque(substitute substitution payload)
                        | HirBox payload -> HirBox(substitute substitution payload)
                        | HirView payload -> HirView(substitute substitution payload)
                        | HirMutView payload -> HirMutView(substitute substitution payload)
                        | HirSpan payload -> HirSpan(substitute substitution payload)
                        | HirMutableSpan payload -> HirMutableSpan(substitute substitution payload)
                        | HirList payload -> HirList(substitute substitution payload)
                        | HirSmallList(payload, storage, capacity) ->
                            HirSmallList(substitute substitution payload, substitute substitution storage, capacity)
                        | HirOwnedArray payload -> HirOwnedArray(substitute substitution payload)
                        | HirShared payload -> HirShared(substitute substitution payload)
                        | HirWeak payload -> HirWeak(substitute substitution payload)
                        | HirAtomic payload -> HirAtomic(substitute substitution payload)
                        | HirRawPointer(pointerKind, payload) ->
                            HirRawPointer(pointerKind, substitute substitution payload)
                        | HirCFunctionPointer(convention, parameters, result) ->
                            HirCFunctionPointer(
                                convention,
                                parameters |> List.map (substitute substitution),
                                substitute substitution result
                            )
                        | HirCallable contract ->
                            HirCallable
                                { contract with
                                    ParameterTypes = contract.ParameterTypes |> List.map (substitute substitution)
                                    ResultType = substitute substitution contract.ResultType
                                    FailureType = contract.FailureType |> Option.map (substitute substitution) }
                        | kind -> kind

                    { template.Definition with
                        TypeId = application.TypeId
                        Kind = kind
                        Fields = template.Definition.Fields |> List.map lowerField
                        Cases =
                            template.Definition.Cases
                            |> List.map (fun case ->
                                { case with
                                    CaseId = caseIds[case.CaseId]
                                    Fields = case.Fields |> List.map lowerField }) }))

        let concreteTypes =
            hir.Types
            |> List.filter (fun definition -> not (aliasDependent Set.empty definition.TypeId))

        let allTypes = concreteTypes @ materializedApplications

        let typeDefinitions =
            allTypes
            |> List.map (fun definition -> definition.TypeId, definition)
            |> Map.ofList

        let viewTypeIds = Seq.append typeDefinitions.Keys fixedArrays.Keys |> Set.ofSeq

        let viewSafeLeaf typeId =
            IntegerConversion.isPrimitiveScalar builtins typeId
            || FloatOperation.isFloat builtins typeId
            || typeId = builtins.Bool
            || typeId = builtins.Unit
            || typeId = builtins.Allocator
            || typeId = builtins.AllocError
            || (FfiBinding.tryScalar builtins typeId |> Option.isSome)

        let viewChildren typeId =
            match Map.tryFind typeId typeDefinitions with
            | None when
                fixedArrays.ContainsKey typeId
                && not (ConstantExtent.isZero fixedArrays[typeId].Length)
                ->
                [ fixedArrays[typeId].ElementTypeId ]
            | None -> []
            | Some { Kind = HirOpaque representation
                     InlineOpaque = false } -> [ representation ]
            | Some definition ->
                definition.Fields @ (definition.Cases |> List.collect _.Fields)
                |> List.map _.Type

        let viewTypes =
            SemanticTypeGraph.typesReaching
                viewTypeIds
                viewChildren
                (seq {
                    for definition in allTypes do
                        if
                            definition.Kind = HirViewStruct
                            || (match definition.Kind with
                                | HirView _
                                | HirMutView _
                                | HirSpan _
                                | HirMutableSpan _ -> true
                                | _ -> false)
                            || (viewChildren definition.TypeId
                                |> List.exists (fun child ->
                                    child = builtins.StringView
                                    || (not (viewSafeLeaf child) && not (viewTypeIds.Contains child))))
                        then
                            yield definition.TypeId
                })

        let carriesView typeId =
            typeId = builtins.StringView
            || (not (viewSafeLeaf typeId)
                && (not (viewTypeIds.Contains typeId) || viewTypes.Contains typeId))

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
            | HirFloatConstant bits ->
                { Kind = MirFloatConstant bits
                  Type = value.Type }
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
            | _ ->
                match Hir.tryScalarConstantTerm (Meta.constantBudget ()) value with
                | Some term ->
                    { Kind = MirScalarConstantRecipe term
                      Type = value.Type }
                | None -> invalidOp "verified associated constant is outside the admitted scalar recipe language"

        // Each lowered body's own local numbering (T4.5), by function.
        let numberings =
            (hir.FunctionTemplates |> List.map _.Body) @ hir.Bodies
            |> List.map (fun body -> body.FunctionId, LocalNumbering.ofBody body)
            |> Map.ofList

        let numberingOf functionId =
            match Map.tryFind functionId numberings with
            | Some numbering -> numbering
            | None -> invalidOp $"function #{FunctionId.value functionId} has no lowered body to number its locals"

        let cleanupFunctions =
            [ yield!
                  hir.Bodies
                  |> List.choose (fun body ->
                      if body.IsCleanup then
                          body.OwnerTypeId |> Option.map (fun owner -> owner, body.FunctionId)
                      else
                          None)
              yield!
                  hir.FunctionTemplates
                  |> List.map _.Body
                  |> List.choose (fun body ->
                      if body.IsCleanup then
                          body.OwnerTypeId |> Option.map (fun owner -> owner, body.FunctionId)
                      else
                          None)
              yield!
                  hir.ImportedFunctions
                  |> List.choose (fun function' ->
                      if function'.IsCleanup then
                          function'.OwnerTypeId |> Option.map (fun owner -> owner, function'.FunctionId)
                      else
                          None) ]
            |> Map.ofList

        let typeParameters =
            Set.ofList
                [ yield!
                      hir.FunctionTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId)
                  yield!
                      hir.TypeTemplates
                      |> List.collect (fun template -> template.Parameters |> List.map _.TypeId) ]

        // Self and interface parameters stay generic inside default method bodies.
        let interfaceParameters =
            hir.Interfaces
            |> List.collect (fun interface' -> interface'.SelfTypeId :: (interface'.Parameters |> List.map _.TypeId))
            |> Set.ofList

        // A Look parameter of a type parameter may be instantiated with an aggregate
        // that the specialized call receives by address, so lending counts it (OD1).
        let lendCapable typeId =
            HirTypeDefinition.borrowCapable typeDefinitions fixedArrays typeId
            || typeParameters.Contains typeId
            || interfaceParameters.Contains typeId

        let signaturePassing hasReceiver modes types relations =
            MirParameterPassing.ofSignature lendCapable hasReceiver modes types relations

        let templatesByFunction =
            hir.FunctionTemplates
            |> List.map (fun template -> template.Body.FunctionId, template)
            |> Map.ofList

        // A call's passing is final only when its callee's contract is: a stated body or
        // template, or an import. A local body or template without stated relations, and
        // every application (its contract is its template's at its substitution, P3c), is
        // inferred after lowering (the summary scheduler), so its call sites lend each
        // lend-capable Look argument as generic call sites do; the ABI and codegen read the
        // final contract and materialize the kept place (decision BA6, P2).
        let bodyPassing (body: HirBody) =
            let modes = body.Parameters |> List.map _.Mode
            let types = body.Parameters |> List.map _.Type

            if (RelationDescriptor.relations body.Relations).IsEmpty then
                MirParameterPassing.undetermined lendCapable modes types
            else
                signaturePassing body.HasReceiver modes types body.Relations

        let functionPassing =
            [ for body in hir.Bodies do
                  yield body.FunctionId, bodyPassing body
              for template in hir.FunctionTemplates do
                  yield template.Body.FunctionId, bodyPassing template.Body
              for application in hir.FunctionApplications do
                  match Map.tryFind application.TemplateFunctionId templatesByFunction with
                  | Some template ->
                      // The application's own parameter types: a bare `T` lends as the
                      // type it is instantiated with.
                      let substitution =
                          Seq.zip (template.Parameters |> List.map _.TypeId) application.Arguments
                          |> Map.ofSeq

                      yield
                          application.FunctionId,
                          MirParameterPassing.undetermined
                              lendCapable
                              (template.Body.Parameters |> List.map _.Mode)
                              (template.Body.Parameters
                               |> List.map (fun parameter ->
                                   Map.tryFind parameter.Type substitution |> Option.defaultValue parameter.Type))
                  | None -> ()
              for imported in hir.ImportedFunctions do
                  yield
                      imported.FunctionId,
                      signaturePassing
                          imported.HasReceiver
                          imported.ParameterModes
                          imported.ParameterTypes
                          (if imported.Ffi.IsSome then
                               RelationDescriptor.independent
                           else
                               imported.Relations) ]
            |> Map.ofList

        let unresolvedTypes =
            Set.union
                typeParameters
                (hir.TypeApplications
                 |> List.filter (fun application -> not application.Concrete)
                 |> List.map _.TypeId
                 |> Set.ofList)

        let copyBound = Hir.copyBoundTypes hir
        let neverType = Map.tryFind NeverType hir.AuthenticatedTypes

        let exactCleanupOwners =
            Set.ofList (
                (hir.Bodies |> List.filter _.IsCleanup |> List.choose _.OwnerTypeId)
                @ (hir.FunctionTemplates
                   |> List.map _.Body
                   |> List.filter _.IsCleanup
                   |> List.choose _.OwnerTypeId)
                @ (hir.ImportedFunctions |> List.filter _.IsCleanup |> List.choose _.OwnerTypeId)
            )

        let runtimeHostRoles = HirPrimitiveAuthority.runtimeHosts hir.PrimitiveAuthority

        let families = (MirWork.work recorder).Families

        let catalog =
            if families.Retained then
                Some(lazy (HirIdentityCatalog.prepareHirWithMembers builtins hir allTypes))
            else
                None

        // Complete actual lowering reads, prepared only for retained products.
        let environment =
            if families.Retained then
                Some(
                    lazy
                        { UnresolvedTypes = Set.toList unresolvedTypes
                          CopyBound = copyBound
                          Builtins =
                            BuiltinTypeIdentity.all
                            |> List.map (fun (identity, _) -> identity, BuiltinTypes.id builtins identity)
                          NeverType = neverType
                          StableTypeKeys = Map.toList hir.StableTypeKeys
                          FixedArrays = Map.toList fixedArrays
                          Types = Map.toList typeDefinitions
                          Applications = Map.toList applications
                          ApplicationsByKey = Map.toList applicationsByKey
                          Fields = Map.toList fieldDefinitions
                          Cases = Map.toList cases
                          ExactCleanupOwners = Set.toList exactCleanupOwners
                          CleanupFunctions = Map.toList cleanupFunctions
                          TypeParameters = Set.toList typeParameters
                          InterfaceParameters = Set.toList interfaceParameters
                          FunctionPassing = Map.toList functionPassing
                          PanicFunctions = Set.toList panicFunctions
                          PanicInterfaceMethods = Set.toList panicInterfaceMethods
                          InterfaceMethods =
                            interfaceMethods
                            |> Map.toList
                            |> List.map (fun (identity, (interfaceId, interface', method')) ->
                                identity,
                                (interfaceId,
                                 { Self = interface'.SelfTypeId
                                   Parameters = interface'.Parameters |> List.map _.TypeId
                                   FailureConversion = interface'.FailureConversion
                                   HasReceiver = method'.HasReceiver
                                   Modes = method'.ParameterModes
                                   Types = method'.ParameterTypes
                                   Relations = method'.Relations }))
                          ViewTypeIds = Set.toList viewTypeIds
                          ViewTypes = Set.toList viewTypes
                          RuntimeHostRoles = Map.toList runtimeHostRoles }
                )
            else
                None

        // The environment is body-independent: it is walked and fingerprinted once per
        // lowering, and each body input binds its fingerprint (HirIdentityCatalog.captureWithin).
        let sharedEnvironment =
            match catalog, environment with
            | Some catalog, Some environment ->
                Some(
                    lazy
                        (families.Count "mir-lowered-environment-captures"
                         HirIdentityCatalog.captureShared catalog.Value rewriteEnvironment environment.Value)
                )
            | _ -> None

        let failureCatalog = SemanticTypeCatalog.create [] [] []

        for KeyValue(identity, key) in hir.StableTypeKeys do
            SemanticTypeCatalog.registerStableTypeKey
                failureCatalog
                identity
                (StableKey.create key |> Result.defaultWith invalidOp)

        for KeyValue(identity, definition) in typeDefinitions do
            match definition.Kind with
            | HirFailureSet members -> SemanticTypeCatalog.registerFailureSetIdentity failureCatalog identity members
            | _ -> ()

        let lowerBodyFresh (body: HirBody) =
            lowerFunction
                checkWork
                (numberingOf body.FunctionId)
                unresolvedTypes
                copyBound
                builtins
                (fun typeId -> neverType = Some typeId)
                failureCatalog
                fixedArrays
                typeDefinitions
                applications
                applicationsByKey
                fieldDefinitions
                cases
                exactCleanupOwners
                cleanupFunctions
                lendCapable
                functionPassing
                panicFunctions
                panicInterfaceMethods
                interfaceMethods
                carriesView
                runtimeHostRoles
                body

        let unit =
            if families.Retained then
                hir.IdentityPackage + "@" + (MirWork.work recorder).Unit
            else
                ""

        // Preparation is retained-only. The normalized body/read projection binds actual
        // reference meaning and the full HIR-local -> MIR-number relation. Current resolves
        // every output reference and validates declarations before Query replays any work.
        let lowerBody (body: HirBody) =
            let fresh () =
                families.Count "functions-lowered"
                lowerBodyFresh body

            MirWork.segment recorder (FunctionWork body.StableKey) (fun () ->
                match catalog, environment, sharedEnvironment with
                | Some catalog, Some environment, Some sharedEnvironment ->
                    let catalog = catalog.Value

                    // The complete input: normalized raw HIR, the full LocalNumbering relation and
                    // the complete environment, with stable reference meaning. The joint form binds
                    // the once-captured environment by fingerprint (one walk and hash per lowering,
                    // INT-2); a body naming a reference the environment lacks captures body and
                    // environment together.
                    let preparation =
                        HirIdentityCatalog.hirScope catalog body
                        |> Result.bind (fun scope ->
                            let numbering =
                                (numberingOf body.FunctionId).Ranks
                                |> Map.toList
                                |> List.map (fun (local, rank) -> local, LocalId.value rank)

                            let numbered mapping =
                                List.map (fun (local, rank) -> (mapping: IdentityMapping).Local local, rank)

                            let together () =
                                families.Count "mir-lowered-environment-captures"

                                let walk mapping (body, numbering, environment) =
                                    HirIdentityRewrite.body mapping body,
                                    numbered mapping numbering,
                                    rewriteEnvironment mapping environment

                                HirIdentityCatalog.capture scope walk (body, numbering, environment.Value)
                                |> Result.map (fun (normalized, references) ->
                                    StructuralFingerprint.ofValue (
                                        "buk.mir.lowered.input.v1",
                                        normalized,
                                        HirIdentityCatalog.referenceFingerprint references
                                    ))

                            match sharedEnvironment.Value with
                            | Ok shared ->
                                let walk mapping (body, numbering) =
                                    HirIdentityRewrite.body mapping body, numbered mapping numbering

                                HirIdentityCatalog.captureWithin shared scope walk (body, numbering)
                                |> Result.bind (function
                                    | Some(normalized, references) ->
                                        Ok(
                                            StructuralFingerprint.ofValue (
                                                "buk.mir.lowered.input.joint.v1",
                                                normalized,
                                                references
                                            )
                                        )
                                    | None -> together ())
                            // The environment names no local, cleanup or range, so its own
                            // refusal is the refusal of every joint capture.
                            | Error refusal -> Error refusal)

                    match preparation with
                    | Error _ ->
                        families.Count "mir-lowered-refused"
                        fresh ()
                    | Ok input ->
                        let cleanups = ResizeArray<CleanupId * IdentityCleanupDeclaration>()

                        let declarations =
                            { Local = fun _ _ -> ()
                              Cleanup = fun identity role -> cleanups.Add(identity, role) }

                        HirIdentityRewrite.bodyWithDeclarations (Some declarations) BoundRewrite.identity body
                        |> ignore

                        let scope locals =
                            HirIdentityCatalog.bodyScope catalog body.FunctionId body.BodyId locals cleanups

                        let restore product =
                            match product with
                            | FreshLoweredBody _ -> Error HirIdentityCatalog.UnsupportedOwner
                            | RetainedLoweredBody(previous, locals, blocks, references, normalized, _) when
                                previous = input
                                ->
                                scope locals
                                |> Result.bind (fun scope ->
                                    HirIdentityCatalog.recommit scope rewriteLowered normalized references)
                                |> Result.bind (fun ((function', (points, _)) as value) ->
                                    match outputDeclarations function' points with
                                    | Some(currentLocals, currentBlocks) when
                                        currentLocals = locals && currentBlocks = blocks
                                        ->
                                        Ok value
                                    | _ -> Error HirIdentityCatalog.UnsupportedOwner)
                            | RetainedLoweredBody _ -> Error HirIdentityCatalog.UnsupportedOwner

                        let compute () =
                            let ((function', (points, _)) as value) = fresh ()

                            let captured =
                                match outputDeclarations function' points with
                                | None -> Error HirIdentityCatalog.UnsupportedOwner
                                | Some(locals, blocks) ->
                                    scope locals
                                    |> Result.bind (fun scope -> HirIdentityCatalog.capture scope rewriteLowered value)
                                    |> Result.bind (fun (normalized, references) ->
                                        let fingerprint =
                                            StructuralFingerprint.ofValue (
                                                "buk.mir.lowered.output.v1",
                                                normalized,
                                                HirIdentityCatalog.referenceFingerprint references,
                                                locals,
                                                blocks,
                                                MirFacts.sharingDigest [ fst normalized ]
                                            )

                                        let product =
                                            RetainedLoweredBody(
                                                input,
                                                locals,
                                                blocks,
                                                references,
                                                normalized,
                                                fingerprint
                                            )

                                        restore product |> Result.map (fun _ -> product))

                            match captured with
                            | Ok product -> product
                            | Error _ ->
                                families.Count "mir-lowered-refused"
                                families.MarkTransient()
                                FreshLoweredBody value

                        let product =
                            families.Product(
                                (fun () ->
                                    "MirLowered:"
                                    + unit
                                    + "/"
                                    + FunctionKeys.digest body.StableKey
                                    + "@"
                                    + ContentHash.value input),
                                compute,
                                (function
                                | RetainedLoweredBody(_, _, _, _, _, fingerprint) -> fingerprint
                                | FreshLoweredBody value -> StructuralFingerprint.ofValue value),
                                current = (restore >> Result.isOk)
                            )

                        match product with
                        | FreshLoweredBody value -> value
                        | RetainedLoweredBody _ ->
                            restore product
                            |> Result.defaultWith (fun _ ->
                                invalidOp "validated MirLowered product lost its current identity owner")
                | _ -> fresh ())

        let loweredTemplates =
            hir.FunctionTemplates
            |> List.map (fun template -> template, lowerBody template.Body)

        let loweredBodies = hir.Bodies |> List.map (fun body -> body, lowerBody body)

        let loweredFunctions =
            (loweredTemplates |> List.map (fun (_, (function', _)) -> function'))
            @ (loweredBodies |> List.map (fun (_, (function', _)) -> function'))

        let cleanupFunctionIds = cleanupFunctions |> Map.values |> Set.ofSeq

        let cleanupContracts =
            [ yield!
                  loweredFunctions
                  |> List.map (fun function' ->
                      function'.FunctionId, (function'.Pure, function'.NoAlloc, function'.Effects, function'.Blocking))
              yield!
                  hir.ImportedFunctions
                  |> List.map (fun function' ->
                      function'.FunctionId, (function'.Pure, function'.NoAlloc, function'.Effects, function'.Blocking)) ]
            |> Map.ofList

        let generatedCleanupTargets (function': MirFunction) =
            let rec valueTargets (value: MirValue) =
                let own =
                    match value.Kind with
                    | MirCall(target, _) when cleanupFunctionIds.Contains target -> [ target ]
                    | _ -> []

                own @ (MirValue.children value |> List.collect valueTargets)

            function'.Blocks
            |> List.collect (fun block ->
                block.Instructions
                |> List.collect (function
                    | MirEvaluate value -> valueTargets value
                    | _ -> []))
            |> Set.ofList

        let addGeneratedCleanupContracts (function': MirFunction) =
            let contracts =
                generatedCleanupTargets function'
                |> Set.toList
                |> List.choose (fun target -> Map.tryFind target cleanupContracts)

            if contracts.IsEmpty then
                function'
            else
                let effects =
                    contracts
                    |> List.fold
                        (fun facts (_, _, domains, blocking) ->
                            { Domains = Set.union facts.Domains domains
                              Blocking = BlockingPolicy.join facts.Blocking blocking })
                        EffectFacts.none

                { function' with
                    Pure = function'.Pure && (contracts |> List.forall (fun (isPure, _, _, _) -> isPure))
                    NoAlloc =
                        function'.NoAlloc
                        && (contracts |> List.forall (fun (_, noAlloc, _, _) -> noAlloc))
                    NonBlocking = function'.NonBlocking && effects.Blocking = NonBlocking
                    Effects = Set.union function'.Effects effects.Domains
                    Blocking = BlockingPolicy.join function'.Blocking effects.Blocking }

        let loweredTemplates =
            loweredTemplates
            |> List.map (fun (template, (function', points)) ->
                template, (addGeneratedCleanupContracts function', points))

        // A library publishes each non-generic function's HIR exit fact as its MayPanic, and its
        // consumers call that exit (A27). The function keeps that Panic exit even where MIR
        // proves the body cannot panic, so the library's ABI is the contract it publishes.
        let publishesExits = not (Hir.requiresExecutableEntry verifiedHir)

        let loweredBodies =
            loweredBodies
            |> List.map (fun (body, (function', points)) ->
                let function' = addGeneratedCleanupContracts function'

                body,
                ({ function' with
                    PublishedPanic = publishesExits && panicFunctions.Contains function'.FunctionId },
                 points))

        // A HIR local of a lowered body in that body's own numbering (T4.5).
        let hirLocal functionId local =
            LocalNumbering.local (numberingOf functionId) local

        let templateSnapshots =
            loweredTemplates
            |> List.map (fun (template, (function', _)) ->
                let existing =
                    Hir.bodyLocals template.Body
                    |> List.map (hirLocal template.Body.FunctionId)
                    |> Set.ofList

                let snapshots =
                    function'.Blocks
                    |> List.collect _.Instructions
                    |> List.choose (function
                        | MirDeclareLocal(local, _, _) when not (existing.Contains local) -> Some local
                        | _ -> None)

                function'.FunctionId, snapshots)
            |> Map.ofList

        // Every source-declared local, including those of value blocks.
        let rec localOrigins functionId statement =
            let own =
                match statement with
                | HirLocalDeclaration(local, _, _, origin)
                | HirUse(_, local, _, _, origin) ->
                    [ { FunctionId = functionId
                        LocalId = local
                        Origin = origin } ]
                | _ -> []

            own
            @ (HirExpression.statementParts statement |> List.collect (partOrigins functionId))

        and partOrigins functionId part =
            match part with
            | HirPart.Statement statement -> localOrigins functionId statement
            | HirPart.Expression expression -> HirExpression.parts expression |> List.collect (partOrigins functionId)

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
            |> List.map (fun (functionId, local) -> functionId, hirLocal functionId local)

        let sourcePatternLocals =
            ((hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies)
            |> List.collect (fun body -> Hir.bodyPatternLocals body |> List.map (fun local -> body.FunctionId, local))
            |> List.distinct
            |> List.map (fun (functionId, local) -> functionId, hirLocal functionId local)

        let unsafeCalls =
            (hir.FunctionTemplates |> List.map (fun template -> template.Body)) @ hir.Bodies
            |> List.collect (fun body -> body.UnsafeCalls |> List.map (fun site -> body.FunctionId, site))

        let rawSourcePoints =
            (loweredTemplates |> List.collect (fun (_, (_, (points, _))) -> points))
            @ (loweredBodies |> List.collect (fun (_, (_, (points, _))) -> points))

        let operandOrigins =
            (loweredTemplates |> List.collect (fun (_, (_, (_, operands))) -> operands))
            @ (loweredBodies |> List.collect (fun (_, (_, (_, operands))) -> operands))

        let unsafeEvidenceInValue (value: MirValue) =
            let pending = Stack<MirValue>()
            let evidence = ResizeArray<UnsafeReconstructionEvidence>()
            pending.Push value

            while pending.Count > 0 do
                let current = pending.Pop()

                match current.Kind with
                | MirUnary((MirViewFromRaw item | MirMutViewFromRaw item), _)
                | MirBinary(_, (MirSpanFromRaw item | MirMutableSpanFromRaw item), _) -> evidence.Add item
                | _ -> ()

                MirValue.children current |> List.iter pending.Push

            evidence |> Seq.toList

        let expectedUnsafeOrigins =
            unsafeCalls
            |> List.groupBy (fun (functionId, site) -> functionId, site.Target)
            |> List.map (fun (key, sites) ->
                key,
                ResizeArray(
                    sites
                    |> List.map (fun (_, site) -> site.Origin)
                    |> List.sortBy (fun origin -> origin.Start, origin.Length)
                ))
            |> Map.ofList

        let sourcePointOrigins =
            rawSourcePoints
            |> List.groupBy (fun point -> point.FunctionId, point.BlockId, point.Index)
            |> Map.ofList

        let containsOrigin outer inner =
            int64 outer.Start <= int64 inner.Start
            && int64 inner.Start + int64 inner.Length <= int64 outer.Start + int64 outer.Length

        let unsafeTargetsInValue (root: MirValue) =
            let pending = Stack<MirValue>()
            let targets = ResizeArray<HirUnsafeCallTarget>()
            pending.Push root

            while pending.Count > 0 do
                let value = pending.Pop()

                match value.Kind with
                | MirFunctionAddress target
                | MirCall(target, _) -> targets.Add(HirUnsafeFunction target)
                | MirCallableCall(callable, _) -> targets.Add(HirUnsafeCallable callable.Type)
                | _ -> ()

                MirValue.children value |> List.iter pending.Push

            targets |> Seq.toList

        let unsafeTargetsInTerminator terminator =
            [ match terminator with
              | Some(MirInvoke(target, _, _, _))
              | Some(MirInvokeNoPanic(target, _, _))
              | Some(MirInvokePanic(target, _, _, _))
              | Some(MirInvokeFailurePanic(target, _, _, _, _)) -> yield HirUnsafeFunction target
              | Some(MirCallableInvoke(callable, _, _, _, _)) -> yield HirUnsafeCallable callable.Type
              | _ -> ()
              yield! MirTerminator.blockValues terminator |> List.collect unsafeTargetsInValue ]

        let authenticatedSourcePoints = ResizeArray<MirSourcePoint>(rawSourcePoints)

        let authenticatedSourcePointSet = HashSet<MirSourcePoint>(rawSourcePoints)

        let authenticateLocation functionId blockId index target =
            match
                Map.tryFind (functionId, target) expectedUnsafeOrigins,
                Map.tryFind (functionId, blockId, index) sourcePointOrigins
            with
            | Some origins, points ->
                (points
                 |> Option.bind (fun points ->
                     origins
                     |> Seq.tryFindIndex (fun origin ->
                         points
                         |> List.exists (fun point ->
                             containsOrigin point.Origin origin || containsOrigin origin point.Origin)))
                 |> Option.orElseWith (fun () -> if origins.Count > 0 then Some 0 else None))
                |> Option.iter (fun originIndex ->
                    let origin = origins[originIndex]
                    origins.RemoveAt originIndex

                    let point =
                        { FunctionId = functionId
                          BlockId = blockId
                          Index = index
                          Origin = origin }

                    if authenticatedSourcePointSet.Add point then
                        authenticatedSourcePoints.Add point)
            | _ -> ()

        let loweredFunctions =
            (loweredTemplates |> List.map (fun (_, (function', _)) -> function'))
            @ (loweredBodies |> List.map (fun (_, (function', _)) -> function'))

        for function' in loweredFunctions do
            for block in function'.Blocks do
                block.Instructions
                |> List.iteri (fun index instruction ->
                    MirInstruction.values instruction
                    |> List.collect unsafeTargetsInValue
                    |> List.iter (authenticateLocation function'.FunctionId block.Id index))

                unsafeTargetsInTerminator block.Terminator
                |> List.iter (authenticateLocation function'.FunctionId block.Id block.Instructions.Length)

        // An unsafe call that no path reaches (after a `return`) is not lowered, so no MIR
        // target authenticates its site and the MIR records no such call (ERA1 K48; the
        // binder still required its unsafe block).
        let unloweredUnsafeSites =
            expectedUnsafeOrigins
            |> Map.toSeq
            |> Seq.collect (fun ((functionId, target), origins) ->
                origins |> Seq.map (fun origin -> functionId, target, origin))
            |> Set.ofSeq

        let unsafeCalls =
            unsafeCalls
            |> List.filter (fun (functionId, site) ->
                not (unloweredUnsafeSites.Contains(functionId, site.Target, site.Origin)))

        let unsafeEvidence =
            (loweredTemplates |> List.map (fun (_, (function', _)) -> function'))
            @ (loweredBodies |> List.map (fun (_, (function', _)) -> function'))
            |> List.collect (fun function' ->
                function'.Blocks
                |> List.collect (fun block ->
                    [ yield!
                          block.Instructions
                          |> List.indexed
                          |> List.collect (fun (index, instruction) ->
                              MirInstruction.values instruction
                              |> List.collect unsafeEvidenceInValue
                              |> List.map (fun evidence -> function'.FunctionId, block.Id, index, evidence))
                      yield!
                          MirTerminator.blockValues block.Terminator
                          |> List.collect unsafeEvidenceInValue
                          |> List.map (fun evidence ->
                              function'.FunctionId, block.Id, block.Instructions.Length, evidence) ]))

        for functionId, blockId, index, evidence in unsafeEvidence do
            let point =
                { FunctionId = functionId
                  BlockId = blockId
                  Index = index
                  Origin = UnsafeSiteId.range evidence.Site }

            if authenticatedSourcePointSet.Add point then
                authenticatedSourcePoints.Add point

        let sourcePoints = List.ofSeq authenticatedSourcePoints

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
                @ (body.Statements |> List.collect (localOrigins body.FunctionId))
                @ (Hir.bodyPatternOrigins body
                   |> List.map (fun (local, origin) ->
                       { FunctionId = body.FunctionId
                         LocalId = local
                         Origin = origin })))
            |> List.map (fun origin ->
                { origin with
                    LocalId = hirLocal origin.FunctionId origin.LocalId })

        // An application's template-to-copy rows: each template local in the template's own
        // numbering, each copy in the application's (T4.5): its HIR copies ranked in ascending
        // HIR id, then the copies of the template's snapshot locals in order.
        let applicationLocalIds templateFunctionId (rows: (LocalId * LocalId) list) =
            let copies = LocalNumbering.applicationCopies (rows |> List.map snd)

            let snapshots =
                Map.tryFind templateFunctionId templateSnapshots |> Option.defaultValue []

            (rows
             |> List.map (fun (source, copy) -> hirLocal templateFunctionId source, Map.find copy copies))
            @ (snapshots
               |> List.mapi (fun index local -> local, LocalId.create (copies.Count + index + 1)))

        // Each application is completed by its stable key once the program's type catalog exists.
        let applicationDrafts: (HirFunctionApplication * (FunctionKey -> MirFunctionApplication)) list =
            hir.FunctionApplications
            |> List.map (fun application ->
                let localIds =
                    applicationLocalIds application.TemplateFunctionId application.LocalIds

                application,
                fun stableKey ->
                    { FunctionId = application.FunctionId
                      StableKey = stableKey
                      BodyId = application.BodyId
                      TemplateFunctionId = application.TemplateFunctionId
                      ConcurrencyPrimitive = application.ConcurrencyPrimitive
                      Effects = application.Effects
                      Blocking = application.Blocking
                      Arguments = application.Arguments
                      GenerativeDomain = application.GenerativeDomain
                      LocalIds = localIds
                      InstantiationOrigin = application.InstantiationOrigin
                      Concrete = application.Concrete
                      Relations = application.Relations })

        let lowered =
            { Context = hir.Context
              SourceCoordinates = hir.SourceCoordinates
              Phase = SemanticGeneric
              ModuleName = hir.ModuleName
              IdentityPackage = hir.IdentityPackage
              StableTypeKeys = hir.StableTypeKeys
              StableInterfaceKeys = hir.StableInterfaceKeys
              StableFunctionKeys = hir.StableFunctionKeys
              AuthenticatedTypes = hir.AuthenticatedTypes
              AuthenticatedProtocols = hir.AuthenticatedProtocols
              OptionRoles = HirPrimitiveAuthority.options hir.PrimitiveAuthority
              MainFunctionId = hir.MainFunctionId
              CExports = hir.CExports
              RequireExecutableEntry = Hir.requiresExecutableEntry verifiedHir
              Types =
                concreteTypes
                |> List.map (fun definition ->
                    { TypeId = definition.TypeId
                      Name = definition.Name
                      Representation = definition.Representation
                      Sealed = definition.Sealed
                      InlineOpaque = definition.InlineOpaque
                      ModuleOwned = definition.ModuleOwned
                      MoveOnlyRoot = definition.MoveOnlyRoot
                      MustDropRoot = definition.MustDropRoot
                      NoSendRoot = definition.NoSendRoot
                      NoSuspendRoot = definition.NoSuspendRoot
                      EmptyCaseUpdateEligible = definition.EmptyCaseUpdateEligible
                      Kind =
                        match definition.Kind with
                        | HirStruct -> MirStruct
                        | HirViewStruct -> MirViewStruct
                        | HirTuple elements -> MirTuple elements
                        | HirEnum -> MirEnum
                        | HirFlagsEnum -> MirFlagsEnum
                        | HirUnion -> MirUnion
                        | HirFailureSet members -> MirFailureSet members
                        | HirOpaque representation -> MirOpaque representation
                        | HirErasedInterface interfaceId -> MirErasedInterface interfaceId
                        | HirBox payload -> MirBox payload
                        | HirView payload -> MirView payload
                        | HirMutView payload -> MirMutView payload
                        | HirSpan payload -> MirSpan payload
                        | HirMutableSpan payload -> MirMutableSpan payload
                        | HirList payload -> MirList payload
                        | HirSmallList(payload, storage, capacity) -> MirSmallList(payload, storage, capacity)
                        | HirSmallListIterator owner -> MirSmallListIterator owner
                        | HirOwnedArray payload -> MirOwnedArray payload
                        | HirShared payload -> MirShared payload
                        | HirWeak payload -> MirWeak payload
                        | HirAtomic payload -> MirAtomic payload
                        | HirRawPointer(kind, payload) -> MirRawPointer(kind, payload)
                        | HirCFunctionPointer(convention, parameters, result) ->
                            MirCFunctionPointer(convention, parameters, result)
                        | HirCallable contract -> MirCallable contract
                      Fields = definition.Fields |> List.map lowerField
                      Cases =
                        definition.Cases
                        |> List.map (fun case ->
                            { CaseId = case.CaseId
                              Name = case.Name
                              Fields = case.Fields |> List.map lowerField
                              DiscriminantBits = case.DiscriminantBits
                              FlagsRole = case.FlagsRole })
                      FiniteScalar = definition.FiniteScalar })
              TypeTemplates =
                hir.TypeTemplates
                |> List.map (fun template ->
                    { Definition =
                        { TypeId = template.Definition.TypeId
                          Name = template.Definition.Name
                          Representation = template.Definition.Representation
                          Sealed = template.Definition.Sealed
                          InlineOpaque = template.Definition.InlineOpaque
                          ModuleOwned = template.Definition.ModuleOwned
                          MoveOnlyRoot = template.Definition.MoveOnlyRoot
                          MustDropRoot = template.Definition.MustDropRoot
                          NoSendRoot = template.Definition.NoSendRoot
                          NoSuspendRoot = template.Definition.NoSuspendRoot
                          EmptyCaseUpdateEligible = template.Definition.EmptyCaseUpdateEligible
                          Kind =
                            match template.Definition.Kind with
                            | HirStruct -> MirStruct
                            | HirViewStruct -> MirViewStruct
                            | HirTuple elements -> MirTuple elements
                            | HirEnum -> MirEnum
                            | HirFlagsEnum -> MirFlagsEnum
                            | HirUnion -> MirUnion
                            | HirFailureSet members -> MirFailureSet members
                            | HirOpaque representation -> MirOpaque representation
                            | HirErasedInterface interfaceId -> MirErasedInterface interfaceId
                            | HirBox payload -> MirBox payload
                            | HirView payload -> MirView payload
                            | HirMutView payload -> MirMutView payload
                            | HirSpan payload -> MirSpan payload
                            | HirMutableSpan payload -> MirMutableSpan payload
                            | HirList payload -> MirList payload
                            | HirSmallList(payload, storage, capacity) -> MirSmallList(payload, storage, capacity)
                            | HirSmallListIterator owner -> MirSmallListIterator owner
                            | HirOwnedArray payload -> MirOwnedArray payload
                            | HirShared payload -> MirShared payload
                            | HirWeak payload -> MirWeak payload
                            | HirAtomic payload -> MirAtomic payload
                            | HirRawPointer(kind, payload) -> MirRawPointer(kind, payload)
                            | HirCFunctionPointer(convention, parameters, result) ->
                                MirCFunctionPointer(convention, parameters, result)
                            | HirCallable contract -> MirCallable contract
                          Fields = template.Definition.Fields |> List.map lowerField
                          Cases =
                            template.Definition.Cases
                            |> List.map (fun case ->
                                { CaseId = case.CaseId
                                  Name = case.Name
                                  Fields = case.Fields |> List.map lowerField
                                  DiscriminantBits = case.DiscriminantBits
                                  FlagsRole = case.FlagsRole })
                          FiniteScalar = template.Definition.FiniteScalar }
                      Parameters =
                        template.Parameters
                        |> List.map (fun parameter ->
                            { TypeId = parameter.TypeId
                              Kind = parameter.Kind })
                      Constraints =
                        template.Constraints
                        |> List.map (fun constraint' ->
                            { Subject = constraint'.Subject
                              InterfaceId = constraint'.InterfaceId
                              Arguments = constraint'.Arguments }) })
              TypeApplications =
                hir.TypeApplications
                |> List.filter (fun application -> not (aliasDependent Set.empty application.TypeId))
                |> List.map (fun application ->
                    { TypeId = application.TypeId
                      TemplateTypeId = application.TemplateTypeId
                      Arguments = application.Arguments
                      FieldIds = application.FieldIds
                      CaseIds = application.CaseIds
                      Concrete = application.Concrete })
              TypeConstructors =
                hir.TypeConstructors
                |> List.map (fun constructor ->
                    { TypeId = constructor.TypeId
                      TemplateTypeId = constructor.TemplateTypeId
                      Arguments = constructor.Arguments })
              FixedArrays =
                hir.FixedArrays
                |> List.filter (fun array -> not (aliasDependent Set.empty array.ElementTypeId))
                |> List.map (fun array ->
                    { TypeId = array.TypeId
                      ElementTypeId = array.ElementTypeId
                      Length = array.Length })
              ConstantArguments = hir.ConstantArguments
              FunctionTemplates =
                loweredTemplates
                |> List.map (fun (template, (function', _)) ->
                    { Function = function'
                      Parameters =
                        template.Parameters
                        |> List.map (fun parameter ->
                            { TypeId = parameter.TypeId
                              Kind = parameter.Kind })
                      GenerativeParameter = template.GenerativeParameter
                      Constraints = template.Constraints })
              FunctionApplications = []
              ApplicationLocals = []
              ImportedFunctionTemplateIds =
                Set.union
                    (HirPrimitiveAuthority.importedFunctionTemplates hir.PrimitiveAuthority
                     |> Map.keys
                     |> Set.ofSeq)
                    (hir.ImportedFunctionTemplates |> List.map _.FunctionId |> Set.ofList)
                |> Set.union hir.ImportedFunctionTemplateBodyIds
              OpaqueAccessRows =
                let accessRows: Map<FunctionId, MirOpaqueAccess> =
                    HirPrimitiveAuthority.opaqueAccessRows hir.PrimitiveAuthority
                    |> Map.map (fun _ access ->
                        { Construction = access.Construction
                          Fields = access.Fields
                          Operations = access.Operations })

                hir.FunctionApplications
                |> List.fold
                    (fun rows application ->
                        Map.tryFind application.TemplateFunctionId rows
                        |> Option.map (fun access -> Map.add application.FunctionId access rows)
                        |> Option.defaultValue rows)
                    accessRows
              ImportedFunctions =
                hir.ImportedFunctions
                |> List.map (fun imported ->
                    { FunctionId = imported.FunctionId
                      Name = imported.Name
                      LinkName = imported.LinkName
                      Ffi = imported.Ffi
                      UnsafeCallerObligation = imported.UnsafeCallerObligation
                      OwnerTypeId = imported.OwnerTypeId
                      ConcurrencyPrimitive = imported.ConcurrencyPrimitive
                      RuntimeLinkRole = imported.RuntimeLinkRole
                      IsCleanup = imported.IsCleanup
                      HasReceiver = imported.HasReceiver
                      ParameterRoles = imported.ParameterRoles
                      ParameterModes = imported.ParameterModes
                      ParameterTypes = imported.ParameterTypes
                      TakeFailureDispositions = imported.TakeFailureDispositions
                      TakeRetentions = imported.TakeRetentions
                      ResultType = imported.ResultType
                      FailureType = imported.FailureType
                      Pure = imported.Pure
                      NoAlloc = imported.NoAlloc
                      NonBlocking = imported.NonBlocking
                      Effects = imported.Effects
                      Blocking = imported.Blocking
                      MayPanic = imported.MayPanic
                      MayTrap = imported.MayTrap
                      Execution = imported.ActualExecution
                      AsyncAbiDigest = imported.AsyncAbiDigest
                      Relations = imported.Relations
                      AccessSummary = imported.AccessSummary
                      OpaqueAccess =
                        imported.OpaqueAccess
                        |> Option.map (fun access ->
                            { Construction = access.Construction
                              Fields = access.Fields
                              Operations = access.Operations })
                      StatedRelations = imported.StatedRelations })
              Interfaces =
                hir.Interfaces
                |> List.map (fun interface' ->
                    { InterfaceId = interface'.InterfaceId
                      SelfTypeId = interface'.SelfTypeId
                      SelfKind = interface'.SelfKind
                      FailureConversion = interface'.FailureConversion
                      Parameters =
                        interface'.Parameters
                        |> List.map (fun parameter ->
                            { TypeId = parameter.TypeId
                              Kind = parameter.Kind })
                      Constraints =
                        interface'.Constraints
                        |> List.map (fun constraint' ->
                            { Subject = constraint'.Subject
                              InterfaceId = constraint'.InterfaceId
                              Arguments = constraint'.Arguments })
                      AssociatedTypes = interface'.AssociatedTypes
                      AssociatedConstructors =
                        interface'.AssociatedConstructors
                        |> List.map (fun (parameter, value) ->
                            ({ TypeId = parameter.TypeId
                               Kind = parameter.Kind },
                             value))
                      AssociatedConsts =
                        interface'.AssociatedConsts
                        |> List.map (fun (name, typeId, value) -> name, typeId, (value |> Option.map lowerConstant))
                      AssociatedRelations = interface'.AssociatedRelations
                      Methods =
                        interface'.Methods
                        |> List.map (fun method' ->
                            { FunctionId = method'.FunctionId
                              Origin = method'.Origin
                              HasReceiver = method'.HasReceiver
                              Parameters =
                                method'.Parameters
                                |> List.map (fun parameter ->
                                    { TypeId = parameter.TypeId
                                      Kind = parameter.Kind })
                              Constraints =
                                method'.Constraints
                                |> List.map (fun constraint' ->
                                    { Subject = constraint'.Subject
                                      InterfaceId = constraint'.InterfaceId
                                      Arguments = constraint'.Arguments })
                              ParameterNames = method'.ParameterNames
                              ParameterRoles = method'.ParameterRoles
                              ParameterModes = method'.ParameterModes
                              ParameterTypes = method'.ParameterTypes
                              TakeFailureDispositions = method'.TakeFailureDispositions
                              ResultType = method'.ResultType
                              FailureType = method'.FailureType
                              Pure = method'.Pure
                              NoAlloc = method'.NoAlloc
                              NonBlocking = method'.NonBlocking
                              Effects = method'.Effects
                              Blocking = method'.Blocking
                              NoPanic = method'.NoPanic
                              NoTrap = method'.NoTrap
                              Execution = method'.Execution
                              Relations = method'.Relations
                              AccessSummary = method'.AccessSummary
                              RelationApplications = method'.RelationApplications
                              DefaultImplementation = method'.DefaultImplementation
                              HasDefault = method'.HasDefault }) })
              Conformances =
                hir.Conformances
                |> List.map (fun conformance ->
                    { ConformanceId = conformance.ConformanceId
                      ParentConformanceId = conformance.ParentConformanceId
                      Parameters =
                        conformance.Parameters
                        |> List.map (fun parameter ->
                            { TypeId = parameter.TypeId
                              Kind = parameter.Kind })
                      TargetTypeId = conformance.TargetTypeId
                      Constraints =
                        conformance.Constraints
                        |> List.map (fun value ->
                            { Subject = value.Subject
                              InterfaceId = value.InterfaceId
                              Arguments = value.Arguments })
                      InterfaceId = conformance.InterfaceId
                      InterfaceArguments = conformance.InterfaceArguments
                      AssociatedTypes = conformance.AssociatedTypes
                      AssociatedConsts = conformance.AssociatedConsts |> List.map lowerConstant
                      AssociatedRelations = conformance.AssociatedRelations
                      MethodBindings = conformance.MethodBindings })
              SpecializationSelections = []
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
              EntryFailureReports = hir.EntryFailureReports
              CanonicalDisjointFunctionId = canonicalDisjointFunctionId
              CanonicalDisjointFunctionIds =
                canonicalDisjointFunctionId
                |> Option.map Set.singleton
                |> Option.defaultValue Set.empty
              SourceMapProof =
                SourceMapProof(
                    sourceBlocks,
                    sourceLocals,
                    sourcePoints,
                    unsafeEvidence,
                    unsafeCalls,
                    functionOrigins,
                    sourceLocalOrigins
                )
              SourceBlocks = sourceBlocks
              SourceLocals = sourceLocals
              SourcePatternLocals = sourcePatternLocals
              SourcePoints = sourcePoints
              OperandOrigins = operandOrigins
              UnsafeEvidence = unsafeEvidence
              UnsafeCalls = unsafeCalls
              FunctionOrigins = functionOrigins
              LocalOrigins = sourceLocalOrigins
              Functions = loweredBodies |> List.map (fun (_, (function', _)) -> function') }

        // Applications are keyed by their template's key and their argument types' keys,
        // resolved over the program's own type catalog (MirTypeKeys).
        let lowered =
            let resolve = MirTypeKeys.ofProgram builtins lowered

            // A template body, or an interface slot (an interface application's template).
            let templateKeys =
                (lowered.FunctionTemplates
                 |> List.map (fun template -> template.Function.FunctionId, template.Function.StableKey))
                @ (hir.Interfaces
                   |> List.collect (fun interface' ->
                       interface'.Methods
                       |> List.map (fun method' -> method'.FunctionId, method'.StableKey)))
                |> Map.ofList

            let functionApplications =
                applicationDrafts
                |> List.map (fun (application, complete) ->
                    match Map.tryFind application.TemplateFunctionId templateKeys with
                    | Some template -> complete (MirTypeKeys.instance resolve template application.Arguments)
                    | None ->
                        invalidOp $"generic application {application.FunctionId} has no template with a stable key")

            { lowered with
                FunctionApplications = functionApplications
                ApplicationLocals = functionApplications |> List.map MirApplicationLocals.ofApplication }

        // Await points are a property of the body: plan them here, over the type facts the
        // SemanticGeneric frame check reads (its definitions and its materialized type
        // applications', MirMaterialization.semanticClosureTypesOf; T3.4, plan §10.4, R63).
        let semantic =
            lazy (MirMaterialization.materializedApplicationsWithWork checkWork builtins (ResizeArray()) false lowered)

        let semanticDefinitions =
            lazy
                (lowered.Types @ semantic.Value.Types
                 |> List.map (fun definition -> definition.TypeId, definition)
                 |> Map.ofList)

        // Await planning forces the body-wide materialized applications and planned uses for the
        // first suspending function: one program segment.
        MirWork.segment recorder (ProgramWork "await-plans") (fun () ->
            MirAsync.withSemanticPlans
                (lazy (MirMaterialization.semanticClosureTypes lowered semantic.Value))
                (lazy (MirVerification.semanticPlannedUses checkWork builtins semanticDefinitions.Value lowered))
                lowered)

    let lower builtins verifiedHir =
        MirWork.phase (MirWork.unmetered ignore ignore) (fun recorder -> lowerWithWork recorder builtins verifiedHir)
        |> fst
