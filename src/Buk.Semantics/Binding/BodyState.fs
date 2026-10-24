// What this file is:
// BodyState owns the mutable local facts of one prepared ordinary body.
// What it does:
// Creates body/local state, admits locals, projects lexical constant masks and
// snapshots/restores availability, local membership and capture/expected scopes.
// Owns catch-local registration and captured/handled ownership state joins.
// Owns error-recovery facts: names poisoned by a rejected binding, the cascade
// diagnostics their uses produce, and whether a failed statement left control flow
// incomplete, so reporting keeps only root causes.
// Why and how:
// The driver owns evaluation order and declaration synchronization. This owner
// receives concrete facts, never a binder callback. Local records remain shared;
// snapshots copy only the requested values, not local identities or other flags.
namespace Buk.Semantics

open System
open System.Collections.Generic
open Buk.Base
open Buk.SourceSyntax

type internal LocalBinding =
    { Id: LocalId
      Type: TypeId
      Mutable: bool
      mutable Borrowed: bool
      mutable Available: bool
      mutable Retirements: int
      // The binding gave its ownership away on a path that left the function, whose
      // retirement the join did not keep. With Retirements it answers "transferred
      // somewhere in this body", which the whole-body borrowed-binding rule needs.
      mutable Transferred: bool
      mutable NoopEvidence: BoundExpression option
      // Where the source introduced the binding, for diagnostics located at it;
      // closure-frame shadows carry none.
      Origin: TextRange option }

/// One Take capture of a closed closure environment, as the environment check reads it
/// (CE4, CE8): the captured binding's name and type, and its witness, which is the
/// capture-list entry or, for an inferred capture, its first consuming `take` use.
type internal ClosureTakeCapture =
    { Name: string
      Type: TypeId
      Witness: TextRange }

/// PARTIAL-MOVE-RECLAIM-001 (BB2): an owner whose field `Moved` (a dotted path) left it.
/// Each remaining field path lives on as the hidden local named in `Remaining`; the owner
/// itself is retired, so a whole use of it is SEM422 (BodyState.retiredUse).
type internal SplitOwner =
    { Moved: string
      Remaining: Map<string, string> }

// Per-body mutable facts share one capture across the recursive ordinary binder.
type internal BodyBindingState =
    { mutable AmbientFailureType: TypeId option
      mutable BodyResultType: TypeId
      mutable InferredReturnTypes: ResizeArray<TypeId> option
      mutable BodyIsCleanup: bool
      // The statements being bound are a defer's actions, which share the cleanup ceiling
      // (SEM168) with an `@cleanup` body.
      mutable InDeferActions: bool
      mutable Context: SemanticContext
      mutable CaptureFailure: bool
      mutable HandlingFailure: bool
      mutable PropagationAllowed: bool
      mutable PropagationEdges: int
      mutable ExpectedType: TypeId option
      mutable ExpectedOrigin: TextRange option
      mutable ResultOrigin: TextRange option
      mutable InferenceTypes: Set<TypeId>
      mutable ActiveGenerativeDomains: Set<TypeId>
      mutable DeferredLocals: Set<LocalId>
      mutable PatternOwners: Set<LocalId>
      mutable CapturedPatternOwners: Set<LocalId>
      mutable RepresentedPatternSubjects: Set<LocalId>
      mutable LoopOuterLocals: Set<LocalId> list
      // Outer bindings unavailable at a `continue` or `break` of each enclosing loop, innermost
      // first. Those edges bypass the body's end, so its restoring assignments do not cover them.
      mutable LoopContinueRetired: System.Collections.Generic.HashSet<string> list
      mutable ArmedUses: Map<LocalId, CleanupId>
      // The bindings an earlier argument of a call being bound retired (a `take`), with that
      // call's range: a later argument's use of one is the call's conflicting authority
      // (SEM125, decision CLOSEOUT-C9-ARGRETIRE1), not a use after retirement.
      mutable ArgumentRetirements: Map<LocalId, TextRange>
      // Every `use` binding of the body, armed or moved out: a `use` owner is never
      // replaced (SEM171), so a later store into a moved-out one is no restore (FR1 C3).
      UseOwners: HashSet<LocalId>
      mutable CapturedStates: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> option
      mutable OwnerScopeDepth: int
      mutable ActiveUnsafeReason: string option
      // The generated body (closure or defer thunk) being bound, by its steps; None while
      // the declaration's own body binds. Unsafe evidence names the function whose body
      // HIR verification checks (CLOSURE-RAW-VIEW-EVIDENCE-001).
      mutable GeneratedBody: GeneratedStep list option
      mutable ActiveScratch: Set<LocalId>
      ScratchBackings: Dictionary<LocalId, LocalId>
      ScratchRegions: Dictionary<LocalId, Set<LocalId>>
      mutable BodyParameters: BoundParameter list
      mutable LookParameters: Set<LocalId>
      // Bindings of the frames enclosing the closure body being bound. They stay visible
      // to capture inference, but a suspension inside the closure holds none of them.
      mutable EnclosingFrameLocals: Set<LocalId>
      // Written only through BodyState, which keeps LexicalScope current with every write.
      Locals: Dictionary<string, LocalBinding>
      LocalConstants: Dictionary<string, BoundExpression>
      InheritedConstants: Map<string, BoundExpression option>
      // The constant scope a name resolves in: inherited constants, overlaid by this
      // body's local constants (Some) and its runtime locals (None, they shadow).
      // Maintained per written name, so reading it never copies the whole scope.
      mutable LexicalScope: Map<string, BoundExpression option>
      ConstantBudget: ConstantEvaluationBudget
      Errors: ResizeArray<Diagnostic>
      // Names claimed by let/var/use/tuple bindings that were rejected after their
      // own diagnostic; they shadow outer names but have no local identity.
      PoisonedLocals: HashSet<string>
      // Diagnostics caused only by an earlier reported root (reference identity).
      Cascades: HashSet<Diagnostic>
      // A statement of the current body that could have diverged failed to bind, so its
      // flow facts are partial (see BindingModel.statementMayDiverge).
      mutable IncompleteFlow: bool
      DeferredThunks: ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>
      NestedTargets: HashSet<FunctionId>
      // The Take captures of each closed thunk this body created, in capture order,
      // for the environment check where the thunk receives its callable type (SEM418).
      ClosureTakeCaptures: Dictionary<FunctionId, ClosureTakeCapture list>
      // PARTIAL-MOVE-RECLAIM-001 (BB2): an owner split by a field move, by its local: the
      // field path it moved out and the hidden local of each remaining field path (BodyBinding).
      Splits: Dictionary<LocalId, SplitOwner>
      // Each read of a remaining field routed to a split's hidden local (owner, source range), and
      // each split owner given a whole new value, in binding order: the loop check reads them
      // (checkLoopSplits, C6 review rev-c6-2 F1).
      SplitRoutes: ResizeArray<LocalId * TextRange>
      // Each restore with the SplitRoutes count at it: only earlier reads saw the old split.
      SplitRestores: ResizeArray<LocalId * int>
      // The origins of the declaration body's closures and defers (decision ID1).
      GeneratedOrigins: GeneratedNames.BodyOrigins
      // BA10 exclusive aliases: pattern bindings out of a field of a var or Change holder.
      // Each is stored as a MutView of the payload (the field's exclusive loan) and named
      // in source as the payload place itself.
      FieldAliases: HashSet<LocalId> }

