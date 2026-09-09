// What this file is:
// Ownership provides the completed-type classification for reference claims.
// What it does:
// Identifies Shared and Weak owners for consumers of semantic type facts.
// Why and how:
// Claim classification is independent of source member admission, which belongs
// to StorageBinding, and performs no declaration demand or ownership transition.
namespace Buk.Semantics

[<RequireQualifiedAccess>]
module Ownership =
    let isClaim =
        function
        | SharedType _
        | WeakType _ -> true
        | _ -> false
