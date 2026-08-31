namespace Buk.Semantics

open Buk.Base

type BuiltinTypeIdentity =
    | I32
    | I64
    | U8
    | U16
    | U32
    | USize
    | Bool
    | Unit
    | StringView
    | Allocator
    | AllocError
    | Box
    | View
    | MutView
    | Span
    | MutableSpan
    | List
    | SmallList
    | SmallListIterator
    | OwnedArray
    | Shared
    | Weak
    | Atomic
    | CVoid
    | CChar
    | CSChar
    | CUChar
    | CShort
    | CUShort
    | CInt
    | CUInt
    | CLong
    | CULong
    | CLongLong
    | CULongLong
    | CSize
    | CSSize
    | CFloat
    | CDouble
    | CWChar
    | CBool
    | Ptr
    | MutPtr
    | NullablePtr
    | NullableMutPtr
    | Out
    | OutPtr
    | Uninit

[<RequireQualifiedAccess>]
module BuiltinTypeIdentity =
    let all =
        [ I32, "i32"
          I64, "i64"
          U8, "u8"
          U16, "u16"
          U32, "u32"
          USize, "usize"
          Bool, "bool"
          Unit, "Unit"
          StringView, "StringView"
          Allocator, "Allocator"
          AllocError, "AllocError"
          Box, "Box"
          View, "View"
          MutView, "MutView"
          Span, "Span"
          MutableSpan, "MutableSpan"
          List, "List"
          SmallList, "SmallList"
          SmallListIterator, "SmallListIterator"
          OwnedArray, "OwnedArray"
          Shared, "Shared"
          Weak, "Weak"
          Atomic, "Atomic"
          CVoid, "C.Void"
          CChar, "C.Char"
          CSChar, "C.SChar"
          CUChar, "C.UChar"
          CShort, "C.Short"
          CUShort, "C.UShort"
          CInt, "C.Int"
          CUInt, "C.UInt"
          CLong, "C.Long"
          CULong, "C.ULong"
          CLongLong, "C.LongLong"
          CULongLong, "C.ULongLong"
          CSize, "C.Size"
          CSSize, "C.SSize"
          CFloat, "C.Float"
          CDouble, "C.Double"
          CWChar, "C.WChar"
          CBool, "C.Bool"
          Ptr, "Ptr"
          MutPtr, "MutPtr"
          NullablePtr, "NullablePtr"
          NullableMutPtr, "NullableMutPtr"
          Out, "Out"
          OutPtr, "OutPtr"
          Uninit, "Uninit" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd

    let stableKey identity = "buk.builtin/" + name identity

    let tryParseStableKey key =
        all
        |> List.tryPick (fun (identity, _) -> if stableKey identity = key then Some identity else None)

type BuiltinProtocolIdentity =
    | Allocator
    | Iterator
    | From
    | Result
    | Never
    | Rejected
    | Option

[<RequireQualifiedAccess>]
module BuiltinProtocolIdentity =
    let all =
        [ Allocator, "Allocator"
          Iterator, "Iterator"
          From, "From"
          Result, "Result"
          Never, "Never"
          Rejected, "Rejected"
          Option, "Option" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd

    let stableKey identity = "buk.protocol/" + name identity

    let is identity spelling = tryParse spelling = Some identity
    let allocatorInterfaceId = InterfaceId.create 0
