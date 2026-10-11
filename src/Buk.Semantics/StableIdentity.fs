// What this file is:
// Shared stable semantic identities for source and authenticated projection facts.
// What it does:
// Validates stable declaration keys and hashes canonical structural type shapes,
// callable contracts and relation descriptors without allocating semantic IDs.
// Why and how:
// Binding needs these identities before projection for canonical failure sets.
// Projection adapters use these same pure builders; byte spelling stays stable.
namespace Buk.Semantics

open System
open System.Text
open System.Text.RegularExpressions
open System.Globalization
open Buk.Base

type StableKey = private StableKey of string

// StableKey validates finite canonical identity spelling before exposing its value.
[<RequireQualifiedAccess>]
module StableKey =
    let private pattern =
        Regex("^[A-Za-z][A-Za-z0-9_]*(?:[./-][A-Za-z0-9_]+)*$", RegexOptions.CultureInvariant)

    // Generated steps (decision ID1): a closure or defer thunk is keyed by its parent's key (its
    // declaration's, or its enclosing closure's or defer's) followed by `closure/<n>` or
    // `defer/<n>`, and a closure's environment type by its closure's key followed by the leaf
    // `environment`.
    let private generatedKinds = [| "closure"; "defer" |]

    let private declarationKinds =
        [| "type"; "function"; "interface"; "const"; "alias"; "conformance"; "ffi" |]

    [<Literal>]
    let private EnvironmentLeaf = "environment"

    // A declaration key holds at most 240 characters. A generated key appends compiler-derived
    // steps to an already valid declaration key, one per enclosing closure or defer, so its own
    // documented cap is 1024: nesting deep enough to exceed it is reported (BKI101) at creation.
    [<Literal>]
    let private MaximumDeclarationLength = 240

    [<Literal>]
    let private MaximumGeneratedLength = 1024

    // True when the key's first generated step (a `closure` or `defer` at a kind position) follows
    // a declaration prefix: `<package>/<module>/<kind>/<name>` for a declaration kind, then only
    // `member/<name>` or `default/<name>` steps; or, for a compiler-owned `buk.*` root, a
    // structural member (`.../member/<name>`), which owns its thunks. Only such keys are generated
    // keys and take the generated cap. Kinds are read by position, never by searching the text.
    let private hasGeneratedSteps (value: string) =
        let parts = value.Split('/')
        let compilerOwned = parts[0].StartsWith("buk.", StringComparison.Ordinal)
        let start = if compilerOwned then 1 else 2

        let generatedAt index =
            index < parts.Length - 1 && Array.contains parts[index] generatedKinds

        match seq { start..2 .. parts.Length - 1 } |> Seq.tryFind generatedAt with
        | None -> false
        | Some first when compilerOwned -> first >= start + 2 && parts[first - 2] = "member"
        | Some first ->
            first >= 4
            && Array.contains parts[2] declarationKinds
            && seq { 4..2 .. first - 2 }
               |> Seq.forall (fun index -> parts[index] = "member" || parts[index] = "default")

    let create value =
        if
            not (String.IsNullOrWhiteSpace value)
            && value.Length <= MaximumGeneratedLength
            && pattern.IsMatch value
            && (value.Length <= MaximumDeclarationLength || hasGeneratedSteps value)
        then
            Ok(StableKey value)
        else
            Error $"BKI101 invalid stable key '{value}'"

    /// The key spelling of a generated function below `owner` (a declaration key): one
    /// `closure/<n>` or `defer/<n>` step per entry of `steps`, outermost first.
    let generated owner (steps: GeneratedStep list) =
        steps
        |> List.map (function
            | ClosureStep ordinal -> $"/closure/{ordinal}"
            | DeferStep ordinal -> $"/defer/{ordinal}")
        |> String.concat ""
        |> (+) owner

    /// The key spelling of the environment type of the closure keyed `closure`.
    let environment closure = closure + "/" + EnvironmentLeaf

    // The one display spelling of a generated step and of a closure's environment.
    let private generatedName kind ordinal = $"{kind}_{ordinal}"
    let private environmentName closureName = $"{closureName}_{EnvironmentLeaf}"

    /// The display name of a generated function: its last step, `closure_<n>` or `defer_<n>`.
    let generatedFunctionName (steps: GeneratedStep list) =
        match List.tryLast steps with
        | Some(ClosureStep ordinal) -> generatedName "closure" ordinal
        | Some(DeferStep ordinal) -> generatedName "defer" ordinal
        | None -> invalidOp "a generated function has at least one step"

    /// The display name of a closure's environment type.
    let generatedEnvironmentName steps =
        environmentName (generatedFunctionName steps)

    let value (StableKey value) = value

    // A key is read by position, never by searching its text for a keyword. Its grammar is a
    // root, then (for a package root) a module segment, then (kind, name) steps, and at most one
    // trailing leaf such as `Self`: `<package>/<module>/<kind>/<name>(/<kind>/<name>)*[/<leaf>]`,
    // or `buk.<namespace>/<kind>/<name>...` for a compiler-owned root. Only kind positions are
    // compared with kind words, so a package, module, declaration or member may be named like any
    // kind (`member`, `type`, `field`, ...).
    let private segments key = (value key).Split('/')

    // The segment index of the first step's kind.
    let private firstStep (segments: string array) =
        if segments[0].StartsWith("buk.", StringComparison.Ordinal) then
            1
        else
            2

    // The key's steps in order: (index of the kind segment, kind, name).
    let private steps key =
        let parts = segments key
        let start = firstStep parts

        [ for index in start..2 .. parts.Length - 2 -> index, parts[index], parts[index + 1] ]

    let private prefix key (index: int) =
        create (String.Join('/', segments key, 0, index)) |> Result.toOption

    // A step, as (owner key before it, kind, the path after the kind).
    let private stepAt key (index: int, kind: string, _: string) =
        let parts = segments key

        prefix key index
        |> Option.map (fun owner -> owner, kind, String.Join('/', parts, index + 1, parts.Length - index - 1))

    /// The name a key's declaration is shown by: its last segment, or for a generated step
    /// (decision ID1) `closure_<n>` / `defer_<n>`, and `closure_<n>_environment` for a closure's
    /// environment, exactly as the producer names them.
    let name key =
        let parts = segments key
        let start = firstStep parts

        let isKind index =
            index >= start && (index - start) % 2 = 0

        let generatedAt index =
            isKind index && Array.contains parts[index] generatedKinds

        let last = parts.Length - 1

        if
            last >= 2
            && parts[last] = EnvironmentLeaf
            && isKind last
            && generatedAt (last - 2)
        then
            environmentName (generatedName parts[last - 2] parts[last - 1])
        elif last >= 1 && generatedAt (last - 1) then
            generatedName parts[last - 1] parts[last]
        else
            parts[last]

    /// The last step whose kind is one of `kinds`: its owner key, kind and the path after it.
    let lastStep (kinds: string list) key =
        steps key
        |> List.filter (fun (_, kind, _) -> List.contains kind kinds)
        |> List.tryLast
        |> Option.bind (stepAt key)

    /// The first step whose kind is one of `kinds` (its owner is the shortest such prefix).
    let firstStepOf (kinds: string list) key =
        steps key
        |> List.tryFind (fun (_, kind, _) -> List.contains kind kinds)
        |> Option.bind (stepAt key)

    /// The owner and name of a member key: its last step, read by step parity from the root and
    /// module, is `member/<name>` and no leaf follows it.
    let memberOf key =
        let parts = segments key

        match steps key |> List.tryLast with
        | Some(index, "member", name) when index + 2 = parts.Length ->
            prefix key index |> Option.map (fun owner -> owner, name)
        | _ -> None


    let private segmentIs (text: string) start length (candidate: string) =
        candidate.Length = length
        && String.CompareOrdinal(text, start, candidate, 0, length) = 0

    /// True when a package-rooted key is a declaration key of the grammar:
    /// `<package>/<module>/<kind>/<name>` for a type, function, interface, constant (`const`),
    /// alias, conformance or foreign function (`ffi`), then only `member/<name>` or
    /// `default/<name>` steps, then only generated `closure/<n>` or `defer/<n>` steps (decision
    /// ID1), and no leaf but a closure's `environment`. A compiler-owned `buk.*` identity (a structural type
    /// or application and its members) has its own compiler-produced spelling and is not a
    /// package declaration key. Verification reads every declaration key, so this scans the text
    /// in place instead of splitting it.
    let isDeclarationKey key =
        let text = value key

        if text.StartsWith("buk.", StringComparison.Ordinal) then
            true
        else
            // Segment `index` (0-based) spans [start, finish); kinds sit at even indexes >= 2.
            let mutable valid = true
            let mutable index = 0
            let mutable start = 0
            // The kind of the last generated step (closure or defer), once one was read.
            let mutable lastGenerated = ""
            let mutable leaf = false

            while valid && start <= text.Length do
                let slash = text.IndexOf('/', start)
                let finish = if slash < 0 then text.Length else slash
                let length = finish - start

                if index = 2 then
                    let mutable kind = 0
                    valid <- false

                    while not valid && kind < declarationKinds.Length do
                        valid <- segmentIs text start length declarationKinds[kind]
                        kind <- kind + 1
                elif index > 2 && index % 2 = 0 then
                    let generatedStep =
                        segmentIs text start length "closure" || segmentIs text start length "defer"

                    let environment =
                        lastGenerated = "closure"
                        && finish = text.Length
                        && segmentIs text start length EnvironmentLeaf

                    if generatedStep then
                        lastGenerated <- text.Substring(start, length)
                        valid <- true
                    elif environment then
                        valid <- true
                        leaf <- true
                    else
                        valid <-
                            String.IsNullOrEmpty lastGenerated
                            && (segmentIs text start length "member" || segmentIs text start length "default")
                elif index > 2 && not (String.IsNullOrEmpty lastGenerated) then
                    // A generated step's name is its decimal ordinal.
                    let mutable digit = 0

                    while valid && digit < length do
                        valid <- Char.IsAsciiDigit text[start + digit]
                        digit <- digit + 1

                index <- index + 1
                start <- finish + 1

            valid && index >= 4 && (index % 2 = 0 || leaf)

    /// True when the key names a member of a type, interface or conformance.
    let isMember key = (memberOf key).IsSome

    /// True when one of the key's steps has kind `kind`.
    let hasStep kind key =
        steps key |> List.exists (fun (_, stepKind, _) -> stepKind = kind)

    /// True for a generic parameter of a conformance (`<conformance>/parameter/<name>`):
    /// such a key is symbolic wherever it appears, like a declaration's parameter.
    let isConformanceParameter key =
        match steps key |> List.tryLast with
        | Some(index, "parameter", _) when index + 2 = (segments key).Length ->
            prefix key index |> Option.exists (hasStep "conformance")
        | _ -> false

    /// The owner of a key that ends in the trailing leaf `name` (for example `<owner>/Self`).
    let ownerOfLeaf name key =
        let parts = segments key
        let start = firstStep parts

        if
            parts.Length > start
            && (parts.Length - start) % 2 = 1
            && parts[parts.Length - 1] = name
        then
            prefix key (parts.Length - 1)
        else
            None

    /// The key's root: its package name, or None for a compiler-owned `buk.*` root.
    let package key =
        let root = (segments key)[0]

        if root.StartsWith("buk.", StringComparison.Ordinal) then
            None
        else
            Some root

