namespace Buk.Semantics

open Buk.Base

type HirTerminator = ReturnI32 of int

type HirBody =
    { BodyId: BodyId
      FunctionId: FunctionId
      ResultType: TypeId
      Terminator: HirTerminator option
      Origin: TextRange }

type VerifiedHir = private VerifiedHir of HirBody

[<RequireQualifiedAccess>]
module Hir =
    let lower program =
        { BodyId = program.Main.BodyId
          FunctionId = program.Main.FunctionId
          ResultType = program.Main.ResultType
          Terminator =
            match program.Main.Body.ReturnExpression with
            | Int32Constant value -> Some(ReturnI32 value)
          Origin = program.Main.Origin }

    let createUnchecked bodyId functionId resultType terminator origin =
        { BodyId = bodyId
          FunctionId = functionId
          ResultType = resultType
          Terminator = terminator
          Origin = origin }

    let verify i32 body =
        if body.ResultType <> i32 then
            Error "HIR001 invalid or unsupported result type identity"
        elif body.Origin.Start < 0 || body.Origin.Length < 0 then
            Error "HIR002 invalid source origin"
        else
            match body.Terminator with
            | None -> Error "HIR003 missing terminator"
            | Some(ReturnI32 _) -> Ok(VerifiedHir body)

    let value (VerifiedHir body) = body

    let fingerprint body =
        ContentHash.ofString (sprintf "%A" body)

    let dump (VerifiedHir body) =
        match body.Terminator with
        | Some(ReturnI32 value) -> $"hir body#{BodyId.value body.BodyId} : i32\n  return const.i32 {value}\n"
        | None -> "hir invalid\n"
