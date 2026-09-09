// What this file is:
// The FfiHeader C declaration generator.
// What it does:
// Renders represented exported types and explicit C exports from a bound module.
// Why and how:
// Each referenced type first passes FfiBinding.requireValue; rendering consumes those
// shapes in module order and balances packing pragmas around individual aggregates.

namespace Buk.Semantics

open System
open System.Text

[<RequireQualifiedAccess>]
module FfiHeader =
    let private scalar =
        function
        | CVoid -> "void"
        | CChar -> "char"
        | CSChar -> "signed char"
        | CUChar -> "unsigned char"
        | CShort -> "short"
        | CUShort -> "unsigned short"
        | CInt -> "int"
        | CUInt -> "unsigned int"
        | CLong -> "long"
        | CULong -> "unsigned long"
        | CLongLong -> "long long"
        | CULongLong -> "unsigned long long"
        | CSize -> "size_t"
        | CSSize -> "ptrdiff_t"
        | CFloat -> "float"
        | CDouble -> "double"
        | CWChar -> "wchar_t"
        | CBool -> "_Bool"

    let rec private declaration value name =
        match value with
        | CScalarValue scalar' -> $"{scalar scalar'} {name}".TrimEnd()
        | CPointerValue(kind, payload) ->
            let pointerName = "*" + name

            match kind with
            | ReadPointer
            | NullableReadPointer -> declaration payload ("const " + pointerName)
            | MutablePointer
            | NullableMutablePointer
            | OutValue
            | OutPointer
            | Uninitialized -> declaration payload pointerName
        | CFixedArrayValue(element, length) -> declaration element $"{name}[{length}]"
        | CStructValue(typeName, _, _) -> $"{typeName} {name}".TrimEnd()
        | CUnionValue(typeName, _, _) -> $"{typeName} {name}".TrimEnd()
        | CFunctionPointerValue(convention, parameters, result) ->
            let parameters =
                match parameters with
                | [] -> "void"
                | values ->
                    values
                    |> List.mapi (fun index parameter -> declaration parameter $"arg{index}")
                    |> String.concat ", "

            let convention = if convention = WinApi then "__stdcall " else ""
            declaration result $"({convention}*{name})({parameters})"
        | CUnsafeValue _ -> invalidOp "verified C header contains an unsupported declarator"

    let generate (module': BoundModule) =
        let builtins = SemanticContext.builtins module'.Context

        let definitions =
            module'.Types |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let arrays =
            module'.FixedArrays |> List.map (fun value -> value.TypeId, value) |> Map.ofList

        let functions =
            module'.Functions
            |> List.map (fun value -> value.FunctionId, value)
            |> Map.ofList

        let safe typeId =
            FfiBinding.requireValue
                builtins
                (fun typeId -> Map.tryFind typeId definitions)
                (fun typeId -> Map.tryFind typeId arrays)
                typeId

        // Selection/rendering follows module order; there is no dependency topological sort
        // or target calling-convention classification in this header-generation pass.
        let representedTypes =
            module'.Types
            |> List.filter (fun definition -> definition.Exported && definition.Representation.IsSome)
            |> List.map (fun definition -> safe definition.TypeId |> Result.map (fun value -> definition, value))

        let exports =
            module'.CExports
            |> List.map (fun (functionId, symbol) ->
                match Map.tryFind functionId functions with
                | None -> Error $"FFI020 C export '{symbol}' has no semantic body"
                | Some function' ->
                    function'.Parameters
                    |> List.map (fun parameter ->
                        safe parameter.Type |> Result.map (fun value -> parameter.Name, value))
                    |> List.fold
                        (fun state value ->
                            state
                            |> Result.bind (fun values -> value |> Result.map (fun value -> value :: values)))
                        (Ok [])
                    |> Result.bind (fun reversed ->
                        safe function'.ResultType
                        |> Result.map (fun result -> symbol, List.rev reversed, result)))

        let collect values =
            values
            |> List.fold
                (fun state value ->
                    state
                    |> Result.bind (fun items -> value |> Result.map (fun item -> item :: items)))
                (Ok [])
            |> Result.map List.rev

        collect representedTypes
        |> Result.bind (fun representedTypes ->
            collect exports
            |> Result.map (fun exports ->
                let guard =
                    module'.Name
                    |> Seq.map (fun character ->
                        if Char.IsLetterOrDigit character then
                            Char.ToUpperInvariant character
                        else
                            '_')
                    |> Seq.toArray
                    |> String
                    |> fun value -> $"BUK_{value}_H"

                let lines = ResizeArray<string>()
                lines.Add $"#ifndef {guard}"
                lines.Add $"#define {guard}"
                lines.Add "#include <stddef.h>"
                lines.Add "#include <stdbool.h>"
                lines.Add ""

                for definition, value in representedTypes do
                    match value with
                    | CStructValue(name, representation, fields) ->
                        match representation with
                        | PackedCRepresentation packing -> lines.Add $"#pragma pack(push, {packing})"
                        | _ -> ()

                        lines.Add $"typedef struct {name} {{"

                        fields
                        |> List.iter (fun (field, value) -> lines.Add $"    {declaration value field};")

                        lines.Add $"}} {name};"

                        match representation with
                        | PackedCRepresentation _ -> lines.Add "#pragma pack(pop)"
                        | _ -> ()
                    | CUnionValue(name, representation, fields) ->
                        match representation with
                        | PackedCRepresentation packing -> lines.Add $"#pragma pack(push, {packing})"
                        | _ -> ()

                        lines.Add $"typedef union {name} {{"

                        fields
                        |> List.iter (fun (field, value) ->
                            lines.Add $"    {declaration value (field.Replace('.', '_'))};")

                        lines.Add $"}} {name};"

                        match representation with
                        | PackedCRepresentation _ -> lines.Add "#pragma pack(pop)"
                        | _ -> ()
                    | value ->
                        let representation = declaration value ""
                        lines.Add $"typedef {representation} {definition.Name};"

                    lines.Add ""

                for symbol, parameters, result in exports do
                    let parameters =
                        parameters
                        |> List.map (fun (name, value) -> declaration value name)
                        |> function
                            | [] -> "void"
                            | values -> String.concat ", " values

                    lines.Add $"{declaration result symbol}({parameters});"

                lines.Add ""
                lines.Add $"#endif /* {guard} */"
                String.Join(Environment.NewLine, lines) + Environment.NewLine))
