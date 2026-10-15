// What this file is:
// UserDataProtection, the compiler's one owner of Windows current-user DPAPI.
// What it does:
// Protects and unprotects bytes with CryptProtectData/CryptUnprotectData in user scope
// (never machine scope) under a caller-chosen entropy that separates purposes.
// Why and how:
// Authority grants and receipts (FfiBindgen) and the persistent library cache key
// (LibraryCacheKey) both bind secrets to the current Windows user. One P/Invoke owner keeps
// the pinning and LocalFree discipline in one place. Windows only; callers choose their
// non-Windows policy themselves.
namespace Buk.Compiler

open System.Runtime.InteropServices
open System.Security.Cryptography

[<RequireQualifiedAccess>]
module internal UserDataProtection =
    [<Struct; StructLayout(LayoutKind.Sequential)>]
    type DataBlob =
        val mutable Size: int
        val mutable Data: nativeint

        new(size, data) = { Size = size; Data = data }

    [<DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)>]
    extern bool CryptProtectData(
        DataBlob& input,
        string description,
        DataBlob& entropy,
        nativeint reserved,
        nativeint prompt,
        uint32 flags,
        DataBlob& output
    )

    [<DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)>]
    extern bool CryptUnprotectData(
        DataBlob& input,
        nativeint description,
        DataBlob& entropy,
        nativeint reserved,
        nativeint prompt,
        uint32 flags,
        DataBlob& output
    )

    [<DllImport("kernel32.dll")>]
    extern nativeint LocalFree(nativeint memory)

    // CRYPTPROTECT_UI_FORBIDDEN: never prompt. User scope is the default (no LOCAL_MACHINE flag).
    let private uiForbidden = 1u

    // Both managed inputs remain pinned until the native call and output copy finish.
    // DPAPI owns the returned buffer, so release it with LocalFree even on copy failure.
    let private dataProtection unprotect (input: byte array) (entropy: byte array) =
        let inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned)
        let entropyHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned)
        let mutable output = DataBlob(0, 0n)

        try
            let mutable inputBlob = DataBlob(input.Length, inputHandle.AddrOfPinnedObject())

            let mutable entropyBlob =
                DataBlob(entropy.Length, entropyHandle.AddrOfPinnedObject())

            let succeeded =
                if unprotect then
                    CryptUnprotectData(&inputBlob, 0n, &entropyBlob, 0n, 0n, uiForbidden, &output)
                else
                    CryptProtectData(&inputBlob, null, &entropyBlob, 0n, 0n, uiForbidden, &output)

            if not succeeded then
                raise (CryptographicException(Marshal.GetLastWin32Error()))

            let result = Array.zeroCreate<byte> output.Size
            Marshal.Copy(output.Data, result, 0, result.Length)
            result
        finally
            if output.Data <> 0n then
                LocalFree output.Data |> ignore

            entropyHandle.Free()
            inputHandle.Free()

    /// Protects input for the current Windows user under entropy. Raises CryptographicException.
    let protect input entropy = dataProtection false input entropy

    /// Recovers bytes protected for the current Windows user under the same entropy.
    /// Raises CryptographicException for another user's blob, other entropy or corruption.
    let unprotect input entropy = dataProtection true input entropy
