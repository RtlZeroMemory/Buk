// What this file is:
// BodyState owns the mutable local facts of one prepared ordinary body.
// What it does:
// Creates body/local state, admits locals, projects lexical constant masks and
// snapshots/restores availability, local membership and capture/expected scopes.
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
      mutable Available: bool
      mutable Retirements: int
      mutable NoopEvidence: BoundExpression option
      mutable CallableEnvironmentObligation: bool }

// Per-body mutable facts share one capture across the recursive ordinary binder.
type internal BodyBindingState =
    { mutable AmbientFailureType: TypeId option
      mutable BodyResultType: TypeId
      mutable InferredReturnTypes: ResizeArray<TypeId> option
      mutable BodyIsCleanup: bool
      mutable Context: SemanticContext
      mutable CaptureFailure: bool
      mutable ExpectedType: TypeId option
      mutable InferenceTypes: Set<TypeId>
      mutable ActiveGenerativeDomains: Set<TypeId>
      mutable DeferredLocals: Set<LocalId>
      mutable PatternOwners: Set<LocalId>
      mutable CapturedPatternOwners: Set<LocalId>
      mutable RepresentedPatternSubjects: Set<LocalId>
      mutable LoopOuterLocals: Set<LocalId> list
      mutable ArmedUses: Map<LocalId, CleanupId>
      mutable CapturedStates: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> option
      mutable OwnerScopeDepth: int
      mutable ActiveUnsafeReason: string option
      mutable BodyParameters: BoundParameter list
      mutable LookParameters: Set<LocalId>
      Locals: Dictionary<string, LocalBinding>
      LocalConstants: Dictionary<string, BoundExpression>
      InheritedConstants: Map<string, BoundExpression option>
      ConstantBudget: ConstantEvaluationBudget
      Errors: ResizeArray<Diagnostic>
      DeferredThunks: ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>
      NestedTargets: HashSet<FunctionId> }

// BodyState operations advance only the supplied body's SemanticContext. The
// driver still merges that cursor around declaration demands and nested bodies.
module internal BodyState =
    open BindingModel

    let create (header: FunctionHeader) initialContext inheritedConstants : BodyBindingState =
        { AmbientFailureType = header.FailureType
          BodyResultType = header.ResultType
          InferredReturnTypes = None
          BodyIsCleanup = header.IsCleanup
          Context = initialContext
          CaptureFailure = false
          ExpectedType = None
          InferenceTypes = Set.empty
          ActiveGenerativeDomains = Set.empty
          DeferredLocals = Set.empty
          PatternOwners = Set.empty
          CapturedPatternOwners = Set.empty
          RepresentedPatternSubjects = Set.empty
          LoopOuterLocals = []
          ArmedUses = Map.empty
          CapturedStates = None
          OwnerScopeDepth = 0
          ActiveUnsafeReason = None
          BodyParameters = []
          LookParameters = Set.empty
          Locals = Dictionary<string, LocalBinding>(StringComparer.Ordinal)
          LocalConstants = Dictionary<string, BoundExpression>(StringComparer.Ordinal)
          InheritedConstants = inheritedConstants
          ConstantBudget = Meta.constantBudget ()
          Errors = ResizeArray<Diagnostic>()
          DeferredThunks = ResizeArray<BoundFunction * SemanticGenericParameter list * FunctionHeader>()
          NestedTargets = HashSet<FunctionId>() }

    let constantScope (bodyState: BodyBindingState) =
        let constants =
            bodyState.LocalConstants
            |> Seq.fold (fun scope pair -> Map.add pair.Key (Some pair.Value) scope) bodyState.InheritedConstants

        bodyState.Locals
        |> Seq.fold (fun scope pair -> Map.add pair.Key None scope) constants

    let unshadowedName (bodyState: BodyBindingState) (name: Token) =
        not (bodyState.Locals.ContainsKey name.Text)
        && not (bodyState.LocalConstants.ContainsKey name.Text)
        && not (Map.containsKey name.Text bodyState.InheritedConstants)


    // Duplicate names consume no ID. Success adopts the fresh ID context before
    // publishing a local; constants and runtime locals remain in distinct stores.
    let addLocal (bodyState: BodyBindingState) tree name type' mutable' range =
        if bodyState.Locals.ContainsKey name || bodyState.LocalConstants.ContainsKey name then
            bodyState.Errors.Add(diagnostic "SEM011" tree range $"duplicate local binding '{name}'")
            None
        else
            let localId, next = SemanticContext.addLocal bodyState.Context
            bodyState.Context <- next

            bodyState.Locals.Add(
                name,
                { Id = localId
                  Type = type'
                  Mutable = mutable'
                  Available = true
                  Retirements = 0
                  NoopEvidence = None
                  CallableEnvironmentObligation = false }
            )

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

    let restoreAvailability (bodyState: BodyBindingState) (state: Map<string, bool>) =
        state
        |> Map.iter (fun name available -> bodyState.Locals[name].Available <- available)

    let restoreLocals (bodyState: BodyBindingState) (before: Set<string>) =
        bodyState.Locals.Keys
        |> Seq.filter (before.Contains >> not)
        |> Seq.toList
        |> List.iter (bodyState.Locals.Remove >> ignore)

    let armedLocals (bodyState: BodyBindingState) locals =
        locals |> List.filter bodyState.ArmedUses.ContainsKey |> Set.ofList

    // Capture entry saves references to the outer capture buffer/owner set. The
    // driver binds once, then restores on an ordinary return (including Error).
    // It deliberately does not add finally-based restoration for host exceptions.
    type CaptureScope =
        private
            { PreviousFailure: bool
              PreviousStates: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> option
              PreviousOwners: Set<LocalId>
              States: ResizeArray<Map<string, bool> * Map<LocalId, CleanupId>> }

    let enterCaptured (bodyState: BodyBindingState) =
        let previous = bodyState.CaptureFailure
        let previousStates = bodyState.CapturedStates
        let previousOwners = bodyState.CapturedPatternOwners
        let states = ResizeArray()
        bodyState.CaptureFailure <- true
        bodyState.CapturedStates <- Some states
        bodyState.CapturedPatternOwners <- bodyState.PatternOwners

        { PreviousFailure = previous
          PreviousStates = previousStates
          PreviousOwners = previousOwners
          States = states }

    let leaveCaptured (bodyState: BodyBindingState) scope =
        bodyState.CaptureFailure <- scope.PreviousFailure
        bodyState.CapturedStates <- scope.PreviousStates
        bodyState.CapturedPatternOwners <- scope.PreviousOwners
        Seq.toList scope.States

    // Expected-type scopes have the same normal-return restoration boundary as
    // capture scopes. The driver retains binding and post-bind view conversion.
    let setExpected (bodyState: BodyBindingState) expected =
        let previous = bodyState.ExpectedType
        bodyState.ExpectedType <- expected
        previous
