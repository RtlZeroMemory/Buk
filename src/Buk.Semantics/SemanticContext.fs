namespace Buk.Semantics

open Buk.Base

type BuiltinTypes = { I32: TypeId }

type SemanticContext =
    private
        { NextModule: int
          NextFunction: int
          NextBody: int
          Builtins: BuiltinTypes }

[<RequireQualifiedAccess>]
module SemanticContext =
    let create () =
        { NextModule = 1
          NextFunction = 1
          NextBody = 1
          Builtins = { I32 = TypeId.create 1 } }

    let builtins context = context.Builtins

    let addModule context =
        ModuleId.create context.NextModule,
        { context with
            NextModule = context.NextModule + 1 }

    let addFunction context =
        FunctionId.create context.NextFunction,
        { context with
            NextFunction = context.NextFunction + 1 }

    let addBody context =
        BodyId.create context.NextBody,
        { context with
            NextBody = context.NextBody + 1 }
