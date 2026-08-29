namespace Buk.Semantics

open Buk.Base

type SharedOwnershipMember =
    | GetShared of TypeId
    | RetainShared
    | DowngradeShared of TypeId
    | ReleaseShared
    | UpgradeWeak of TypeId
    | ReleaseWeak

[<RequireQualifiedAccess>]
module Ownership =
    let trySharedMember kind name =
        match kind, name with
        | SharedType payload, "Get" -> Some(GetShared payload)
        | SharedType _, "Retain" -> Some RetainShared
        | SharedType payload, "Downgrade" -> Some(DowngradeShared payload)
        | SharedType _, "Release" -> Some ReleaseShared
        | WeakType payload, "Upgrade" -> Some(UpgradeWeak payload)
        | WeakType _, "Release" -> Some ReleaseWeak
        | _ -> None

    let isClaim =
        function
        | SharedType _
        | WeakType _ -> true
        | _ -> false
