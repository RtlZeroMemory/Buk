// What this file is:
// The Hkt partial type-constructor operations.
// What it does:
// Counts holes, fills them in order and checks supplied argument kinds.
// Why and how:
// Constructors retain fixed arguments alongside holes; applying one substitutes only
// the holes and leaves identity allocation and semantic type construction to callers.

namespace Buk.Semantics

open Buk.Base

[<RequireQualifiedAccess>]
module Hkt =
    let constructorArity (arguments: TypeId option list) =
        arguments |> List.sumBy (fun argument -> if argument.IsNone then 1 else 0)

    let create typeId templateTypeId (arguments: TypeId option list) =
        { TypeId = typeId
          TemplateTypeId = templateTypeId
          HoleCount = constructorArity arguments
          Arguments = arguments }

    // HoleCount is checked before dequeueing. Callers must use a constructor whose count
    // agrees with Arguments (as create establishes); apply does not repair malformed records.
    let apply (supplied: TypeId list) (constructor: SemanticTypeConstructor) =
        if supplied.Length <> constructor.HoleCount then
            Error $"constructor expects {constructor.HoleCount} arguments, found {supplied.Length}"
        else
            let remaining = System.Collections.Generic.Queue<TypeId>(supplied)

            Ok(
                constructor.Arguments
                |> List.map (function
                    | Some argument -> argument
                    | None -> remaining.Dequeue())
            )

    let accepts argumentKind (isConstructor: int option) (isConst: TypeId option) =
        match argumentKind with
        | ConcreteTypeKind -> isConstructor.IsNone && isConst.IsNone
        | ConstructorKind arity -> isConstructor = Some arity && isConst.IsNone
        | ConstKind expected -> isConst = Some expected && isConstructor.IsNone
