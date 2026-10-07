// What this file is:
// The FfiBinding semantic-type to C-value conversion.
// What it does:
// Resolves admitted scalar, pointer, array and represented aggregate shapes for Ffi checks.
// Why and how:
// Caller lookups supply definitions; path-local visiting detects recursive conversion
// and reports the failing member path instead of guessing a C representation.

namespace Buk.Semantics

open Buk.Base

[<RequireQualifiedAccess>]
module FfiBinding =
    let tryScalar (builtins: BuiltinTypes) typeId =
        [ builtins.I8, CSChar
          builtins.U8, CUChar
          builtins.I16, CShort
          builtins.U16, CUShort
          builtins.I32, CInt
          builtins.U32, CUInt
          builtins.I64, CLongLong
          builtins.U64, CULongLong
          builtins.Unit, CVoid
          builtins.CVoid, CVoid
          builtins.CChar, CChar
          builtins.CSChar, CSChar
          builtins.CUChar, CUChar
          builtins.CShort, CShort
          builtins.CUShort, CUShort
          builtins.CInt, CInt
          builtins.CUInt, CUInt
          builtins.CLong, CLong
          builtins.CULong, CULong
          builtins.CLongLong, CLongLong
          builtins.CULongLong, CULongLong
          builtins.CSize, CSize
          builtins.CSSize, CSSize
          builtins.CFloat, CFloat
          builtins.CDouble, CDouble
          builtins.CWChar, CWChar
          builtins.CBool, CBool ]
        |> List.tryPick (fun (candidate, scalar) -> if candidate = typeId then Some scalar else None)

    let value
        (builtins: BuiltinTypes)
        (findDefinition: TypeId -> SemanticTypeDefinition option)
        (findFixedArray: TypeId -> SemanticFixedArray option)
        typeId
        =
        // The visiting set is path-local, so repeated sibling types are permitted. Pointer
        // pointees are also converted here; cycles there are rejected even though later
        // layout treats pointers as fixed-size. No numeric recursion/work cutoff is present.
        let rec visit path visiting current =
            match tryScalar builtins current with
            | Some scalar -> Ok(CScalarValue scalar)
            | None when Set.contains current visiting -> Error $"{path}: recursive value layout"
            | None ->
                match findFixedArray current, findDefinition current with
                | Some array, _ ->
                    match array.Length with
                    | DependentExtent _ -> Error $"{path}: C ABI requires a concrete array extent"
                    | KnownExtent length ->
                        visit (path + "[]") (Set.add current visiting) array.ElementTypeId
                        |> Result.map (fun element -> CFixedArrayValue(element, length))
                | None, Some definition ->
                    match definition.Kind with
                    | RawPointerType(kind, payload) ->
                        visit (path + " pointee") (Set.add current visiting) payload
                        |> Result.map (fun value -> CPointerValue(kind, value))
                    | CFunctionPointerType(convention, parameters, result) ->
                        parameters
                        |> List.fold
                            (fun state parameter ->
                                state
                                |> Result.bind (fun values ->
                                    visit (path + " parameter") (Set.add current visiting) parameter
                                    |> Result.map (fun value -> value :: values)))
                            (Ok [])
                        |> Result.map List.rev
                        |> Result.bind (fun parameters ->
                            visit (path + " result") (Set.add current visiting) result
                            |> Result.map (fun result -> CFunctionPointerValue(convention, parameters, result)))
                    | StructType
                    | UnionType
                    | FailureSetType _ ->
                        match definition.Representation with
                        | None -> Error $"{path}: '{definition.Name}' has default Buk representation"
                        | Some representation ->
                            let members =
                                if definition.Kind = UnionType then
                                    definition.Cases
                                    |> List.collect (fun case' ->
                                        case'.Fields
                                        |> List.map (fun field -> case'.Name + "." + field.Name, field.Type))
                                else
                                    definition.Fields |> List.map (fun field -> field.Name, field.Type)

                            members
                            |> List.fold
                                (fun state (name, memberType) ->
                                    state
                                    |> Result.bind (fun values ->
                                        visit (path + "." + name) (Set.add current visiting) memberType
                                        |> Result.map (fun value -> (name, value) :: values)))
                                (Ok [])
                            |> Result.bind (fun values ->
                                let values = List.rev values

                                if representation = TransparentRepresentation && values.Length <> 1 then
                                    Error $"{path}: transparent representation requires exactly one field"
                                elif definition.Kind = UnionType && representation = TransparentRepresentation then
                                    Error $"{path}: a union cannot be transparent"
                                elif definition.Kind = UnionType then
                                    Ok(CUnionValue(definition.Name, representation, values))
                                else
                                    Ok(CStructValue(definition.Name, representation, values)))
                    | OpaqueType payload when definition.Representation = Some TransparentRepresentation ->
                        visit (path + ".Value") (Set.add current visiting) payload
                        |> Result.map (fun value ->
                            CStructValue(definition.Name, TransparentRepresentation, [ "Value", value ]))
                    | _ -> Error $"{path}: '{definition.Name}' is not C ABI compatible"
                | None, None -> Error $"{path}: unknown type"

        visit "value" Set.empty typeId

    let requireValue builtins findDefinition findFixedArray typeId =
        value builtins findDefinition findFixedArray typeId
        |> Result.bind (fun value ->
            match value, Ffi.firstUnsafePath value with
            | CScalarValue CVoid, _ -> Ok value
            | _, Some path -> Error path
            | _, None -> Ok value)
