namespace Buk.Semantics

open Buk.Base

type BuiltinTypes =
    { I32: TypeId
      U8: TypeId
      USize: TypeId
      Bool: TypeId
      Unit: TypeId
      Allocator: TypeId
      Box: TypeId
      AllocError: TypeId
      View: TypeId
      MutView: TypeId
      Span: TypeId
      MutableSpan: TypeId
      List: TypeId }

type SemanticContext =
    private
        { NextModule: int
          NextFunction: int
          NextBody: int
          NextLocal: int
          NextCleanup: int
          NextType: int
          NextField: int
          NextCase: int
          NextInterface: int
          NextConformance: int
          Builtins: BuiltinTypes }

[<RequireQualifiedAccess>]
module SemanticContext =
    let create () =
        { NextModule = 1
          NextFunction = 1
          NextBody = 1
          NextLocal = 1
          NextCleanup = 1
          NextType = 14
          NextField = 1
          NextCase = 1
          NextInterface = 1
          NextConformance = 1
          Builtins =
            { I32 = TypeId.create 1
              Bool = TypeId.create 2
              Unit = TypeId.create 3
              Allocator = TypeId.create 4
              Box = TypeId.create 5
              AllocError = TypeId.create 6
              U8 = TypeId.create 7
              USize = TypeId.create 8
              View = TypeId.create 9
              MutView = TypeId.create 10
              Span = TypeId.create 11
              MutableSpan = TypeId.create 12
              List = TypeId.create 13 } }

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

    let addLocal context =
        LocalId.create context.NextLocal,
        { context with
            NextLocal = context.NextLocal + 1 }

    let addCleanup context =
        CleanupId.create context.NextCleanup,
        { context with
            NextCleanup = context.NextCleanup + 1 }

    let addType context =
        TypeId.create context.NextType,
        { context with
            NextType = context.NextType + 1 }

    let addField context =
        FieldId.create context.NextField,
        { context with
            NextField = context.NextField + 1 }

    let addCase context =
        CaseId.create context.NextCase,
        { context with
            NextCase = context.NextCase + 1 }

    let addInterface context =
        InterfaceId.create context.NextInterface,
        { context with
            NextInterface = context.NextInterface + 1 }

    let addConformance context =
        ConformanceId.create context.NextConformance,
        { context with
            NextConformance = context.NextConformance + 1 }