// BodyState operations advance only the supplied body's SemanticContext. The
// driver still merges that cursor around declaration demands and nested bodies.
module internal BodyState =
    open BindingModel

    let create (header: FunctionHeader) initialContext inheritedConstants generatedOrigins : BodyBindingState =
        { AmbientFailureType = header.FailureType
          BodyResultType = header.ResultType
          InferredReturnTypes = None
          BodyIsCleanup = header.IsCleanup
          InDeferActions = false
          Context = initialContext
          CaptureFailure = false
          HandlingFailure = false
          PropagationAllowed = false
          PropagationEdges = 0
          ExpectedType = None
          ExpectedOrigin = None
          ResultOrigin = header.Syntax.ReturnType |> Option.map _.Range
          InferenceTypes = Set.empty
          ActiveGenerativeDomains = Set.empty
          DeferredLocals = Set.empty
          PatternOwners = Set.empty
          CapturedPatternOwners = Set.empty
          RepresentedPatternSubjects = Set.empty
          LoopOuterLocals = []
          LoopContinueRetired = []
          ArmedUses = Map.empty
          ArgumentRetirements = Map.empty
          UseOwners = HashSet<LocalId>()
          CapturedStates = None
          OwnerScopeDepth = 0
          ActiveUnsafeReason = None
          GeneratedBody = None
          ActiveScratch = Set.empty
          ScratchBackings = Dictionary<LocalId, LocalId>()
          ScratchRegions = Dictionary<LocalId, Set<LocalId>>()
          BodyParameters = []
          LookParameters = Set.empty
          EnclosingFrameLocals = Set.empty
          Locals = Dictionary<string, LocalBinding>(StringComparer.Ordinal)
          LocalConstants = Dictionary<string, BoundExpression>(StringComparer.Ordinal)
          InheritedConstants = inheritedConstants
          LexicalScope = inheritedConstants
          ConstantBudget = Meta.constantBudget ()
          Errors = ResizeArray<Diagnostic>()
          PoisonedLocals = HashSet<string>(StringComparer.Ordinal)
          Cascades = HashSet<Diagnostic>(HashIdentity.Reference)
          IncompleteFlow = false
          DeferredThunks = ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>()
          NestedTargets = HashSet<FunctionId>()
          ClosureTakeCaptures = Dictionary<FunctionId, ClosureTakeCapture list>()
          Splits = Dictionary<LocalId, SplitOwner>()
          SplitRoutes = ResizeArray<LocalId * TextRange>()
          SplitRestores = ResizeArray<LocalId * int>()
          GeneratedOrigins = generatedOrigins
          FieldAliases = HashSet<LocalId>() }

    // Recomputes the lexical-scope entry of one name after a write to Locals or
    // LocalConstants: a runtime local shadows a local constant, which shadows an
    // inherited one.
    let private refreshScope (bodyState: BodyBindingState) name =
        bodyState.LexicalScope <-
            if bodyState.Locals.ContainsKey name then
                Map.add name None bodyState.LexicalScope
            else
                match bodyState.LocalConstants.TryGetValue name with
                | true, value -> Map.add name (Some value) bodyState.LexicalScope
                | _ ->
                    match Map.tryFind name bodyState.InheritedConstants with
                    | Some inherited -> Map.add name inherited bodyState.LexicalScope
                    | None -> Map.remove name bodyState.LexicalScope

    // Every write to the local and constant tables goes through these helpers.
    let insertLocal (bodyState: BodyBindingState) name binding =
        bodyState.Locals.Add(name, binding)
        refreshScope bodyState name

    let setLocal (bodyState: BodyBindingState) name binding =
        bodyState.Locals[name] <- binding
        refreshScope bodyState name

    let removeLocal (bodyState: BodyBindingState) name =
        bodyState.Locals.Remove name |> ignore
        refreshScope bodyState name

    let addConstant (bodyState: BodyBindingState) name value =
        bodyState.LocalConstants.Add(name, value)
        refreshScope bodyState name

    let constantScope (bodyState: BodyBindingState) = bodyState.LexicalScope

    let unshadowedName (bodyState: BodyBindingState) (name: Token) =
        not (bodyState.Locals.ContainsKey name.Text)
        && not (bodyState.PoisonedLocals.Contains name.Text)
        && not (bodyState.LocalConstants.ContainsKey name.Text)
        && not (Map.containsKey name.Text bodyState.InheritedConstants)

    // Error recovery. A binding statement that reports its own diagnostic and is not
    // declared poisons its name: the name still occupies its lexical scope (a second
    // binding is a duplicate) and shadows outer types, constants and functions, and
    // each use fails with the ordinary unknown-value diagnostic marked as a cascade. Such a use makes its enclosing statement fail silently, which in
    // turn poisons a dependent binding, so one root error never multiplies. Reporting
    // drops cascades whenever a root diagnostic remains; if speculation ever removed
    // the root, the cascade is reported rather than letting the body succeed.
    let poison (bodyState: BodyBindingState) name =
        if not (bodyState.Locals.ContainsKey name || bodyState.LocalConstants.ContainsKey name) then
            bodyState.PoisonedLocals.Add name |> ignore

    let isPoisoned (bodyState: BodyBindingState) name = bodyState.PoisonedLocals.Contains name

    let poisonedUse (bodyState: BodyBindingState) tree range name =
        let problem = diagnostic "SEM015" tree range $"unknown value '{name}'"
        bodyState.Cascades.Add problem |> ignore
        problem

    // A use of a retired binding (SEM117). A binding retired by a partial move
    // (PARTIAL-MOVE-RECLAIM-001) is SEM422: it names the field that left and the fields
    // that stay usable, since only the owner as a whole is gone.
    // The source spelling of a split's hidden local (`o%split0.Data` is `o.Data`, BodyBinding
    // splitHiddenName); any other name is its own spelling.
    let sourceSpelling (name: string) =
        match name.IndexOf "%split" with
        | -1 -> name
        | marker ->
            match name.IndexOf('.', marker) with
            | -1 -> name
            | path -> name.Substring(0, marker) + name.Substring path

    let retiredUse (bodyState: BodyBindingState) tree (token: Token) =
        match bodyState.Locals.TryGetValue token.Text with
        | true, local when bodyState.Splits.ContainsKey local.Id ->
            let split = bodyState.Splits[local.Id]
            let owner = token.Text

            diagnostic
                "SEM422"
                tree
                token.Range
                $"'{owner}' was split when its field '{split.Moved}' was moved out; its remaining fields stay usable as `{owner}.<field>`, but '{owner}' cannot be used as a whole"
        | true, local when bodyState.ArgumentRetirements.ContainsKey local.Id ->
            diagnostic "SEM125" tree token.Range (CallAuthorityText.conflict None $"'{token.Text}'")
            |> fun problem ->
                { problem with
                    Related =
                        [ { Span = bodyState.ArgumentRetirements[local.Id]
                            Label = $"an earlier argument of this call takes '{token.Text}'" } ]
                    Notes = [ CallAuthorityText.advice ] }
        | _ -> diagnostic "SEM117" tree token.Range $"binding '{sourceSpelling token.Text}' was retired"

    // A nested body (for example a closure block) returns its first recorded
    // diagnostic as its own failure, and the enclosing statement records that same
    // instance again; one diagnostic instance is reported once.
    let reportableErrors (bodyState: BodyBindingState) =
        let seen = HashSet<Diagnostic>(HashIdentity.Reference)

        let reported = bodyState.Errors |> Seq.filter seen.Add |> Seq.toList

        let roots = reported |> List.filter (bodyState.Cascades.Contains >> not)

        if roots.IsEmpty then reported else roots

    // Closure block bodies complete their own control flow and statement scope; the
    // enclosing body's partial-flow flag and poisoned names are restored after them.
    let enterFlowBody (bodyState: BodyBindingState) =
        let outer = bodyState.IncompleteFlow, Set.ofSeq bodyState.PoisonedLocals
        bodyState.IncompleteFlow <- false
        outer

    let leaveFlowBody (bodyState: BodyBindingState) (incompleteFlow, poisoned: Set<string>) =
        bodyState.IncompleteFlow <- incompleteFlow
        bodyState.PoisonedLocals.Clear()
        bodyState.PoisonedLocals.UnionWith poisoned


    // Duplicate names consume no ID; a poisoned name still occupies its scope.
    // Success adopts the fresh ID context before publishing a local; constants
    // and runtime locals remain in distinct stores.
    let addLocal (bodyState: BodyBindingState) tree name type' mutable' range =
        if
            bodyState.Locals.ContainsKey name
            || bodyState.PoisonedLocals.Contains name
            || bodyState.LocalConstants.ContainsKey name
        then
            bodyState.Errors.Add(diagnostic "SEM011" tree range $"duplicate local binding '{name}'")
            None
        else
            let localId, next = SemanticContext.addLocal bodyState.Context
            bodyState.Context <- next
            bodyState.ScratchRegions[localId] <- bodyState.ActiveScratch

            insertLocal
                bodyState
                name
                { Id = localId
                  Type = type'
                  Mutable = mutable'
                  Borrowed = false
                  Available = true
                  Retirements = 0
                  Transferred = false
                  NoopEvidence = None
                  Origin = Some range }

            Some localId

    let localNames (bodyState: BodyBindingState) () =
        bodyState.Locals.Keys |> Seq.toList |> Set.ofList


    // Availability restoration changes no retirement, Noop or environment facts.
    // Local removal snapshots keys before mutation of the live dictionary.
    let availability (bodyState: BodyBindingState) (names: Set<string>) =
        names
        |> Seq.map (fun name -> name, bodyState.Locals[name].Available)
        |> Map.ofSeq

    let retirements (bodyState: BodyBindingState) (names: Set<string>) =
        names
        |> Seq.map (fun name -> name, bodyState.Locals[name].Retirements)
        |> Map.ofSeq

    // A branch that leaves the function (return, fail, panic) does not carry its retirements
    // to the join or to a loop backedge or exit; `counts` are the joined totals.
    let restoreRetirements (bodyState: BodyBindingState) (counts: Map<string, int>) =
        counts
        |> Map.iter (fun name count ->
            let local = bodyState.Locals[name]
            local.Transferred <- local.Transferred || local.Retirements > count
            local.Retirements <- count)

    let restoreAvailability (bodyState: BodyBindingState) (state: Map<string, bool>) =
        state
        |> Map.iter (fun name available -> bodyState.Locals[name].Available <- available)

    let restoreLocals (bodyState: BodyBindingState) (before: Set<string>) =
        bodyState.Locals.Keys
        |> Seq.filter (before.Contains >> not)
        |> Seq.toList
        |> List.iter (removeLocal bodyState)

    let armedLocals (bodyState: BodyBindingState) locals =
        locals |> List.filter bodyState.ArmedUses.ContainsKey |> Set.ofList

    // Capture entry saves references to the outer capture buffer/owner set. The
    // driver binds once, then restores on an ordinary return (including Error).
    // It deliberately does not add finally-based restoration for host exceptions.
    type CaptureScope =
        private
            { PreviousFailure: bool
              PreviousHandling: bool
              PreviousStates: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> option
              PreviousOwners: Set<LocalId>
              States: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> }

    let enterCaptured (bodyState: BodyBindingState) =
        let previous = bodyState.CaptureFailure
        let previousStates = bodyState.CapturedStates
        let previousOwners = bodyState.CapturedPatternOwners
        let states = ResizeArray()
        bodyState.CaptureFailure <- true
        let previousHandling = bodyState.HandlingFailure
        bodyState.HandlingFailure <- true
        bodyState.CapturedStates <- Some states
        bodyState.CapturedPatternOwners <- bodyState.PatternOwners

        { PreviousFailure = previous
          PreviousHandling = previousHandling
          PreviousStates = previousStates
          PreviousOwners = previousOwners
          States = states }

    let leaveCaptured (bodyState: BodyBindingState) scope =
        bodyState.CaptureFailure <- scope.PreviousFailure
        bodyState.HandlingFailure <- scope.PreviousHandling
        bodyState.CapturedStates <- scope.PreviousStates
        bodyState.CapturedPatternOwners <- scope.PreviousOwners
        Seq.toList scope.States

    // Expected-type scopes have the same normal-return restoration boundary as
    // capture scopes. The driver retains binding and post-bind view conversion.
    let setExpected (bodyState: BodyBindingState) expected =
        let previous = bodyState.ExpectedType
        bodyState.ExpectedType <- expected
        previous

    let addCatchLocal (state: BodyBindingState) range errorLocal failureType =
        let name = $"$catch{LocalId.value errorLocal}"

        insertLocal
            state
            name
            { Id = errorLocal
              Type = failureType
              Mutable = false
              Borrowed = false
              Available = true
              Retirements = 0
              Transferred = false
              NoopEvidence = None
              Origin = Some range }

        name,
        { Kind = Identifier
          Text = name
          Range = range }

    // The driver reports divergent ownership edges before joining. Availability
    // is the intersection of all captured edges; cleanup registrations retain
    // the first edge's state even when a later edge was diagnosed inconsistent.
    let enterCatchHandler
        (state: BodyBindingState)
        afterOperand
        firstUses
        (failureStates: (Map<string, bool> * Map<LocalId, CleanupId>) list)
        =
        restoreAvailability
            state
            (afterOperand
             |> Map.map (fun name _ -> failureStates |> List.forall (fun (available, _) -> available[name])))

        state.ArmedUses <- firstUses

    // A divergent handler leaves only the operand-success state. A returning
    // handler intersects availability even after a consistency diagnostic, and
    // restores success-edge cleanup registrations after a conditional-use error.
    let finishCatch
        (state: BodyBindingState)
        tree
        range
        afterOperand
        afterOperandUses
        (afterHandler: Map<string, bool>)
        handlerDiverges
        inconsistentOwner
        =
        if handlerDiverges then
            restoreAvailability state afterOperand
            state.ArmedUses <- afterOperandUses
        elif inconsistentOwner then
            state.Errors.Add(
                BindingModel.diagnostic "SEM169" tree range "catch cannot conditionally consume MustDrop ownership"
            )

            restoreAvailability state afterOperand

        if not handlerDiverges then
            restoreAvailability state (afterOperand |> Map.map (fun name available -> available && afterHandler[name]))

        if not handlerDiverges && state.ArmedUses <> afterOperandUses then
            state.Errors.Add(
                BindingModel.diagnostic "SEM169" tree range "catch cannot conditionally consume a resource"
            )

            state.ArmedUses <- afterOperandUses

    // The one ownership-authority rule of a transfer source (ownership.md, GC4): a
    // borrowed binding or a Look parameter that is not proven Copy never gives up
    // ownership, whatever the consuming form (take, take … with, a consuming
    // receiver, a consuming match or a failure value). Retirement and defer
    // checks stay with each form, because their diagnostic order differs.
    let transferAuthority tree (bodyState: BodyBindingState) range (local: LocalBinding) =
        if local.Borrowed || bodyState.FieldAliases.Contains local.Id then
            Error(BindingModel.diagnostic "SEM207" tree range "borrowed pattern binding cannot be transferred")
        elif bodyState.LookParameters.Contains local.Id then
            Error(BindingModel.diagnostic "SEM207" tree range "Look parameter ownership cannot be transferred")
        else
            Ok()

    // A consuming storage operation retires its already-bound local exactly once
    // and carries the armed cleanup on the transfer. Copy/defer admission and
    // declaration demands have already happened at the caller's original point.
    let transferStorageLocal (bodyState: BodyBindingState) (local: LocalBinding) range (receiver: BoundExpression) =
        let disarm = Map.tryFind local.Id bodyState.ArmedUses
        local.Available <- false
        local.Retirements <- local.Retirements + 1
        bodyState.ArmedUses <- Map.remove local.Id bodyState.ArmedUses

        { Kind = BoundTransfer(true, disarm, receiver)
          Type = receiver.Type
          Origin = range }

    let noopEvidence (state: BodyBindingState) =
        state.Locals.Values
        |> Seq.choose (fun binding -> binding.NoopEvidence |> Option.map (fun evidence -> binding.Id, evidence))
        |> Map.ofSeq

    // Captures and closure parameters intentionally shadow the outer local map.
    // Their IDs were allocated by the driver; ordinary duplicate admission does
    // not apply, and frame restoration later reinstates the outer bindings.
    let shadowClosureLocal (state: BodyBindingState) name localId typeId mutable' =
        setLocal
            state
            name
            { Id = localId
              Type = typeId
              Mutable = mutable'
              Borrowed = false
              Available = true
              Retirements = 0
              Transferred = false
              NoopEvidence = None
              Origin = None }

    // A closure temporarily replaces these context fields, not the semantic
    // cursor, diagnostics or generated-body evidence. Collection references are
    // retained exactly as in the original explicit save/restore sequence.
    type ClosureContext =
        { AmbientFailureType: TypeId option
          CapturedStates: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> option
          CaptureFailure: bool
          HandlingFailure: bool
          PropagationAllowed: bool
          PropagationEdges: int
          ExpectedType: TypeId option
          ExpectedOrigin: TextRange option
          ResultOrigin: TextRange option
          BodyResultType: TypeId
          InferredReturnTypes: ResizeArray<TypeId> option
          BodyParameters: BoundParameter list
          LookParameters: Set<LocalId>
          EnclosingFrameLocals: Set<LocalId>
          BodyIsCleanup: bool
          InDeferActions: bool
          DeferredLocals: Set<LocalId>
          PatternOwners: Set<LocalId>
          CapturedPatternOwners: Set<LocalId>
          RepresentedPatternSubjects: Set<LocalId>
          LoopOuterLocals: Set<LocalId> list
          LoopContinueRetired: System.Collections.Generic.HashSet<string> list
          OwnerScopeDepth: int
          ArmedUses: Map<LocalId, CleanupId>
          ArgumentRetirements: Map<LocalId, TextRange>
          GeneratedBody: GeneratedStep list option }

    let closureContext (state: BodyBindingState) : ClosureContext =
        { AmbientFailureType = state.AmbientFailureType
          CapturedStates = state.CapturedStates
          CaptureFailure = state.CaptureFailure
          HandlingFailure = state.HandlingFailure
          PropagationAllowed = state.PropagationAllowed
          PropagationEdges = state.PropagationEdges
          ExpectedType = state.ExpectedType
          ExpectedOrigin = state.ExpectedOrigin
          ResultOrigin = state.ResultOrigin
          BodyResultType = state.BodyResultType
          InferredReturnTypes = state.InferredReturnTypes
          BodyParameters = state.BodyParameters
          LookParameters = state.LookParameters
          EnclosingFrameLocals = state.EnclosingFrameLocals
          BodyIsCleanup = state.BodyIsCleanup
          InDeferActions = state.InDeferActions
          DeferredLocals = state.DeferredLocals
          PatternOwners = state.PatternOwners
          CapturedPatternOwners = state.CapturedPatternOwners
          RepresentedPatternSubjects = state.RepresentedPatternSubjects
          LoopOuterLocals = state.LoopOuterLocals
          LoopContinueRetired = state.LoopContinueRetired
          OwnerScopeDepth = state.OwnerScopeDepth
          ArmedUses = state.ArmedUses
          ArgumentRetirements = state.ArgumentRetirements
          GeneratedBody = state.GeneratedBody }

    // Enter the nested body's failure/result frame before the driver asks which
    // parameters borrow. Those queries may complete declarations and advance IDs;
    // retain caller cleanup facts until they finish, then reset ownership below.
    let enterClosureBody (state: BodyBindingState) steps failureType inferFailure resultType parameters =
        state.GeneratedBody <- Some steps
        state.CapturedStates <- None
        state.AmbientFailureType <- failureType
        state.CaptureFailure <- inferFailure
        state.HandlingFailure <- false
        state.PropagationAllowed <- false
        state.PropagationEdges <- 0
        state.BodyResultType <- resultType
        state.ResultOrigin <- None
        state.ExpectedOrigin <- None
        state.InferredReturnTypes <- None
        state.BodyIsCleanup <- false
        state.InDeferActions <- false
        state.BodyParameters <- parameters

    let enterClosureOwnership (state: BodyBindingState) borrowed enclosing =
        state.LookParameters <- Set.union state.LookParameters borrowed
        state.EnclosingFrameLocals <- Set.union state.EnclosingFrameLocals enclosing
        state.DeferredLocals <- Set.empty
        state.PatternOwners <- Set.empty
        state.CapturedPatternOwners <- Set.empty
        state.RepresentedPatternSubjects <- Set.empty
        state.LoopOuterLocals <- []
        state.LoopContinueRetired <- []
        state.OwnerScopeDepth <- 0
        // Caller cleanups transfer at construction, never inside the generated body.
        state.ArmedUses <- Map.empty
        state.ArgumentRetirements <- Map.empty

    let restoreClosureContext (state: BodyBindingState) (saved: ClosureContext) =
        state.AmbientFailureType <- saved.AmbientFailureType
        state.CapturedStates <- saved.CapturedStates
        state.CaptureFailure <- saved.CaptureFailure
        state.HandlingFailure <- saved.HandlingFailure
        state.PropagationAllowed <- saved.PropagationAllowed
        state.PropagationEdges <- saved.PropagationEdges
        state.ExpectedType <- saved.ExpectedType
        state.ExpectedOrigin <- saved.ExpectedOrigin
        state.ResultOrigin <- saved.ResultOrigin
        state.BodyResultType <- saved.BodyResultType
        state.InferredReturnTypes <- saved.InferredReturnTypes
        state.BodyParameters <- saved.BodyParameters
        state.LookParameters <- saved.LookParameters
        state.EnclosingFrameLocals <- saved.EnclosingFrameLocals
        state.BodyIsCleanup <- saved.BodyIsCleanup
        state.InDeferActions <- saved.InDeferActions
        state.DeferredLocals <- saved.DeferredLocals
        state.PatternOwners <- saved.PatternOwners
        state.CapturedPatternOwners <- saved.CapturedPatternOwners
        state.RepresentedPatternSubjects <- saved.RepresentedPatternSubjects
        state.LoopOuterLocals <- saved.LoopOuterLocals
        state.LoopContinueRetired <- saved.LoopContinueRetired
        state.OwnerScopeDepth <- saved.OwnerScopeDepth
        state.ArmedUses <- saved.ArmedUses
        state.ArgumentRetirements <- saved.ArgumentRetirements
        state.GeneratedBody <- saved.GeneratedBody

    let closureLocals (state: BodyBindingState) =
        let outer = state.Locals |> Seq.map (fun pair -> pair.Key, pair.Value) |> Seq.toList

        outer,
        outer
        |> List.map (fun (_, binding) -> binding.Id, binding.Available, binding.Retirements)

    // Restore only availability/retirements on the original shared records;
    // Noop/environment evidence and identity allocation retain their own lifetime.
    let restoreClosureLocals (state: BodyBindingState) (outer: (string * LocalBinding) list) outerState =
        outerState
        |> List.iter (fun (localId, available, retirements) ->
            outer
            |> List.find (fun (_, binding) -> binding.Id = localId)
            |> snd
            |> fun binding ->
                binding.Available <- available
                binding.Retirements <- retirements)

        let replaced = state.Locals.Keys |> Seq.toList
        state.Locals.Clear()
        outer |> List.iter state.Locals.Add
        replaced |> List.iter (refreshScope state)
        outer |> List.iter (fst >> refreshScope state)

    // Check every selected capture before changing any restored outer binding.
    // Successful retirement and cleanup disarm retain capture traversal order.
    let retireClosureCaptures tree range (state: BodyBindingState) (takenCaptures: seq<LocalBinding>) =
        if
            takenCaptures
            |> Seq.exists (fun binding -> state.DeferredLocals.Contains binding.Id)
        then
            Error(diagnostic "SEM155" tree range "closure capture is required by an active defer")
        else
            takenCaptures
            |> Seq.iter (fun binding ->
                binding.Available <- false
                binding.Retirements <- binding.Retirements + 1
                state.ArmedUses <- Map.remove binding.Id state.ArmedUses)

            Ok()

    // Out.Take and Uninit.AssumeInit consume initialization state only after
    // unsafe admission. They do not perform an ordinary cleanup disarm.
    let retireInitializationState (local: LocalBinding) =
        local.Available <- false
        local.Retirements <- local.Retirements + 1

    let constantNames (state: BodyBindingState) = state.LocalConstants.Keys |> Set.ofSeq

    let restoreConstants (state: BodyBindingState) (before: Set<string>) =
        state.LocalConstants.Keys
        |> Seq.filter (before.Contains >> not)
        |> Seq.toList
        |> List.iter (fun name ->
            state.LocalConstants.Remove name |> ignore
            refreshScope state name)

    // Nested blocks retain outer cleanup membership, including a disarm that
    // happened inside the block. Restoration filters current uses, never replaces
    // them with the entry map. The driver invokes leave in its existing finally.
    // Poisoned names follow lexical scope exactly: names poisoned inside the block
    // leave with its locals, and an outer poisoned name that an inner local reused
    // is poisoned again once that local leaves scope.
    let enterNestedScope (state: BodyBindingState) =
        state.OwnerScopeDepth <- state.OwnerScopeDepth + 1

        state.DeferredLocals, (state.ArmedUses |> Map.toSeq |> Seq.map fst |> Set.ofSeq), Set.ofSeq state.PoisonedLocals

    let leaveNestedScope (state: BodyBindingState) (deferred, uses: Set<LocalId>, poisoned: Set<string>) =
        state.DeferredLocals <- deferred
        state.ArmedUses <- state.ArmedUses |> Map.filter (fun local _ -> uses.Contains local)
        state.PoisonedLocals.Clear()
        state.PoisonedLocals.UnionWith poisoned
        state.OwnerScopeDepth <- state.OwnerScopeDepth - 1

    let enterPatternScope (state: BodyBindingState) isLoop reachable before =
        let previousOwners = state.PatternOwners
        let previousLoops = state.LoopOuterLocals

        let introduced =
            state.Locals
            |> Seq.choose (fun (KeyValue(name, local)) -> if Set.contains name before then None else Some local.Id)
            |> Set.ofSeq

        if reachable then
            state.PatternOwners <- Set.union state.PatternOwners introduced

        if isLoop then
            let outer = before |> Seq.map (fun name -> state.Locals[name].Id) |> Set.ofSeq
            state.LoopOuterLocals <- outer :: state.LoopOuterLocals

        introduced, (previousOwners, previousLoops)

    let leavePatternScope (state: BodyBindingState) (owners, loops) =
        state.PatternOwners <- owners
        state.LoopOuterLocals <- loops

    // A completed header fixes receiver/parameter order and aligned origins.
    // Reuse ordinary local admission so failed names consume no local ID and
    // successful parameters advance this body's context exactly once each.
    let bindParameters bodyTree (bodyState: BodyBindingState) (header: FunctionHeader) =
        let parameters =
            let origins =
                (header.Syntax.Receiver
                 |> Option.map (fun _ -> [ header.Syntax.Range ])
                 |> Option.defaultValue [])
                @ (header.Syntax.Parameters |> List.map _.Range)

            List.zip
                (List.zip
                    (List.zip3 header.ParameterNames header.ParameterRoles header.ParameterModes)
                    header.ParameterTypes)
                origins
            |> List.choose (fun (((name, role, mode), type'), origin) ->
                if String.IsNullOrEmpty name then
                    bodyState.Errors.Add(diagnostic "SEM012" bodyTree header.Syntax.Range "parameter name is missing")

                    None
                else
                    let mutable' = mode <> Look

                    addLocal bodyState bodyTree name type' mutable' origin
                    |> Option.map (fun localId ->
                        { LocalId = localId
                          Name = name
                          Role = role
                          Mode = mode
                          Type = type'
                          Origin = origin }))

        bodyState.BodyParameters <- parameters

        parameters

    // Contextual closure parameters shadow outer names after capture admission.
    // Their immutable bound records are reused for body entry and final thunk
    // publication; local IDs are allocated once, in parameter order.
    let bindClosureParameters
        (state: BodyBindingState)
        (bindings: (ClosureParameterSyntax * PassingMode * TypeId) option list)
        =
        bindings
        |> List.choose id
        |> List.map (fun (parameter, mode, typeId) ->
            let localId, next = SemanticContext.addLocal state.Context
            state.Context <- next
            shadowClosureLocal state parameter.Name.Text localId typeId (mode = Change)

            { LocalId = localId
              Name = parameter.Name.Text
              Role = Ordinary
              Mode = mode
              Type = typeId
              Origin = parameter.Range })

    // Register the completed thunk before exposing its target to nested-body facts.
    let publishThunk (state: BodyBindingState) genericParameters (thunk: BoundFunction) header =
        state.DeferredThunks.Add(thunk, genericParameters, header)
        state.NestedTargets.Add thunk.FunctionId |> ignore

    // Divergence was observed by BoundFlow in the driver. Only a falling-through
    // Unit body allocates an implicit return local; missing non-Unit returns
    // diagnose without changing the identity frontier or supplied statements.
    // A failed statement that could have diverged (for example a dropped return) makes
    // the observed flow partial, so its reported diagnostic owns the missing return.
    let completeStatements tree (state: BodyBindingState) unitType name resultType range diverges statements =
        if diverges || (resultType <> unitType && state.IncompleteFlow) then
            statements
        elif resultType = unitType then
            let returnLocal, next = SemanticContext.addLocal state.Context
            state.Context <- next

            statements
            @ [ BoundReturn(
                    returnLocal,
                    { Kind = BoundUnitConstant
                      Type = unitType
                      Origin = range },
                    range
                ) ]
        else
            state.Errors.Add(diagnostic "SEM030" tree range $"function '{name}' may not return a value")
            statements

    // Allocate the hidden tuple local first, then named field locals in source
    // order. Duplicate-name errors keep earlier declarations and their IDs. A tuple
    // lent by a borrowed place (`lentPlace`) has no hidden local: its elements are
    // projected from that place, as `let a = p.0;` would bind them.
    let bindTupleLocals
        tree
        (state: BodyBindingState)
        range
        (names: Token list)
        elements
        (fields: SemanticField list)
        mutableElements
        lentPlace
        (value: BoundExpression)
        =
        let declarations = ResizeArray<BoundStatement>()

        let tupleValue =
            if lentPlace then
                value
            else
                let tupleLocal, next = SemanticContext.addLocal state.Context
                state.Context <- next
                declarations.Add(BoundLocalDeclaration(tupleLocal, false, value, range))

                { Kind = BoundLocal tupleLocal
                  Type = value.Type
                  Origin = range }

        for name, field, element in List.zip3 names fields elements do
            addLocal state tree name.Text element mutableElements name.Range
            |> Option.iter (fun local ->
                declarations.Add(
                    BoundLocalDeclaration(
                        local,
                        mutableElements,
                        { Kind = BoundField(tupleValue, field.FieldId)
                          Type = element
                          Origin = name.Range },
                        name.Range
                    )
                ))

        tupleValue, List.ofSeq declarations

    // Called after initializer ownership and exact cleanup admission. Local
    // admission precedes cleanup-ID allocation; failed names arm no cleanup.
    let bindUse
        tree
        (state: BodyBindingState)
        (name: Token)
        (value: BoundExpression)
        range
        (cleanup: FunctionHeader option)
        =
        match addLocal state tree name.Text value.Type true range with
        | None -> None
        | Some local ->
            let cleanupId, next = SemanticContext.addCleanup state.Context
            state.Context <- next
            state.ArmedUses <- Map.add local cleanupId state.ArmedUses
            state.UseOwners.Add local |> ignore

            let target =
                cleanup
                |> Option.map (_.FunctionId >> StaticCleanupTarget)
                |> Option.defaultValue (CallableEnvironmentCleanupTarget value.Type)

            Some(BoundUse(cleanupId, local, target, value, range))

    // The driver has restored lexical locals and reported MustDrop inconsistencies.
    // Live branches intersect availability. A cleanup mismatch diagnoses and clears
    // the armed set; two divergent branches preserve the incoming cleanup state.
    let finishIf
        tree
        range
        (state: BodyBindingState)
        (initial, initialUses)
        ((afterTrue: Map<string, bool>), afterTrueUses, trueDiverges)
        ((afterFalse: Map<string, bool>), afterFalseUses, falseDiverges)
        =
        state.ArmedUses <-
            match trueDiverges, falseDiverges with
            | true, false -> afterFalseUses
            | false, true -> afterTrueUses
            | false, false when afterTrueUses = afterFalseUses -> afterTrueUses
            | false, false ->
                state.Errors.Add(diagnostic "SEM169" tree range "resource ownership differs across control-flow join")

                Map.empty
            | true, true -> initialUses

        initial
        |> Map.iter (fun name available ->
            state.Locals[name].Available <-
                match trueDiverges, falseDiverges with
                | true, false -> afterFalse[name]
                | false, true -> afterTrue[name]
                | false, false -> afterTrue[name] && afterFalse[name]
                | true, true -> available)

    // Condition effects diagnose cleanup consumption before retirement. These
    // checks observe completed binding facts and do not restore condition state.
    let checkLoopCondition
        tree
        range
        (state: BodyBindingState)
        beforeUses
        beforeRetirements
        (afterRetirements: Map<string, int>)
        =
        if state.ArmedUses <> beforeUses then
            state.Errors.Add(diagnostic "SEM169" tree range "loop condition cannot consume a resource")

        if
            beforeRetirements
            |> Map.exists (fun name count -> afterRetirements[name] > count)
        then
            state.Errors.Add(diagnostic "SEM123" tree range "loop condition cannot retire a binding")

    // Both loop forms reject an unrestored retirement before cleanup consumption, then remove
    // body locals and intersect outer availability with its incoming snapshot.
    // While supplies post-condition retirement counts, but pre-condition cleanup
    // and availability snapshots, so condition and body effects stay distinct.
    let finishLoop
        tree
        range
        (state: BodyBindingState)
        before
        initial
        beforeUses
        beforeRetirements
        (afterRetirements: Map<string, int>)
        (afterBody: Map<string, bool>)
        (continued: System.Collections.Generic.HashSet<string>)
        =
        if
            beforeRetirements
            |> Map.exists (fun name count ->
                afterRetirements[name] > count
                && (not afterBody[name] || continued.Contains name))
        then
            state.Errors.Add(diagnostic "SEM123" tree range "loop body cannot retire an outer binding")

        if state.ArmedUses <> beforeUses then
            state.Errors.Add(diagnostic "SEM169" tree range "loop body cannot consume an outer resource")

        restoreLocals state before
        state.ArmedUses <- beforeUses

        initial
        |> Map.iter (fun name available -> state.Locals[name].Available <- available && afterBody[name])

    // The split owners on one edge of a branch (C6 review rev-c6-2 q13): each branch starts from
    // the state at its own entry, so one branch's whole new value or split never leaks into the
    // other. At the join an owner stays split only where every edge that reaches it agrees.
    let snapshotSplits (state: BodyBindingState) =
        state.Splits |> Seq.map (fun entry -> entry.Key, entry.Value) |> Map.ofSeq

    let restoreSplits (state: BodyBindingState) (splits: Map<LocalId, SplitOwner>) =
        state.Splits.Clear()
        splits |> Map.iter (fun owner split -> state.Splits[owner] <- split)

    let joinSplits
        (state: BodyBindingState)
        (afterTrue: Map<LocalId, SplitOwner>, trueDiverges)
        (afterFalse: Map<LocalId, SplitOwner>, falseDiverges)
        =
        match trueDiverges, falseDiverges with
        | true, _ -> afterFalse
        | false, true -> afterTrue
        | false, false ->
            afterTrue
            |> Map.filter (fun owner split -> Map.tryFind owner afterFalse = Some split)
        |> restoreSplits state

    // The split owners and the split bookkeeping counts at a loop's entry (checkLoopSplits).
    type LoopSplitMark =
        { Split: Set<LocalId>
          Routes: int
          Restores: int }

    // Only an owner retired at the loop's entry is split there: a `Splits` entry whose owner is
    // whole again (a non-matching `o.F is P` edge, C6 review rev-c6-2 P2-1) routes nothing.
    let markLoopSplits (state: BodyBindingState) =
        let retired =
            state.Locals.Values
            |> Seq.filter (fun local -> not local.Available)
            |> Seq.map _.Id
            |> Set.ofSeq

        { Split = state.Splits.Keys |> Seq.filter retired.Contains |> Set.ofSeq
          Routes = state.SplitRoutes.Count
          Restores = state.SplitRestores.Count }

    // An owner split before a loop and given a whole new value inside it is whole again on the
    // next iteration, so a remaining field the loop read through the split's hidden local would
    // read the old value there (C6 review rev-c6-2 F1). Such a read is rejected (SEM123); a read
    // after the reassignment names the new owner and is not routed.
    let checkLoopSplits tree (state: BodyBindingState) (mark: LoopSplitMark) =
        // The first restore of each owner split at loop entry, by the routes recorded before it;
        // a read after it names the new owner or a split made inside the loop (review q07).
        let restored =
            state.SplitRestores
            |> Seq.skip mark.Restores
            |> Seq.filter (fst >> mark.Split.Contains)
            |> Seq.distinctBy fst
            |> Map.ofSeq

        state.SplitRoutes
        |> Seq.mapi (fun index route -> index, route)
        |> Seq.skip mark.Routes
        |> Seq.filter (fun (index, (owner, _)) ->
            Map.tryFind owner restored
            |> Option.exists (fun routesAtRestore -> index < routesAtRestore))
        |> Seq.map snd
        |> Seq.distinctBy fst
        |> Seq.toList
        |> List.iter (fun (_, range) ->
            state.Errors.Add(
                diagnostic
                    "SEM123"
                    tree
                    range
                    "this loop reassigns the split owner, so a remaining field cannot be read here before that reassignment"
            ))

    // A `continue` carries the current availability to the innermost loop's backedge
    // and a `break` to the code after it; neither edge is restored at the body's end.
    let recordLoopExit (state: BodyBindingState) =
        match state.LoopContinueRetired, state.LoopOuterLocals with
        | continued :: _, outer :: _ ->
            for KeyValue(name, local) in state.Locals do
                if outer.Contains local.Id && not local.Available then
                    continued.Add name |> ignore
        | _ -> ()

    // Qualified constant names are admitted only through an unshadowed root.
    // This is lexical classification, with no type or initializer demand.
    let rec constantName (state: BodyBindingState) =
        function
        | NameExpression token when unshadowedName state token -> Some token.Text
        | MemberExpression(owner, Some member', _) ->
            constantName state owner |> Option.map (fun owner -> owner + "." + member'.Text)
        | _ -> None

    // Called only after the driver has queried MustDrop for this Take parameter.
    // Cleanup receivers and deferred parameters do not need a fallthrough check.
    let fallthroughParameterNeedsCheck (state: BodyBindingState) isCleanup (parameter: BoundParameter) =
        not (state.DeferredLocals.Contains parameter.LocalId)
        && not (isCleanup && parameter.Name = "self")

    // All ownership queries finish before this availability pass and diagnostics.
    // Keep the two passes: declaration demands may update shared body facts.
    let validateFallthroughParameters tree (state: BodyBindingState) (parameters: BoundParameter list) =
        parameters
        |> List.filter (fun parameter ->
            state.Locals.Values
            |> Seq.exists (fun local -> local.Id = parameter.LocalId && local.Available))
        |> List.iter (fun parameter ->
            state.Errors.Add(
                diagnostic
                    (if state.AmbientFailureType.IsSome then
                         "SEM174"
                     else
                         "SEM170")
                    tree
                    parameter.Origin
                    (if state.AmbientFailureType.IsSome then
                         $"fallible Take owner '{parameter.Name}' has no Returned, Transferred, Discharged, Committed, or Reclaimed disposition"
                     else
                         $"MustDrop parameter '{parameter.Name}' is not consumed or transferred")
            ))

    // A function or closure body that falls through ends every MustDrop Take parameter it
    // still holds: its implicit Unit return carries no owner check of its own (SEM170).
    let validateFallthroughTakeParameters tree state isMustDrop isCleanup (parameters: BoundParameter list) =
        parameters
        |> List.filter (fun parameter ->
            parameter.Mode = Take
            && isMustDrop parameter.Type
            && fallthroughParameterNeedsCheck state isCleanup parameter)
        |> validateFallthroughParameters tree state

    // Publish an ordinary body only after local diagnostics settle. Summary and
    // execution owners fill their facts later; preserve the existing raw defaults.
    let finishFunction (state: BodyBindingState) (header: FunctionHeader) parameters statements =
        if state.Errors.Count > 0 then
            Error(reportableErrors state)
        else
            Ok(
                { FunctionId = header.FunctionId
                  BodyId = header.BodyId
                  Name = header.Name
                  Exported = header.Exported
                  CExported = header.CExported
                  UnsafeCallerObligation =
                    header.Syntax.Attributes
                    |> List.exists (fun attribute -> attribute.Text = "unsafe")
                  ConcurrencyPrimitive = header.ConcurrencyPrimitive
                  RuntimeLinkRole = header.RuntimeLinkRole
                  CompilerPrimitive = header.CompilerPrimitive
                  OwnerTypeId = header.OwnerTypeId
                  ConformanceId = header.ConformanceId
                  HasReceiver = header.HasReceiver
                  IsCleanup = header.IsCleanup
                  Pure = header.Pure
                  NoAlloc = header.NoAlloc
                  NonBlocking = (SignatureBinding.bindEffectNames header.Syntax.Effects).Contains "nonblocking"
                  Infallible = false
                  NoPanic = false
                  NoTrap = false
                  Effects = header.DeclaredEffects.Domains
                  Blocking = header.DeclaredEffects.Blocking |> Option.defaultValue BlockingUnknown
                  ActualExecution = Direct
                  PublishedExecution = Direct
                  EntersRuntimeHost = false
                  Relations = header.Relations
                  AccessSummary = header.AccessSummary
                  Parameters = parameters
                  TakeFailureDispositions = []
                  TakeRetentions = []
                  ResultType = header.ResultType
                  FailureType = header.FailureType
                  Body =
                    { ResultType = header.ResultType
                      FailureType = header.FailureType
                      Parameters = parameters
                      Statements = statements }
                  Origin = header.Syntax.Range },
                state.DeferredThunks |> Seq.toList,
                state.Context
            )

        |> Result.map (fun (function', thunks, next) -> FunctionBodyBinding function', thunks, next)