/// The contract flags that enter a callable type's structural identity, in identity order.
/// The semantic contract (`ofContract`) and the projected shape
/// (`CallableShapeContract.identityFlags`) both build it, so one record carries them to
/// `StableIdentity.callableTypeIdentity` and a new flag is one field, not another
/// positional argument at every caller.
type internal CallableIdentityFlags =
    { UnsafeCallerObligation: bool
      Scoped: bool
      Escaping: bool
      MustDrop: bool
      NoAlloc: bool
      NonBlocking: bool
      NoPanic: bool
      NoTrap: bool }

[<RequireQualifiedAccess>]
module internal CallableIdentityFlags =
    let ofContract (contract: CallableContract) : CallableIdentityFlags =
        { UnsafeCallerObligation = contract.UnsafeCallerObligation
          Scoped = contract.Scoped
          Escaping = contract.Escaping
          MustDrop = contract.MustDrop
          NoAlloc = contract.NoAlloc
          NonBlocking = contract.NonBlocking
          NoPanic = contract.NoPanic
          NoTrap = contract.NoTrap }

[<RequireQualifiedAccess>]
module internal StableIdentity =
    let declarationKey package moduleName kind name =
        StableKey.create $"{package}/{moduleName}/{kind}/{name}"
        |> Result.defaultWith invalidOp

    let nestedKey owner kind name =
        StableKey.create $"{StableKey.value owner}/{kind}/{name}"
        |> Result.defaultWith invalidOp

    let conformanceKey prefix target interfaceKey arguments =
        let head =
            StableKey.value target
            + ":"
            + StableKey.value interfaceKey
            + "["
            + (List.map StableKey.value arguments |> String.concat ",")
            + "]"

        StableKey.create $"{prefix}/conformance/{ContentHash.ofString head |> ContentHash.value}"
        |> Result.defaultWith invalidOp

    type ScalarAtom =
        | Value of ScalarConstantValue option
        | Parameter of StableKey
        | Associated of StableKey * StableKey * StableKey list * string
        | Unary of BoundUnaryOperator
        | Binary of BoundBinaryOperator

    let scalarNodeTokens valueType atom =
        let tokens =
            match atom with
            | Value(Some(ScalarFloatBits value)) -> [ "f"; value.ToString(CultureInfo.InvariantCulture) ]
            | Value(Some(ScalarInt32 value)) -> [ "i"; value.ToString(CultureInfo.InvariantCulture) ]
            | Value(Some(ScalarInt64 value)) -> [ "l"; value.ToString(CultureInfo.InvariantCulture) ]
            | Value(Some(ScalarUnsigned value)) -> [ "u"; value.ToString(CultureInfo.InvariantCulture) ]
            | Value(Some(ScalarBoolean value)) ->
                [ "b"
                  if value then "1" else "0" ]
            | Value None -> [ "invalid" ]
            | Parameter key -> [ "p"; StableKey.value key ]
            | Associated(subject, interfaceKey, arguments, name) ->
                [ "assoc"
                  StableKey.value subject
                  StableKey.value interfaceKey
                  Convert.ToHexString(Encoding.UTF8.GetBytes name)
                  arguments.Length.ToString(CultureInfo.InvariantCulture)
                  yield! arguments |> List.map StableKey.value ]
            | Unary operator ->
                [ match operator with
                  | BoundNegate -> "neg"
                  | BoundNot -> "not"
                  | BoundBitNot -> "bitnot"
                  | _ -> "invalid" ]
            | Binary operator ->
                [ match operator with
                  | BoundAdd -> "add"
                  | BoundSubtract -> "sub"
                  | BoundMultiply -> "mul"
                  | BoundDivide -> "div"
                  | BoundRemainder -> "rem"
                  | BoundBitAnd -> "bitand"
                  | BoundBitOr -> "bitor"
                  | BoundBitXor -> "bitxor"
                  | BoundShiftLeft -> "shl"
                  | BoundShiftRight -> "shr"
                  | BoundAnd -> "and"
                  | BoundOr -> "or"
                  | BoundEqual -> "eq"
                  | BoundNotEqual -> "ne"
                  | BoundLess -> "lt"
                  | BoundLessEqual -> "le"
                  | BoundGreater -> "gt"
                  | BoundGreaterEqual -> "ge"
                  | _ -> "invalid" ]

        StableKey.value valueType :: tokens

    let scalarConstantKey shape =
        let identity = shape |> ContentHash.ofString |> ContentHash.value

        StableKey.create $"buk.structural/constant/{identity}"
        |> Result.defaultWith invalidOp

    let private utf8 = UTF8Encoding(false, true)

    let private encodeIdentityText (value: string) =
        Convert.ToBase64String(utf8.GetBytes value)

    let effectIdentity domains blocking =
        (domains |> List.map EffectDomain.name |> String.concat ",")
        + ":"
        + (match blocking with
           | BlockingPolicy.NonBlocking -> "n"
           | BlockingPolicy.Blocking -> "b"
           | BlockingPolicy.BlockingUnknown -> "u")

    let relationPlace (place: BoundaryPlace) =
        let root =
            match place.Root with
            | ReceiverRoot -> "r"
            | EnvironmentRoot -> "e"
            | ResultRoot -> "o"
            | ParameterRoot index -> $"p{index}"

        String.concat "/" (root :: (place.Path |> List.map encodeIdentityText))

    let relationEvent (event: BoundaryEvent) =
        match event with
        | NextChange place -> "n:" + relationPlace place
        | Reset place -> "s:" + relationPlace place
        | Rewind place -> "w:" + relationPlace place
        | Release place -> "l:" + relationPlace place

    let relationAtom (relation: BoundaryRelation) =
        match relation with
        | Owned place -> "owned|" + relationPlace place
        | SharedBorrow(place, sources) ->
            "shared|"
            + relationPlace place
            + "|"
            + (sources |> List.map relationPlace |> String.concat ",")
        | ExclusiveBorrow(place, sources) ->
            "exclusive|"
            + relationPlace place
            + "|"
            + (sources |> List.map relationPlace |> String.concat ",")
        | BackedBy(place, sources) ->
            "backed|"
            + relationPlace place
            + "|"
            + (sources |> List.map relationPlace |> String.concat ",")
        | InvalidatedBy(place, event) -> "invalidated|" + relationPlace place + "|" + relationEvent event
        | RetainedUntil(place, event) -> "retained|" + relationPlace place + "|" + relationEvent event
        | GenerationBound(place, source) -> "generation|" + relationPlace place + "|" + relationPlace source
        | Disjoint(left, right) -> "disjoint|" + relationPlace left + "|" + relationPlace right
        | NoSuspendWhileLive place -> "nosuspend|" + relationPlace place
        | CrossingRequirement(place, fact) ->
            let value =
                match fact with
                | ShareRequired -> "share"
                | SendRequired -> "send"
                | SyncRequired -> "sync"
                | ThreadLocalRequired -> "thread-local"
                | NoSendRequired -> "no-send"
                | NoSuspendRequired -> "no-suspend"
                | StableAddressRequired -> "stable"

            "crossing|" + relationPlace place + "|" + value

    let relationHash descriptor =
        RelationDescriptor.relations descriptor
        |> List.map relationAtom
        |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
        |> String.concat "\n"
        |> fun value -> utf8.GetBytes(value + "\n")
        |> ContentHash.ofBytes

    let failureSetKey members =
        members
        |> List.map StableKey.value
        |> String.concat ","
        |> ContentHash.ofString
        |> ContentHash.value
        |> fun identity -> StableKey.create $"buk.structural/type/failure-set/{identity}"
        |> Result.defaultWith invalidOp

    let fixedArrayKey (elementTypeKey: StableKey) (lengthShape: string) =
        let identity =
            $"buk.native-fixed-array|{StableKey.value elementTypeKey}|{lengthShape}"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/native-array/{identity}"
        |> Result.defaultWith invalidOp

    let typeApplicationKey (templateKey: StableKey) (argumentKeys: StableKey list) =
        let identity =
            StableKey.value templateKey
            + "["
            + (argumentKeys |> List.map StableKey.value |> String.concat ",")
            + "]"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type-application/{identity}"
        |> Result.defaultWith invalidOp

    let typeConstructorKey (templateKey: StableKey) (argumentKeys: StableKey option list) =
        let identity =
            StableKey.value templateKey
            + "["
            + (argumentKeys
               |> List.map (Option.map StableKey.value >> Option.defaultValue "_")
               |> String.concat ",")
            + "]"
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type-constructor/{identity}"
        |> Result.defaultWith invalidOp

    let cFunctionPointerTypeKey convention parameters result =
        let convention = if convention = C then "c" else "winapi"

        let identity =
            convention
            + "|"
            + String.concat "," (parameters |> List.map StableKey.value)
            + "|"
            + StableKey.value result
            |> ContentHash.ofString
            |> ContentHash.value

        StableKey.create $"buk.structural/type/c-function/{identity}"
        |> Result.defaultWith invalidOp

    let tupleTypeKey elements =
        elements
        |> List.map StableKey.value
        |> String.concat ","
        |> ContentHash.ofString
        |> ContentHash.value
        |> fun identity -> StableKey.create $"buk.structural/type/tuple/{identity}"
        |> Result.defaultWith invalidOp

    let callableTypeIdentity
        (flags: CallableIdentityFlags)
        (invocation: PassingMode)
        (parameterModes: PassingMode list)
        referencedTypes
        execution
        effects
        (relationHashes: string list)
        (accesses: BoundaryAccess list)
        =
        let accessIdentity (value: BoundaryAccess) =
            let kind =
                match value.AccessKind with
                | AccessLook -> "l"
                | AccessChange -> "c"
                | AccessTake -> "t"
                | AccessInvalidate -> "i"
                | AccessRetain -> "r"

            kind + ":" + relationPlace value.Target

        String.concat
            "|"
            [ string flags.UnsafeCallerObligation
              string flags.Scoped
              string flags.Escaping
              string flags.MustDrop
              string flags.NoAlloc
              string flags.NonBlocking
              string flags.NoPanic
              string flags.NoTrap
              string invocation
              String.concat "," (parameterModes |> List.map string)
              String.concat "," (referencedTypes |> List.map StableKey.value)
              execution
              effects
              String.concat "," (relationHashes |> List.sort)
              String.concat "," (accesses |> List.map accessIdentity |> List.sort) ]
        |> ContentHash.ofString
        |> ContentHash.value
