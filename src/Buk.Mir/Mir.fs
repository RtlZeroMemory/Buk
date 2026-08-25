namespace Buk.Mir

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

type MirTerminator =
    | ReturnI32 of int
    | Goto of BlockId

type MirBlock =
    { Id: BlockId
      Terminators: MirTerminator list }

type UncheckedMir =
    { Phase: MirPhase
      BodyId: BodyId
      ResultType: TypeId
      Blocks: MirBlock list }

type MirBody<'phase> = private MirBody of TypeId * UncheckedMir
type VerifiedCodegenReady = private VerifiedCodegenReady of MirBody<CodegenReadyState>

[<RequireQualifiedAccess>]
module Pipeline =
    let verifyUnchecked expectedPhase expectedResultType body =
        if body.Phase <> expectedPhase then
            Error $"MIR001 phase mismatch: expected {expectedPhase}, found {body.Phase}"
        elif body.ResultType <> expectedResultType then
            Error "MIR002 wrong or foreign result type identity"
        elif body.Blocks.IsEmpty then
            Error "MIR003 function has no basic block"
        elif body.Blocks |> List.exists (fun block -> block.Terminators.Length <> 1) then
            Error "MIR004 every block must have exactly one terminator"
        else
            let ids =
                body.Blocks |> List.map (fun block -> BlockId.value block.Id) |> Set.ofList

            if ids.Count <> body.Blocks.Length then
                Error "MIR005 duplicate block identity"
            elif
                body.Blocks
                |> List.collect _.Terminators
                |> List.exists (function
                    | Goto target -> not (ids.Contains(BlockId.value target))
                    | ReturnI32 _ -> false)
            then
                Error "MIR006 invalid block target"
            elif
                expectedPhase = CodegenReady
                && not (
                    match body.Blocks with
                    | [ { Terminators = [ ReturnI32 _ ] } ] -> true
                    | _ -> false
                )
            then
                Error "MIR007 CodegenReady requires one returning block"
            else
                Ok body

    let private transition expected next (MirBody(expectedResultType, body)) =
        match verifyUnchecked expected expectedResultType body with
        | Error problem -> Error problem
        | Ok _ ->
            let nextBody = { body with Phase = next }

            verifyUnchecked next expectedResultType nextBody
            |> Result.map (fun verified -> MirBody(expectedResultType, verified))

    let lower (verifiedHir: VerifiedHir) =
        let hir = Hir.value verifiedHir

        let terminator =
            match hir.Terminator with
            | Some(HirTerminator.ReturnI32 value) -> ReturnI32 value
            | None -> invalidOp "verified HIR cannot omit its terminator"

        MirBody(
            hir.ResultType,
            { Phase = SemanticGeneric
              BodyId = hir.BodyId
              ResultType = hir.ResultType
              Blocks =
                [ { Id = BlockId.create 0
                    Terminators = [ terminator ] } ] }
        )

    let instantiate body : Result<MirBody<InstantiatedState>, string> =
        transition SemanticGeneric Instantiated body

    let specialize body : Result<MirBody<SpecializedState>, string> =
        transition Instantiated Specialized body

    let primitive body : Result<MirBody<PrimitiveState>, string> = transition Specialized Primitive body

    let codegenReady body =
        transition Primitive CodegenReady body
        |> Result.bind (fun verified ->
            let (MirBody(expectedResultType, value)) = verified

            verifyUnchecked CodegenReady expectedResultType value
            |> Result.map (fun _ -> VerifiedCodegenReady verified))

    let value (VerifiedCodegenReady(MirBody(_, body))) = body

    let fingerprint (MirBody(_, body)) =
        ContentHash.ofString (sprintf "%A" body)

    let dump (VerifiedCodegenReady(MirBody(_, body))) =
        let blocks =
            body.Blocks
            |> List.map (fun block ->
                let terminator =
                    match block.Terminators with
                    | [ ReturnI32 value ] -> $"return const.i32 {value}"
                    | [ Goto target ] -> $"goto bb{BlockId.value target}"
                    | _ -> "invalid"

                $"bb{BlockId.value block.Id}: {terminator}")
            |> String.concat "\n"

        $"mir CodegenReady body#{BodyId.value body.BodyId} : i32\n{blocks}\n"

    let tryAdmitUnchecked expectedResultType body =
        verifyUnchecked CodegenReady expectedResultType body |> Result.map ignore
