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

type BuiltinProtocolIdentity =
    | Allocator
    | Iterator
    | From
    | Result
    | Never
    | Discharge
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
          Discharge, "Discharge"
          Rejected, "Rejected"
          Option, "Option" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd

    let is identity spelling = tryParse spelling = Some identity
    let allocatorInterfaceId = InterfaceId.create 0

[<RequireQualifiedAccess>]
type TrustedPrimitiveId =
    | WriteStandardError
    | WriteStandardOutput
    | WriteStandardOutputBytes
    | CurrentProcessArguments
    | CurrentProcessId
    | SpawnProcess
    | WaitProcess
    | CloseProcess
    | EnvironmentVariableExists
    | ProcessArgument
    | NativeCodeUnit
    | NativeCodeUnitEqualsByte
    | OpenFileRead
    | OpenFileReadUnits
    | ReadFileChunk
    | CloseFile
    | FindFirstFile
    | FindNextFile
    | CloseFind
    | FindDataIsDirectory
    | FindDataIsReparsePoint
    | WallClockTicks
    | MonotonicTicks
    | MonotonicFrequency
    | RuntimeSuspendOnce

[<RequireQualifiedAccess>]
module TrustedPrimitive =
    let all =
        [ TrustedPrimitiveId.WriteStandardError, "WriteStandardError"
          TrustedPrimitiveId.WriteStandardOutput, "WriteStandardOutput"
          TrustedPrimitiveId.WriteStandardOutputBytes, "WriteStandardOutputBytes"
          TrustedPrimitiveId.CurrentProcessArguments, "CurrentProcessArguments"
          TrustedPrimitiveId.CurrentProcessId, "CurrentProcessId"
          TrustedPrimitiveId.SpawnProcess, "SpawnProcess"
          TrustedPrimitiveId.WaitProcess, "WaitProcess"
          TrustedPrimitiveId.CloseProcess, "CloseProcess"
          TrustedPrimitiveId.EnvironmentVariableExists, "EnvironmentVariableExists"
          TrustedPrimitiveId.ProcessArgument, "ProcessArgument"
          TrustedPrimitiveId.NativeCodeUnit, "NativeCodeUnit"
          TrustedPrimitiveId.NativeCodeUnitEqualsByte, "NativeCodeUnitEqualsByte"
          TrustedPrimitiveId.OpenFileRead, "OpenFileRead"
          TrustedPrimitiveId.OpenFileReadUnits, "OpenFileReadUnits"
          TrustedPrimitiveId.ReadFileChunk, "ReadFileChunk"
          TrustedPrimitiveId.CloseFile, "CloseFile"
          TrustedPrimitiveId.FindFirstFile, "FindFirstFile"
          TrustedPrimitiveId.FindNextFile, "FindNextFile"
          TrustedPrimitiveId.CloseFind, "CloseFind"
          TrustedPrimitiveId.FindDataIsDirectory, "FindDataIsDirectory"
          TrustedPrimitiveId.FindDataIsReparsePoint, "FindDataIsReparsePoint"
          TrustedPrimitiveId.WallClockTicks, "WallClockTicks"
          TrustedPrimitiveId.MonotonicTicks, "MonotonicTicks"
          TrustedPrimitiveId.MonotonicFrequency, "MonotonicFrequency"
          TrustedPrimitiveId.RuntimeSuspendOnce, "RuntimeSuspendOnce" ]

    let tryParse name =
        all
        |> List.tryPick (fun (identity, spelling) -> if spelling = name then Some identity else None)

    let name identity =
        all |> List.find (fst >> (=) identity) |> snd
