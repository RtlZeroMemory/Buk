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
