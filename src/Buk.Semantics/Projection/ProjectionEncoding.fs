// What this file is:
// ProjectionCodec is the bounded BKI wire codec.
// What it does:
// Encodes and structurally decodes raw records, archive rows and signatures.
// Why and how:
// Decode bounds apply before semantic verification; decoding constructs no accepted bundle.
namespace Buk.Semantics

open System
open System.Buffers.Binary
open System.Collections.Generic
open System.IO
open System.Globalization
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open Buk.Base

module internal ProjectionCodec =
    open ProjectionIdentity

    [<AllowNullLiteral>]
    type private GenericHirDto() =
        // Private F# types give these accessors non-public visibility. Explicit
        // inclusion keeps the established JSON fields while the DTO stays local.
        [<System.Text.Json.Serialization.JsonInclude>]
        member val EncodedKind = "" with get, set

        [<System.Text.Json.Serialization.JsonInclude>]
        member val EncodedTypeKey = "" with get, set

        [<System.Text.Json.Serialization.JsonInclude>]
        member val EncodedKeys = Array.empty<string> with get, set

        [<System.Text.Json.Serialization.JsonInclude>]
        member val EncodedNumbers = Array.empty<int64> with get, set

        [<System.Text.Json.Serialization.JsonInclude>]
        member val EncodedFlags = Array.empty<bool> with get, set

        [<System.Text.Json.Serialization.JsonInclude>]
        member val EncodedTexts = Array.empty<string> with get, set

        [<System.Text.Json.Serialization.JsonInclude>]
        member val EncodedChildren = Array.empty<GenericHirDto> with get, set

    let utf8 = UTF8Encoding(false, true)
    let magic = utf8.GetBytes "BUKBKI01"

    let maxArchiveBytes = 16L * 1024L * 1024L
    let maxSectionBytes = 4 * 1024 * 1024
    let maxSections = 256
    let maxRows = 16384
    let maxStringBytes = maxSectionBytes

    let encodeText (value: string) =
        Convert.ToBase64String(utf8.GetBytes value)

    let decodeText (value: string) =
        try
            let bytes = Convert.FromBase64String value

            if bytes.Length > maxStringBytes then
                Error(Malformed "BKI102 encoded string exceeds limit")
            else
                Ok(utf8.GetString bytes)
        with
        | :? FormatException -> Error(Malformed "BKI103 invalid base64 string")
        | :? DecoderFallbackException -> Error(Malformed "BKI104 invalid UTF-8")

    let private splitRows (value: string) =
        if value = "\n" then
            Ok []
        elif not (value.EndsWith('\n')) || value.Contains('\r') || value.Length = 0 then
            Error(Malformed "BKI138 noncanonical row framing")
        elif value |> Seq.filter ((=) '\n') |> Seq.truncate (maxRows + 1) |> Seq.length > maxRows then
            Error(Malformed "BKI139 oversized or empty row set")
        else
            let rows = value.Substring(0, value.Length - 1).Split('\n') |> Array.toList

            if rows.Length > maxRows || rows |> List.exists String.IsNullOrEmpty then
                Error(Malformed "BKI139 oversized or empty row set")
            else
                Ok rows

    // Every row-based section is read here, during verify and lazy loads alike, outside the
    // archive reader's own handler: invalid UTF-8 is a located BKI104, never an exception.
    let decodeRows (bytes: byte array) =
        let decoded =
            try
                Ok(utf8.GetString bytes)
            with :? DecoderFallbackException ->
                Error(Malformed "BKI104 invalid UTF-8")

        decoded |> Result.bind splitRows

    let hashText (value: string) =
        ContentHash.ofBytes (utf8.GetBytes value)

    let key (value: string) =
        StableKey.create value |> Result.mapError Malformed

    let contentHash (value: string) =
        ContentHash.tryParse value
        |> Option.map Ok
        |> Option.defaultValue (Error(Malformed $"BKI105 invalid content hash '{value}'"))

    let collect values =
        values
        |> List.fold
            (fun state value ->
                state
                |> Result.bind (fun accumulated -> value |> Result.map (fun item -> item :: accumulated)))
            (Ok [])
        |> Result.map List.rev

    let canonicalRows (rows: string list) =
        rows
        |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
        |> String.concat "\n"
        |> fun value -> value + "\n"

    let optionHash (value: ContentHash option) =
        match value with
        | Some hash -> ContentHash.value hash
        | None -> "-"

    let parseOptionHash (value: string) =
        if value = "-" then
            Ok None
        else
            contentHash value |> Result.map Some

    let splitDelimited delimiter limit problem (value: string) =
        if value |> Seq.filter ((=) delimiter) |> Seq.truncate limit |> Seq.length >= limit then
            Error(Malformed problem)
        else
            Ok(value.Split delimiter)

    let splitTabs fields (value: string) =
        splitDelimited '\t' fields "BKI144 tab-separated field count exceeds limit" value
        |> Result.bind (fun values ->
            if values.Length = fields then
                Ok values
            else
                Error(Malformed "BKI144 invalid tab-separated field count"))

    let parseHashes (value: string) =
        splitDelimited ',' maxRows "BKI140 comma-separated value count exceeds limit" value
        |> Result.bind (fun values ->
            let values =
                if String.IsNullOrEmpty value then
                    []
                else
                    values |> Array.toList

            if
                values <> List.sort values
                || values.Length <> (values |> Set.ofList |> Set.count)
            then
                Error(Malformed "BKI137 noncanonical content hash list")
            else
                values |> List.map contentHash |> collect)

    let splitComma (value: string) =
        if String.IsNullOrEmpty value then
            Ok []
        else
            splitDelimited ',' maxRows "BKI140 comma-separated value count exceeds limit" value
            |> Result.map Array.toList

    let encodeEffectContract (value: EffectContract) =
        StableIdentity.effectIdentity value.Domains value.Blocking

    let decodeEffectContract value =
        splitDelimited ':' 2 "BKI156 invalid effect contract" value
        |> Result.bind (function
            | [| domains; blocking |] ->
                splitDelimited ',' maxRows "BKI156 effect domain count exceeds limit" domains
                |> Result.bind (fun values ->
                    let names =
                        if String.IsNullOrEmpty domains then
                            []
                        else
                            values |> Array.toList

                    let parsed = names |> List.map EffectDomain.tryParse

                    if parsed |> List.exists Option.isNone then
                        Error(Malformed "BKI156 unknown effect domain")
                    else
                        let domains = parsed |> List.choose id

                        let canonical =
                            EffectDomain.all
                            |> List.choose (fun (domain, name) ->
                                if List.contains domain domains then Some name else None)

                        if names <> canonical then
                            Error(Malformed "BKI156 noncanonical effect domains")
                        else
                            match blocking with
                            | "n" -> Ok BlockingPolicy.NonBlocking
                            | "b" -> Ok BlockingPolicy.Blocking
                            | "u" -> Ok BlockingPolicy.BlockingUnknown
                            | _ -> Error(Malformed "BKI156 invalid Blocking classification")
                            |> Result.map (fun blocking ->
                                { Domains = domains
                                  Blocking = blocking }))
            | _ -> Error(Malformed "BKI156 invalid effect contract"))

    let relationPlace = RelationAtom.ofPlace
    let relationEvent = RelationAtom.ofEvent
    let relationAtom = RelationAtom.render

    let parsePlace (value: string) =
        splitDelimited '/' 256 "BKI141 boundary place depth exceeds limit" value
        |> Result.bind (fun parts ->
            match parts |> Array.toList with
            | [] -> Error(Malformed "BKI106 empty boundary place")
            | root :: path ->
                let rootResult =
                    if root = "r" then
                        Ok ReceiverRoot
                    elif root = "e" then
                        Ok EnvironmentRoot
                    elif root = "o" then
                        Ok ResultRoot
                    elif root.StartsWith("p", StringComparison.Ordinal) then
                        match Int32.TryParse(root.AsSpan 1) with
                        | true, index when index >= 0 -> Ok(ParameterRoot index)
                        | _ -> Error(Malformed "BKI107 invalid boundary parameter")
                    else
                        Error(Malformed "BKI108 invalid boundary root")

                rootResult
                |> Result.bind (fun parsedRoot ->
                    path
                    |> List.map decodeText
                    |> collect
                    |> Result.map (fun parsedPath -> { Root = parsedRoot; Path = parsedPath })))

    let encodeLockOrder (summary: LockOrderSummary) =
        let edge value =
            relationPlace value.Before + ">" + relationPlace value.After

        String.concat
            "!"
            [ if summary.Unknown then "1" else "0"
              summary.Acquisitions |> List.map relationPlace |> String.concat ","
              summary.Edges |> List.map edge |> String.concat "," ]

    let decodeLockOrder (value: string) =
        let places value =
            splitComma value |> Result.bind (List.map parsePlace >> collect)

        let edge value =
            splitDelimited '>' 2 "BKI155 invalid lock-order edge" value
            |> Result.bind (function
                | [| before; after |] ->
                    parsePlace before
                    |> Result.bind (fun before ->
                        parsePlace after |> Result.map (fun after -> { Before = before; After = after }))
                | _ -> Error(Malformed "BKI155 invalid lock-order edge"))

        splitDelimited '!' 3 "BKI155 invalid lock-order summary" value
        |> Result.bind (function
            | [| unknown; acquisitions; edges |] ->
                (match unknown with
                 | "0" -> Ok false
                 | "1" -> Ok true
                 | _ -> Error(Malformed "BKI155 invalid lock-order unknown flag"))
                |> Result.bind (fun unknown ->
                    places acquisitions
                    |> Result.bind (fun acquisitions ->
                        splitComma edges
                        |> Result.bind (List.map edge >> collect)
                        |> Result.bind (fun edges ->
                            let summary = LockOrderSummary.create acquisitions edges unknown

                            if summary.Acquisitions = acquisitions && summary.Edges = edges then
                                Ok summary
                            else
                                Error(Malformed "BKI155 noncanonical lock-order summary"))))
            | _ -> Error(Malformed "BKI155 invalid lock-order summary"))

    let parseEvent (value: string) =
        if value.Length < 3 || value[1] <> ':' then
            Error(Malformed "BKI109 invalid boundary event")
        else
            parsePlace (value.Substring 2)
            |> Result.bind (fun place ->
                match value[0] with
                | 'n' -> Ok(NextChange place)
                | 's' -> Ok(Reset place)
                | 'w' -> Ok(Rewind place)
                | 'l' -> Ok(Release place)
                | _ -> Error(Malformed "BKI109 invalid boundary event"))

    let private parsePlainRelationAtom (line: string) =
        let sources (value: string) =
            splitDelimited ',' maxRows "BKI140 relation source count exceeds limit" value
            |> Result.bind (
                Array.filter (String.IsNullOrEmpty >> not)
                >> Array.toList
                >> List.map parsePlace
                >> collect
            )

        splitDelimited '|' 4 "BKI142 relation field count exceeds limit" line
        |> Result.bind (function
            | [| "owned"; place |] -> parsePlace place |> Result.map Owned
            | [| "shared"; place; values |] ->
                parsePlace place
                |> Result.bind (fun place -> sources values |> Result.map (fun values -> SharedBorrow(place, values)))
            | [| "exclusive"; place; values |] ->
                parsePlace place
                |> Result.bind (fun place ->
                    sources values |> Result.map (fun values -> ExclusiveBorrow(place, values)))
            | [| "backed"; place; values |] ->
                parsePlace place
                |> Result.bind (fun place -> sources values |> Result.map (fun values -> BackedBy(place, values)))
            | [| "invalidated"; place; event |] ->
                parsePlace place
                |> Result.bind (fun place -> parseEvent event |> Result.map (fun event -> InvalidatedBy(place, event)))
            | [| "retained"; place; event |] ->
                parsePlace place
                |> Result.bind (fun place -> parseEvent event |> Result.map (fun event -> RetainedUntil(place, event)))
            | [| "generation"; place; source |] ->
                parsePlace place
                |> Result.bind (fun place ->
                    parsePlace source |> Result.map (fun source -> GenerationBound(place, source)))
            | [| "prior"; place; source |] ->
                parsePlace place
                |> Result.bind (fun place ->
                    parsePlace source |> Result.map (fun source -> PriorBackedBy(place, source)))
            | [| "disjoint"; left; right |] ->
                parsePlace left
                |> Result.bind (fun left -> parsePlace right |> Result.map (fun right -> Disjoint(left, right)))
            | [| "nosuspend"; place |] -> parsePlace place |> Result.map NoSuspendWhileLive
            | [| "crossing"; place; fact |] ->
                parsePlace place
                |> Result.bind (fun place ->
                    match fact with
                    | "share" -> Ok(CrossingRequirement(place, ShareRequired))
                    | "send" -> Ok(CrossingRequirement(place, SendRequired))
                    | "sync" -> Ok(CrossingRequirement(place, SyncRequired))
                    | "thread-local" -> Ok(CrossingRequirement(place, ThreadLocalRequired))
                    | "no-send" -> Ok(CrossingRequirement(place, NoSendRequired))
                    | "no-suspend" -> Ok(CrossingRequirement(place, NoSuspendRequired))
                    | "stable" -> Ok(CrossingRequirement(place, StableAddressRequired))
                    | _ -> Error(Malformed "BKI110 invalid crossing fact"))
            | _ -> Error(Malformed "BKI111 invalid relation atom"))

    // Decision FR1: `failure:<atom>` wraps one result-shaped atom of the failure payload;
    // RelationDescriptor.create refuses a nested failure or an inner kind it does not admit.
    let parseRelationAtom (line: string) =
        if line.StartsWith("failure:", StringComparison.Ordinal) then
            parsePlainRelationAtom (line.Substring "failure:".Length)
            |> Result.map FailureRelation
        else
            parsePlainRelationAtom line

    let encodeCompilerPrimitive =
        function
        | None -> "-"
        | Some SuspendExecution -> "suspend-execution"
        | Some ProcessArgumentCount -> "process-argument-count"
        | Some ProcessArgument -> "process-argument"

    let decodeCompilerPrimitive =
        function
        | "-" -> Ok None
        | "suspend-execution" -> Ok(Some SuspendExecution)
        | "process-argument-count" -> Ok(Some ProcessArgumentCount)
        | "process-argument" -> Ok(Some ProcessArgument)
        | _ -> Error(Malformed "BKI155 invalid compiler primitive")

    let encodeConcurrencyPrimitive =
        function
        | None -> "-"
        | Some RuntimeHostEntry -> "runtime-host-entry"
        | Some RuntimeScopeSpawn -> "runtime-scope-spawn"
        | Some MutexAcquire -> "mutex-acquire"
        | Some MutexScopedAcquire -> "mutex-scoped-acquire"
        | Some RwLockReadAcquire -> "rwlock-read-acquire"
        | Some RwLockWriteAcquire -> "rwlock-write-acquire"
        | Some RwLockScopedReadAcquire -> "rwlock-scoped-read-acquire"
        | Some RwLockScopedWriteAcquire -> "rwlock-scoped-write-acquire"
        | Some LockGuardRelease -> "lock-guard-release"
        | Some RetainedCallbackStart -> "retained-callback-start"
        | Some RetainedCallbackFinish -> "retained-callback-finish"
        | Some StructuredCallbackScope -> "structured-callback-scope"
        | Some StructuredChildStart -> "structured-child-start"

    let decodeConcurrencyPrimitive =
        function
        | "-" -> Ok None
        | "runtime-host-entry" -> Ok(Some RuntimeHostEntry)
        | "runtime-scope-spawn" -> Ok(Some RuntimeScopeSpawn)
        | "mutex-acquire" -> Ok(Some MutexAcquire)
        | "mutex-scoped-acquire" -> Ok(Some MutexScopedAcquire)
        | "rwlock-read-acquire" -> Ok(Some RwLockReadAcquire)
        | "rwlock-write-acquire" -> Ok(Some RwLockWriteAcquire)
        | "rwlock-scoped-read-acquire" -> Ok(Some RwLockScopedReadAcquire)
        | "rwlock-scoped-write-acquire" -> Ok(Some RwLockScopedWriteAcquire)
        | "lock-guard-release" -> Ok(Some LockGuardRelease)
        | "retained-callback-start" -> Ok(Some RetainedCallbackStart)
        | "retained-callback-finish" -> Ok(Some RetainedCallbackFinish)
        | "structured-callback-scope" -> Ok(Some StructuredCallbackScope)
        | "structured-child-start" -> Ok(Some StructuredChildStart)
        | _ -> Error(Malformed "BKI156 invalid concurrency primitive")

    let encodeRuntimeLinkRole =
        function
        | None -> "-"
        | Some ForeignThreadStartSupport -> "foreign-thread-start"
        | Some ForeignThreadJoinSupport -> "foreign-thread-join"

    let decodeRuntimeLinkRole =
        function
        | "-" -> Ok None
        | "foreign-thread-start" -> Ok(Some ForeignThreadStartSupport)
        | "foreign-thread-join" -> Ok(Some ForeignThreadJoinSupport)
        | _ -> Error(Malformed "BKI157 invalid runtime link role")

    let encodeTakeFailureDisposition =
        function
        | ReturnedContract -> "r"
        | TransferredContract key -> "t:" + StableKey.value key
        | DischargedContract key -> "d:" + StableKey.value key
        | EnvironmentDischargedContract key -> "e:" + StableKey.value key
        | CommittedContract key -> "c:" + StableKey.value key
        | InvokedContract key -> "i:" + StableKey.value key
        | ReclaimedContract key -> "k:" + StableKey.value key

    /// The canonical order of take-failure dispositions (decision ID1b): parameters by index and
    /// each parameter's dispositions by their stable-key spelling, never by a dense semantic ID.
    /// Producers and the encoder use it, so in-memory and decoded contracts agree.
    let canonicalTakeFailures (values: (int * TakeFailureDispositionContract list) list) =
        values
        |> List.sortBy fst
        |> List.map (fun (index, dispositions) ->
            index,
            dispositions
            |> List.sortWith (fun left right ->
                String.CompareOrdinal(encodeTakeFailureDisposition left, encodeTakeFailureDisposition right)))

    /// Whether take-failure rows are in their one canonical form (canonicalTakeFailures): each
    /// parameter once, each parameter's dispositions distinct and in canonical order. The index
    /// and capsule verifiers check this form, never a structural sort of the contract cases,
    /// which orders a Returned before a Committed disposition the other way (TV-12b).
    let isCanonicalTakeFailures (rows: (int * TakeFailureDispositionContract list) list) =
        let indexes = rows |> List.map fst

        indexes = List.distinct indexes
        && (rows
            |> List.forall (fun (_, dispositions) -> dispositions = List.distinct dispositions))
        && rows = canonicalTakeFailures rows

    /// Decoded take-failure rows in canonical parameter order: indexes increasing, each at most
    /// once (canonicalTakeFailures, decision ID1b); any other order is refused (BKI154).
    let canonicalTakeFailureRows (rows: (int * TakeFailureDispositionContract list) list) =
        let indexes = rows |> List.map fst

        if indexes <> (indexes |> List.distinct |> List.sort) then
            Error(Malformed "BKI154 noncanonical take-failure parameters")
        else
            Ok rows

    /// The one spelling of Take retention rows (C6 B2, CLOSEOUT-C6-RETENTION1): `index=h:p.p` per Take
    /// position, positions increasing, `h` 1 when the value may be handed back, the retaining positions
    /// increasing. Producers publish them in this order, so in-memory and decoded contracts agree.
    let encodeTakeRetentions (values: (int * TakeRetention) list) =
        values
        |> List.sortBy fst
        |> List.map (fun (index, retention) ->
            let positions =
                retention.RetainedIn |> List.sort |> List.map string |> String.concat "."

            $"{index}={(if retention.HandsBack then 1 else 0)}:{positions}")
        |> String.concat ","

    /// Decoded Take retention rows, refused unless canonical (BKI154): positions increasing and distinct,
    /// each row's retaining positions increasing and distinct.
    let decodeTakeRetentions (value: string) =
        let malformed () =
            Error(Malformed "BKI154 noncanonical take-retention rows")

        let increasing (values: int list) =
            values |> List.pairwise |> List.forall (fun (left, right) -> left < right)

        // Only the canonical decimal spelling of a value: no leading zero, sign or padding, so
        // every accepted row is exactly what the encoder emits for it (rev-c6-3 R1-2).
        let number (text: string) =
            match
                System.Int32.TryParse(
                    text,
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture
                )
            with
            | true, parsed when text = string parsed -> Some parsed
            | _ -> None

        let row (text: string) =
            match text.Split('=') with
            | [| index; summary |] ->
                match summary.Split(':'), number index with
                | [| handsBack; positions |], Some index when handsBack = "0" || handsBack = "1" ->
                    let retained =
                        if positions = "" then
                            Some []
                        else
                            positions.Split('.')
                            |> Array.toList
                            |> List.map number
                            |> List.fold
                                (fun state item -> Option.map2 (fun items item -> items @ [ item ]) state item)
                                (Some [])

                    retained
                    |> Option.filter increasing
                    |> Option.map (fun retained ->
                        index,
                        { HandsBack = handsBack = "1"
                          RetainedIn = retained })
                | _ -> None
            | _ -> None

        if value = "" then
            Ok []
        else
            let rows = value.Split(',') |> Array.toList |> List.map row

            if rows |> List.forall Option.isSome then
                let rows = rows |> List.choose id

                if increasing (rows |> List.map fst) then
                    Ok rows
                else
                    malformed ()
            else
                malformed ()

    let encodeConstraint (value: ConstraintContract) =
        String.concat
            ":"
            [ StableKey.value value.SubjectTypeKey
              StableKey.value value.InterfaceKey
              value.ArgumentTypeKeys |> List.map StableKey.value |> String.concat "," ]

    let parseConstraint (value: string) =
        match value.Split(':') with
        | [| subject; interface'; arguments |] ->
            key subject
            |> Result.bind (fun subject ->
                key interface'
                |> Result.bind (fun interface' ->
                    (if String.IsNullOrEmpty arguments then
                         Ok []
                     else
                         splitComma arguments |> Result.bind (List.map key >> collect))
                    |> Result.map (fun arguments ->
                        { SubjectTypeKey = subject
                          InterfaceKey = interface'
                          ArgumentTypeKeys = arguments })))
        | _ -> Error(Malformed "BKI113 invalid constraint")

    // Decode a finite prefix recipe, charging nodes and depth before recursion.
    // No evaluation or trusted semantic value is produced at this raw boundary.
    let decodeScalarConstant (value: string) =
        let tokens = value.Split(',')
        let mutable index = 0
        let mutable work = 0

        let invalid () =
            Error(Malformed "BKI158 malformed scalar constant recipe")

        let rec node depth =
            work <- work + 1

            if depth > 128 || work > 65536 || index + 1 >= tokens.Length then
                invalid ()
            else
                let typeText, tag = tokens[index], tokens[index + 1]
                index <- index + 2

                key typeText
                |> Result.bind (fun typeKey ->
                    let finish kind =
                        Ok { ValueTypeKey = typeKey; Kind = kind }

                    let atom parse =
                        if index >= tokens.Length then
                            invalid ()
                        else
                            let text = tokens[index]
                            index <- index + 1
                            parse text |> Result.bind finish

                    match tag with
                    | "i" ->
                        atom (fun (text: string) ->
                            match
                                Int32.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                            with
                            | true, value when value.ToString(CultureInfo.InvariantCulture) = text ->
                                Ok(ScalarValueContract(Int32ConstantContract value))
                            | _ -> invalid ())
                    | "l" ->
                        atom (fun (text: string) ->
                            match
                                Int64.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                            with
                            | true, value when value.ToString(CultureInfo.InvariantCulture) = text ->
                                Ok(ScalarValueContract(Int64ConstantContract value))
                            | _ -> invalid ())
                    | "f" ->
                        atom (fun text ->
                            match tryParseFixedArrayLength text with
                            | Some bits -> Ok(ScalarValueContract(FloatBitsConstantContract bits))
                            | _ -> invalid ())
                    | "u" ->
                        atom (fun text ->
                            match tryParseFixedArrayLength text with
                            | Some value -> Ok(ScalarValueContract(UnsignedConstantContract value))
                            | _ -> invalid ())
                    | "b" ->
                        atom (function
                            | "1" -> Ok(ScalarValueContract(BooleanConstantContract true))
                            | "0" -> Ok(ScalarValueContract(BooleanConstantContract false))
                            | _ -> invalid ())
                    | "p" -> atom (key >> Result.map ScalarParameterContract)
                    | "assoc" ->
                        if index + 3 >= tokens.Length then
                            invalid ()
                        else
                            let subject, interfaceKey, nameText, countText =
                                tokens[index], tokens[index + 1], tokens[index + 2], tokens[index + 3]

                            index <- index + 4

                            match Int32.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture) with
                            | true, count when
                                count >= 0
                                && count <= 65536 - work
                                && count.ToString(CultureInfo.InvariantCulture) = countText
                                && count <= tokens.Length - index
                                ->
                                let name =
                                    try
                                        let bytes = Convert.FromHexString nameText
                                        let name = UTF8Encoding(false, true).GetString bytes

                                        if
                                            name.Length > 0
                                            && name.Length <= 240
                                            && Convert.ToHexString bytes = nameText
                                        then
                                            Some name
                                        else
                                            None
                                    with
                                    | :? FormatException
                                    | :? DecoderFallbackException -> None

                                match name with
                                | None -> invalid ()
                                | Some name ->
                                    let arguments =
                                        tokens[index .. index + count - 1] |> Array.toList |> List.map key |> collect

                                    index <- index + count
                                    work <- work + count

                                    key subject
                                    |> Result.bind (fun subject ->
                                        key interfaceKey
                                        |> Result.bind (fun interfaceKey ->
                                            arguments
                                            |> Result.bind (fun arguments ->
                                                finish (
                                                    ScalarAssociatedConstantContract
                                                        { SubjectTypeKey = subject
                                                          InterfaceKey = interfaceKey
                                                          ArgumentKeys = arguments
                                                          Name = name }
                                                ))))
                            | _ -> invalid ()
                    | "neg"
                    | "not" ->
                        node (depth + 1)
                        |> Result.bind (fun operand ->
                            finish (ScalarUnaryContract((if tag = "neg" then BoundNegate else BoundNot), operand)))
                    | _ ->
                        let operator =
                            match tag with
                            | "add" -> Some BoundAdd
                            | "sub" -> Some BoundSubtract
                            | "mul" -> Some BoundMultiply
                            | "div" -> Some BoundDivide
                            | "rem" -> Some BoundRemainder
                            | "and" -> Some BoundAnd
                            | "or" -> Some BoundOr
                            | "eq" -> Some BoundEqual
                            | "ne" -> Some BoundNotEqual
                            | "lt" -> Some BoundLess
                            | "le" -> Some BoundLessEqual
                            | "gt" -> Some BoundGreater
                            | "ge" -> Some BoundGreaterEqual
                            | _ -> None

                        match operator with
                        | None -> invalid ()
                        | Some operator ->
                            node (depth + 1)
                            |> Result.bind (fun left ->
                                node (depth + 1)
                                |> Result.bind (fun right -> finish (ScalarBinaryContract(left, operator, right)))))

        node 0
        |> Result.bind (fun term -> if index = tokens.Length then Ok term else invalid ())

    let encodeDeclarations (values: DeclarationContract list) =
        let boolean value = if value then "1" else "0"

        let execution =
            function
            | DirectContract -> "d"
            | SelectableContract -> "s"
            | SuspendingContract -> "a"

        let constant =
            function
            | FloatBitsConstantContract bits -> "f:" + bits.ToString(CultureInfo.InvariantCulture)
            | Int32ConstantContract value -> "i:" + string value
            | Int64ConstantContract value -> "l:" + string value
            | UnsignedConstantContract value -> "u:" + string value
            | BooleanConstantContract value -> "b:" + boolean value
            | TextConstantContract value -> "t:" + Convert.ToBase64String(value.ToArray())
            | UnitConstantContract -> "z"
            | ScalarRecipeConstantContract key -> "r:" + StableKey.value key

        let parameter (value: ParameterContract) =
            let role =
                match value.Role with
                | Ordinary -> "ordinary"
                | UsingCapability -> "using"
                | StorageDestination -> "storage"

            String.concat
                ":"
                [ role
                  match value.Mode with
                  | Look -> "look"
                  | Change -> "change"
                  | Take -> "take"
                  StableKey.value value.TypeKey
                  encodeText value.Name ]

        let items encode values =
            values |> List.map (encode >> encodeText) |> String.concat ","

        let generic (name, typeKey) =
            encodeText name + ":" + StableKey.value typeKey

        let constructorParameter (typeKey, arity) =
            StableKey.value typeKey + ":" + string arity

        let field (value: FieldContract) =
            encodeText value.Name + ":" + StableKey.value value.TypeKey

        let case (value: CaseContract) =
            let bits = value.DiscriminantBits |> Option.map string |> Option.defaultValue "-"

            let role =
                match value.FlagsRole with
                | OrdinaryEnumCase -> "e"
                | FlagsAtom -> "a"
                | FlagsComposite -> "c"

            String.concat ":" [ encodeText value.Name; items field value.Fields; bits; role ]

        let access (value: BoundaryAccess) =
            let kind =
                match value.AccessKind with
                | AccessLook -> "l"
                | AccessChange -> "c"
                | AccessTake -> "t"
                | AccessInvalidate -> "i"
                | AccessRetain -> "r"

            kind + ":" + relationPlace value.Target

        let opaqueAccess =
            function
            | None -> "-"
            | Some value ->
                let construction =
                    value.Construction |> List.map StableKey.value |> String.concat ","

                let fields =
                    value.Fields
                    |> List.map (fun (owner, field) -> StableKey.value owner + ":" + StableKey.value field)
                    |> String.concat ";"

                let operationKind =
                    function
                    | AccessLook -> "l"
                    | AccessChange -> "c"
                    | AccessTake -> "t"
                    | _ -> invalidOp "invalid opaque access operation"

                let receiverMode =
                    function
                    | OpaqueDirect -> "d"
                    | OpaqueView -> "v"
                    | OpaqueMutView -> "m"

                let operations =
                    value.Operations
                    |> List.map (fun (owner, field, mode, operation) ->
                        StableKey.value owner
                        + ":"
                        + StableKey.value field
                        + ":"
                        + receiverMode mode
                        + ":"
                        + operationKind operation)
                    |> String.concat ";"

                construction + "~" + fields + "~" + operations

        let kind =
            function
            | ScalarConstantArgumentContract term -> "k:" + encodeText (scalarConstantShape term)
            | StructContract -> "s"
            | ViewStructContract -> "v"
            | EnumContract -> "e"
            | FlagsEnumContract -> "f"
            | UnionContract -> "u"
            | FailureSetContract members -> "failure-set:" + items StableKey.value members
            | TupleContract elements -> "j:" + items StableKey.value elements
            | OpaqueContract payload -> "o:" + StableKey.value payload
            | OpaqueInlineContract -> "oi"
            | CFunctionPointerContract(convention, parameters, result) ->
                let convention = if convention = C then "c" else "w"

                "x:"
                + convention
                + ":"
                + StableKey.value result
                + ":"
                + items StableKey.value parameters
            | CallableTypeContract shape ->
                let mode =
                    function
                    | Look -> "l"
                    | Change -> "c"
                    | Take -> "t"

                let flags =
                    [ shape.UnsafeCallerObligation
                      shape.Scoped
                      shape.Escaping
                      shape.MustDrop
                      shape.NoAlloc
                      shape.NonBlocking
                      shape.NoPanic
                      shape.NoTrap ]
                    |> List.map boolean
                    |> String.concat ""

                "q:"
                + flags
                + ":"
                + mode shape.Invocation
                + ":"
                + execution shape.Execution
                + ":"
                + StableKey.value shape.ResultKey
                + ":"
                + (shape.FailureKey |> Option.map StableKey.value |> Option.defaultValue "-")
                + ":"
                + items mode shape.ParameterModes
                + ":"
                + items StableKey.value shape.ParameterKeys
                + ":"
                + encodeText (encodeEffectContract shape.Effects)
                + ":"
                + (shape.Relations |> List.map ContentHash.value |> String.concat ",")
                + ":"
                + (shape.Accesses |> List.map access |> String.concat ",")

        let representation =
            function
            | None -> "-"
            | Some CRepresentation -> "c"
            | Some TransparentRepresentation -> "t"
            | Some(PackedCRepresentation packing) -> $"p:{packing}"

        let optionKey = Option.map StableKey.value >> Option.defaultValue "-"

        let ffi (boundary: ImportedFfiBoundary option) =
            match boundary with
            | None -> "-"
            | Some value ->
                String.concat
                    ":"
                    [ match value.Convention with
                      | C -> "c"
                      | WinApi -> "w"
                      encodeText value.NativeDependency
                      boolean value.RawFfiAuthenticated
                      match value.Blocking with
                      | BlockingPolicy.NonBlocking -> "n"
                      | BlockingPolicy.Blocking -> "b"
                      | BlockingPolicy.BlockingUnknown -> "u"
                      value.TreatyIdentity |> Option.map encodeText |> Option.defaultValue "-"
                      value.ResultProvenance
                      |> Option.map (fun proof -> $"{proof.BackingParameter},{proof.LengthParameter}")
                      |> Option.defaultValue "-" ]

        let relationApplication (value: RelationApplicationContract) =
            String.concat
                ":"
                [ encodeText value.Name
                  relationPlace value.Target
                  relationPlace value.Source ]

        let takeFailures values =
            canonicalTakeFailures values
            |> List.map (fun (index, dispositions) ->
                string index
                + "="
                + (dispositions |> List.map encodeTakeFailureDisposition |> String.concat ";"))
            |> String.concat ","

        let method' (value: InterfaceMethodContract) =
            String.concat
                "|"
                [ StableKey.value value.MemberKey
                  encodeText value.Name
                  items generic value.GenericParameters
                  items encodeConstraint value.Constraints
                  boolean value.HasReceiver
                  items parameter value.Parameters
                  StableKey.value value.ResultType
                  optionKey value.FailureType
                  boolean value.Pure
                  boolean value.NoAlloc
                  boolean value.NonBlocking
                  encodeEffectContract value.Effects
                  boolean value.NoPanic
                  boolean value.NoTrap
                  execution value.Execution
                  boolean value.EntersRuntimeHost
                  value.Relations |> List.sort |> List.map ContentHash.value |> String.concat ","
                  items access value.Accesses
                  items relationApplication value.RelationApplications
                  takeFailures value.TakeFailureDispositions
                  optionKey value.DefaultImplementation ]

        let associatedType (name, typeKey, defaultType) =
            String.concat ":" [ encodeText name; StableKey.value typeKey; optionKey defaultType ]

        let associatedConstructor (name, typeKey, arity, defaultType) =
            String.concat
                ":"
                [ encodeText name
                  StableKey.value typeKey
                  string arity
                  optionKey defaultType ]

        let associatedConst (name, typeKey, defaultValue) =
            String.concat
                ":"
                [ encodeText name
                  StableKey.value typeKey
                  defaultValue |> Option.map (constant >> encodeText) |> Option.defaultValue "-" ]

        let associatedRelation (name, hash) =
            encodeText name + ":" + ContentHash.value hash

        let shape =
            function
            | ConstantDeclaration(typeKey, value) -> String.concat "|" [ "c"; StableKey.value typeKey; constant value ]
            | TypeDeclaration value ->
                String.concat
                    "|"
                    [ "t"
                      kind value.Kind
                      items generic value.GenericParameters
                      items encodeConstraint value.Constraints
                      representation value.Representation
                      boolean value.Sealed
                      boolean value.InlineOpaque
                      boolean value.MoveOnlyRoot
                      boolean value.MustDropRoot
                      boolean value.NoSendRoot
                      boolean value.NoSuspendRoot
                      items field value.Fields
                      items case value.Cases
                      optionKey value.IntegerRepresentation ]
            | TypeAliasDeclaration value ->
                String.concat
                    "|"
                    [ "a"
                      items generic value.GenericParameters
                      StableKey.value value.TargetTypeKey ]
            | FunctionDeclaration value ->
                String.concat
                    "|"
                    [ "f"
                      items generic value.GenericParameters
                      optionKey value.GenerativeParameter
                      items encodeConstraint value.Constraints
                      boolean value.IsCleanup
                      boolean value.HasReceiver
                      items parameter value.Parameters
                      StableKey.value value.ResultType
                      optionKey value.FailureType
                      boolean value.Pure
                      boolean value.NoAlloc
                      boolean value.NonBlocking
                      encodeEffectContract value.Effects
                      boolean value.MayPanic
                      boolean value.MayTrap
                      execution value.ActualExecution
                      execution value.Execution
                      boolean value.EntersRuntimeHost
                      boolean value.CExported
                      ffi value.Ffi
                      boolean value.UnsafeCallerObligation
                      encodeCompilerPrimitive value.CompilerPrimitive
                      encodeConcurrencyPrimitive value.ConcurrencyPrimitive
                      encodeRuntimeLinkRole value.RuntimeLinkRole
                      items access value.Accesses
                      opaqueAccess value.OpaqueAccess
                      encodeLockOrder value.LockOrder
                      takeFailures value.TakeFailureDispositions
                      boolean value.StatedRelations
                      encodeTakeRetentions value.TakeRetentions ]
            | InterfaceDeclaration value ->
                String.concat
                    "|"
                    [ "i"
                      StableKey.value value.SelfTypeKey
                      boolean value.DefaultNoop
                      items generic value.GenericParameters
                      items encodeConstraint value.Constraints
                      items associatedType value.AssociatedTypes
                      items associatedConstructor value.AssociatedConstructors
                      items associatedConst value.AssociatedConsts
                      items associatedRelation value.AssociatedRelations
                      items method' value.Methods ]

        values
        |> List.map (fun value ->
            String.concat
                "\t"
                [ StableKey.value value.DeclarationKey
                  StableKey.value value.ModuleKey
                  encodeText value.Name
                  items
                      (fun (parameter, valueType) -> StableKey.value parameter + ":" + StableKey.value valueType)
                      value.ConstantParameters
                  items constructorParameter value.ConstructorParameters
                  value.Shape |> shape |> encodeText
                  value.Relations |> List.sort |> List.map ContentHash.value |> String.concat ","
                  optionHash value.GenericCapsule
                  value.CodeSymbol |> Option.map encodeText |> Option.defaultValue "-" ])
        |> canonicalRows
        |> utf8.GetBytes

    let decodeDeclarations (bytes: byte array) =
        let invalid () =
            Error(Malformed "BKI113 invalid declaration")

        let parseBool =
            function
            | "1" -> Ok true
            | "0" -> Ok false
            | _ -> invalid ()

        let parseExecution =
            function
            | "d" -> Ok DirectContract
            | "s" -> Ok SelectableContract
            | "a" -> Ok SuspendingContract
            | _ -> invalid ()

        let parseConstant (value: string) =
            match value.Split(':', 4) with
            | [| "l"; value |] ->
                match Int64.TryParse value with
                | true, value -> Ok(Int64ConstantContract value)
                | _ -> invalid ()
            | [| "f"; value |] ->
                match UInt64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, bits -> Ok(FloatBitsConstantContract bits)
                | _ -> invalid ()
            | [| "i"; value |] ->
                match Int32.TryParse value with
                | true, value -> Ok(Int32ConstantContract value)
                | _ -> invalid ()
            | [| "u"; value |] ->
                match UInt64.TryParse value with
                | true, value -> Ok(UnsignedConstantContract value)
                | _ -> invalid ()
            | [| "b"; value |] -> parseBool value |> Result.map BooleanConstantContract
            | [| "z" |] -> Ok UnitConstantContract
            | [| "t"; text |] ->
                decodeText text
                |> Result.map (utf8.GetBytes >> ImmutableBytes.ofArray >> TextConstantContract)
            | [| "r"; recipe |] -> key recipe |> Result.map ScalarRecipeConstantContract
            | _ -> invalid ()

        let parseParameter (value: string) =
            match value.Split(':') with
            | [| role; mode; typeKey; name |] ->
                (match role with
                 | "ordinary" -> Ok Ordinary
                 | "using" -> Ok UsingCapability
                 | "storage" -> Ok StorageDestination
                 | _ -> Error(Malformed "BKI144 invalid parameter role"))
                |> Result.bind (fun role ->
                    (match mode with
                     | "look" -> Ok Look
                     | "change" -> Ok Change
                     | "take" -> Ok Take
                     | _ -> Error(Malformed "BKI145 invalid parameter passing mode"))
                    |> Result.bind (fun mode ->
                        key typeKey
                        |> Result.bind (fun typeKey ->
                            decodeText name
                            |> Result.map (fun name ->
                                { Name = name
                                  Role = role
                                  Mode = mode
                                  TypeKey = typeKey }))))
            | _ -> Error(Malformed "BKI146 invalid parameter contract")

        let parseItems parser value =
            splitComma value
            |> Result.bind (List.map decodeText >> collect)
            |> Result.bind (List.map parser >> collect)

        let parseGeneric (value: string) =
            match value.Split(':', 2) with
            | [| name; typeKey |] ->
                decodeText name
                |> Result.bind (fun name -> key typeKey |> Result.map (fun key -> name, key))
            | _ -> invalid ()

        let parseConstructorParameter (value: string) =
            match value.Split(':', 2) with
            | [| typeKey; arity |] ->
                key typeKey
                |> Result.bind (fun typeKey ->
                    match Int32.TryParse arity with
                    | true, arity when arity > 0 -> Ok(typeKey, arity)
                    | _ -> invalid ())
            | _ -> invalid ()

        let parseField value =
            parseGeneric value
            |> Result.map (fun (name, key) -> { Name = name; TypeKey = key })

        let parseCase (value: string) =
            match value.Split(':', 4) with
            | [| name; fields; bits; role |] ->
                decodeText name
                |> Result.bind (fun name ->
                    parseItems parseField fields
                    |> Result.bind (fun fields ->
                        let discriminant =
                            if bits = "-" then
                                Ok None
                            else
                                match System.UInt64.TryParse bits with
                                | true, value -> Ok(Some value)
                                | _ -> invalid ()

                        let flagsRole =
                            match role with
                            | "e" -> Ok OrdinaryEnumCase
                            | "a" -> Ok FlagsAtom
                            | "c" -> Ok FlagsComposite
                            | _ -> invalid ()

                        discriminant
                        |> Result.bind (fun discriminant ->
                            flagsRole
                            |> Result.map (fun flagsRole ->
                                { Name = name
                                  Fields = fields
                                  DiscriminantBits = discriminant
                                  FlagsRole = flagsRole }))))
            | _ -> invalid ()

        let parseOptionKey value =
            if value = "-" then
                Ok None
            else
                key value |> Result.map Some

        let parseAccess (value: string) =
            if value.Length < 3 || value[1] <> ':' then
                invalid ()
            else
                let kind =
                    match value[0] with
                    | 'l' -> Ok AccessLook
                    | 'c' -> Ok AccessChange
                    | 't' -> Ok AccessTake
                    | 'i' -> Ok AccessInvalidate
                    | 'r' -> Ok AccessRetain
                    | _ -> invalid ()

                kind
                |> Result.bind (fun kind ->
                    parsePlace (value.Substring 2)
                    |> Result.map (fun target -> { AccessKind = kind; Target = target }))

        let parseKind (value: string) =
            match value.Split(':', 11) with
            | [| "k"; term |] ->
                decodeText term
                |> Result.bind decodeScalarConstant
                |> Result.map ScalarConstantArgumentContract
            | [| "s" |] -> Ok StructContract
            | [| "v" |] -> Ok ViewStructContract
            | [| "e" |] -> Ok EnumContract
            | [| "f" |] -> Ok FlagsEnumContract
            | [| "u" |] -> Ok UnionContract
            | [| "failure-set"; members |] -> parseItems key members |> Result.map FailureSetContract
            | [| "j"; elements |] -> parseItems key elements |> Result.map TupleContract
            | [| "o"; payload |] -> key payload |> Result.map OpaqueContract
            | [| "oi" |] -> Ok OpaqueInlineContract
            | [| "x"; convention; result; parameters |] ->
                (match convention with
                 | "c" -> Ok C
                 | "w" -> Ok WinApi
                 | _ -> invalid ())
                |> Result.bind (fun convention ->
                    key result
                    |> Result.bind (fun result ->
                        parseItems key parameters
                        |> Result.map (fun parameters -> CFunctionPointerContract(convention, parameters, result))))
            | [| "q"; flags; invocation; execution; result; failure; modes; parameters; effects; relations; accesses |] when
                flags.Length = 8
                ->
                let mode =
                    function
                    | "l" -> Ok Look
                    | "c" -> Ok Change
                    | "t" -> Ok Take
                    | _ -> invalid ()

                [ for flag in flags -> parseBool (string flag) ]
                |> collect
                |> Result.bind (fun flags ->
                    mode invocation
                    |> Result.bind (fun invocation ->
                        parseExecution execution
                        |> Result.bind (fun execution ->
                            key result
                            |> Result.bind (fun result ->
                                parseOptionKey failure
                                |> Result.bind (fun failure ->
                                    parseItems mode modes
                                    |> Result.bind (fun modes ->
                                        parseItems key parameters
                                        |> Result.bind (fun parameters ->
                                            decodeText effects
                                            |> Result.bind decodeEffectContract
                                            |> Result.bind (fun effects ->
                                                parseHashes relations
                                                |> Result.bind (fun relations ->
                                                    parseItems parseAccess accesses
                                                    |> Result.map (fun accesses ->
                                                        CallableTypeContract
                                                            { UnsafeCallerObligation = flags[0]
                                                              Scoped = flags[1]
                                                              Escaping = flags[2]
                                                              MustDrop = flags[3]
                                                              NoAlloc = flags[4]
                                                              NonBlocking = flags[5]
                                                              NoPanic = flags[6]
                                                              NoTrap = flags[7]
                                                              Invocation = invocation
                                                              ParameterModes = modes
                                                              ParameterKeys = parameters
                                                              ResultKey = result
                                                              FailureKey = failure
                                                              Execution = execution
                                                              Effects = effects
                                                              Relations = relations
                                                              Accesses = accesses }))))))))))
            | _ -> invalid ()

        let parseFfi value =
            if value = "-" then
                Ok None
            else
                match value.Split(':') with
                | [| convention; dependency; authenticated; blocking; treaty; provenance |] ->
                    (match convention with
                     | "c" -> Ok C
                     | "w" -> Ok WinApi
                     | _ -> invalid ())
                    |> Result.bind (fun convention ->
                        decodeText dependency
                        |> Result.bind (fun dependency ->
                            parseBool authenticated
                            |> Result.bind (fun authenticated ->
                                (match blocking with
                                 | "n" -> Ok BlockingPolicy.NonBlocking
                                 | "b" -> Ok BlockingPolicy.Blocking
                                 | "u" -> Ok BlockingPolicy.BlockingUnknown
                                 | _ -> invalid ())
                                |> Result.bind (fun blocking ->
                                    (if treaty = "-" then
                                         Ok None
                                     else
                                         decodeText treaty |> Result.map Some)
                                    |> Result.bind (fun treaty ->
                                        let resultProvenance =
                                            if provenance = "-" then
                                                Ok None
                                            else
                                                match provenance.Split(',') with
                                                | [| backing; length |] ->
                                                    match Int32.TryParse backing, Int32.TryParse length with
                                                    | (true, backing), (true, length) when
                                                        backing >= 0 && length >= 0
                                                        ->
                                                        Ok(
                                                            Some
                                                                { BackingParameter = backing
                                                                  LengthParameter = length }
                                                        )
                                                    | _ -> invalid ()
                                                | _ -> invalid ()

                                        resultProvenance
                                        |> Result.map (fun resultProvenance ->
                                            Some
                                                { Convention = convention
                                                  NativeDependency = dependency
                                                  RawFfiAuthenticated = authenticated
                                                  Blocking = blocking
                                                  TreatyIdentity = treaty
                                                  ResultProvenance = resultProvenance }))))))
                | _ -> invalid ()

        let parseRepresentation (value: string) =
            match value.Split(':', 2) with
            | [| "-" |] -> Ok None
            | [| "c" |] -> Ok(Some CRepresentation)
            | [| "t" |] -> Ok(Some TransparentRepresentation)
            | [| "p"; packing |] ->
                match Int32.TryParse packing with
                | true, value when value > 0 && (value &&& (value - 1)) = 0 -> Ok(Some(PackedCRepresentation value))
                | _ -> invalid ()
            | _ -> invalid ()

        let parseApplication (value: string) : Result<RelationApplicationContract, BkiError> =
            match value.Split(':') with
            | [| name; target; source |] ->
                decodeText name
                |> Result.bind (fun name ->
                    parsePlace target
                    |> Result.bind (fun target ->
                        parsePlace source
                        |> Result.map (fun source ->
                            { Name = name
                              Target = target
                              Source = source })))
            | _ -> invalid ()

        let parseTakeFailure value =
            splitDelimited '=' 2 "BKI154 invalid take-failure disposition row" value
            |> Result.bind (function
                | [| index; dispositions |] ->
                    match Int32.TryParse index with
                    | false, _ -> invalid ()
                    | true, index ->
                        splitDelimited ';' maxRows "BKI154 take-failure disposition count exceeds limit" dispositions
                        |> Result.bind (fun dispositions ->
                            // Each parameter's dispositions are in their canonical spelling order
                            // (canonicalTakeFailures, decision ID1b).
                            if
                                dispositions
                                <> Array.sortWith (fun left right -> String.CompareOrdinal(left, right)) dispositions
                            then
                                Error(Malformed "BKI154 noncanonical take-failure dispositions")
                            else
                                Ok dispositions)
                        |> Result.bind (
                            Array.toList
                            >> List.map (fun disposition ->
                                match disposition with
                                | "r" -> Ok ReturnedContract
                                | _ when disposition.Length > 2 && disposition[1] = ':' ->
                                    key (disposition.Substring 2)
                                    |> Result.bind (fun key ->
                                        match disposition[0] with
                                        | 't' -> Ok(TransferredContract key)
                                        | 'd' -> Ok(DischargedContract key)
                                        | 'e' -> Ok(EnvironmentDischargedContract key)
                                        | 'c' -> Ok(CommittedContract key)
                                        | 'i' -> Ok(InvokedContract key)
                                        | 'k' -> Ok(ReclaimedContract key)
                                        | _ -> invalid ())
                                | _ -> invalid ())
                            >> collect
                        )
                        |> Result.map (fun dispositions -> index, dispositions)
                | _ -> invalid ())

        let parseTakeFailures value =
            splitComma value
            |> Result.bind (List.map parseTakeFailure >> collect)
            |> Result.bind canonicalTakeFailureRows

        let parseOpaqueAccess value =
            if value = "-" then
                Ok None
            else
                splitDelimited '~' 3 "BKI156 invalid opaque access row" value
                |> Result.bind (function
                    | [| construction; fields; operations |] ->
                        let construction = splitComma construction |> Result.bind (List.map key >> collect)

                        let field value =
                            splitDelimited ':' 2 "BKI156 invalid opaque field row" value
                            |> Result.bind (function
                                | [| owner; field |] ->
                                    key owner
                                    |> Result.bind (fun owner -> key field |> Result.map (fun field -> owner, field))
                                | _ -> invalid ())

                        let operation value =
                            splitDelimited ':' 4 "BKI156 invalid opaque operation row" value
                            |> Result.bind (function
                                | [| owner; field; mode; kind |] ->
                                    let operation =
                                        match kind with
                                        | "l" -> Ok AccessLook
                                        | "c" -> Ok AccessChange
                                        | "t" -> Ok AccessTake
                                        | _ -> invalid ()

                                    let receiverMode =
                                        match mode with
                                        | "d" -> Ok OpaqueDirect
                                        | "v" -> Ok OpaqueView
                                        | "m" -> Ok OpaqueMutView
                                        | _ -> invalid ()

                                    key owner
                                    |> Result.bind (fun owner ->
                                        key field
                                        |> Result.bind (fun field ->
                                            receiverMode
                                            |> Result.bind (fun receiverMode ->
                                                operation
                                                |> Result.map (fun operation ->
                                                    owner, field, receiverMode, operation))))
                                | _ -> invalid ())

                        construction
                        |> Result.bind (fun construction ->
                            let parsedFields =
                                if String.IsNullOrEmpty fields then
                                    Ok []
                                else
                                    splitDelimited ';' maxRows "BKI156 opaque field count exceeds limit" fields
                                    |> Result.bind (Array.toList >> List.map field >> collect)

                            parsedFields
                            |> Result.bind (fun fields ->
                                let parsedOperations =
                                    if String.IsNullOrEmpty operations then
                                        Ok []
                                    else
                                        splitDelimited
                                            ';'
                                            maxRows
                                            "BKI156 opaque operation count exceeds limit"
                                            operations
                                        |> Result.bind (Array.toList >> List.map operation >> collect)

                                parsedOperations
                                |> Result.map (fun operations ->
                                    Some
                                        { Construction = construction
                                          Fields = fields
                                          Operations = operations })))
                    | _ -> invalid ())

        let parseMethod value =
            splitDelimited '|' 21 "BKI143 interface method field count exceeds limit" value
            |> Result.bind (function
                | [| memberKey
                     name
                     genericParameters
                     constraints
                     receiver
                     parameters
                     resultType
                     failureType
                     pureText
                     noAlloc
                     nonBlocking
                     effectContractText
                     mayPanic
                     mayTrap
                     execution
                     entersRuntimeHost
                     relations
                     accesses
                     applications
                     takeFailures
                     defaultImplementation |] ->
                    parseOptionKey defaultImplementation
                    |> Result.bind (fun defaultImplementation ->
                        key memberKey
                        |> Result.bind (fun memberKey ->
                            decodeText name
                            |> Result.bind (fun name ->
                                parseItems parseGeneric genericParameters
                                |> Result.bind (fun genericParameters ->
                                    parseItems parseConstraint constraints
                                    |> Result.bind (fun constraints ->
                                        parseBool receiver
                                        |> Result.bind (fun hasReceiver ->
                                            parseItems parseParameter parameters
                                            |> Result.bind (fun parameters ->
                                                key resultType
                                                |> Result.bind (fun resultType ->
                                                    parseOptionKey failureType
                                                    |> Result.bind (fun failureType ->
                                                        [ parseBool pureText
                                                          parseBool noAlloc
                                                          parseBool nonBlocking
                                                          parseBool mayPanic
                                                          parseBool mayTrap
                                                          parseBool entersRuntimeHost ]
                                                        |> collect
                                                        |> Result.bind (fun effects ->
                                                            decodeEffectContract effectContractText
                                                            |> Result.bind (fun effectContract ->
                                                                parseExecution execution
                                                                |> Result.bind (fun execution ->
                                                                    parseHashes relations
                                                                    |> Result.bind (fun relations ->
                                                                        parseItems parseAccess accesses
                                                                        |> Result.bind (fun accesses ->
                                                                            parseItems
                                                                                parseApplication
                                                                                applications
                                                                            |> Result.bind
                                                                                (fun applications ->
                                                                                    parseTakeFailures
                                                                                        takeFailures
                                                                                    |> Result.map
                                                                                        (fun takeFailures ->
                                                                                            { MemberKey =
                                                                                                memberKey
                                                                                              DefaultImplementation =
                                                                                                defaultImplementation
                                                                                              Name =
                                                                                                name
                                                                                              GenericParameters =
                                                                                                genericParameters
                                                                                              Constraints =
                                                                                                constraints
                                                                                              HasReceiver =
                                                                                                hasReceiver
                                                                                              Parameters =
                                                                                                parameters
                                                                                              ResultType =
                                                                                                resultType
                                                                                              FailureType =
                                                                                                failureType
                                                                                              TakeFailureDispositions =
                                                                                                takeFailures
                                                                                              Pure =
                                                                                                effects[0]
                                                                                              NoAlloc =
                                                                                                effects[1]
                                                                                              NonBlocking =
                                                                                                effects[2]
                                                                                              Effects =
                                                                                                effectContract
                                                                                              NoPanic =
                                                                                                effects[3]
                                                                                              NoTrap =
                                                                                                effects[4]
                                                                                              Execution =
                                                                                                execution
                                                                                              EntersRuntimeHost =
                                                                                                effects[5]
                                                                                              Relations =
                                                                                                relations
                                                                                              Accesses =
                                                                                                accesses
                                                                                              RelationApplications =
                                                                                                applications }))))))))))))))))
                | _ -> invalid ())

        let parseAssociatedType (value: string) =
            match value.Split(':') with
            | [| name; typeKey; defaultType |] ->
                decodeText name
                |> Result.bind (fun name ->
                    key typeKey
                    |> Result.bind (fun typeKey ->
                        parseOptionKey defaultType
                        |> Result.map (fun defaultType -> name, typeKey, defaultType)))
            | _ -> invalid ()

        let parseAssociatedConstructor (value: string) =
            match value.Split(':') with
            | [| name; typeKey; arity; defaultType |] ->
                decodeText name
                |> Result.bind (fun name ->
                    key typeKey
                    |> Result.bind (fun typeKey ->
                        match Int32.TryParse arity with
                        | true, arity when arity > 0 ->
                            parseOptionKey defaultType
                            |> Result.map (fun defaultType -> name, typeKey, arity, defaultType)
                        | _ -> invalid ()))
            | _ -> invalid ()

        let parseAssociatedConst (value: string) =
            match value.Split(':') with
            | [| name; typeKey; defaultValue |] ->
                decodeText name
                |> Result.bind (fun name ->
                    key typeKey
                    |> Result.bind (fun typeKey ->
                        (if defaultValue = "-" then
                             Ok None
                         else
                             decodeText defaultValue |> Result.bind parseConstant |> Result.map Some)
                        |> Result.map (fun defaultValue -> name, typeKey, defaultValue)))
            | _ -> invalid ()

        let parseAssociatedRelation (value: string) =
            match value.Split(':') with
            | [| name; hash |] ->
                decodeText name
                |> Result.bind (fun name -> contentHash hash |> Result.map (fun hash -> name, hash))
            | _ -> invalid ()

        let parseShape value =
            splitDelimited '|' 30 "BKI143 declaration shape field count exceeds limit" value
            |> Result.bind (function
                | [| "c"; typeKey; value |] ->
                    key typeKey
                    |> Result.bind (fun typeKey ->
                        parseConstant value
                        |> Result.map (fun value -> ConstantDeclaration(typeKey, value)))
                | [| "t"
                     kind
                     genericParameters
                     constraints
                     representation
                     sealed'
                     inlineOpaque
                     moveOnly
                     mustDrop
                     noSend
                     noSuspend
                     fields
                     cases
                     integerRepresentation |] ->
                    parseKind kind
                    |> Result.bind (fun kind ->
                        parseItems parseGeneric genericParameters
                        |> Result.bind (fun genericParameters ->
                            parseItems parseConstraint constraints
                            |> Result.bind (fun constraints ->
                                parseRepresentation representation
                                |> Result.bind (fun representation ->
                                    parseBool sealed'
                                    |> Result.bind (fun sealed' ->
                                        parseBool inlineOpaque
                                        |> Result.bind (fun inlineOpaque ->
                                            parseBool moveOnly
                                            |> Result.bind (fun moveOnly ->
                                                parseBool mustDrop
                                                |> Result.bind (fun mustDrop ->
                                                    parseBool noSend
                                                    |> Result.bind (fun noSend ->
                                                        parseBool noSuspend
                                                        |> Result.bind (fun noSuspend ->
                                                            parseItems parseField fields
                                                            |> Result.bind (fun fields ->
                                                                parseItems parseCase cases
                                                                |> Result.bind (fun cases ->
                                                                    parseOptionKey integerRepresentation
                                                                    |> Result.map
                                                                        (fun integerRepresentation ->
                                                                            TypeDeclaration
                                                                                { Kind = kind
                                                                                  GenericParameters =
                                                                                    genericParameters
                                                                                  Constraints = constraints
                                                                                  Representation =
                                                                                    representation
                                                                                  Sealed = sealed'
                                                                                  InlineOpaque =
                                                                                    inlineOpaque
                                                                                  MoveOnlyRoot = moveOnly
                                                                                  MustDropRoot = mustDrop
                                                                                  NoSendRoot = noSend
                                                                                  NoSuspendRoot = noSuspend
                                                                                  Fields = fields
                                                                                  Cases = cases
                                                                                  IntegerRepresentation =
                                                                                    integerRepresentation })))))))))))))
                | [| "a"; genericParameters; targetType |] ->
                    parseItems parseGeneric genericParameters
                    |> Result.bind (fun genericParameters ->
                        key targetType
                        |> Result.map (fun targetType ->
                            TypeAliasDeclaration
                                { GenericParameters = genericParameters
                                  TargetTypeKey = targetType }))
                | [| "f"
                     genericParameters
                     generativeParameter
                     constraints
                     cleanup
                     receiver
                     parameters
                     resultType
                     failureType
                     pureText
                     noAlloc
                     nonBlocking
                     effectContractText
                     mayPanic
                     mayTrap
                     actualExecution
                     execution
                     entersRuntimeHost
                     cExported
                     ffi
                     unsafeCaller
                     compilerPrimitive
                     concurrencyPrimitive
                     runtimeLinkRole
                     accesses
                     opaqueAccess
                     lockOrder
                     takeFailures
                     statedRelations
                     takeRetentions |] ->
                    parseItems parseGeneric genericParameters
                    |> Result.bind (fun genericParameters ->
                        parseOptionKey generativeParameter
                        |> Result.bind (fun generativeParameter ->
                            parseItems parseConstraint constraints
                            |> Result.bind (fun constraints ->
                                parseBool cleanup
                                |> Result.bind (fun cleanup ->
                                    parseBool receiver
                                    |> Result.bind (fun receiver ->
                                        parseItems parseParameter parameters
                                        |> Result.bind (fun parameters ->
                                            key resultType
                                            |> Result.bind (fun resultType ->
                                                parseOptionKey failureType
                                                |> Result.bind (fun failureType ->
                                                    [ parseBool pureText
                                                      parseBool noAlloc
                                                      parseBool nonBlocking
                                                      parseBool mayPanic
                                                      parseBool mayTrap
                                                      parseBool entersRuntimeHost ]
                                                    |> collect
                                                    |> Result.bind (fun effects ->
                                                        decodeEffectContract effectContractText
                                                        |> Result.bind (fun effectContract ->
                                                            parseExecution actualExecution
                                                            |> Result.bind (fun actualExecution ->
                                                                parseExecution execution
                                                                |> Result.bind (fun execution ->
                                                                    parseBool cExported
                                                                    |> Result.bind (fun cExported ->
                                                                        parseFfi ffi
                                                                        |> Result.bind (fun ffi ->
                                                                            parseBool unsafeCaller
                                                                            |> Result.bind
                                                                                (fun unsafeCaller ->
                                                                                    decodeCompilerPrimitive
                                                                                        compilerPrimitive
                                                                                    |> Result.bind
                                                                                        (fun
                                                                                            compilerPrimitive ->
                                                                                            decodeConcurrencyPrimitive
                                                                                                concurrencyPrimitive
                                                                                            |> Result.bind
                                                                                                (fun
                                                                                                    concurrencyPrimitive ->
                                                                                                    decodeRuntimeLinkRole
                                                                                                        runtimeLinkRole
                                                                                                    |> Result.bind
                                                                                                        (fun
                                                                                                            runtimeLinkRole ->
                                                                                                            parseItems
                                                                                                                parseAccess
                                                                                                                accesses
                                                                                                            |> Result.bind
                                                                                                                (fun
                                                                                                                    accesses ->
                                                                                                                    parseOpaqueAccess
                                                                                                                        opaqueAccess
                                                                                                                    |> Result.bind
                                                                                                                        (fun
                                                                                                                            opaqueAccess ->
                                                                                                                            decodeLockOrder
                                                                                                                                lockOrder
                                                                                                                            |> Result.bind
                                                                                                                                (fun
                                                                                                                                    lockOrder ->
                                                                                                                                    parseTakeFailures
                                                                                                                                        takeFailures
                                                                                                                                    |> Result.bind
                                                                                                                                        (fun
                                                                                                                                            takeFailures ->
                                                                                                                                            decodeTakeRetentions
                                                                                                                                                takeRetentions
                                                                                                                                            |> Result.map
                                                                                                                                                (fun
                                                                                                                                                    takeRetentions ->
                                                                                                                                                    accesses,
                                                                                                                                                    opaqueAccess,
                                                                                                                                                    lockOrder,
                                                                                                                                                    takeFailures,
                                                                                                                                                    takeRetentions)))))
                                                                                                            |> Result.bind
                                                                                                                (fun
                                                                                                                    (accesses,
                                                                                                                     opaqueAccess,
                                                                                                                     lockOrder,
                                                                                                                     takeFailures,
                                                                                                                     takeRetentions) ->
                                                                                                                    parseBool
                                                                                                                        statedRelations
                                                                                                                    |> Result.map
                                                                                                                        (fun
                                                                                                                            statedRelations ->
                                                                                                                            FunctionDeclaration
                                                                                                                                { GenericParameters =
                                                                                                                                    genericParameters
                                                                                                                                  GenerativeParameter =
                                                                                                                                    generativeParameter
                                                                                                                                  Constraints =
                                                                                                                                    constraints
                                                                                                                                  IsCleanup =
                                                                                                                                    cleanup
                                                                                                                                  HasReceiver =
                                                                                                                                    receiver
                                                                                                                                  Parameters =
                                                                                                                                    parameters
                                                                                                                                  ResultType =
                                                                                                                                    resultType
                                                                                                                                  FailureType =
                                                                                                                                    failureType
                                                                                                                                  Pure =
                                                                                                                                    effects[0]
                                                                                                                                  NoAlloc =
                                                                                                                                    effects[1]
                                                                                                                                  NonBlocking =
                                                                                                                                    effects[2]
                                                                                                                                  Effects =
                                                                                                                                    effectContract
                                                                                                                                  MayPanic =
                                                                                                                                    effects[3]
                                                                                                                                  MayTrap =
                                                                                                                                    effects[4]
                                                                                                                                  ActualExecution =
                                                                                                                                    actualExecution
                                                                                                                                  Execution =
                                                                                                                                    execution
                                                                                                                                  EntersRuntimeHost =
                                                                                                                                    effects[5]
                                                                                                                                  CExported =
                                                                                                                                    cExported
                                                                                                                                  Ffi =
                                                                                                                                    ffi
                                                                                                                                  UnsafeCallerObligation =
                                                                                                                                    unsafeCaller
                                                                                                                                  CompilerPrimitive =
                                                                                                                                    compilerPrimitive
                                                                                                                                  ConcurrencyPrimitive =
                                                                                                                                    concurrencyPrimitive
                                                                                                                                  RuntimeLinkRole =
                                                                                                                                    runtimeLinkRole
                                                                                                                                  Accesses =
                                                                                                                                    accesses
                                                                                                                                  OpaqueAccess =
                                                                                                                                    opaqueAccess
                                                                                                                                  LockOrder =
                                                                                                                                    lockOrder
                                                                                                                                  TakeFailureDispositions =
                                                                                                                                    takeFailures
                                                                                                                                  StatedRelations =
                                                                                                                                    statedRelations
                                                                                                                                  TakeRetentions =
                                                                                                                                    takeRetentions }))))))))))))))))))))
                | [| "i"
                     selfType
                     defaultNoop
                     genericParameters
                     constraints
                     associatedTypes
                     associatedConstructors
                     associatedConsts
                     associatedRelations
                     methods |] ->
                    key selfType
                    |> Result.bind (fun selfType ->
                        parseBool defaultNoop
                        |> Result.bind (fun defaultNoop ->
                            parseItems parseGeneric genericParameters
                            |> Result.bind (fun genericParameters ->
                                parseItems parseConstraint constraints
                                |> Result.bind (fun constraints ->
                                    parseItems parseAssociatedType associatedTypes
                                    |> Result.bind (fun associatedTypes ->
                                        parseItems parseAssociatedConstructor associatedConstructors
                                        |> Result.bind (fun associatedConstructors ->
                                            parseItems parseAssociatedConst associatedConsts
                                            |> Result.bind (fun associatedConsts ->
                                                parseItems parseAssociatedRelation associatedRelations
                                                |> Result.bind (fun associatedRelations ->
                                                    parseItems parseMethod methods
                                                    |> Result.map (fun methods ->
                                                        InterfaceDeclaration
                                                            { SelfTypeKey = selfType
                                                              DefaultNoop = defaultNoop
                                                              GenericParameters = genericParameters
                                                              Constraints = constraints
                                                              AssociatedTypes = associatedTypes
                                                              AssociatedConstructors = associatedConstructors
                                                              AssociatedConsts = associatedConsts
                                                              AssociatedRelations = associatedRelations
                                                              Methods = methods })))))))))
                | _ -> invalid ())

        let parseRow (row: string) =
            match splitTabs 9 row with
            | Ok [| declaration
                    module'
                    name
                    constantParameters
                    constructorParameters
                    shape
                    relation
                    capsule
                    codeSymbol |] ->
                key declaration
                |> Result.bind (fun declaration ->
                    key module'
                    |> Result.bind (fun module' ->
                        decodeText name
                        |> Result.bind (fun name ->
                            let parseConstantParameter (text: string) =
                                match text.Split(':') with
                                | [| parameter; valueType |] ->
                                    key parameter
                                    |> Result.bind (fun parameter ->
                                        key valueType |> Result.map (fun valueType -> parameter, valueType))
                                | _ -> invalid ()

                            parseItems parseConstantParameter constantParameters
                            |> Result.bind (fun constants ->
                                parseItems parseConstructorParameter constructorParameters
                                |> Result.map (fun constructors -> constants, constructors))
                            |> Result.bind (fun (constantParameters, constructorParameters) ->
                                decodeText shape
                                |> Result.bind parseShape
                                |> Result.bind (fun shape ->
                                    parseHashes relation
                                    |> Result.bind (fun relations ->
                                        parseOptionHash capsule
                                        |> Result.bind (fun capsule ->
                                            (if codeSymbol = "-" then
                                                 Ok None
                                             else
                                                 decodeText codeSymbol |> Result.map Some)
                                            |> Result.map (fun codeSymbol ->
                                                { DeclarationKey = declaration
                                                  ModuleKey = module'
                                                  Name = name
                                                  ConstantParameters = constantParameters
                                                  ConstructorParameters = constructorParameters
                                                  Shape = shape
                                                  Relations = relations
                                                  GenericCapsule = capsule
                                                  CodeSymbol = codeSymbol }))))))))
            | _ -> invalid ()

        decodeRows bytes
        |> Result.bind (fun rows ->
            if
                rows
                <> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)) rows
            then
                Error(Malformed "BKI112 declarations are oversized or noncanonical")
            else
                rows |> List.map parseRow |> collect)

    let encodeConformances (values: ConformanceContract list) =
        let constant =
            function
            | Int64ConstantContract value -> "l:" + string value
            | FloatBitsConstantContract bits -> "f:" + bits.ToString(CultureInfo.InvariantCulture)
            | Int32ConstantContract value -> "i:" + string value
            | UnsignedConstantContract value -> "u:" + string value
            | BooleanConstantContract value -> "b:" + if value then "1" else "0"
            | TextConstantContract value -> "t:" + Convert.ToBase64String(value.ToArray())
            | UnitConstantContract -> "z"
            | ScalarRecipeConstantContract key -> "r:" + StableKey.value key

        let associatedValue =
            function
            | AssociatedTypeContract key -> "type:" + StableKey.value key
            | AssociatedConstructorContract(arity, key) -> $"constructor:{arity}:{StableKey.value key}"
            | AssociatedRelationContract hash -> "relation:" + ContentHash.value hash
            | AssociatedConstContract value -> "const:" + encodeText (constant value)

        values
        |> List.map (fun value ->
            let associated =
                value.AssociatedItems
                |> List.sortBy fst
                |> List.map (fun (name, item) -> encodeText name + ":" + encodeText (associatedValue item))
                |> String.concat ","

            let members =
                value.MemberBindings
                |> List.sort
                |> List.map (fun binding ->
                    let kind =
                        match binding.Kind with
                        | ExplicitFulfillment -> "explicit"
                        | InherentFulfillment -> "inherent"
                        | DefaultFulfillment -> "default"

                    StableKey.value binding.Slot + ":" + StableKey.value binding.Target + ":" + kind)
                |> String.concat ","

            String.concat
                "\t"
                [ StableKey.value value.ConformanceKey
                  value.ParentConformanceKey
                  |> Option.map StableKey.value
                  |> Option.defaultValue ""
                  value.GenericParameters |> List.map StableKey.value |> String.concat ","
                  value.ConstructorParameters
                  |> List.sort
                  |> List.map (fun (key, arity) -> $"{StableKey.value key}:{arity}")
                  |> String.concat ","
                  value.ConstantParameters
                  |> List.map (fun (parameter, valueType) ->
                      StableKey.value parameter + ":" + StableKey.value valueType)
                  |> List.sort
                  |> String.concat ","
                  StableKey.value value.TargetTypeKey
                  StableKey.value value.InterfaceKey
                  value.InterfaceArguments |> List.map StableKey.value |> String.concat ","
                  associated
                  members
                  // Derived constraints arrive in TypeId order; the row orders them by their
                  // stable spelling (decision ID1b).
                  value.Constraints
                  |> List.map (encodeConstraint >> encodeText)
                  |> List.sort
                  |> String.concat "," ])
        |> canonicalRows
        |> utf8.GetBytes

    let parsePairs
        (parseLeft: string -> Result<'left, BkiError>)
        (parseRight: string -> Result<'right, BkiError>)
        (value: string)
        =
        if String.IsNullOrEmpty value then
            Ok []
        else
            splitComma value
            |> Result.bind (fun pairs ->
                if pairs <> List.sort pairs || pairs.Length <> (pairs |> Set.ofList |> Set.count) then
                    Error(Malformed "BKI141 noncanonical pair set")
                else
                    pairs
                    |> List.map (fun pair ->
                        match pair.Split(':') with
                        | [| left; right |] ->
                            parseLeft left
                            |> Result.bind (fun left -> parseRight right |> Result.map (fun right -> left, right))
                        | _ -> Error(Malformed "BKI114 invalid pair"))
                    |> collect)

    let decodeConformances (bytes: byte array) =
        // The target and fulfillment kind form one producer choice. Old untagged
        // pairs cannot establish that choice and are intentionally not admitted.
        let memberBindings value =
            if System.String.IsNullOrEmpty value then
                Ok []
            else
                splitComma value
                |> Result.bind (
                    List.map (fun (value: string) ->
                        match value.Split(':') with
                        | [| slot; target; kind |] ->
                            let kind =
                                match kind with
                                | "explicit" -> Ok ExplicitFulfillment
                                | "inherent" -> Ok InherentFulfillment
                                | "default" -> Ok DefaultFulfillment
                                | _ -> Error(Malformed "BKI137 invalid conformance fulfillment kind")

                            key slot
                            |> Result.bind (fun slot ->
                                key target
                                |> Result.bind (fun target ->
                                    kind
                                    |> Result.map (fun kind ->
                                        { Slot = slot
                                          Target = target
                                          Kind = kind })))
                        | _ -> Error(Malformed "BKI137 invalid conformance member binding"))
                    >> collect
                )

        let constant (value: string) =
            match value.Split(':', 2) with
            | [| "l"; value |] ->
                match Int64.TryParse value with
                | true, value -> Ok(Int64ConstantContract value)
                | _ -> Error(Malformed "BKI137 invalid associated const")
            | [| "f"; value |] ->
                match UInt64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, bits -> Ok(FloatBitsConstantContract bits)
                | _ -> Error(Malformed "BKI137 invalid associated float constant")
            | [| "i"; value |] ->
                match Int32.TryParse value with
                | true, value -> Ok(Int32ConstantContract value)
                | _ -> Error(Malformed "BKI137 invalid associated const")
            | [| "u"; value |] ->
                match UInt64.TryParse value with
                | true, value -> Ok(UnsignedConstantContract value)
                | _ -> Error(Malformed "BKI137 invalid associated const")
            | [| "b"; "1" |] -> Ok(BooleanConstantContract true)
            | [| "b"; "0" |] -> Ok(BooleanConstantContract false)
            | [| "z" |] -> Ok UnitConstantContract
            | [| "t"; text |] ->
                decodeText text
                |> Result.map (utf8.GetBytes >> ImmutableBytes.ofArray >> TextConstantContract)
            | [| "r"; recipe |] -> key recipe |> Result.map ScalarRecipeConstantContract
            | _ -> Error(Malformed "BKI137 invalid associated const")

        let associatedValue value =
            decodeText value
            |> Result.bind (fun value ->
                match value.Split(':', 3) with
                | [| "type"; keyValue |] -> key keyValue |> Result.map AssociatedTypeContract
                | [| "constructor"; arity; keyValue |] ->
                    match Int32.TryParse arity with
                    | true, arity when arity > 0 ->
                        key keyValue
                        |> Result.map (fun key -> AssociatedConstructorContract(arity, key))
                    | _ -> Error(Malformed "BKI137 invalid associated constructor")
                | [| "relation"; hashValue |] -> contentHash hashValue |> Result.map AssociatedRelationContract
                | [| "const"; constValue |] ->
                    decodeText constValue
                    |> Result.bind constant
                    |> Result.map AssociatedConstContract
                | _ -> Error(Malformed "BKI137 invalid associated item"))

        let positiveInt (value: string) =
            match Int32.TryParse value with
            | true, parsed when parsed > 0 -> Ok parsed
            | _ -> Error(Malformed "BKI137 invalid constructor parameter")

        decodeRows bytes
        |> Result.bind (fun rows ->
            if
                rows
                <> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)) rows
            then
                Error(Malformed "BKI115 conformances are oversized or noncanonical")
            else
                rows
                |> List.map (fun row ->
                    match splitTabs 11 row with
                    | Ok [| conformance
                            parent
                            genericParameters
                            constructorParameters
                            constantParameters
                            target
                            interface'
                            arguments
                            associated
                            members
                            constraints |] ->
                        key conformance
                        |> Result.bind (fun conformance ->
                            (if String.IsNullOrEmpty parent then
                                 Ok None
                             else
                                 key parent |> Result.map Some)
                            |> Result.bind (fun parent ->
                                (if String.IsNullOrEmpty genericParameters then
                                     Ok []
                                 else
                                     splitComma genericParameters |> Result.bind (List.map key >> collect))
                                |> Result.bind (fun genericParameters ->
                                    parsePairs key key constantParameters
                                    |> Result.bind (fun constants ->
                                        parsePairs key positiveInt constructorParameters
                                        |> Result.map (fun constructors -> constants, constructors))
                                    |> Result.bind (fun (constantParameters, constructorParameters) ->
                                        key target
                                        |> Result.bind (fun target ->
                                            key interface'
                                            |> Result.bind (fun interface' ->
                                                (if String.IsNullOrEmpty arguments then
                                                     Ok []
                                                 else
                                                     splitComma arguments
                                                     |> Result.bind (List.map key >> collect))
                                                |> Result.bind (fun arguments ->
                                                    parsePairs decodeText associatedValue associated
                                                    |> Result.bind (fun associated ->
                                                        memberBindings members
                                                        |> Result.bind (fun members ->
                                                            splitComma constraints
                                                            |> Result.bind (fun constraints ->
                                                                // The row orders derived constraints by
                                                                // their spelling (decision ID1b).
                                                                if constraints <> List.sort constraints then
                                                                    Error(
                                                                        Malformed
                                                                            "BKI115 conformance constraints are noncanonical"
                                                                    )
                                                                else
                                                                    Ok constraints)
                                                            |> Result.bind (List.map decodeText >> collect)
                                                            |> Result.bind (
                                                                List.map parseConstraint >> collect
                                                            )
                                                            |> Result.map (fun constraints ->
                                                                { ConformanceKey = conformance
                                                                  ParentConformanceKey = parent
                                                                  GenericParameters = genericParameters
                                                                  ConstructorParameters =
                                                                    constructorParameters
                                                                  ConstantParameters = constantParameters
                                                                  TargetTypeKey = target
                                                                  InterfaceKey = interface'
                                                                  InterfaceArguments = arguments
                                                                  AssociatedItems = associated
                                                                  MemberBindings = members
                                                                  Constraints = constraints }))))))))))
                    | _ -> Error(Malformed "BKI116 invalid conformance"))
                |> collect)

    let encodeTypeApplications (values: TypeApplicationContract list) =
        values
        |> List.map (fun value ->
            String.concat
                "\t"
                [ StableKey.value value.TypeKey
                  StableKey.value value.TemplateKey
                  value.ArgumentKeys |> List.map StableKey.value |> String.concat ","
                  value.HoleIndexes |> List.map string |> String.concat "," ])
        |> canonicalRows
        |> utf8.GetBytes

    let decodeTypeApplications (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if
                rows
                <> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)) rows
            then
                Error(Malformed "BKI145 type applications are oversized or noncanonical")
            else
                rows
                |> List.map (fun row ->
                    match splitTabs 4 row with
                    | Ok [| typeKey; templateKey; arguments; holes |] ->
                        key typeKey
                        |> Result.bind (fun typeKey ->
                            key templateKey
                            |> Result.bind (fun templateKey ->
                                (if String.IsNullOrEmpty arguments then
                                     Ok []
                                 else
                                     splitComma arguments |> Result.bind (List.map key >> collect))
                                |> Result.bind (fun arguments ->
                                    (if String.IsNullOrEmpty holes then
                                         Ok []
                                     else
                                         splitComma holes
                                         |> Result.bind (fun values ->
                                             values
                                             |> List.map (fun value ->
                                                 match Int32.TryParse value with
                                                 | true, index when index >= 0 -> Ok index
                                                 | _ -> Error(Malformed "BKI146 invalid constructor hole"))
                                             |> collect))
                                    |> Result.map (fun holes ->
                                        { TypeKey = typeKey
                                          TemplateKey = templateKey
                                          ArgumentKeys = arguments
                                          HoleIndexes = holes }))))
                    | _ -> Error(Malformed "BKI146 invalid type application"))
                |> collect)

    // The projected member-module list: one canonical row per `<package>/<module>` key.
    let encodeModules (values: StableKey list) =
        values |> List.map StableKey.value |> canonicalRows |> utf8.GetBytes

    let decodeModules (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if
                rows
                <> (rows
                    |> List.distinct
                    |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)))
            then
                Error(Malformed "BKI161 module list is noncanonical")
            else
                rows |> List.map key |> collect)

    let encodeFixedArrays (values: FixedArrayContract list) =
        values
        |> List.map (fun value ->
            String.concat
                "\t"
                [ StableKey.value value.TypeKey
                  StableKey.value value.ElementTypeKey
                  extentShape value.Length ])
        |> canonicalRows
        |> utf8.GetBytes

    let decodeFixedArrays (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if
                rows
                <> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)) rows
            then
                Error(Malformed "BKI156 fixed arrays are oversized or noncanonical")
            else
                rows
                |> List.map (fun row ->
                    match splitTabs 3 row with
                    | Ok [| typeKey; elementTypeKey; length |] ->
                        let parsed =
                            if length.StartsWith("const:", StringComparison.Ordinal) then
                                key (length.Substring 6) |> Result.map DependentExtentContract
                            else
                                match tryParseFixedArrayLength length with
                                | Some value -> Ok(KnownExtentContract value)
                                | None -> Error(Malformed "BKI157 invalid fixed-array length")

                        match parsed with
                        | Ok parsed ->
                            key typeKey
                            |> Result.bind (fun typeKey ->
                                key elementTypeKey
                                |> Result.map (fun elementTypeKey ->
                                    { TypeKey = typeKey
                                      ElementTypeKey = elementTypeKey
                                      Length = parsed }))
                        | Error problem -> Error problem
                    | _ -> Error(Malformed "BKI157 invalid fixed-array contract"))
                |> collect)

    let encodeRelation (value: RelationSummary) =
        RelationDescriptor.relations value.Descriptor
        |> List.map relationAtom
        |> canonicalRows
        |> utf8.GetBytes

    let relationHash = StableIdentity.relationHash

    let decodeRelation (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if
                rows
                <> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)) rows
            then
                Error(Malformed "BKI117 relation is oversized or noncanonical")
            else
                rows
                |> List.map parseRelationAtom
                |> collect
                |> Result.bind (fun atoms ->
                    RelationDescriptor.create atoms
                    |> Result.mapError (fun _ -> VerificationFailed "BKI201 impossible relation summary"))
                // A source list is an unordered upper bound: only its normalized spelling
                // (sorted, without duplicates, split facts merged) is a canonical row set.
                |> Result.bind (fun descriptor ->
                    let canonical =
                        RelationDescriptor.relations descriptor
                        |> List.map relationAtom
                        |> canonicalRows
                        |> utf8.GetBytes

                    if canonical = bytes then
                        Ok descriptor
                    else
                        Error(Malformed "BKI117 relation is oversized or noncanonical")))

    let encodeGenericHir (nodes: GenericHirNode list) =
        let rec dto (node: GenericHirNode) : GenericHirDto =
            let value = GenericHirDto()
            value.EncodedKind <- node.Kind
            value.EncodedTypeKey <- StableKey.value node.NodeTypeKey
            value.EncodedKeys <- node.Keys |> List.map StableKey.value |> List.toArray
            value.EncodedNumbers <- List.toArray node.Numbers
            value.EncodedFlags <- List.toArray node.Flags
            value.EncodedTexts <- List.toArray node.Texts
            value.EncodedChildren <- node.Children |> List.map dto |> List.toArray
            value

        nodes
        |> List.map dto
        |> List.toArray
        |> JsonSerializer.SerializeToUtf8Bytes
        |> Convert.ToBase64String

    let decodeGenericHir value =
        try
            let bytes = Convert.FromBase64String value

            if bytes.Length > maxSectionBytes then
                Error(Malformed "BKI153 generic HIR exceeds section limit")
            else
                let options = JsonSerializerOptions(MaxDepth = 128)
                let values = JsonSerializer.Deserialize<GenericHirDto array>(bytes, options)
                let mutable count = 0

                let rec node depth (value: GenericHirDto) =
                    count <- count + 1

                    if
                        obj.ReferenceEquals(value, null)
                        || depth > 128
                        || count > maxRows
                        || String.IsNullOrWhiteSpace value.EncodedKind
                        || value.EncodedKind.Length > maxStringBytes
                        || isNull value.EncodedTypeKey
                        || isNull value.EncodedKeys
                        || isNull value.EncodedNumbers
                        || isNull value.EncodedFlags
                        || isNull value.EncodedTexts
                        || isNull value.EncodedChildren
                        || value.EncodedKeys.Length > maxRows
                        || value.EncodedNumbers.Length > maxRows
                        || value.EncodedFlags.Length > maxRows
                        || value.EncodedTexts.Length > maxRows
                        || value.EncodedChildren.Length > maxRows
                    then
                        Error(
                            Malformed(
                                "BKI153 invalid generic HIR node '"
                                + (if obj.ReferenceEquals(value, null) then
                                       "<null>"
                                   else
                                       value.EncodedKind)
                                + "'"
                            )
                        )
                    else
                        key value.EncodedTypeKey
                        |> Result.bind (fun typeKey ->
                            value.EncodedKeys
                            |> Array.toList
                            |> List.map key
                            |> collect
                            |> Result.bind (fun keys ->
                                value.EncodedChildren
                                |> Array.toList
                                |> List.map (node (depth + 1))
                                |> collect
                                |> Result.map (fun children ->
                                    { Kind = value.EncodedKind
                                      NodeTypeKey = typeKey
                                      Keys = keys
                                      Numbers = Array.toList value.EncodedNumbers
                                      Flags = Array.toList value.EncodedFlags
                                      Texts = Array.toList value.EncodedTexts
                                      Children = children })))

                if isNull values || values.Length > maxRows then
                    Error(Malformed "BKI153 invalid generic HIR body")
                else
                    values |> Array.toList |> List.map (node 0) |> collect
        with
        | :? FormatException
        | :? JsonException -> Error(Malformed "BKI153 invalid generic HIR encoding")

    let encodeGenericDefinition (value: GenericDefinition) =
        let parameter (value: ParameterContract) =
            let role =
                match value.Role with
                | Ordinary -> "ordinary"
                | UsingCapability -> "using"
                | StorageDestination -> "storage"

            String.concat
                ":"
                [ encodeText value.Name
                  role
                  (match value.Mode with
                   | Look -> "look"
                   | Change -> "change"
                   | Take -> "take")
                  StableKey.value value.TypeKey ]

        let access (value: BoundaryAccess) =
            let kind =
                match value.AccessKind with
                | AccessLook -> "l"
                | AccessChange -> "c"
                | AccessTake -> "t"
                | AccessInvalidate -> "i"
                | AccessRetain -> "r"

            kind + ":" + relationPlace value.Target

        let opaqueAccess =
            function
            | None -> "-"
            | Some value ->
                let construction =
                    value.Construction |> List.map StableKey.value |> String.concat ","

                let fields =
                    value.Fields
                    |> List.map (fun (owner, field) -> StableKey.value owner + ":" + StableKey.value field)
                    |> String.concat ";"

                let operationKind =
                    function
                    | AccessLook -> "l"
                    | AccessChange -> "c"
                    | AccessTake -> "t"
                    | _ -> invalidOp "invalid opaque access operation"

                let receiverMode =
                    function
                    | OpaqueDirect -> "d"
                    | OpaqueView -> "v"
                    | OpaqueMutView -> "m"

                let operations =
                    value.Operations
                    |> List.map (fun (owner, field, mode, operation) ->
                        StableKey.value owner
                        + ":"
                        + StableKey.value field
                        + ":"
                        + receiverMode mode
                        + ":"
                        + operationKind operation)
                    |> String.concat ";"

                construction + "~" + fields + "~" + operations

        String.concat
            "\t"
            [ StableKey.value value.DefinitionKey
              value.GenericParameters |> List.map StableKey.value |> String.concat ","
              value.GenerativeParameter
              |> Option.map StableKey.value
              |> Option.defaultValue "-"
              value.Constraints
              |> List.map (fun constraint' ->
                  String.concat
                      ":"
                      [ StableKey.value constraint'.SubjectTypeKey
                        StableKey.value constraint'.InterfaceKey
                        constraint'.ArgumentTypeKeys |> List.map StableKey.value |> String.concat ";" ])
              |> String.concat ","
              value.Parameters |> List.map parameter |> String.concat ","
              StableKey.value value.ResultType
              value.FailureType |> Option.map StableKey.value |> Option.defaultValue "-"
              if value.IsCleanup then "1" else "0"
              if value.UnsafeCallerObligation then "1" else "0"
              encodeCompilerPrimitive value.CompilerPrimitive
              encodeConcurrencyPrimitive value.ConcurrencyPrimitive
              encodeRuntimeLinkRole value.RuntimeLinkRole
              if value.Pure then "1" else "0"
              if value.NoAlloc then "1" else "0"
              if value.NonBlocking then "1" else "0"
              encodeEffectContract value.Effects
              if value.MayPanic then "1" else "0"
              if value.MayTrap then "1" else "0"
              (match value.ActualExecution with
               | DirectContract -> "d"
               | SelectableContract -> "s"
               | SuspendingContract -> "u")
              (match value.Execution with
               | DirectContract -> "d"
               | SelectableContract -> "s"
               | SuspendingContract -> "u")
              if value.EntersRuntimeHost then "1" else "0"
              value.Relations |> List.map ContentHash.value |> String.concat ","
              value.Accesses |> List.map access |> String.concat ","
              opaqueAccess value.OpaqueAccess
              encodeLockOrder value.LockOrder
              // The declaration row's canonical order and spelling (decision ID1b).
              canonicalTakeFailures value.TakeFailureDispositions
              |> List.map (fun (index, dispositions) ->
                  string index
                  + "="
                  + (dispositions |> List.map encodeTakeFailureDisposition |> String.concat ";"))
              |> String.concat ","
              encodeTakeRetentions value.TakeRetentions
              value.Body |> encodeGenericHir |> encodeText ]

    let decodeGenericDefinition (value: string) =
        let parameter (value: string) =
            match value.Split(':') with
            | [| name; role; mode; typeKey |] ->
                decodeText name
                |> Result.bind (fun name ->
                    let roleResult =
                        match role with
                        | "ordinary" -> Ok Ordinary
                        | "using" -> Ok UsingCapability
                        | "storage" -> Ok StorageDestination
                        | _ -> Error(Malformed "BKI148 invalid generic parameter role")

                    let modeResult =
                        match mode with
                        | "look" -> Ok Look
                        | "change" -> Ok Change
                        | "take" -> Ok Take
                        | _ -> Error(Malformed "BKI149 invalid generic parameter mode")

                    roleResult
                    |> Result.bind (fun role ->
                        modeResult
                        |> Result.bind (fun mode ->
                            key typeKey
                            |> Result.map (fun typeKey ->
                                { Name = name
                                  Role = role
                                  Mode = mode
                                  TypeKey = typeKey }))))
            | _ -> Error(Malformed "BKI150 invalid generic parameter")

        let boolean =
            function
            | "1" -> Ok true
            | "0" -> Ok false
            | _ -> Error(Malformed "BKI151 invalid generic effect")

        let execution =
            function
            | "d" -> Ok DirectContract
            | "s" -> Ok SelectableContract
            | "u" -> Ok SuspendingContract
            | _ -> Error(Malformed "BKI151 invalid generic execution")

        let constraint' value =
            splitDelimited ':' 3 "BKI152 invalid generic constraint" value
            |> Result.bind (function
                | [| subject; interface'; arguments |] ->
                    key subject
                    |> Result.bind (fun subject ->
                        key interface'
                        |> Result.bind (fun interface' ->
                            (if String.IsNullOrEmpty arguments then
                                 Ok []
                             else
                                 splitDelimited
                                     ';'
                                     maxRows
                                     "BKI140 generic constraint argument count exceeds limit"
                                     arguments
                                 |> Result.bind (Array.toList >> List.map key >> collect))
                            |> Result.map (fun arguments ->
                                { SubjectTypeKey = subject
                                  InterfaceKey = interface'
                                  ArgumentTypeKeys = arguments })))
                | _ -> Error(Malformed "BKI152 invalid generic constraint"))

        let takeFailure value =
            splitDelimited '=' 2 "BKI154 invalid take-failure disposition row" value
            |> Result.bind (function
                | [| index; dispositions |] ->
                    match Int32.TryParse index with
                    | false, _ -> Error(Malformed "BKI154 invalid take-failure parameter index")
                    | true, index ->
                        splitDelimited ';' maxRows "BKI154 take-failure disposition count exceeds limit" dispositions
                        |> Result.bind (fun dispositions ->
                            // Each parameter's dispositions are in their canonical spelling order
                            // (canonicalTakeFailures, decision ID1b).
                            if
                                dispositions
                                <> Array.sortWith (fun left right -> String.CompareOrdinal(left, right)) dispositions
                            then
                                Error(Malformed "BKI154 noncanonical take-failure dispositions")
                            else
                                Ok dispositions)
                        |> Result.bind (
                            Array.toList
                            >> List.map (fun disposition ->
                                match disposition with
                                | "r" -> Ok ReturnedContract
                                | _ when disposition.Length > 2 && disposition[1] = ':' ->
                                    key (disposition.Substring 2)
                                    |> Result.bind (fun key ->
                                        match disposition[0] with
                                        | 't' -> Ok(TransferredContract key)
                                        | 'd' -> Ok(DischargedContract key)
                                        | 'e' -> Ok(EnvironmentDischargedContract key)
                                        | 'c' -> Ok(CommittedContract key)
                                        | 'i' -> Ok(InvokedContract key)
                                        | 'k' -> Ok(ReclaimedContract key)
                                        | _ -> Error(Malformed "BKI154 invalid take-failure disposition"))
                                | _ -> Error(Malformed "BKI154 invalid take-failure disposition"))
                            >> collect
                        )
                        |> Result.map (fun dispositions -> index, dispositions)
                | _ -> Error(Malformed "BKI154 invalid take-failure disposition row"))

        let access (value: string) =
            if value.Length < 3 || value[1] <> ':' then
                Error(Malformed "BKI155 invalid generic access")
            else
                let kind =
                    match value[0] with
                    | 'l' -> Ok AccessLook
                    | 'c' -> Ok AccessChange
                    | 't' -> Ok AccessTake
                    | 'i' -> Ok AccessInvalidate
                    | 'r' -> Ok AccessRetain
                    | _ -> Error(Malformed "BKI155 invalid generic access")

                kind
                |> Result.bind (fun kind ->
                    parsePlace (value.Substring 2)
                    |> Result.map (fun target -> { AccessKind = kind; Target = target }))

        let opaqueAccess value =
            if value = "-" then
                Ok None
            else
                splitDelimited '~' 3 "BKI156 invalid opaque access row" value
                |> Result.bind (function
                    | [| construction; fields; operations |] ->
                        let construction = splitComma construction |> Result.bind (List.map key >> collect)

                        let field value =
                            splitDelimited ':' 2 "BKI156 invalid opaque field row" value
                            |> Result.bind (function
                                | [| owner; field |] ->
                                    key owner
                                    |> Result.bind (fun owner -> key field |> Result.map (fun field -> owner, field))
                                | _ -> Error(Malformed "BKI156 invalid opaque field row"))

                        let operation value =
                            splitDelimited ':' 4 "BKI156 invalid opaque operation row" value
                            |> Result.bind (function
                                | [| owner; field; mode; kind |] ->
                                    let operation =
                                        match kind with
                                        | "l" -> Ok AccessLook
                                        | "c" -> Ok AccessChange
                                        | "t" -> Ok AccessTake
                                        | _ -> Error(Malformed "BKI156 invalid opaque operation row")

                                    let receiverMode =
                                        match mode with
                                        | "d" -> Ok OpaqueDirect
                                        | "v" -> Ok OpaqueView
                                        | "m" -> Ok OpaqueMutView
                                        | _ -> Error(Malformed "BKI156 invalid opaque operation row")

                                    key owner
                                    |> Result.bind (fun owner ->
                                        key field
                                        |> Result.bind (fun field ->
                                            receiverMode
                                            |> Result.bind (fun receiverMode ->
                                                operation
                                                |> Result.map (fun operation ->
                                                    owner, field, receiverMode, operation))))
                                | _ -> Error(Malformed "BKI156 invalid opaque operation row"))

                        construction
                        |> Result.bind (fun construction ->
                            (if String.IsNullOrEmpty fields then
                                 Ok []
                             else
                                 splitDelimited ';' maxRows "BKI156 opaque field count exceeds limit" fields
                                 |> Result.bind (Array.toList >> List.map field >> collect))
                            |> Result.bind (fun fields ->
                                (if String.IsNullOrEmpty operations then
                                     Ok []
                                 else
                                     splitDelimited
                                         ';'
                                         maxRows
                                         "BKI156 opaque operation count exceeds limit"
                                         operations
                                     |> Result.bind (Array.toList >> List.map operation >> collect))
                                |> Result.map (fun operations ->
                                    Some
                                        { Construction = construction
                                          Fields = fields
                                          Operations = operations })))
                    | _ -> Error(Malformed "BKI156 invalid opaque access row"))

        match splitTabs 28 value with
        | Ok [| definition
                genericParameters
                generativeParameter
                constraints
                parameters
                resultType
                failureType
                cleanupText
                unsafeCallerText
                compilerPrimitiveText
                concurrencyPrimitiveText
                runtimeLinkRoleText
                pureText
                noAlloc
                nonBlocking
                effectContractText
                mayPanic
                mayTrap
                actualExecutionText
                executionText
                entersRuntimeHostText
                relations
                accesses
                opaqueAccessText
                lockOrder
                takeFailures
                takeRetentions
                body |] ->
            key definition
            |> Result.bind (fun definition ->
                splitComma genericParameters
                |> Result.bind (List.map key >> collect)
                |> Result.bind (fun genericParameters ->
                    (if generativeParameter = "-" then
                         Ok None
                     else
                         key generativeParameter |> Result.map Some)
                    |> Result.bind (fun generativeParameter ->
                        splitComma constraints
                        |> Result.bind (List.map constraint' >> collect)
                        |> Result.bind (fun constraints ->
                            splitComma parameters
                            |> Result.bind (List.map parameter >> collect)
                            |> Result.bind (fun parameters ->
                                key resultType
                                |> Result.bind (fun resultType ->
                                    (if failureType = "-" then
                                         Ok None
                                     else
                                         key failureType |> Result.map Some)
                                    |> Result.bind (fun failureType ->
                                        decodeCompilerPrimitive compilerPrimitiveText
                                        |> Result.bind (fun compilerPrimitive ->
                                            decodeConcurrencyPrimitive concurrencyPrimitiveText
                                            |> Result.bind (fun concurrencyPrimitive ->
                                                decodeRuntimeLinkRole runtimeLinkRoleText
                                                |> Result.bind (fun runtimeLinkRole ->
                                                    [ boolean cleanupText
                                                      boolean unsafeCallerText
                                                      boolean pureText
                                                      boolean noAlloc
                                                      boolean nonBlocking
                                                      boolean mayPanic
                                                      boolean mayTrap
                                                      boolean entersRuntimeHostText ]
                                                    |> collect
                                                    |> Result.bind (fun effects ->
                                                        decodeEffectContract effectContractText
                                                        |> Result.bind (fun effectContract ->
                                                            execution actualExecutionText
                                                            |> Result.bind (fun actualExecution ->
                                                                execution executionText
                                                                |> Result.bind (fun execution ->
                                                                    splitComma relations
                                                                    |> Result.bind (
                                                                        List.map contentHash >> collect
                                                                    )
                                                                    |> Result.bind (fun relations ->
                                                                        splitComma accesses
                                                                        |> Result.bind (
                                                                            List.map access >> collect
                                                                        )
                                                                        |> Result.bind (fun accesses ->
                                                                            opaqueAccess
                                                                                opaqueAccessText
                                                                            |> Result.bind
                                                                                (fun opaqueAccess ->
                                                                                    decodeLockOrder
                                                                                        lockOrder
                                                                                    |> Result.bind
                                                                                        (fun lockOrder ->
                                                                                            splitComma
                                                                                                takeFailures
                                                                                            |> Result
                                                                                                .bind (
                                                                                                    List.map
                                                                                                        takeFailure
                                                                                                    >> collect
                                                                                                )
                                                                                            |> Result.bind
                                                                                                canonicalTakeFailureRows
                                                                                            |> Result.bind
                                                                                                (fun
                                                                                                    takeFailures ->
                                                                                                    decodeTakeRetentions
                                                                                                        takeRetentions
                                                                                                    |> Result.map
                                                                                                        (fun
                                                                                                            takeRetentions ->
                                                                                                            accesses,
                                                                                                            opaqueAccess,
                                                                                                            lockOrder,
                                                                                                            takeFailures,
                                                                                                            takeRetentions)))))
                                                                        |> Result.bind
                                                                            (fun
                                                                                (accesses,
                                                                                 opaqueAccess,
                                                                                 lockOrder,
                                                                                 takeFailures,
                                                                                 takeRetentions) ->
                                                                                decodeText body
                                                                                |> Result.bind
                                                                                    decodeGenericHir
                                                                                |> Result.map
                                                                                    (fun body ->
                                                                                        { DefinitionKey =
                                                                                            definition
                                                                                          GenericParameters =
                                                                                            genericParameters
                                                                                          GenerativeParameter =
                                                                                            generativeParameter
                                                                                          Constraints =
                                                                                            constraints
                                                                                          Parameters =
                                                                                            parameters
                                                                                          ResultType =
                                                                                            resultType
                                                                                          FailureType =
                                                                                            failureType
                                                                                          IsCleanup =
                                                                                            effects[0]
                                                                                          UnsafeCallerObligation =
                                                                                            effects[1]
                                                                                          CompilerPrimitive =
                                                                                            compilerPrimitive
                                                                                          ConcurrencyPrimitive =
                                                                                            concurrencyPrimitive
                                                                                          RuntimeLinkRole =
                                                                                            runtimeLinkRole
                                                                                          Pure =
                                                                                            effects[2]
                                                                                          NoAlloc =
                                                                                            effects[3]
                                                                                          NonBlocking =
                                                                                            effects[4]
                                                                                          Effects =
                                                                                            effectContract
                                                                                          MayPanic =
                                                                                            effects[5]
                                                                                          MayTrap =
                                                                                            effects[6]
                                                                                          ActualExecution =
                                                                                            actualExecution
                                                                                          Execution =
                                                                                            execution
                                                                                          EntersRuntimeHost =
                                                                                            effects[7]
                                                                                          Relations =
                                                                                            relations
                                                                                          Accesses =
                                                                                            accesses
                                                                                          OpaqueAccess =
                                                                                            opaqueAccess
                                                                                          LockOrder =
                                                                                            lockOrder
                                                                                          TakeFailureDispositions =
                                                                                            takeFailures
                                                                                          TakeRetentions =
                                                                                            takeRetentions
                                                                                          Body = body })))))))))))))))))
        | _ -> Error(Malformed "BKI151 invalid generic definition")

    let encodeGeneric (value: GenericCapsule) =
        canonicalRows
            [ String.concat
                  "\t"
                  [ StableKey.value value.DefinitionKey
                    StableKey.value value.BodyKey
                    value.Cohort |> encodeText
                    value.PrivateClosure
                    |> List.map StableKey.value
                    |> List.sort
                    |> String.concat ","
                    value.RelationInputs
                    |> List.map ContentHash.value
                    |> List.sort
                    |> String.concat ","
                    value.Definitions
                    |> List.sortBy _.DefinitionKey
                    |> List.map encodeGenericDefinition
                    |> String.concat "\n"
                    |> encodeText
                    value.Applications
                    |> List.sortBy _.ApplicationKey
                    |> List.map (fun application ->
                        String.concat
                            ":"
                            [ StableKey.value application.ApplicationKey
                              StableKey.value application.TemplateKey
                              application.ArgumentKeys |> List.map StableKey.value |> String.concat ";"
                              application.GenerativeDomain
                              |> Option.map StableKey.value
                              |> Option.defaultValue "-"
                              if application.Concrete then "1" else "0" ])
                    |> String.concat ","
                    value.PrivateDeclarations |> encodeDeclarations |> Convert.ToBase64String
                    value.PrivateTypeApplications
                    |> encodeTypeApplications
                    |> Convert.ToBase64String
                    value.PrivateFixedArrays |> encodeFixedArrays |> Convert.ToBase64String
                    value.PrivateConformances |> encodeConformances |> Convert.ToBase64String ] ]
        |> utf8.GetBytes

    let parseGenericFunctionApplication (value: string) =
        splitDelimited ':' 5 "BKI155 invalid generic application" value
        |> Result.bind (function
            | [| application; template; arguments; generativeDomain; concrete |] ->
                key application
                |> Result.bind (fun application ->
                    key template
                    |> Result.bind (fun template ->
                        (if String.IsNullOrEmpty arguments then
                             Ok []
                         else
                             splitDelimited ';' maxRows "BKI155 invalid generic application arguments" arguments
                             |> Result.bind (Array.toList >> List.map key >> collect))
                        |> Result.bind (fun arguments ->
                            (if generativeDomain = "-" then
                                 Ok None
                             else
                                 key generativeDomain |> Result.map Some)
                            |> Result.bind (fun generativeDomain ->
                                (match concrete with
                                 | "0" -> Ok false
                                 | "1" -> Ok true
                                 | _ -> Error(Malformed "BKI155 invalid generic application concrete flag"))
                                |> Result.map (fun concrete ->
                                    { ApplicationKey = application
                                      TemplateKey = template
                                      ArgumentKeys = arguments
                                      GenerativeDomain = generativeDomain
                                      Concrete = concrete })))))
            | _ -> Error(Malformed "BKI155 invalid generic application"))

    // Bundle verify may discover application identities without admitting private
    // recipes. loadGeneric remains the point that decodes private IR.
    let decodeGenericApplicationKeys (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (function
            | [ row ] ->
                match splitTabs 11 row with
                | Ok [| _; _; _; _; _; _; applications; _; _; _; _ |] ->
                    splitComma applications
                    |> Result.bind (List.map parseGenericFunctionApplication >> collect)
                    |> Result.map (List.map _.ApplicationKey)
                | _ -> Error(Malformed "BKI118 invalid generic capsule")
            | _ -> Error(Malformed "BKI118 invalid generic capsule"))

    let decodeGeneric (expectedHash: ContentHash) (bytes: byte array) =
        let nested decode value =
            try
                Convert.FromBase64String value |> decode
            with :? FormatException ->
                Error(Malformed "BKI154 invalid generic closure encoding")

        decodeRows bytes
        |> Result.bind (function
            | [ row ] ->
                match splitTabs 11 row with
                | Ok [| definition
                        body
                        cohort
                        closure
                        relations
                        definitions
                        applications
                        privateDeclarations
                        privateTypeApplications
                        privateFixedArrays
                        privateConformances |] ->
                    key definition
                    |> Result.bind (fun definition ->
                        key body
                        |> Result.bind (fun body ->
                            decodeText cohort
                            |> Result.bind (fun cohort ->
                                splitComma closure
                                |> Result.bind (List.map key >> collect)
                                |> Result.bind (fun closure ->
                                    splitComma relations
                                    |> Result.bind (List.map contentHash >> collect)
                                    |> Result.bind (fun relations ->
                                        decodeText definitions
                                        |> Result.bind (fun definitions ->
                                            let values =
                                                if String.IsNullOrEmpty definitions then
                                                    []
                                                else
                                                    definitions.Split('\n') |> Array.toList

                                            values
                                            |> List.map decodeGenericDefinition
                                            |> collect
                                            |> Result.bind (fun definitions ->
                                                splitComma applications
                                                |> Result.bind (
                                                    List.map parseGenericFunctionApplication >> collect
                                                )
                                                |> Result.bind (fun applications ->
                                                    nested decodeDeclarations privateDeclarations
                                                    |> Result.bind (fun privateDeclarations ->
                                                        nested decodeTypeApplications privateTypeApplications
                                                        |> Result.bind (fun privateTypeApplications ->
                                                            nested decodeFixedArrays privateFixedArrays
                                                            |> Result.bind (fun privateFixedArrays ->
                                                                nested decodeConformances privateConformances
                                                                |> Result.map (fun privateConformances ->
                                                                    { Hash = expectedHash
                                                                      DefinitionKey = definition
                                                                      BodyKey = body
                                                                      PrivateClosure = closure
                                                                      RelationInputs = relations
                                                                      Cohort = cohort
                                                                      Definitions = definitions
                                                                      Applications = applications
                                                                      PrivateDeclarations =
                                                                        privateDeclarations
                                                                      PrivateTypeApplications =
                                                                        privateTypeApplications
                                                                      PrivateFixedArrays =
                                                                        privateFixedArrays
                                                                      PrivateConformances =
                                                                        privateConformances }))))))))))))
                | _ -> Error(Malformed "BKI118 invalid generic capsule")
            | _ -> Error(Malformed "BKI118 invalid generic capsule"))

    let encodeTarget (value: TargetOverlay) =
        let layouts =
            value.Layouts
            |> List.map (fun (key, layout) ->
                StableKey.value key + ":" + encodeText $"{layout.Size}:{layout.Alignment}")
            |> List.sort
            |> String.concat ","

        let asyncAbis =
            value.AsyncAbis
            |> List.map (fun (symbol, digest) -> encodeText symbol + ":" + digest)
            |> List.sort
            |> String.concat ","

        let asyncAbiAnchors =
            value.AsyncAbiAnchors |> List.map encodeText |> List.sort |> String.concat ","

        canonicalRows
            [ String.concat
                  "\t"
                  [ encodeText value.Triple
                    string value.PointerBits
                    layouts
                    asyncAbis
                    asyncAbiAnchors ] ]
        |> utf8.GetBytes

    let validLayout value =
        value.Size >= 0
        && value.Alignment > 0
        && value.Alignment <= 65536
        && (value.Alignment &&& (value.Alignment - 1)) = 0
        && (value.Size = 0 || value.Size % value.Alignment = 0)

    let decodeLayout value =
        decodeText value
        |> Result.bind (fun value ->
            match value.Split(':') with
            | [| size; alignment |] ->
                match Int32.TryParse size, Int32.TryParse alignment with
                | (true, size), (true, alignment) -> Ok { Size = size; Alignment = alignment }
                | _ -> Error(Malformed "BKI216 invalid target layout")
            | _ -> Error(Malformed "BKI216 invalid target layout"))

    let validTriple (value: string) =
        not (String.IsNullOrWhiteSpace value)
        && value.Length <= 120
        && Regex.IsMatch(value, "^[a-z0-9_]+(?:-[a-z0-9_]+)+$", RegexOptions.CultureInvariant)

    let decodeTarget (expectedHash: ContentHash) (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (function
            | [ row ] ->
                match splitTabs 5 row with
                | Ok [| triple; pointerBits; layouts; asyncAbis; asyncAbiAnchors |] ->
                    decodeText triple
                    |> Result.bind (fun triple ->
                        if not (validTriple triple) then
                            Error(VerificationFailed "BKI218 invalid target triple")
                        else
                            match Int32.TryParse pointerBits with
                            | true, bits when bits = 32 || bits = 64 ->
                                parsePairs key decodeLayout layouts
                                |> Result.bind (fun layouts ->
                                    parsePairs decodeText Ok asyncAbis
                                    |> Result.bind (fun asyncAbis ->
                                        splitComma asyncAbiAnchors
                                        |> Result.bind (List.map decodeText >> collect)
                                        |> Result.bind (fun asyncAbiAnchors ->
                                            if
                                                layouts.Length
                                                <> (layouts |> List.map fst |> Set.ofList |> Set.count)
                                                || layouts |> List.exists (snd >> validLayout >> not)
                                                || asyncAbis.Length
                                                   <> (asyncAbis |> List.map fst |> Set.ofList |> Set.count)
                                                || asyncAbis
                                                   |> List.exists (fun (symbol, digest) ->
                                                       String.IsNullOrWhiteSpace symbol
                                                       || digest.Length <> 64
                                                       || not (
                                                           Regex.IsMatch(
                                                               digest,
                                                               "^[0-9a-f]{64}$",
                                                               RegexOptions.CultureInvariant
                                                           )
                                                       ))
                                                || asyncAbiAnchors.IsEmpty
                                                || asyncAbiAnchors.Length
                                                   <> (asyncAbiAnchors |> List.distinct |> List.length)
                                                || asyncAbiAnchors
                                                   |> List.exists (fun symbol ->
                                                       not (
                                                           Regex.IsMatch(
                                                               symbol,
                                                               "^__buk_(?:async|native_thread)_abi_[0-9a-f]{64}$",
                                                               RegexOptions.CultureInvariant
                                                           )
                                                       ))
                                            then
                                                Error(VerificationFailed "BKI216 invalid target layout")
                                            else
                                                Ok
                                                    { Hash = expectedHash
                                                      Triple = triple
                                                      PointerBits = bits
                                                      Layouts = layouts
                                                      AsyncAbis = asyncAbis
                                                      AsyncAbiAnchors = asyncAbiAnchors })))
                            | _ -> Error(VerificationFailed "BKI202 invalid pointer width"))
                | _ -> Error(Malformed "BKI119 invalid target overlay")
            | _ -> Error(Malformed "BKI119 invalid target overlay"))

    let encodeTooling (value: ToolingCompanion) =
        value.Declarations
        |> List.map (fun (key, text) -> StableKey.value key + "\t" + encodeText text)
        |> canonicalRows
        |> utf8.GetBytes

    let decodeTooling (expectedHash: ContentHash) (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if rows <> List.sort rows || rows.Length <> (rows |> Set.ofList |> Set.count) then
                Error(Malformed "BKI142 noncanonical tooling companion")
            else
                rows
                |> List.map (fun row ->
                    match splitTabs 2 row with
                    | Ok [| declaration; text |] ->
                        key declaration
                        |> Result.bind (fun declaration ->
                            decodeText text |> Result.map (fun text -> declaration, text))
                    | _ -> Error(Malformed "BKI120 invalid tooling companion"))
                |> collect)
        |> Result.map (fun declarations ->
            { Hash = expectedHash
              Declarations = declarations })

    let encodeNative (value: NativeCompanion) =
        value.Requirements |> List.map StableKey.value |> canonicalRows |> utf8.GetBytes

    let decodeNative (expectedHash: ContentHash) (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if rows <> List.sort rows || rows.Length <> (rows |> Set.ofList |> Set.count) then
                Error(Malformed "BKI143 noncanonical native companion")
            else
                rows |> List.map key |> collect)
        |> Result.map (fun requirements ->
            { Hash = expectedHash
              Requirements = requirements })

    let manifestUnsigned
        (authority: ContentHash)
        (package: StableKey)
        (cohort: string)
        (publicContract: ContentHash)
        (sections: (string * ContentHash) list)
        =
        ([ $"package\t{StableKey.value package}"
           $"cohort\t{encodeText cohort}"
           $"public\t{ContentHash.value publicContract}"
           $"authority\t{ContentHash.value authority}" ]
         @ (sections
            |> List.sortBy fst
            |> List.map (fun (name, hash) -> $"section\t{encodeText name}\t{ContentHash.value hash}")))
        |> String.concat "\n"
        |> fun value -> value + "\n"

    let signature (signer: ProjectionSigner) (unsigned: string) =
        use authority = RSA.Create()
        let mutable read = 0
        authority.ImportPkcs8PrivateKey(signer.PrivateKey, &read)

        authority.SignData(utf8.GetBytes unsigned, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
        |> Convert.ToBase64String

    let encodeManifest (signer: ProjectionSigner) package cohort publicContract sections =
        let unsigned =
            manifestUnsigned signer.Authority package cohort publicContract sections

        unsigned + $"signature\t{signature signer unsigned}\n" |> utf8.GetBytes

    let decodeManifest (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (function
            | packageRow :: cohortRow :: publicRow :: authorityRow :: rest ->
                match
                    splitTabs 2 packageRow,
                    splitTabs 2 cohortRow,
                    splitTabs 2 publicRow,
                    splitTabs 2 authorityRow,
                    List.tryLast rest
                with
                | Ok [| "package"; package |],
                  Ok [| "cohort"; cohort |],
                  Ok [| "public"; publicHash |],
                  Ok [| "authority"; authority |],
                  Some signatureRow ->
                    match splitTabs 2 signatureRow with
                    | Ok [| "signature"; signature |] when signature.Length <= 512 ->
                        key package
                        |> Result.bind (fun package ->
                            decodeText cohort
                            |> Result.bind (fun cohort ->
                                contentHash publicHash
                                |> Result.bind (fun publicHash ->
                                    contentHash authority
                                    |> Result.bind (fun authority ->
                                        rest
                                        |> List.take (rest.Length - 1)
                                        |> List.map (fun row ->
                                            match splitTabs 3 row with
                                            | Ok [| "section"; name; hash |] ->
                                                decodeText name
                                                |> Result.bind (fun name ->
                                                    contentHash hash |> Result.map (fun hash -> name, hash))
                                            | _ -> Error(Malformed "BKI121 invalid manifest section"))
                                        |> collect
                                        |> Result.map (fun sections ->
                                            { Package = package
                                              Cohort = cohort
                                              PublicContract = publicHash
                                              Authority = authority
                                              Sections = sections
                                              Signature = signature })))))
                    | _ -> Error(Malformed "BKI122 missing signature")
                | _ -> Error(Malformed "BKI123 invalid manifest")
            | _ -> Error(Malformed "BKI123 invalid manifest"))

    let validateSectionName (name: string) =
        name.Length > 0
        && name.Length <= 240
        && not (
            name.StartsWith('/')
            || name.Contains('\\')
            || name.Split('/') |> Array.contains ".."
        )
        && Regex.IsMatch(name, "^[a-z0-9][a-z0-9._/-]*$", RegexOptions.CultureInvariant)

    // Encodes the canonical archive: magic, section count, a directory sorted by name with each
    // section's offset, length and content hash, then the section bytes in directory order.
    let encodeArchive (sections: (string * byte array) list) =
        let sections = sections |> List.sortBy fst

        if
            sections.Length > maxSections
            || sections.Length <> (sections |> List.map fst |> Set.ofList |> Set.count)
            || sections
               |> List.exists (fun (name, bytes) -> not (validateSectionName name) || bytes.Length > maxSectionBytes)
        then
            Error(Malformed "BKI124 invalid section set")
        else
            let entries =
                sections
                |> List.map (fun (name, bytes) -> name, bytes, ContentHash.ofBytes bytes)

            let directoryLength =
                entries
                |> List.sumBy (fun (name, _, _) -> 2 + utf8.GetByteCount name + 8 + 4 + 64)

            let mutable offset = int64 (magic.Length + 4 + directoryLength)

            use stream = new MemoryStream()
            stream.Write magic
            let count = Array.zeroCreate<byte> 4
            BinaryPrimitives.WriteInt32LittleEndian(count, entries.Length)
            stream.Write count

            for name, bytes, hash in entries do
                let nameBytes = utf8.GetBytes name
                let length = Array.zeroCreate<byte> 2
                BinaryPrimitives.WriteUInt16LittleEndian(length, uint16 nameBytes.Length)
                stream.Write length
                stream.Write nameBytes
                let offsetBytes = Array.zeroCreate<byte> 8
                BinaryPrimitives.WriteInt64LittleEndian(offsetBytes, offset)
                stream.Write offsetBytes
                let sectionLength = Array.zeroCreate<byte> 4
                BinaryPrimitives.WriteInt32LittleEndian(sectionLength, bytes.Length)
                stream.Write sectionLength
                stream.Write(utf8.GetBytes(ContentHash.value hash))
                offset <- offset + int64 bytes.Length

            for _, bytes, _ in entries do
                stream.Write bytes

            Ok(stream.ToArray())

    let writeArchive (path: string) (sections: (string * byte array) list) =
        encodeArchive sections
        |> Result.map (fun bytes ->
            use stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)
            stream.Write bytes)
