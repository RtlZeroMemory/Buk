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

type StableKey = private StableKey of string

[<RequireQualifiedAccess>]
module StableKey =
    let private pattern =
        Regex("^[A-Za-z][A-Za-z0-9]*(?:[._/-][A-Za-z0-9]+)*$", RegexOptions.CultureInvariant)

    let create value =
        if
            not (String.IsNullOrWhiteSpace value)
            && value.Length <= 240
            && pattern.IsMatch value
        then
            Ok(StableKey value)
        else
            Error $"BKI101 invalid stable key '{value}'"

    let value (StableKey value) = value

type ParameterContract =
    { Name: string
      Role: ParameterRole
      Mode: PassingMode
      TypeKey: StableKey }

type ConstantContract =
    | Int32ConstantContract of int32
    | UnsignedConstantContract of uint64
    | BooleanConstantContract of bool
    | UnitConstantContract

type TypeKindContract =
    | StructContract
    | ViewStructContract
    | EnumContract
    | FlagsEnumContract
    | UnionContract
    | OpaqueContract of StableKey

type FieldContract = { Name: string; TypeKey: StableKey }

type CaseContract =
    { Name: string
      Fields: FieldContract list }

type TypeDeclarationContract =
    { Kind: TypeKindContract
      GenericParameters: (string * StableKey) list
      MoveOnlyRoot: bool
      MustDropRoot: bool
      Fields: FieldContract list
      Cases: CaseContract list }

type ConstraintContract =
    { SubjectTypeKey: StableKey
      InterfaceKey: StableKey
      ArgumentTypeKeys: StableKey list }

type RelationApplicationContract =
    { Name: string
      Target: BoundaryPlace
      Source: BoundaryPlace }

type ExecutionContract =
    | DirectContract
    | SelectableContract
    | SuspendingContract

type TakeFailureDispositionContract =
    | ReturnedContract
    | TransferredContract of StableKey
    | DischargedContract of StableKey
    | CommittedContract of StableKey

type InterfaceMethodContract =
    { MemberKey: StableKey
      Name: string
      GenericParameters: (string * StableKey) list
      HasReceiver: bool
      Parameters: ParameterContract list
      ResultType: StableKey
      FailureType: StableKey option
      TakeFailureDispositions: (int * TakeFailureDispositionContract list) list
      Pure: bool
      NoAlloc: bool
      NoPanic: bool
      NoTrap: bool
      Execution: ExecutionContract
      Relations: ContentHash list
      RelationApplications: RelationApplicationContract list }

type InterfaceContract =
    { SelfTypeKey: StableKey
      GenericParameters: (string * StableKey) list
      Constraints: ConstraintContract list
      AssociatedTypes: (string * StableKey * StableKey option) list
      AssociatedConsts: (string * StableKey * ConstantContract option) list
      AssociatedRelations: (string * ContentHash) list
      Methods: InterfaceMethodContract list }

type FunctionContract =
    { GenericParameters: (string * StableKey) list
      Constraints: ConstraintContract list
      IsCleanup: bool
      HasReceiver: bool
      Parameters: ParameterContract list
      ResultType: StableKey
      FailureType: StableKey option
      Pure: bool
      NoAlloc: bool
      MayPanic: bool
      MayTrap: bool
      Execution: ExecutionContract
      TakeFailureDispositions: (int * TakeFailureDispositionContract list) list }

type DeclarationShape =
    | TypeDeclaration of TypeDeclarationContract
    | FunctionDeclaration of FunctionContract
    | InterfaceDeclaration of InterfaceContract

type DeclarationContract =
    { DeclarationKey: StableKey
      ModuleKey: StableKey
      Name: string
      Shape: DeclarationShape
      Relations: ContentHash list
      GenericCapsule: ContentHash option
      CodeSymbol: string option }

type AssociatedItemContract =
    | AssociatedTypeContract of StableKey
    | AssociatedRelationContract of ContentHash
    | AssociatedConstContract of ConstantContract

type ConformanceContract =
    { ConformanceKey: StableKey
      TargetTypeKey: StableKey
      InterfaceKey: StableKey
      InterfaceArguments: StableKey list
      AssociatedItems: (string * AssociatedItemContract) list
      MemberBindings: (StableKey * StableKey) list }

type TypeApplicationContract =
    { TypeKey: StableKey
      TemplateKey: StableKey
      ArgumentKeys: StableKey list }

type FixedArrayContract =
    { TypeKey: StableKey
      ElementTypeKey: StableKey
      Length: uint64 }

type RelationSummary =
    { Hash: ContentHash
      Descriptor: RelationDescriptor }

type GenericHirNode =
    { Kind: string
      NodeTypeKey: StableKey
      Keys: StableKey list
      Numbers: int64 list
      Flags: bool list
      Texts: string list
      Children: GenericHirNode list }

type GenericDefinition =
    { DefinitionKey: StableKey
      GenericParameters: StableKey list
      Constraints: ConstraintContract list
      Parameters: ParameterContract list
      ResultType: StableKey
      FailureType: StableKey option
      IsCleanup: bool
      Pure: bool
      NoAlloc: bool
      MayPanic: bool
      MayTrap: bool
      Execution: ExecutionContract
      Relations: ContentHash list
      TakeFailureDispositions: (int * TakeFailureDispositionContract list) list
      Body: GenericHirNode list }

type GenericFunctionApplication =
    { ApplicationKey: StableKey
      TemplateKey: StableKey
      ArgumentKeys: StableKey list
      Concrete: bool }

type GenericCapsule =
    { Hash: ContentHash
      DefinitionKey: StableKey
      BodyKey: StableKey
      PrivateClosure: StableKey list
      RelationInputs: ContentHash list
      Cohort: string
      Definitions: GenericDefinition list
      Applications: GenericFunctionApplication list
      PrivateDeclarations: DeclarationContract list
      PrivateTypeApplications: TypeApplicationContract list
      PrivateFixedArrays: FixedArrayContract list
      PrivateConformances: ConformanceContract list }

type LayoutContract = { Size: int; Alignment: int }

type TargetOverlay =
    { Hash: ContentHash
      Triple: string
      PointerBits: int
      Layouts: (StableKey * LayoutContract) list }

type ToolingCompanion =
    { Hash: ContentHash
      Declarations: (StableKey * string) list }

type NativeCompanion =
    { Hash: ContentHash
      Requirements: StableKey list }

type ProjectionInput =
    { Package: StableKey
      Cohort: string
      Declarations: DeclarationContract list
      TypeApplications: TypeApplicationContract list
      FixedArrays: FixedArrayContract list
      Conformances: ConformanceContract list
      Relations: RelationSummary list
      Generics: GenericCapsule list
      Targets: TargetOverlay list
      Tooling: ToolingCompanion option
      Native: NativeCompanion option }

type ApiChange =
    | Added of StableKey
    | Removed of StableKey
    | Changed of StableKey * string list

type BkiError =
    | Malformed of string
    | HashMismatch of string
    | AuthenticationFailed of string
    | VerificationFailed of string
    | MissingSection of string
    | WrongTarget of string
    | WrongCohort of string

type private SectionEntry =
    { Name: string
      Offset: int64
      Length: int
      Hash: ContentHash }

type private BundleManifest =
    { Package: StableKey
      Cohort: string
      PublicContract: ContentHash
      Sections: (string * ContentHash) list
      Receipt: string }

type ParsedBundle =
    private
        { ArchivePath: string
          Entries: Map<string, SectionEntry>
          Manifest: BundleManifest
          Loaded: HashSet<string> }

type AuthenticatedBundle = private AuthenticatedBundle of ParsedBundle

type VerifiedBundle =
    private
        { Parsed: ParsedBundle
          Manifest: BundleManifest
          Declarations: DeclarationContract list
          TypeApplications: TypeApplicationContract list
          FixedArrays: FixedArrayContract list
          Conformances: ConformanceContract list }

[<AllowNullLiteral>]
type GenericHirDto() =
    member val EncodedKind = "" with get, set
    member val EncodedTypeKey = "" with get, set
    member val EncodedKeys = Array.empty<string> with get, set
    member val EncodedNumbers = Array.empty<int64> with get, set
    member val EncodedFlags = Array.empty<bool> with get, set
    member val EncodedTexts = Array.empty<string> with get, set
    member val EncodedChildren = Array.empty<GenericHirDto> with get, set

[<RequireQualifiedAccess>]
module Projection =
    let private utf8 = UTF8Encoding(false, true)
    let private magic = utf8.GetBytes "BUKBKI01"

    let fixedArrayKey (elementTypeKey: StableKey) (length: uint64) =
        let identity =
            $"buk.native-fixed-array|{StableKey.value elementTypeKey}|{length.ToString(CultureInfo.InvariantCulture)}"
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

    let tryParseFixedArrayLength (value: string) =
        let mutable parsed = 0UL

        if
            String.IsNullOrEmpty value
            || (value.Length > 1 && value[0] = '0')
            || not (value |> Seq.forall Char.IsAsciiDigit)
            || not (UInt64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, &parsed))
            || parsed.ToString(CultureInfo.InvariantCulture) <> value
        then
            None
        else
            Some parsed

    let private maxArchiveBytes = 16L * 1024L * 1024L
    let private maxSectionBytes = 4 * 1024 * 1024
    let private maxSections = 256
    let private maxRows = 16384
    let private maxStringBytes = 64 * 1024

    let private encodeText (value: string) =
        Convert.ToBase64String(utf8.GetBytes value)

    let private decodeText (value: string) =
        try
            let bytes = Convert.FromBase64String value

            if bytes.Length > maxStringBytes then
                Error(Malformed "BKI102 encoded string exceeds limit")
            else
                Ok(utf8.GetString bytes)
        with
        | :? FormatException -> Error(Malformed "BKI103 invalid base64 string")
        | :? DecoderFallbackException -> Error(Malformed "BKI104 invalid UTF-8")

    let private decodeRows (bytes: byte array) =
        let value = utf8.GetString bytes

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

    let private hashText (value: string) =
        ContentHash.ofBytes (utf8.GetBytes value)

    let private key (value: string) =
        StableKey.create value |> Result.mapError Malformed

    let private contentHash (value: string) =
        ContentHash.tryParse value
        |> Option.map Ok
        |> Option.defaultValue (Error(Malformed $"BKI105 invalid content hash '{value}'"))

    let private collect values =
        values
        |> List.fold
            (fun state value ->
                state
                |> Result.bind (fun accumulated -> value |> Result.map (fun item -> item :: accumulated)))
            (Ok [])
        |> Result.map List.rev

    let codeSymbol declarationKey =
        "buk_"
        + (StableKey.value declarationKey |> hashText |> ContentHash.value).Substring(0, 32)

    let packageFunctionSymbols package (boundModule: BoundModule) =
        let prefix = StableKey.value package + "/" + boundModule.Name

        let types =
            boundModule.Types
            |> List.map (fun value -> value.TypeId, value.Name)
            |> Map.ofList

        boundModule.Functions
        |> List.map (fun function' ->
            let value =
                match function'.OwnerTypeId |> Option.bind (fun typeId -> Map.tryFind typeId types) with
                | Some owner -> $"{prefix}/type/{owner}/member/{function'.Name}"
                | None -> $"{prefix}/function/{function'.Name}"

            StableKey.create value
            |> Result.mapError Malformed
            |> Result.map (fun key -> function'.FunctionId, codeSymbol key))
        |> collect
        |> Result.map Map.ofList

    let private canonicalRows (rows: string list) =
        rows
        |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))
        |> String.concat "\n"
        |> fun value -> value + "\n"

    let private optionHash (value: ContentHash option) =
        match value with
        | Some hash -> ContentHash.value hash
        | None -> "-"

    let private parseOptionHash (value: string) =
        if value = "-" then
            Ok None
        else
            contentHash value |> Result.map Some

    let private splitDelimited delimiter limit problem (value: string) =
        if value |> Seq.filter ((=) delimiter) |> Seq.truncate limit |> Seq.length >= limit then
            Error(Malformed problem)
        else
            Ok(value.Split delimiter)

    let private splitTabs fields (value: string) =
        splitDelimited '\t' fields "BKI144 tab-separated field count exceeds limit" value
        |> Result.bind (fun values ->
            if values.Length = fields then
                Ok values
            else
                Error(Malformed "BKI144 invalid tab-separated field count"))

    let private parseHashes (value: string) =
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

    let private splitComma (value: string) =
        if String.IsNullOrEmpty value then
            Ok []
        else
            splitDelimited ',' maxRows "BKI140 comma-separated value count exceeds limit" value
            |> Result.map Array.toList

    let private relationPlace (place: BoundaryPlace) =
        let root =
            match place.Root with
            | ReceiverRoot -> "r"
            | ResultRoot -> "o"
            | ParameterRoot index -> $"p{index}"

        String.concat "/" (root :: (place.Path |> List.map encodeText))

    let private relationEvent (event: BoundaryEvent) =
        match event with
        | NextChange place -> "n:" + relationPlace place
        | Reset place -> "s:" + relationPlace place
        | Rewind place -> "w:" + relationPlace place
        | Release place -> "l:" + relationPlace place

    let private relationAtom (relation: BoundaryRelation) =
        match relation with
        | Owned place -> "owned|" + relationPlace place
        | SharedBorrow(place, sources) ->
            "shared|"
            + relationPlace place
            + "|"
            + (sources |> List.map relationPlace |> String.concat ",")
        | ExclusiveBorrow(place, source) -> "exclusive|" + relationPlace place + "|" + relationPlace source
        | BackedBy(place, sources) ->
            "backed|"
            + relationPlace place
            + "|"
            + (sources |> List.map relationPlace |> String.concat ",")
        | InvalidatedBy(place, event) -> "invalidated|" + relationPlace place + "|" + relationEvent event
        | RetainedUntil(place, event) -> "retained|" + relationPlace place + "|" + relationEvent event
        | GenerationBound(place, source) -> "generation|" + relationPlace place + "|" + relationPlace source
        | NoSuspendWhileLive place -> "nosuspend|" + relationPlace place
        | CrossingRequirement(place, fact) ->
            let value =
                match fact with
                | ShareRequired -> "share"
                | SendRequired -> "send"
                | StableAddressRequired -> "stable"

            "crossing|" + relationPlace place + "|" + value

    let private parsePlace (value: string) =
        splitDelimited '/' 256 "BKI141 boundary place depth exceeds limit" value
        |> Result.bind (fun parts ->
            match parts |> Array.toList with
            | [] -> Error(Malformed "BKI106 empty boundary place")
            | root :: path ->
                let rootResult =
                    if root = "r" then
                        Ok ReceiverRoot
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

    let private parseEvent (value: string) =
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

    let private parseRelationAtom (line: string) =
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
            | [| "exclusive"; place; source |] ->
                parsePlace place
                |> Result.bind (fun place ->
                    parsePlace source |> Result.map (fun source -> ExclusiveBorrow(place, source)))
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
            | [| "nosuspend"; place |] -> parsePlace place |> Result.map NoSuspendWhileLive
            | [| "crossing"; place; fact |] ->
                parsePlace place
                |> Result.bind (fun place ->
                    match fact with
                    | "share" -> Ok(CrossingRequirement(place, ShareRequired))
                    | "send" -> Ok(CrossingRequirement(place, SendRequired))
                    | "stable" -> Ok(CrossingRequirement(place, StableAddressRequired))
                    | _ -> Error(Malformed "BKI110 invalid crossing fact"))
            | _ -> Error(Malformed "BKI111 invalid relation atom"))

    let private encodeDeclarations (values: DeclarationContract list) =
        let boolean value = if value then "1" else "0"

        let execution =
            function
            | DirectContract -> "d"
            | SelectableContract -> "s"
            | SuspendingContract -> "a"

        let constant =
            function
            | Int32ConstantContract value -> "i:" + string value
            | UnsignedConstantContract value -> "u:" + string value
            | BooleanConstantContract value -> "b:" + boolean value
            | UnitConstantContract -> "z"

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

        let field (value: FieldContract) =
            encodeText value.Name + ":" + StableKey.value value.TypeKey

        let case (value: CaseContract) =
            encodeText value.Name + ":" + items field value.Fields

        let kind =
            function
            | StructContract -> "s"
            | ViewStructContract -> "v"
            | EnumContract -> "e"
            | FlagsEnumContract -> "f"
            | UnionContract -> "u"
            | OpaqueContract payload -> "o:" + StableKey.value payload

        let optionKey = Option.map StableKey.value >> Option.defaultValue "-"

        let constraint' (value: ConstraintContract) =
            String.concat
                ":"
                [ StableKey.value value.SubjectTypeKey
                  StableKey.value value.InterfaceKey
                  value.ArgumentTypeKeys |> List.map StableKey.value |> String.concat "," ]

        let relationApplication (value: RelationApplicationContract) =
            String.concat
                ":"
                [ encodeText value.Name
                  relationPlace value.Target
                  relationPlace value.Source ]

        let takeFailures values =
            values
            |> List.map (fun (index, dispositions) ->
                string index
                + "="
                + (dispositions
                   |> List.map (function
                       | ReturnedContract -> "r"
                       | TransferredContract key -> "t:" + StableKey.value key
                       | DischargedContract key -> "d:" + StableKey.value key
                       | CommittedContract key -> "c:" + StableKey.value key)
                   |> String.concat ";"))
            |> String.concat ","

        let method' (value: InterfaceMethodContract) =
            String.concat
                "|"
                [ StableKey.value value.MemberKey
                  encodeText value.Name
                  items generic value.GenericParameters
                  boolean value.HasReceiver
                  items parameter value.Parameters
                  StableKey.value value.ResultType
                  optionKey value.FailureType
                  boolean value.Pure
                  boolean value.NoAlloc
                  boolean value.NoPanic
                  boolean value.NoTrap
                  execution value.Execution
                  value.Relations |> List.sort |> List.map ContentHash.value |> String.concat ","
                  items relationApplication value.RelationApplications
                  takeFailures value.TakeFailureDispositions ]

        let associatedType (name, typeKey, defaultType) =
            String.concat ":" [ encodeText name; StableKey.value typeKey; optionKey defaultType ]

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
            | TypeDeclaration value ->
                String.concat
                    "|"
                    [ "t"
                      kind value.Kind
                      items generic value.GenericParameters
                      boolean value.MoveOnlyRoot
                      boolean value.MustDropRoot
                      items field value.Fields
                      items case value.Cases ]
            | FunctionDeclaration value ->
                String.concat
                    "|"
                    [ "f"
                      items generic value.GenericParameters
                      items constraint' value.Constraints
                      boolean value.IsCleanup
                      boolean value.HasReceiver
                      items parameter value.Parameters
                      StableKey.value value.ResultType
                      optionKey value.FailureType
                      boolean value.Pure
                      boolean value.NoAlloc
                      boolean value.MayPanic
                      boolean value.MayTrap
                      execution value.Execution
                      takeFailures value.TakeFailureDispositions ]
            | InterfaceDeclaration value ->
                String.concat
                    "|"
                    [ "i"
                      StableKey.value value.SelfTypeKey
                      items generic value.GenericParameters
                      items constraint' value.Constraints
                      items associatedType value.AssociatedTypes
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
                  value.Shape |> shape |> encodeText
                  value.Relations |> List.sort |> List.map ContentHash.value |> String.concat ","
                  optionHash value.GenericCapsule
                  value.CodeSymbol |> Option.map encodeText |> Option.defaultValue "-" ])
        |> canonicalRows
        |> utf8.GetBytes

    let private decodeDeclarations (bytes: byte array) =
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
            match value.Split(':', 2) with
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

        let parseField value =
            parseGeneric value
            |> Result.map (fun (name, key) -> { Name = name; TypeKey = key })

        let parseCase (value: string) =
            match value.Split(':', 2) with
            | [| name; fields |] ->
                decodeText name
                |> Result.bind (fun name ->
                    parseItems parseField fields
                    |> Result.map (fun fields -> { Name = name; Fields = fields }))
            | _ -> invalid ()

        let parseOptionKey value =
            if value = "-" then
                Ok None
            else
                key value |> Result.map Some

        let parseKind (value: string) =
            match value.Split(':', 2) with
            | [| "s" |] -> Ok StructContract
            | [| "v" |] -> Ok ViewStructContract
            | [| "e" |] -> Ok EnumContract
            | [| "f" |] -> Ok FlagsEnumContract
            | [| "u" |] -> Ok UnionContract
            | [| "o"; payload |] -> key payload |> Result.map OpaqueContract
            | _ -> invalid ()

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
            | _ -> invalid ()

        let parseApplication (value: string) =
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
                                        | 'c' -> Ok(CommittedContract key)
                                        | _ -> invalid ())
                                | _ -> invalid ())
                            >> collect
                        )
                        |> Result.map (fun dispositions -> index, dispositions)
                | _ -> invalid ())

        let parseMethod value =
            splitDelimited '|' 15 "BKI143 interface method field count exceeds limit" value
            |> Result.bind (function
                | [| memberKey
                     name
                     genericParameters
                     receiver
                     parameters
                     resultType
                     failureType
                     pureText
                     noAlloc
                     mayPanic
                     mayTrap
                     execution
                     relations
                     applications
                     takeFailures |] ->
                    key memberKey
                    |> Result.bind (fun memberKey ->
                        decodeText name
                        |> Result.bind (fun name ->
                            parseItems parseGeneric genericParameters
                            |> Result.bind (fun genericParameters ->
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
                                                  parseBool mayPanic
                                                  parseBool mayTrap ]
                                                |> collect
                                                |> Result.bind (fun effects ->
                                                    parseExecution execution
                                                    |> Result.bind (fun execution ->
                                                        parseHashes relations
                                                        |> Result.bind (fun relations ->
                                                            parseItems parseApplication applications
                                                            |> Result.bind (fun applications ->
                                                                splitComma takeFailures
                                                                |> Result.bind (
                                                                    List.map parseTakeFailure >> collect
                                                                )
                                                                |> Result.map (fun takeFailures ->
                                                                    { MemberKey = memberKey
                                                                      Name = name
                                                                      GenericParameters = genericParameters
                                                                      HasReceiver = hasReceiver
                                                                      Parameters = parameters
                                                                      ResultType = resultType
                                                                      FailureType = failureType
                                                                      TakeFailureDispositions = takeFailures
                                                                      Pure = effects[0]
                                                                      NoAlloc = effects[1]
                                                                      NoPanic = effects[2]
                                                                      NoTrap = effects[3]
                                                                      Execution = execution
                                                                      Relations = relations
                                                                      RelationApplications = applications }))))))))))))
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
            splitDelimited '|' 14 "BKI143 declaration shape field count exceeds limit" value
            |> Result.bind (function
                | [| "t"; kind; genericParameters; moveOnly; mustDrop; fields; cases |] ->
                    parseKind kind
                    |> Result.bind (fun kind ->
                        parseItems parseGeneric genericParameters
                        |> Result.bind (fun genericParameters ->
                            parseBool moveOnly
                            |> Result.bind (fun moveOnly ->
                                parseBool mustDrop
                                |> Result.bind (fun mustDrop ->
                                    parseItems parseField fields
                                    |> Result.bind (fun fields ->
                                        parseItems parseCase cases
                                        |> Result.map (fun cases ->
                                            TypeDeclaration
                                                { Kind = kind
                                                  GenericParameters = genericParameters
                                                  MoveOnlyRoot = moveOnly
                                                  MustDropRoot = mustDrop
                                                  Fields = fields
                                                  Cases = cases }))))))
                | [| "f"
                     genericParameters
                     constraints
                     cleanup
                     receiver
                     parameters
                     resultType
                     failureType
                     pureText
                     noAlloc
                     mayPanic
                     mayTrap
                     execution
                     takeFailures |] ->
                    parseItems parseGeneric genericParameters
                    |> Result.bind (fun genericParameters ->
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
                                                  parseBool mayPanic
                                                  parseBool mayTrap ]
                                                |> collect
                                                |> Result.bind (fun effects ->
                                                    parseExecution execution
                                                    |> Result.bind (fun execution ->
                                                        splitComma takeFailures
                                                        |> Result.bind (List.map parseTakeFailure >> collect)
                                                        |> Result.map (fun takeFailures ->
                                                            FunctionDeclaration
                                                                { GenericParameters = genericParameters
                                                                  Constraints = constraints
                                                                  IsCleanup = cleanup
                                                                  HasReceiver = receiver
                                                                  Parameters = parameters
                                                                  ResultType = resultType
                                                                  FailureType = failureType
                                                                  Pure = effects[0]
                                                                  NoAlloc = effects[1]
                                                                  MayPanic = effects[2]
                                                                  MayTrap = effects[3]
                                                                  Execution = execution
                                                                  TakeFailureDispositions = takeFailures }))))))))))
                | [| "i"
                     selfType
                     genericParameters
                     constraints
                     associatedTypes
                     associatedConsts
                     associatedRelations
                     methods |] ->
                    key selfType
                    |> Result.bind (fun selfType ->
                        parseItems parseGeneric genericParameters
                        |> Result.bind (fun genericParameters ->
                            parseItems parseConstraint constraints
                            |> Result.bind (fun constraints ->
                                parseItems parseAssociatedType associatedTypes
                                |> Result.bind (fun associatedTypes ->
                                    parseItems parseAssociatedConst associatedConsts
                                    |> Result.bind (fun associatedConsts ->
                                        parseItems parseAssociatedRelation associatedRelations
                                        |> Result.bind (fun associatedRelations ->
                                            parseItems parseMethod methods
                                            |> Result.map (fun methods ->
                                                InterfaceDeclaration
                                                    { SelfTypeKey = selfType
                                                      GenericParameters = genericParameters
                                                      Constraints = constraints
                                                      AssociatedTypes = associatedTypes
                                                      AssociatedConsts = associatedConsts
                                                      AssociatedRelations = associatedRelations
                                                      Methods = methods })))))))
                | _ -> invalid ())

        let parseRow (row: string) =
            match splitTabs 7 row with
            | Ok [| declaration; module'; name; shape; relation; capsule; codeSymbol |] ->
                key declaration
                |> Result.bind (fun declaration ->
                    key module'
                    |> Result.bind (fun module' ->
                        decodeText name
                        |> Result.bind (fun name ->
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
                                              Shape = shape
                                              Relations = relations
                                              GenericCapsule = capsule
                                              CodeSymbol = codeSymbol })))))))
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

    let private encodeConformances (values: ConformanceContract list) =
        let constant =
            function
            | Int32ConstantContract value -> "i:" + string value
            | UnsignedConstantContract value -> "u:" + string value
            | BooleanConstantContract value -> "b:" + if value then "1" else "0"
            | UnitConstantContract -> "z"

        let associatedValue =
            function
            | AssociatedTypeContract key -> "type:" + StableKey.value key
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
                |> List.map (fun (contract, bound) -> StableKey.value contract + ":" + StableKey.value bound)
                |> String.concat ","

            String.concat
                "\t"
                [ StableKey.value value.ConformanceKey
                  StableKey.value value.TargetTypeKey
                  StableKey.value value.InterfaceKey
                  value.InterfaceArguments |> List.map StableKey.value |> String.concat ","
                  associated
                  members ])
        |> canonicalRows
        |> utf8.GetBytes

    let private parsePairs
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

    let private decodeConformances (bytes: byte array) =
        let constant (value: string) =
            match value.Split(':', 2) with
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
            | _ -> Error(Malformed "BKI137 invalid associated const")

        let associatedValue value =
            decodeText value
            |> Result.bind (fun value ->
                match value.Split(':', 2) with
                | [| "type"; keyValue |] -> key keyValue |> Result.map AssociatedTypeContract
                | [| "relation"; hashValue |] -> contentHash hashValue |> Result.map AssociatedRelationContract
                | [| "const"; constValue |] ->
                    decodeText constValue
                    |> Result.bind constant
                    |> Result.map AssociatedConstContract
                | _ -> Error(Malformed "BKI137 invalid associated item"))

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
                    match splitTabs 6 row with
                    | Ok [| conformance; target; interface'; arguments; associated; members |] ->
                        key conformance
                        |> Result.bind (fun conformance ->
                            key target
                            |> Result.bind (fun target ->
                                key interface'
                                |> Result.bind (fun interface' ->
                                    (if String.IsNullOrEmpty arguments then
                                         Ok []
                                     else
                                         splitComma arguments |> Result.bind (List.map key >> collect))
                                    |> Result.bind (fun arguments ->
                                        parsePairs decodeText associatedValue associated
                                        |> Result.bind (fun associated ->
                                            parsePairs key key members
                                            |> Result.map (fun members ->
                                                { ConformanceKey = conformance
                                                  TargetTypeKey = target
                                                  InterfaceKey = interface'
                                                  InterfaceArguments = arguments
                                                  AssociatedItems = associated
                                                  MemberBindings = members }))))))
                    | _ -> Error(Malformed "BKI116 invalid conformance"))
                |> collect)

    let private encodeTypeApplications (values: TypeApplicationContract list) =
        values
        |> List.map (fun value ->
            String.concat
                "\t"
                [ StableKey.value value.TypeKey
                  StableKey.value value.TemplateKey
                  value.ArgumentKeys |> List.map StableKey.value |> String.concat "," ])
        |> canonicalRows
        |> utf8.GetBytes

    let private decodeTypeApplications (bytes: byte array) =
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
                    match splitTabs 3 row with
                    | Ok [| typeKey; templateKey; arguments |] ->
                        key typeKey
                        |> Result.bind (fun typeKey ->
                            key templateKey
                            |> Result.bind (fun templateKey ->
                                (if String.IsNullOrEmpty arguments then
                                     Ok []
                                 else
                                     splitComma arguments |> Result.bind (List.map key >> collect))
                                |> Result.map (fun arguments ->
                                    { TypeKey = typeKey
                                      TemplateKey = templateKey
                                      ArgumentKeys = arguments })))
                    | _ -> Error(Malformed "BKI146 invalid type application"))
                |> collect)

    let private encodeFixedArrays (values: FixedArrayContract list) =
        values
        |> List.map (fun value ->
            String.concat
                "\t"
                [ StableKey.value value.TypeKey
                  StableKey.value value.ElementTypeKey
                  value.Length.ToString(CultureInfo.InvariantCulture) ])
        |> canonicalRows
        |> utf8.GetBytes

    let private decodeFixedArrays (bytes: byte array) =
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
                        match tryParseFixedArrayLength length with
                        | Some parsed ->
                            key typeKey
                            |> Result.bind (fun typeKey ->
                                key elementTypeKey
                                |> Result.map (fun elementTypeKey ->
                                    { TypeKey = typeKey
                                      ElementTypeKey = elementTypeKey
                                      Length = parsed }))
                        | None -> Error(Malformed "BKI157 invalid fixed-array length")
                    | _ -> Error(Malformed "BKI157 invalid fixed-array contract"))
                |> collect)

    let private encodeRelation (value: RelationSummary) =
        RelationDescriptor.relations value.Descriptor
        |> List.map relationAtom
        |> canonicalRows
        |> utf8.GetBytes

    let private decodeRelation (bytes: byte array) =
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
                    |> Result.mapError (fun _ -> VerificationFailed "BKI201 impossible relation summary")))

    let private encodeGenericHir (nodes: GenericHirNode list) =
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

    let private decodeGenericHir value =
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
                        || value.EncodedKind.Length > 80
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

    let private encodeGenericDefinition (value: GenericDefinition) =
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

        String.concat
            "\t"
            [ StableKey.value value.DefinitionKey
              value.GenericParameters |> List.map StableKey.value |> String.concat ","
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
              if value.Pure then "1" else "0"
              if value.NoAlloc then "1" else "0"
              if value.MayPanic then "1" else "0"
              if value.MayTrap then "1" else "0"
              (match value.Execution with
               | DirectContract -> "d"
               | SelectableContract -> "s"
               | SuspendingContract -> "u")
              value.Relations |> List.map ContentHash.value |> String.concat ","
              value.TakeFailureDispositions
              |> List.map (fun (index, dispositions) ->
                  string index
                  + "="
                  + (dispositions
                     |> List.map (function
                         | ReturnedContract -> "r"
                         | TransferredContract key -> "t:" + StableKey.value key
                         | DischargedContract key -> "d:" + StableKey.value key
                         | CommittedContract key -> "c:" + StableKey.value key)
                     |> String.concat ";"))
              |> String.concat ","
              value.Body |> encodeGenericHir |> encodeText ]

    let private decodeGenericDefinition (value: string) =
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
                                        | 'c' -> Ok(CommittedContract key)
                                        | _ -> Error(Malformed "BKI154 invalid take-failure disposition"))
                                | _ -> Error(Malformed "BKI154 invalid take-failure disposition"))
                            >> collect
                        )
                        |> Result.map (fun dispositions -> index, dispositions)
                | _ -> Error(Malformed "BKI154 invalid take-failure disposition row"))

        match splitTabs 15 value with
        | Ok [| definition
                genericParameters
                constraints
                parameters
                resultType
                failureType
                cleanupText
                pureText
                noAlloc
                mayPanic
                mayTrap
                executionText
                relations
                takeFailures
                body |] ->
            key definition
            |> Result.bind (fun definition ->
                splitComma genericParameters
                |> Result.bind (List.map key >> collect)
                |> Result.bind (fun genericParameters ->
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
                                    [ boolean cleanupText
                                      boolean pureText
                                      boolean noAlloc
                                      boolean mayPanic
                                      boolean mayTrap ]
                                    |> collect
                                    |> Result.bind (fun effects ->
                                        execution executionText
                                        |> Result.bind (fun execution ->
                                            splitComma relations
                                            |> Result.bind (List.map contentHash >> collect)
                                            |> Result.bind (fun relations ->
                                                splitComma takeFailures
                                                |> Result.bind (List.map takeFailure >> collect)
                                                |> Result.bind (fun takeFailures ->
                                                    decodeText body
                                                    |> Result.bind decodeGenericHir
                                                    |> Result.map (fun body ->
                                                        { DefinitionKey = definition
                                                          GenericParameters = genericParameters
                                                          Constraints = constraints
                                                          Parameters = parameters
                                                          ResultType = resultType
                                                          FailureType = failureType
                                                          IsCleanup = effects[0]
                                                          Pure = effects[1]
                                                          NoAlloc = effects[2]
                                                          MayPanic = effects[3]
                                                          MayTrap = effects[4]
                                                          Execution = execution
                                                          Relations = relations
                                                          TakeFailureDispositions = takeFailures
                                                          Body = body })))))))))))
        | _ -> Error(Malformed "BKI151 invalid generic definition")

    let private encodeGeneric (value: GenericCapsule) =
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
                              if application.Concrete then "1" else "0" ])
                    |> String.concat ","
                    value.PrivateDeclarations |> encodeDeclarations |> Convert.ToBase64String
                    value.PrivateTypeApplications
                    |> encodeTypeApplications
                    |> Convert.ToBase64String
                    value.PrivateFixedArrays |> encodeFixedArrays |> Convert.ToBase64String
                    value.PrivateConformances |> encodeConformances |> Convert.ToBase64String ] ]
        |> utf8.GetBytes

    let private decodeGeneric (expectedHash: ContentHash) (bytes: byte array) =
        let nested decode value =
            try
                Convert.FromBase64String value |> decode
            with :? FormatException ->
                Error(Malformed "BKI154 invalid generic closure encoding")

        let application value =
            splitDelimited ':' 4 "BKI155 invalid generic application" value
            |> Result.bind (function
                | [| application; template; arguments; concrete |] ->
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
                                (match concrete with
                                 | "0" -> Ok false
                                 | "1" -> Ok true
                                 | _ -> Error(Malformed "BKI155 invalid generic application concrete flag"))
                                |> Result.map (fun concrete ->
                                    { ApplicationKey = application
                                      TemplateKey = template
                                      ArgumentKeys = arguments
                                      Concrete = concrete }))))
                | _ -> Error(Malformed "BKI155 invalid generic application"))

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
                                                |> Result.bind (List.map application >> collect)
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

    let private encodeTarget (value: TargetOverlay) =
        let layouts =
            value.Layouts
            |> List.map (fun (key, layout) ->
                StableKey.value key + ":" + encodeText $"{layout.Size}:{layout.Alignment}")
            |> List.sort
            |> String.concat ","

        canonicalRows [ String.concat "\t" [ encodeText value.Triple; string value.PointerBits; layouts ] ]
        |> utf8.GetBytes

    let private validLayout value =
        value.Size >= 0
        && value.Alignment > 0
        && value.Alignment <= 65536
        && (value.Alignment &&& (value.Alignment - 1)) = 0
        && (value.Size = 0 || value.Size % value.Alignment = 0)

    let private decodeLayout value =
        decodeText value
        |> Result.bind (fun value ->
            match value.Split(':') with
            | [| size; alignment |] ->
                match Int32.TryParse size, Int32.TryParse alignment with
                | (true, size), (true, alignment) -> Ok { Size = size; Alignment = alignment }
                | _ -> Error(Malformed "BKI216 invalid target layout")
            | _ -> Error(Malformed "BKI216 invalid target layout"))

    let private validTriple (value: string) =
        not (String.IsNullOrWhiteSpace value)
        && value.Length <= 120
        && Regex.IsMatch(value, "^[a-z0-9_]+(?:-[a-z0-9_]+)+$", RegexOptions.CultureInvariant)

    let realizedFixedArrayKeys
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        =
        let realized = HashSet<StableKey>()

        [ "buk.builtin/i32"
          "buk.builtin/i64"
          "buk.builtin/u8"
          "buk.builtin/u16"
          "buk.builtin/u32"
          "buk.builtin/bool"
          "buk.builtin/usize"
          "buk.builtin/Unit"
          "buk.builtin/StringView"
          "buk.builtin/Allocator"
          "buk.builtin/AllocError"
          "buk.builtin/Box"
          "buk.builtin/View"
          "buk.builtin/MutView"
          "buk.builtin/Span"
          "buk.builtin/MutableSpan"
          "buk.builtin/List"
          "buk.builtin/SmallList"
          "buk.builtin/SmallListIterator"
          "buk.builtin/OwnedArray" ]
        |> List.iter (fun value -> StableKey.create value |> Result.iter (realized.Add >> ignore))

        declarations
        |> List.iter (fun declaration ->
            match declaration.Shape with
            | TypeDeclaration shape when shape.GenericParameters.IsEmpty ->
                match shape.Kind with
                | OpaqueContract _ -> ()
                | _ -> realized.Add declaration.DeclarationKey |> ignore
            | _ -> ())

        let pending = Dictionary<StableKey, int>()
        let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()

        let add key dependencies =
            let dependencies =
                dependencies |> List.distinct |> List.filter (realized.Contains >> not)

            pending[key] <- dependencies.Length

            for dependency in dependencies do
                match dependents.TryGetValue dependency with
                | true, values -> values.Add key
                | false, _ -> dependents[dependency] <- ResizeArray([ key ])

        typeApplications
        |> List.iter (fun application -> add application.TypeKey application.ArgumentKeys)

        fixedArrays
        |> List.iter (fun array -> add array.TypeKey [ array.ElementTypeKey ])

        let ready = Queue<StableKey>(realized)

        for KeyValue(key, count) in pending do
            if count = 0 && realized.Add key then
                ready.Enqueue key

        while ready.Count > 0 do
            let key = ready.Dequeue()

            match dependents.TryGetValue key with
            | true, values ->
                for dependent in values do
                    pending[dependent] <- pending[dependent] - 1

                    if pending[dependent] = 0 && realized.Add dependent then
                        ready.Enqueue dependent
            | false, _ -> ()

        fixedArrays
        |> List.choose (fun array ->
            if realized.Contains array.TypeKey then
                Some array.TypeKey
            else
                None)
        |> Set.ofList

    let private validFixedArrayLayouts fixedArrays (target: TargetOverlay) =
        if
            (target.PointerBits <> 32 && target.PointerBits <> 64)
            || (target.Layouts
                |> List.exists (fun (_, layout) -> layout.Size < 0 || layout.Alignment <= 0))
            || (target.Layouts |> List.map fst |> Set.ofList |> Set.count)
               <> target.Layouts.Length
        then
            false
        else
            let layouts = target.Layouts |> Map.ofList
            let resolved = Dictionary<StableKey, uint64 * int>()

            let builtin key =
                match StableKey.value key with
                | "buk.builtin/i32"
                | "buk.builtin/AllocError" -> Some(4UL, 4)
                | "buk.builtin/i64" -> Some(8UL, 8)
                | "buk.builtin/u8"
                | "buk.builtin/bool" -> Some(1UL, 1)
                | "buk.builtin/u16" -> Some(2UL, 2)
                | "buk.builtin/u32" -> Some(4UL, 4)
                | "buk.builtin/usize" -> Some(uint64 (target.PointerBits / 8), target.PointerBits / 8)
                | "buk.builtin/Unit" -> Some(0UL, 1)
                | "buk.builtin/StringView" -> Some(uint64 (target.PointerBits / 4), target.PointerBits / 8)
                | "buk.builtin/Allocator" -> Some(uint64 (target.PointerBits / 4), target.PointerBits / 8)
                | _ ->
                    Map.tryFind key layouts
                    |> Option.map (fun value -> uint64 value.Size, value.Alignment)

            let arrays =
                fixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

            let pending = HashSet<StableKey>(arrays.Keys)
            let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()
            let ready = Queue<StableKey>()
            let mutable valid = true

            let resolve key (elementSize, alignment) =
                let array = arrays[key]

                let stride =
                    if elementSize = 0UL then
                        0UL
                    else
                        ((elementSize + uint64 alignment - 1UL) / uint64 alignment) * uint64 alignment

                if
                    (target.PointerBits = 32 && array.Length > uint64 UInt32.MaxValue)
                    || (stride <> 0UL && array.Length > uint64 Int32.MaxValue / stride)
                then
                    valid <- false
                else
                    let expectedSize = stride * array.Length

                    match Map.tryFind key layouts with
                    | Some actual when uint64 actual.Size = expectedSize && actual.Alignment = alignment ->
                        resolved[key] <- expectedSize, alignment
                        pending.Remove key |> ignore
                        ready.Enqueue key
                    | _ -> valid <- false

            for KeyValue(key, array) in arrays do
                if arrays.ContainsKey array.ElementTypeKey then
                    match dependents.TryGetValue array.ElementTypeKey with
                    | true, values -> values.Add key
                    | false, _ -> dependents[array.ElementTypeKey] <- ResizeArray([ key ])
                else
                    match builtin array.ElementTypeKey with
                    | Some element -> resolve key element
                    | None -> valid <- false

            while valid && ready.Count > 0 do
                let key = ready.Dequeue()

                match dependents.TryGetValue key, resolved.TryGetValue key with
                | (true, values), (true, element) -> values |> Seq.iter (fun dependent -> resolve dependent element)
                | _ -> ()

            valid && pending.Count = 0

    let private decodeTarget (expectedHash: ContentHash) (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (function
            | [ row ] ->
                match splitTabs 3 row with
                | Ok [| triple; pointerBits; layouts |] ->
                    decodeText triple
                    |> Result.bind (fun triple ->
                        if not (validTriple triple) then
                            Error(VerificationFailed "BKI218 invalid target triple")
                        else
                            match Int32.TryParse pointerBits with
                            | true, bits when bits = 32 || bits = 64 ->
                                parsePairs key decodeLayout layouts
                                |> Result.bind (fun layouts ->
                                    if
                                        layouts.Length <> (layouts |> List.map fst |> Set.ofList |> Set.count)
                                        || layouts |> List.exists (snd >> validLayout >> not)
                                    then
                                        Error(VerificationFailed "BKI216 invalid target layout")
                                    else
                                        Ok
                                            { Hash = expectedHash
                                              Triple = triple
                                              PointerBits = bits
                                              Layouts = layouts })
                            | _ -> Error(VerificationFailed "BKI202 invalid pointer width"))
                | _ -> Error(Malformed "BKI119 invalid target overlay")
            | _ -> Error(Malformed "BKI119 invalid target overlay"))

    let private encodeTooling (value: ToolingCompanion) =
        value.Declarations
        |> List.map (fun (key, text) -> StableKey.value key + "\t" + encodeText text)
        |> canonicalRows
        |> utf8.GetBytes

    let private decodeTooling (expectedHash: ContentHash) (bytes: byte array) =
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

    let private encodeNative (value: NativeCompanion) =
        value.Requirements |> List.map StableKey.value |> canonicalRows |> utf8.GetBytes

    let private decodeNative (expectedHash: ContentHash) (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (fun rows ->
            if rows <> List.sort rows || rows.Length <> (rows |> Set.ofList |> Set.count) then
                Error(Malformed "BKI143 noncanonical native companion")
            else
                rows |> List.map key |> collect)
        |> Result.map (fun requirements ->
            { Hash = expectedHash
              Requirements = requirements })

    let private manifestUnsigned
        (package: StableKey)
        (cohort: string)
        (publicContract: ContentHash)
        (sections: (string * ContentHash) list)
        =
        ([ $"package\t{StableKey.value package}"
           $"cohort\t{encodeText cohort}"
           $"public\t{ContentHash.value publicContract}" ]
         @ (sections
            |> List.sortBy fst
            |> List.map (fun (name, hash) -> $"section\t{encodeText name}\t{ContentHash.value hash}")))
        |> String.concat "\n"
        |> fun value -> value + "\n"

    let private receipt (trustKey: byte array) (unsigned: string) =
        use hmac = new HMACSHA256(trustKey)

        hmac.ComputeHash(utf8.GetBytes unsigned)
        |> Convert.ToHexString
        |> _.ToLowerInvariant()

    let private encodeManifest (trustKey: byte array) package cohort publicContract sections =
        let unsigned = manifestUnsigned package cohort publicContract sections
        unsigned + $"receipt\t{receipt trustKey unsigned}\n" |> utf8.GetBytes

    let private decodeManifest (bytes: byte array) =
        decodeRows bytes
        |> Result.bind (function
            | packageRow :: cohortRow :: publicRow :: rest ->
                match splitTabs 2 packageRow, splitTabs 2 cohortRow, splitTabs 2 publicRow, List.tryLast rest with
                | Ok [| "package"; package |], Ok [| "cohort"; cohort |], Ok [| "public"; publicHash |], Some receiptRow ->
                    match splitTabs 2 receiptRow with
                    | Ok [| "receipt"; receipt |] ->
                        key package
                        |> Result.bind (fun package ->
                            decodeText cohort
                            |> Result.bind (fun cohort ->
                                contentHash publicHash
                                |> Result.bind (fun publicHash ->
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
                                          Sections = sections
                                          Receipt = receipt }))))
                    | _ -> Error(Malformed "BKI122 missing receipt")
                | _ -> Error(Malformed "BKI123 invalid manifest")
            | _ -> Error(Malformed "BKI123 invalid manifest"))

    let private validateSectionName (name: string) =
        name.Length > 0
        && name.Length <= 240
        && not (
            name.StartsWith('/')
            || name.Contains('\\')
            || name.Split('/') |> Array.contains ".."
        )
        && Regex.IsMatch(name, "^[a-z0-9][a-z0-9._/-]*$", RegexOptions.CultureInvariant)

    let private writeArchive (path: string) (sections: (string * byte array) list) =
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

            use stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)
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

            Ok()

    let private publicContractHash declarations typeApplications fixedArrays conformances relationHashes =
        let publicDeclarations =
            declarations
            |> List.map (fun declaration ->
                { declaration with
                    GenericCapsule = None
                    CodeSymbol = None })
            |> encodeDeclarations

        [ ContentHash.value (ContentHash.ofBytes publicDeclarations)
          ContentHash.value (ContentHash.ofBytes (encodeTypeApplications typeApplications))
          ContentHash.value (ContentHash.ofBytes (encodeFixedArrays fixedArrays))
          ContentHash.value (ContentHash.ofBytes conformances)
          relationHashes
          |> List.distinct
          |> List.sort
          |> List.map ContentHash.value
          |> String.concat "|" ]
        |> String.concat "|"
        |> hashText


    let private verifySemanticIndex
        hasRelation
        hasGeneric
        (additionalTypes: Set<StableKey>)
        (declarations: DeclarationContract list)
        (typeApplications: TypeApplicationContract list)
        (fixedArrays: FixedArrayContract list)
        (conformances: ConformanceContract list)
        =
        let hasDuplicate (key: 'a -> 'b) (values: 'a list) =
            values |> List.countBy key |> List.exists (fun (_, count) -> count <> 1)

        let declarationKeys = declarations |> List.map _.DeclarationKey |> Set.ofList
        let applicationKeys = typeApplications |> List.map _.TypeKey |> Set.ofList
        let fixedArrayKeys = fixedArrays |> List.map _.TypeKey |> Set.ofList
        let conformanceKeys = conformances |> List.map _.ConformanceKey |> Set.ofList

        let identityProblem =
            hasDuplicate _.DeclarationKey declarations
            || hasDuplicate (fun (value: TypeApplicationContract) -> value.TypeKey) typeApplications
            || hasDuplicate (fun (value: FixedArrayContract) -> value.TypeKey) fixedArrays
            || hasDuplicate
                (fun (application: TypeApplicationContract) -> application.TemplateKey, application.ArgumentKeys)
                typeApplications
            || hasDuplicate (fun (array: FixedArrayContract) -> array.ElementTypeKey, array.Length) fixedArrays
            || hasDuplicate _.ConformanceKey conformances
            || not (Set.intersect declarationKeys applicationKeys).IsEmpty
            || not (Set.intersect declarationKeys fixedArrayKeys).IsEmpty
            || not (Set.intersect declarationKeys conformanceKeys).IsEmpty
            || not (Set.intersect applicationKeys fixedArrayKeys).IsEmpty
            || not (Set.intersect applicationKeys conformanceKeys).IsEmpty
            || not (Set.intersect fixedArrayKeys conformanceKeys).IsEmpty
            || conformances
               |> List.exists (fun conformance ->
                   hasDuplicate fst conformance.AssociatedItems
                   || hasDuplicate fst conformance.MemberBindings)

        let byKey =
            declarations
            |> List.map (fun value -> value.DeclarationKey, value)
            |> Map.ofList

        let applicationsByKey: Map<StableKey, TypeApplicationContract> =
            typeApplications |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let fixedArraysByKey: Map<StableKey, FixedArrayContract> =
            fixedArrays
            |> List.map (fun (value: FixedArrayContract) -> value.TypeKey, value)
            |> Map.ofList

        let validName (value: string) =
            Regex.IsMatch(value, "^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)

        let concreteType key =
            (StableKey.value key).StartsWith("buk.builtin/", StringComparison.Ordinal)
            || additionalTypes.Contains key
            || applicationsByKey.ContainsKey key
            || fixedArraysByKey.ContainsKey key
            || match Map.tryFind key byKey with
               | Some { Shape = TypeDeclaration _ } -> true
               | _ -> false

        let declaredType key =
            concreteType key
            || (declarations
                |> List.exists (fun declaration ->
                    match declaration.Shape with
                    | TypeDeclaration type' -> type'.GenericParameters |> List.exists (snd >> (=) key)
                    | FunctionDeclaration function' -> function'.GenericParameters |> List.exists (snd >> (=) key)
                    | InterfaceDeclaration interface' ->
                        interface'.SelfTypeKey = key
                        || (interface'.GenericParameters |> List.exists (snd >> (=) key))
                        || (interface'.AssociatedTypes |> List.exists (fun (_, item, _) -> item = key))))

        let genericType (declaration: DeclarationContract) key =
            match declaration.Shape with
            | TypeDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | FunctionDeclaration value -> value.GenericParameters |> List.exists (snd >> (=) key)
            | InterfaceDeclaration value ->
                value.SelfTypeKey = key
                || (value.GenericParameters |> List.exists (snd >> (=) key))
                || (value.AssociatedTypes |> List.exists (fun (_, item, _) -> item = key))

        let validType declaration key =
            concreteType key || genericType declaration key

        let validParameter declaration (parameter: ParameterContract) =
            let allocator = StableKey.value parameter.TypeKey = "buk.builtin/Allocator"

            validName parameter.Name
            && validType declaration parameter.TypeKey
            && (match parameter.Role with
                | Ordinary -> not allocator || parameter.Mode = Look
                | UsingCapability -> not allocator && parameter.Mode = Look
                | StorageDestination -> allocator && parameter.Mode = Look)

        let validParameterRoles (parameters: ParameterContract list) =
            parameters
            |> List.filter (fun parameter -> parameter.Role = StorageDestination)
            |> List.length
            |> fun count -> count <= 1

        let validConstant typeKey value =
            match StableKey.value typeKey, value with
            | "buk.builtin/i32", Int32ConstantContract _
            | "buk.builtin/usize", UnsignedConstantContract _
            | "buk.builtin/bool", BooleanConstantContract _
            | "buk.builtin/Unit", UnitConstantContract -> true
            | "buk.builtin/u8", UnsignedConstantContract value -> value <= uint64 Byte.MaxValue
            | "buk.builtin/u16", UnsignedConstantContract value -> value <= uint64 UInt16.MaxValue
            | "buk.builtin/u32", UnsignedConstantContract value -> value <= uint64 UInt32.MaxValue
            | _ -> false

        let validDispositions
            (declaration: DeclarationContract)
            (failureType: StableKey option)
            (parameters: ParameterContract list)
            (rows: (int * TakeFailureDispositionContract list) list)
            =
            let takeIndices =
                parameters
                |> List.indexed
                |> List.choose (fun (index, parameter) -> if parameter.Mode = Take then Some index else None)

            let validDisposition =
                function
                | ReturnedContract -> true
                | TransferredContract key -> validType declaration key || declaration.GenericCapsule.IsSome
                | DischargedContract key
                | CommittedContract key ->
                    (Map.tryFind key byKey
                     |> Option.exists (fun target ->
                         match target.Shape with
                         | FunctionDeclaration target -> target.FailureType.IsNone
                         | _ -> false))
                    || declaration.GenericCapsule.IsSome

            (if failureType.IsSome then
                 rows |> List.map fst = takeIndices
             else
                 rows.IsEmpty)
            && rows = (rows |> List.distinct |> List.sort)
            && (rows
                |> List.forall (fun (index, dispositions) ->
                    List.contains index takeIndices
                    && not dispositions.IsEmpty
                    && dispositions = (dispositions |> List.distinct |> List.sort)
                    && (dispositions |> List.forall validDisposition)))

        let shapeProblem (declaration: DeclarationContract) =
            match declaration.Shape with
            | TypeDeclaration type' ->
                if
                    type'.Fields
                    |> List.exists (fun field ->
                        not (validName field.Name) || not (validType declaration field.TypeKey))
                    || type'.Cases
                       |> List.exists (fun case ->
                           not (validName case.Name)
                           || case.Fields
                              |> List.exists (fun field ->
                                  not (validName field.Name) || not (validType declaration field.TypeKey)))
                    || type'.GenericParameters
                       |> List.exists (fun (name, key) -> not (validName name) || not (genericType declaration key))
                    || (match type'.Kind with
                        | OpaqueContract payload -> not (validType declaration payload)
                        | _ -> false)
                then
                    Some "invalid typed declaration shape"
                else
                    None
            | FunctionDeclaration function' ->
                let cleanupOwner =
                    declarations
                    |> List.tryPick (fun candidate ->
                        match candidate.Shape with
                        | TypeDeclaration type' when
                            type'.MustDropRoot
                            && (StableKey.value declaration.DeclarationKey)
                                .StartsWith(
                                    StableKey.value candidate.DeclarationKey + "/member/",
                                    StringComparison.Ordinal
                                )
                            ->
                            Some candidate.DeclarationKey
                        | _ -> None)

                let dispositionsValid =
                    validDispositions
                        declaration
                        function'.FailureType
                        function'.Parameters
                        function'.TakeFailureDispositions

                let cleanupValid =
                    not function'.IsCleanup
                    || (declaration.GenericCapsule.IsNone
                        && function'.GenericParameters.IsEmpty
                        && function'.Constraints.IsEmpty
                        && function'.HasReceiver
                        && function'.Parameters.Length = 1
                        && function'.Parameters.Head.Name = "self"
                        && function'.Parameters.Head.Role = Ordinary
                        && function'.Parameters.Head.Mode = Take
                        && (cleanupOwner |> Option.exists ((=) function'.Parameters.Head.TypeKey))
                        && StableKey.value function'.ResultType = "buk.builtin/Unit"
                        && function'.FailureType.IsNone
                        && function'.NoAlloc
                        && not function'.MayPanic
                        && not function'.MayTrap
                        && function'.Execution = DirectContract)

                if
                    not (validType declaration function'.ResultType)
                    || (function'.FailureType |> Option.exists (validType declaration >> not))
                    || not (validParameterRoles function'.Parameters)
                    || (function'.Parameters |> List.exists (validParameter declaration >> not))
                    || (function'.GenericParameters
                        |> List.exists (fun (name, key) -> not (validName name) || not (genericType declaration key)))
                    || (function'.Constraints
                        |> List.exists (fun constraint' ->
                            not (validType declaration constraint'.SubjectTypeKey)
                            || (not (byKey.ContainsKey constraint'.InterfaceKey)
                                && declaration.GenericCapsule.IsNone)
                            || (constraint'.ArgumentTypeKeys |> List.exists (validType declaration >> not))))
                    || (function'.HasReceiver
                        && (function'.Parameters.IsEmpty || function'.Parameters.Head.Name <> "self"))
                    || not dispositionsValid
                    || not cleanupValid
                then
                    Some "invalid callable contract"
                elif declaration.GenericCapsule.IsSome && declaration.CodeSymbol.IsSome then
                    Some "generic callable has a native symbol"
                elif
                    declaration.GenericCapsule.IsNone
                    && declaration.CodeSymbol <> Some(codeSymbol declaration.DeclarationKey)
                then
                    Some "invalid package-stable native symbol"
                else
                    None
            | InterfaceDeclaration interface' ->
                let associatedNames =
                    (interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name))
                    @ (interface'.AssociatedConsts |> List.map (fun (name, _, _) -> name))
                    @ (interface'.AssociatedRelations |> List.map fst)

                let methodNames = interface'.Methods |> List.map _.Name
                let memberPrefix = StableKey.value declaration.DeclarationKey + "/member/"
                let interfacePrefix = StableKey.value declaration.DeclarationKey

                let symbolicKeys =
                    interface'.SelfTypeKey :: (interface'.GenericParameters |> List.map snd)
                    @ (interface'.AssociatedTypes |> List.map (fun (_, key, _) -> key))

                let canonicalSymbols =
                    StableKey.value interface'.SelfTypeKey = interfacePrefix + "/Self"
                    && (interface'.GenericParameters
                        |> List.forall (fun (name, key) -> StableKey.value key = interfacePrefix + "/parameter/" + name))
                    && (interface'.AssociatedTypes
                        |> List.forall (fun (name, key, _) ->
                            StableKey.value key = interfacePrefix + "/associated/" + name))

                if not canonicalSymbols then
                    Some $"noncanonical interface symbolic identity: {declaration.Name}"
                elif symbolicKeys.Length <> (symbolicKeys |> Set.ofList |> Set.count) then
                    Some $"duplicate interface symbolic identity: {declaration.Name}"
                elif
                    not (validType declaration interface'.SelfTypeKey)
                    || associatedNames.Length <> (associatedNames |> Set.ofList |> Set.count)
                    || methodNames.Length <> (methodNames |> Set.ofList |> Set.count)
                    || associatedNames |> List.exists (validName >> not)
                    || methodNames |> List.exists (validName >> not)
                    || interface'.AssociatedTypes
                       |> List.exists (fun (_, _, defaultType) ->
                           defaultType |> Option.exists (validType declaration >> not))
                    || interface'.AssociatedConsts
                       |> List.exists (fun (_, typeKey, defaultValue) ->
                           not (validType declaration typeKey)
                           || defaultValue |> Option.exists (validConstant typeKey >> not))
                    || interface'.Methods
                       |> List.exists (fun method' ->
                           StableKey.value method'.MemberKey <> memberPrefix + method'.Name
                           || not (validParameterRoles method'.Parameters)
                           || method'.Parameters
                              |> List.exists (fun parameter -> not (validParameter declaration parameter))
                           || not (validType declaration method'.ResultType)
                           || method'.FailureType |> Option.exists (validType declaration >> not)
                           || not (
                               validDispositions
                                   declaration
                                   method'.FailureType
                                   method'.Parameters
                                   method'.TakeFailureDispositions
                           )
                           || method'.Relations |> List.exists (hasRelation >> not))
                then
                    Some "invalid typed interface contract"
                else
                    None

        let declarationProblem =
            declarations
            |> List.tryPick (fun declaration ->
                if not (validName declaration.Name) then
                    Some "invalid declaration name"
                elif
                    not (
                        (StableKey.value declaration.DeclarationKey)
                            .StartsWith(StableKey.value declaration.ModuleKey + "/", StringComparison.Ordinal)
                    )
                    && not (
                        applicationKeys
                        |> Seq.exists (fun application ->
                            (StableKey.value declaration.DeclarationKey)
                                .StartsWith(StableKey.value application + "/member/", StringComparison.Ordinal))
                    )
                then
                    Some "declaration is outside its module identity"
                elif declaration.Relations |> List.exists (hasRelation >> not) then
                    Some "missing relation companion"
                elif declaration.GenericCapsule |> Option.exists (hasGeneric >> not) then
                    Some "missing generic capsule"
                elif
                    declaration.CodeSymbol.IsSome
                    && not (
                        match declaration.Shape with
                        | FunctionDeclaration _ -> true
                        | _ -> false
                    )
                then
                    Some "non-callable declaration has a native symbol"
                else
                    shapeProblem declaration
                    |> Option.map (fun problem -> $"{problem}: {declaration.Name}"))

        let conformanceProblem =
            conformances
            |> List.tryPick (fun conformance ->
                match Map.tryFind conformance.InterfaceKey byKey with
                | Some { Shape = InterfaceDeclaration interface' } ->
                    let associated = conformance.AssociatedItems |> Map.ofList
                    let members = conformance.MemberBindings |> Map.ofList

                    let substitution =
                        [ yield interface'.SelfTypeKey, conformance.TargetTypeKey
                          yield! List.zip (interface'.GenericParameters |> List.map snd) conformance.InterfaceArguments
                          yield!
                              interface'.AssociatedTypes
                              |> List.choose (fun (name, key, _) ->
                                  match Map.tryFind name associated with
                                  | Some(AssociatedTypeContract value) -> Some(key, value)
                                  | _ -> None) ]
                        |> Map.ofList

                    let substitute key =
                        Map.tryFind key substitution |> Option.defaultValue key

                    let requiredAssociated =
                        (interface'.AssociatedTypes |> List.map (fun (name, _, _) -> name, "type", None))
                        @ (interface'.AssociatedConsts
                           |> List.map (fun (name, typeKey, _) -> name, "const", Some typeKey))
                        @ (interface'.AssociatedRelations
                           |> List.map (fun (name, _) -> name, "relation", None))
                        |> List.map (fun (name, kind, typeKey) -> name, (kind, typeKey))
                        |> Map.ofList

                    let associatedValid =
                        associated.Count = requiredAssociated.Count
                        && requiredAssociated
                           |> Map.forall (fun name (kind, typeKey) ->
                               match kind, typeKey, Map.tryFind name associated with
                               | "type", _, Some(AssociatedTypeContract key) -> concreteType key
                               | "const", Some expected, Some(AssociatedConstContract value) ->
                                   validConstant (substitute expected) value
                               | "relation", _, Some(AssociatedRelationContract hash) -> hasRelation hash
                               | _ -> false)

                    let membersValid =
                        members.Count = interface'.Methods.Length
                        && interface'.Methods
                           |> List.forall (fun method' ->
                               match Map.tryFind method'.MemberKey members with
                               | Some bound ->
                                   match Map.tryFind bound byKey with
                                   | Some { Shape = FunctionDeclaration _ } -> true
                                   | _ -> false
                               | None -> false)

                    if not (concreteType conformance.TargetTypeKey) then
                        Some "conformance target type is not declared"
                    elif conformance.InterfaceArguments.Length <> interface'.GenericParameters.Length then
                        Some "conformance interface arity mismatch"
                    elif conformance.InterfaceArguments |> List.exists (concreteType >> not) then
                        Some "conformance interface argument type is not declared"
                    elif not associatedValid then
                        Some "invalid conformance associated items"
                    elif not membersValid then
                        Some "invalid conformance member bindings"
                    else
                        None
                | _ -> Some "conformance interface is not declared")

        let applicationProblem =
            typeApplications
            |> List.tryPick (fun (application: TypeApplicationContract) ->
                let arity =
                    match StableKey.value application.TemplateKey with
                    | "buk.builtin/Box"
                    | "buk.builtin/View"
                    | "buk.builtin/MutView"
                    | "buk.builtin/Span"
                    | "buk.builtin/MutableSpan"
                    | "buk.builtin/List"
                    | "buk.builtin/SmallListIterator"
                    | "buk.builtin/OwnedArray" -> Some 1
                    | "buk.builtin/SmallList" -> Some 2
                    | _ ->
                        Map.tryFind application.TemplateKey byKey
                        |> Option.bind (fun declaration ->
                            match declaration.Shape with
                            | TypeDeclaration type' when not type'.GenericParameters.IsEmpty ->
                                Some type'.GenericParameters.Length
                            | _ -> None)

                if
                    application.TypeKey
                    <> typeApplicationKey application.TemplateKey application.ArgumentKeys
                    || arity <> Some application.ArgumentKeys.Length
                    || application.ArgumentKeys |> List.exists (declaredType >> not)
                then
                    Some
                        $"invalid type application '{StableKey.value application.TypeKey}' from '{StableKey.value application.TemplateKey}'"
                else
                    None)

        let fixedArrayProblem =
            fixedArrays
            |> List.tryPick (fun array ->
                if
                    array.TypeKey <> fixedArrayKey array.ElementTypeKey array.Length
                    || not (declaredType array.ElementTypeKey)
                then
                    Some "invalid fixed-array type"
                else
                    None)

        let cyclicStructuralType =
            let pending = Dictionary<StableKey, int>()
            let dependents = Dictionary<StableKey, ResizeArray<StableKey>>()

            let structural key =
                applicationsByKey.ContainsKey key || fixedArraysByKey.ContainsKey key

            let add key dependencies =
                let dependencies = dependencies |> List.filter structural |> List.distinct
                pending[key] <- dependencies.Length

                for dependency in dependencies do
                    match dependents.TryGetValue dependency with
                    | true, values -> values.Add key
                    | false, _ -> dependents[dependency] <- ResizeArray([ key ])

            for KeyValue(key, (application: TypeApplicationContract)) in applicationsByKey do
                add key (application.TemplateKey :: application.ArgumentKeys)

            for KeyValue(key, array) in fixedArraysByKey do
                add key [ array.ElementTypeKey ]

            let ready =
                Queue<StableKey>(
                    pending
                    |> Seq.choose (fun pair -> if pair.Value = 0 then Some pair.Key else None)
                )

            let mutable completed = 0

            while ready.Count > 0 do
                let key = ready.Dequeue()
                completed <- completed + 1

                match dependents.TryGetValue key with
                | true, values ->
                    for dependent in values do
                        pending[dependent] <- pending[dependent] - 1

                        if pending[dependent] = 0 then
                            ready.Enqueue dependent
                | false, _ -> ()

            completed <> applicationsByKey.Count + fixedArraysByKey.Count

        match
            (if identityProblem then
                 Some "duplicate or colliding semantic identity"
             else
                 None)
            |> Option.orElse declarationProblem
            |> Option.orElse applicationProblem
            |> Option.orElse fixedArrayProblem
            |> Option.orElse (
                if cyclicStructuralType then
                    Some "cyclic structural type"
                else
                    None
            )
            |> Option.orElse conformanceProblem
        with
        | Some problem -> Error(VerificationFailed $"BKI201 {problem}")
        | None -> Ok()

    let verifyConformanceSemantics relation declarations (typeApplications: TypeApplicationContract list) conformance =
        let byKey =
            declarations
            |> List.map (fun value -> value.DeclarationKey, value)
            |> Map.ofList

        let descriptor hashes =
            hashes
            |> List.map (fun hash ->
                match relation hash with
                | Some value -> Ok value
                | None -> Error(VerificationFailed "BKI202 relation companion is unavailable"))
            |> collect
            |> Result.bind (
                List.collect RelationDescriptor.relations
                >> RelationDescriptor.create
                >> Result.mapError (fun _ -> VerificationFailed "BKI202 invalid relation composition")
            )

        match Map.tryFind conformance.InterfaceKey byKey with
        | Some { Shape = InterfaceDeclaration interface' } ->
            let associated = conformance.AssociatedItems |> Map.ofList
            let members = conformance.MemberBindings |> Map.ofList

            let substitution =
                [ yield interface'.SelfTypeKey, conformance.TargetTypeKey
                  yield! List.zip (interface'.GenericParameters |> List.map snd) conformance.InterfaceArguments
                  for name, typeKey, _ in interface'.AssociatedTypes do
                      match Map.tryFind name associated with
                      | Some(AssociatedTypeContract value) -> yield typeKey, value
                      | _ -> () ]
                |> Map.ofList

            let rec hasSubstitutionCycle visiting key =
                if Set.contains key visiting then
                    true
                else
                    Map.tryFind key substitution
                    |> Option.exists (hasSubstitutionCycle (Set.add key visiting))

            let cyclicSubstitution =
                substitution |> Map.toSeq |> Seq.exists (fst >> hasSubstitutionCycle Set.empty)

            let applications =
                typeApplications
                |> List.map (fun (value: TypeApplicationContract) -> value.TypeKey, value)
                |> Map.ofList

            let rec substitute visiting key =
                match Map.tryFind key substitution with
                | Some value when Set.contains key visiting -> key
                | Some value -> substitute (Set.add key visiting) value
                | None when Set.contains key visiting -> key
                | None ->
                    match Map.tryFind key applications with
                    | Some application ->
                        typeApplicationKey
                            (substitute (Set.add key visiting) application.TemplateKey)
                            (application.ArgumentKeys |> List.map (substitute (Set.add key visiting)))
                    | None -> key

            let substitute = substitute Set.empty

            if cyclicSubstitution then
                Error(VerificationFailed "BKI202 cyclic conformance substitution")
            else
                interface'.Methods
                |> List.map (fun method' ->
                    match
                        Map.tryFind method'.MemberKey members
                        |> Option.bind (fun key -> Map.tryFind key byKey)
                    with
                    | Some { Shape = FunctionDeclaration bound
                             Relations = boundRelations } ->
                        let expectedParameters =
                            method'.Parameters
                            |> List.map (fun value ->
                                { value with
                                    TypeKey = substitute value.TypeKey })

                        let expectedFailure = method'.FailureType |> Option.map substitute

                        let failureMatches =
                            bound.FailureType = expectedFailure
                            || (bound.FailureType.IsNone
                                && expectedFailure
                                   |> Option.exists (fun key ->
                                       Map.tryFind key byKey
                                       |> Option.exists (fun declaration ->
                                           declaration.Name = "Never"
                                           && match declaration.Shape with
                                              | TypeDeclaration { Kind = UnionContract; Cases = [] } -> true
                                              | _ -> false)))

                        let signatureMatches =
                            let expectedDispositions =
                                method'.TakeFailureDispositions
                                |> List.map (fun (index, values) ->
                                    index,
                                    values
                                    |> List.map (function
                                        | TransferredContract key -> TransferredContract(substitute key)
                                        | value -> value))

                            bound.HasReceiver = method'.HasReceiver
                            && bound.Parameters = expectedParameters
                            && bound.ResultType = substitute method'.ResultType
                            && failureMatches
                            && bound.TakeFailureDispositions = expectedDispositions
                            && (not method'.Pure || bound.Pure)
                            && (not method'.NoAlloc || bound.NoAlloc)
                            && (not method'.NoPanic || not bound.MayPanic)
                            && (not method'.NoTrap || not bound.MayTrap)
                            && bound.Execution = method'.Execution

                        descriptor method'.Relations
                        |> Result.bind (fun direct ->
                            method'.RelationApplications
                            |> List.map (fun application ->
                                match Map.tryFind application.Name associated with
                                | Some(AssociatedRelationContract hash) ->
                                    descriptor [ hash ]
                                    |> Result.bind (fun value ->
                                        RelationDescriptor.apply application.Target application.Source value
                                        |> Result.mapError (fun _ ->
                                            VerificationFailed "BKI202 invalid associated relation application"))
                                | _ ->
                                    Error(VerificationFailed "BKI202 associated relation application is unfulfilled"))
                            |> collect
                            |> Result.bind (fun applied ->
                                RelationDescriptor.create (
                                    RelationDescriptor.relations direct
                                    @ (applied |> List.collect RelationDescriptor.relations)
                                )
                                |> Result.mapError (fun _ ->
                                    VerificationFailed "BKI202 invalid expected member relations"))
                            |> Result.bind (fun expected ->
                                descriptor boundRelations
                                |> Result.bind (fun actual ->
                                    let relationsMatch = RelationDescriptor.refines expected actual

                                    if signatureMatches && relationsMatch then
                                        Ok()
                                    else
                                        Error(
                                            VerificationFailed
                                                $"BKI202 conformance member contract mismatch for '{method'.Name}': receiver={bound.HasReceiver = method'.HasReceiver}, parameters={bound.Parameters = expectedParameters}, result={bound.ResultType = substitute method'.ResultType}, failure={failureMatches}, execution={bound.Execution = method'.Execution}, relations={relationsMatch}, effects={signatureMatches}"
                                        ))))
                    | _ -> Error(VerificationFailed "BKI202 conformance member target is unavailable"))
                |> collect
                |> Result.map ignore
        | _ -> Error(VerificationFailed "BKI202 conformance interface is unavailable")

    let private readExact (stream: Stream) (count: int) =
        let bytes = Array.zeroCreate<byte> count
        let mutable offset = 0

        while offset < count do
            let read = stream.Read(bytes, offset, count - offset)

            if read = 0 then
                raise (EndOfStreamException())

            offset <- offset + read

        bytes

    let private loadSection (parsed: ParsedBundle) (name: string) =
        match Map.tryFind name parsed.Entries with
        | None -> Error(MissingSection name)
        | Some entry ->
            try
                use stream =
                    new FileStream(parsed.ArchivePath, FileMode.Open, FileAccess.Read, FileShare.Read)

                stream.Position <- entry.Offset
                let bytes = readExact stream entry.Length

                if ContentHash.ofBytes bytes <> entry.Hash then
                    Error(HashMismatch $"BKI301 section '{name}' hash mismatch")
                else
                    parsed.Loaded.Add name |> ignore
                    Ok bytes
            with :? IOException as problem ->
                Error(Malformed $"BKI125 {problem.Message}")

    let relationSummary descriptor =
        let provisional =
            { Hash = ContentHash.ofString ""
              Descriptor = descriptor }

        { provisional with
            Hash = encodeRelation provisional |> ContentHash.ofBytes }

    let executableGenericCapsule definition body privateClosure relationInputs cohort definitions applications =
        let provisional =
            { Hash = ContentHash.ofString ""
              DefinitionKey = definition
              BodyKey = body
              PrivateClosure = privateClosure
              RelationInputs = relationInputs
              Cohort = cohort
              Definitions = definitions
              Applications = applications
              PrivateDeclarations = []
              PrivateTypeApplications = []
              PrivateFixedArrays = []
              PrivateConformances = [] }

        { provisional with
            Hash = encodeGeneric provisional |> ContentHash.ofBytes }

    let targetOverlay triple pointerBits layouts =
        let provisional =
            { Hash = ContentHash.ofString ""
              Triple = triple
              PointerBits = pointerBits
              Layouts = layouts }

        { provisional with
            Hash = encodeTarget provisional |> ContentHash.ofBytes }

    let toolingCompanion declarations =
        let provisional =
            { Hash = ContentHash.ofString ""
              Declarations = declarations }

        { provisional with
            Hash = encodeTooling provisional |> ContentHash.ofBytes }

    let nativeCompanion requirements =
        let provisional =
            { Hash = ContentHash.ofString ""
              Requirements = requirements }

        { provisional with
            Hash = encodeNative provisional |> ContentHash.ofBytes }

    let private projectBoundModule
        package
        cohort
        builtins
        externalDeclarations
        (panicFunctions: Set<FunctionId>)
        (trapFunctions: Set<FunctionId>)
        (hirProgram: HirProgram)
        (boundModule: BoundModule)
        targets
        tooling
        native
        =
        let stable value = key value
        let prefix = StableKey.value package + "/" + boundModule.Name
        let typeKeys = Dictionary<TypeId, StableKey>()

        let addType typeId value =
            stable value
            |> Result.map (fun stableKey ->
                typeKeys[typeId] <- stableKey
                stableKey)

        let builtinTypes =
            [ builtins.I32, "buk.builtin/i32"
              builtins.I64, "buk.builtin/i64"
              builtins.U8, "buk.builtin/u8"
              builtins.U16, "buk.builtin/u16"
              builtins.U32, "buk.builtin/u32"
              builtins.USize, "buk.builtin/usize"
              builtins.Bool, "buk.builtin/bool"
              builtins.Unit, "buk.builtin/Unit"
              builtins.StringView, "buk.builtin/StringView"
              builtins.Allocator, "buk.builtin/Allocator"
              builtins.Box, "buk.builtin/Box"
              builtins.AllocError, "buk.builtin/AllocError"
              builtins.View, "buk.builtin/View"
              builtins.MutView, "buk.builtin/MutView"
              builtins.Span, "buk.builtin/Span"
              builtins.MutableSpan, "buk.builtin/MutableSpan"
              builtins.List, "buk.builtin/List"
              builtins.SmallList, "buk.builtin/SmallList"
              builtins.SmallListIterator, "buk.builtin/SmallListIterator"
              builtins.OwnedArray, "buk.builtin/OwnedArray" ]

        let seedResults =
            [ for typeId, name in builtinTypes do
                  yield addType typeId name

              for definition in boundModule.Types do
                  yield addType definition.TypeId $"{prefix}/type/{definition.Name}"

              for template in boundModule.TypeTemplates do
                  yield addType template.Definition.TypeId $"{prefix}/type/{template.Definition.Name}"

                  for parameter in template.Parameters do
                      yield
                          addType
                              parameter.TypeId
                              $"{prefix}/type/{template.Definition.Name}/parameter/{parameter.Name}"

              for interface' in boundModule.Interfaces do
                  yield addType interface'.SelfTypeId $"{prefix}/interface/{interface'.Name}/Self"

                  for parameter in interface'.Parameters do
                      yield addType parameter.TypeId $"{prefix}/interface/{interface'.Name}/parameter/{parameter.Name}"

                  for name, associatedType, _ in interface'.AssociatedTypes do
                      yield addType associatedType $"{prefix}/interface/{interface'.Name}/associated/{name}"

              for template in boundModule.FunctionTemplates do
                  for parameter in template.Parameters do
                      yield
                          addType
                              parameter.TypeId
                              $"{prefix}/function/{template.Function.Name}/parameter/{parameter.Name}" ]

        seedResults
        |> collect
        |> Result.bind (fun _ ->
            let applications =
                boundModule.TypeApplications
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let fixedArrays =
                boundModule.FixedArrays
                |> List.map (fun value -> value.TypeId, value)
                |> Map.ofList

            let resolving = HashSet<TypeId>()

            let rec resolveType typeId =
                match typeKeys.TryGetValue typeId with
                | true, value -> Ok value
                | false, _ when not (resolving.Add typeId) ->
                    Error(VerificationFailed "BKI210 cyclic stable type shape")
                | false, _ ->
                    match Map.tryFind typeId applications, Map.tryFind typeId fixedArrays with
                    | None, None -> Error(VerificationFailed "BKI211 semantic type has no stable owner")
                    | None, Some array ->
                        resolveType array.ElementTypeId
                        |> Result.map (fun element ->
                            let value = fixedArrayKey element array.Length
                            typeKeys[typeId] <- value
                            resolving.Remove typeId |> ignore
                            value)
                    | Some application, _ ->
                        resolveType application.TemplateTypeId
                        |> Result.bind (fun template ->
                            application.Arguments
                            |> List.map resolveType
                            |> collect
                            |> Result.bind (fun arguments ->
                                Ok(typeApplicationKey template arguments)
                                |> Result.map (fun value ->
                                    typeKeys[typeId] <- value
                                    resolving.Remove typeId |> ignore
                                    value)))

            let typeDefinitions =
                boundModule.Types @ (boundModule.TypeTemplates |> List.map _.Definition)

            let interfaceKeys =
                boundModule.Interfaces
                |> List.map (fun value ->
                    stable $"{prefix}/interface/{value.Name}"
                    |> Result.map (fun key -> value.InterfaceId, key))
                |> collect
                |> Result.map Map.ofList

            interfaceKeys
            |> Result.bind (fun interfaceKeys ->
                let functionKeyValues = ResizeArray<FunctionId * StableKey>()

                let allFunctions =
                    boundModule.Functions @ (boundModule.FunctionTemplates |> List.map _.Function)
                    |> List.distinctBy _.FunctionId

                let applicationFunctionIds =
                    boundModule.FunctionApplications |> List.map _.FunctionId |> Set.ofList

                let projectedFunctions =
                    allFunctions
                    |> List.filter (fun function' -> not (applicationFunctionIds.Contains function'.FunctionId))

                let addFunctionKey (function': BoundFunction) =
                    let owner =
                        match function'.OwnerTypeId with
                        | None -> Ok $"{prefix}/function/{function'.Name}"
                        | Some owner ->
                            resolveType owner
                            |> Result.map (fun owner -> $"{StableKey.value owner}/member/{function'.Name}")

                    owner
                    |> Result.bind stable
                    |> Result.map (fun key -> functionKeyValues.Add(function'.FunctionId, key))

                allFunctions
                |> List.map addFunctionKey
                |> collect
                |> Result.bind (fun _ ->
                    boundModule.ImportedFunctions
                    |> List.distinctBy _.FunctionId
                    |> List.map (fun function' ->
                        stable function'.DeclarationKey
                        |> Result.map (fun key -> functionKeyValues.Add(function'.FunctionId, key)))
                    |> collect)
                |> Result.bind (fun _ ->
                    boundModule.Interfaces
                    |> List.collect (fun interface' ->
                        interface'.Methods
                        |> List.map (fun method' ->
                            stable $"{StableKey.value interfaceKeys[interface'.InterfaceId]}/member/{method'.Name}"
                            |> Result.map (fun key -> functionKeyValues.Add(method'.FunctionId, key))))
                    |> collect)
                |> Result.bind (fun _ ->
                    let baseFunctionKeys = functionKeyValues |> Seq.toList |> Map.ofList

                    let applicationContracts =
                        boundModule.FunctionApplications
                        |> List.map (fun application ->
                            let templateKey = baseFunctionKeys[application.TemplateFunctionId]

                            let argumentKeys =
                                application.Arguments |> List.map (fun typeId -> typeKeys[typeId])

                            let shape = argumentKeys |> List.map StableKey.value |> String.concat ","

                            let applicationKey =
                                stable
                                    $"{StableKey.value templateKey}/application/{ContentHash.value (hashText shape)}"
                                |> Result.defaultWith (fun _ -> invalidOp "invalid generic application key")

                            application.FunctionId,
                            { ApplicationKey = applicationKey
                              TemplateKey = templateKey
                              ArgumentKeys = argumentKeys
                              Concrete = application.Concrete })
                        |> Map.ofList

                    let functionKeys =
                        boundModule.FunctionApplications
                        |> List.fold
                            (fun keys application ->
                                match Map.tryFind application.FunctionId applicationContracts with
                                | Some contract -> Map.add application.FunctionId contract.ApplicationKey keys
                                | None -> keys)
                            baseFunctionKeys

                    let conformanceKeys =
                        boundModule.Conformances
                        |> List.map (fun conformance ->
                            resolveType conformance.TargetTypeId
                            |> Result.bind (fun target ->
                                match Map.tryFind conformance.InterfaceId interfaceKeys with
                                | None ->
                                    Error(VerificationFailed "BKI212 conformance interface has no stable owner")
                                | Some interfaceKey ->
                                    conformance.InterfaceArguments
                                    |> List.map resolveType
                                    |> collect
                                    |> Result.bind (fun arguments ->
                                        let head =
                                            StableKey.value target
                                            + ":"
                                            + StableKey.value interfaceKey
                                            + "["
                                            + (arguments |> List.map StableKey.value |> String.concat ",")
                                            + "]"

                                        stable $"{prefix}/conformance/{ContentHash.value (hashText head)}"
                                        |> Result.map (fun key -> conformance.ConformanceId, key))))
                        |> collect
                        |> Result.map Map.ofList

                    conformanceKeys
                    |> Result.bind (fun conformanceKeys ->
                        let relationSummaries = Dictionary<ContentHash, RelationSummary>()

                        let relationHash descriptor =
                            let summary = relationSummary descriptor
                            relationSummaries[summary.Hash] <- summary
                            summary.Hash

                        let constContract (expression: BoundExpression) =
                            match expression.Kind with
                            | BoundInt32Constant value -> Ok(Int32ConstantContract value)
                            | BoundUnsignedConstant value -> Ok(UnsignedConstantContract value)
                            | BoundBooleanConstant value -> Ok(BooleanConstantContract value)
                            | BoundUnitConstant -> Ok UnitConstantContract
                            | _ -> Error(VerificationFailed "BKI213 associated const is not stage-stable")

                        let passingMode =
                            function
                            | Look -> "look"
                            | Change -> "change"
                            | Take -> "take"

                        let functionSignature (parameters: BoundParameter list) (resultType: TypeId) =
                            parameters
                            |> List.map (fun parameter ->
                                resolveType parameter.Type
                                |> Result.map (fun typeKey ->
                                    (match parameter.Role with
                                     | Ordinary -> ""
                                     | UsingCapability -> "using-"
                                     | StorageDestination -> "storage-")
                                    + passingMode parameter.Mode
                                    + " "
                                    + StableKey.value typeKey
                                    + " "
                                    + parameter.Name))
                            |> collect
                            |> Result.bind (fun parameters ->
                                resolveType resultType
                                |> Result.map (fun result ->
                                    "(" + String.concat "," parameters + "):" + StableKey.value result))

                        let functionParameters (parameters: BoundParameter list) =
                            parameters
                            |> List.map (fun parameter ->
                                resolveType parameter.Type
                                |> Result.map (fun typeKey ->
                                    { Name = parameter.Name
                                      Role = parameter.Role
                                      Mode = parameter.Mode
                                      TypeKey = typeKey }))
                            |> collect

                        let interfaceMethodShape (method': SemanticInterfaceMethod) =
                            if
                                method'.ParameterNames.Length <> method'.ParameterTypes.Length
                                || method'.ParameterNames.Length <> method'.ParameterModes.Length
                                || method'.ParameterNames.Length <> method'.ParameterRoles.Length
                            then
                                Error(VerificationFailed "BKI215 malformed interface method parameters")
                            else
                                [ 0 .. method'.ParameterNames.Length - 1 ]
                                |> List.map (fun index ->
                                    resolveType method'.ParameterTypes[index]
                                    |> Result.map (fun typeKey ->
                                        (match method'.ParameterRoles[index] with
                                         | Ordinary -> ""
                                         | UsingCapability -> "using-"
                                         | StorageDestination -> "storage-")
                                        + passingMode method'.ParameterModes[index]
                                        + " "
                                        + StableKey.value typeKey
                                        + " "
                                        + method'.ParameterNames[index]))
                                |> collect
                                |> Result.bind (fun parameters ->
                                    resolveType method'.ResultType
                                    |> Result.bind (fun result ->
                                        (match method'.FailureType with
                                         | Some failure -> resolveType failure
                                         | None -> stable "buk.builtin/Never")
                                        |> Result.map (fun failure ->
                                            let applications =
                                                method'.RelationApplications
                                                |> List.map (fun application ->
                                                    application.Name
                                                    + "("
                                                    + relationPlace application.Target
                                                    + ","
                                                    + relationPlace application.Source
                                                    + ")")
                                                |> String.concat ","

                                            method'.Name
                                            + "("
                                            + String.concat "," parameters
                                            + "):"
                                            + StableKey.value result
                                            + "!"
                                            + StableKey.value failure
                                            + (if String.IsNullOrEmpty applications then
                                                   ""
                                               else
                                                   "[" + applications + "]"))))

                        let typeDeclaration (definition: SemanticTypeDefinition) =
                            resolveType definition.TypeId
                            |> Result.bind (fun declarationKey ->
                                let fieldShapes =
                                    match definition.Kind with
                                    | OpaqueType _ -> []
                                    | _ ->
                                        definition.Fields
                                        |> List.map (fun field ->
                                            resolveType field.Type
                                            |> Result.map (fun fieldType ->
                                                { Name = field.Name
                                                  TypeKey = fieldType }))

                                let caseShapes =
                                    definition.Cases
                                    |> List.map (fun case ->
                                        case.Fields
                                        |> List.map (fun field ->
                                            resolveType field.Type
                                            |> Result.map (fun fieldType ->
                                                { Name = field.Name
                                                  TypeKey = fieldType }))
                                        |> collect
                                        |> Result.map (fun fields -> { Name = case.Name; Fields = fields }))

                                fieldShapes
                                |> collect
                                |> Result.bind (fun fields ->
                                    caseShapes
                                    |> collect
                                    |> Result.bind (fun cases ->
                                        (match definition.Kind with
                                         | OpaqueType payload -> resolveType payload |> Result.map OpaqueContract
                                         | StructType -> Ok StructContract
                                         | ViewStructType -> Ok ViewStructContract
                                         | EnumType -> Ok EnumContract
                                         | FlagsEnumType -> Ok FlagsEnumContract
                                         | UnionType -> Ok UnionContract
                                         | _ ->
                                             Error(VerificationFailed "BKI211 unsupported projected type kind"))
                                        |> Result.map (fun kind ->
                                            let genericParameters =
                                                boundModule.TypeTemplates
                                                |> List.tryFind (fun template ->
                                                    template.Definition.TypeId = definition.TypeId)
                                                |> Option.map (fun template ->
                                                    template.Parameters
                                                    |> List.map (fun parameter ->
                                                        parameter.Name, typeKeys[parameter.TypeId]))
                                                |> Option.defaultValue []

                                            { DeclarationKey = declarationKey
                                              ModuleKey =
                                                stable prefix
                                                |> Result.defaultWith (fun _ -> invalidOp "invalid module key")
                                              Name = definition.Name
                                              Shape =
                                                TypeDeclaration
                                                    { Kind = kind
                                                      GenericParameters = genericParameters
                                                      MoveOnlyRoot = definition.MoveOnlyRoot
                                                      MustDropRoot = definition.MustDropRoot
                                                      Fields = fields
                                                      Cases = cases }
                                              Relations = []
                                              GenericCapsule = None
                                              CodeSymbol = None }))))

                        let mutable genericCapsules = Map.empty<FunctionId, GenericCapsule>

                        let rec expressionFacts
                            (functions: HashSet<FunctionId>)
                            (types: HashSet<TypeId>)
                            (expression: BoundExpression)
                            =
                            types.Add expression.Type |> ignore

                            let nested = expressionFacts functions types

                            match expression.Kind with
                            | BoundFunctionAddress functionId -> functions.Add functionId |> ignore
                            | BoundTransfer(_, _, value)
                            | BoundPass(_, _, _, _, value)
                            | BoundOpaquePack(_, value)
                            | BoundErasedPack(_, _, value)
                            | BoundUnary(_, value)
                            | BoundField(value, _)
                            | BoundFail(_, value, _, _)
                            | BoundAttempt(value, _, _, _, _) -> nested value
                            | BoundCall(functionId, _, _, arguments) ->
                                functions.Add functionId |> ignore
                                arguments |> List.iter nested
                            | BoundBoxCreate(typeId, _, arguments) ->
                                types.Add typeId |> ignore
                                arguments |> List.iter nested
                            | BoundListReserve(receiver, additional, _) ->
                                nested receiver
                                nested additional
                            | BoundListAdd(_, receiver, value, rejectedType, _, _, _) ->
                                types.Add rejectedType |> ignore
                                nested receiver
                                nested value
                            | BoundSmallListSet(receiver, index, value, rejectedType, _, _, _) ->
                                types.Add rejectedType |> ignore
                                nested receiver
                                nested index
                                nested value
                            | BoundInterfaceCall(_, _, functionId, _, _, arguments) ->
                                functions.Add functionId |> ignore
                                arguments |> List.iter nested
                            | BoundBinary(left, _, right)
                            | BoundCatch(left, _, right, _) ->
                                nested left
                                nested right
                            | BoundProduct(typeId, fields) ->
                                types.Add typeId |> ignore
                                fields |> List.iter (snd >> nested)
                            | BoundFixedArray values -> values |> List.iter nested
                            | BoundFixedArrayRepeat(value, _) -> nested value
                            | BoundSumCase(typeId, _, values) ->
                                types.Add typeId |> ignore
                                values |> List.iter nested
                            | BoundMatch(subject, _, arms, _) ->
                                nested subject

                                arms
                                |> List.iter (fun arm ->
                                    arm.Condition |> Option.iter nested
                                    nested arm.Value)
                            | BoundIs(subject, _, _, _) -> nested subject
                            | BoundTryResult(value, _, _, _, _, _, typeId, _) ->
                                types.Add typeId |> ignore
                                nested value
                            | BoundInt32Constant _
                            | BoundInt64Constant _
                            | BoundUnsignedConstant _
                            | BoundStringConstant _
                            | BoundBooleanConstant _
                            | BoundUnitConstant
                            | BoundLocal _
                            | BoundPanic
                            | BoundTrap -> ()

                        let rec statementFacts
                            (functions: HashSet<FunctionId>)
                            (types: HashSet<TypeId>)
                            (statement: BoundStatement)
                            =
                            match statement with
                            | BoundLocalDeclaration(_, _, value, _)
                            | BoundAssignment(_, value, _)
                            | BoundExpressionStatement(value, _)
                            | BoundReturn(_, value, _)
                            | BoundUse(_, _, _, value, _) -> expressionFacts functions types value
                            | BoundFieldAssignment(target, value, _) ->
                                expressionFacts functions types target
                                expressionFacts functions types value
                            | BoundIf(condition, thenBody, elseBody, _) ->
                                expressionFacts functions types condition
                                thenBody |> List.iter (statementFacts functions types)
                                elseBody |> List.iter (statementFacts functions types)
                            | BoundWhile(condition, body, _) ->
                                expressionFacts functions types condition
                                body |> List.iter (statementFacts functions types)
                            | BoundLoop(body, _)
                            | BoundBlock(body, _) -> body |> List.iter (statementFacts functions types)
                            | BoundDefer(_, functionId, _, _) -> functions.Add functionId |> ignore
                            | BoundBreak _
                            | BoundContinue _ -> ()

                        let templatesById =
                            boundModule.FunctionTemplates
                            |> List.map (fun template -> template.Function.FunctionId, template)
                            |> Map.ofList

                        let applicationTemplates =
                            boundModule.FunctionApplications
                            |> List.map (fun application -> application.FunctionId, application.TemplateFunctionId)
                            |> Map.ofList

                        let templateFunctionId functionId =
                            Map.tryFind functionId applicationTemplates |> Option.defaultValue functionId

                        let genericConstraints (template: SemanticFunctionTemplate) =
                            template.Constraints
                            |> List.map (fun constraint' ->
                                resolveType constraint'.Subject
                                |> Result.bind (fun subject ->
                                    match Map.tryFind constraint'.InterfaceId interfaceKeys with
                                    | None ->
                                        Error(VerificationFailed "BKI212 generic constraint has no stable owner")
                                    | Some interface' ->
                                        constraint'.Arguments
                                        |> List.map resolveType
                                        |> collect
                                        |> Result.map (fun arguments ->
                                            { SubjectTypeKey = subject
                                              InterfaceKey = interface'
                                              ArgumentTypeKeys = arguments })))
                            |> collect

                        let hirTemplates =
                            hirProgram.FunctionTemplates
                            |> List.map (fun template -> template.Body.FunctionId, template)
                            |> Map.ofList

                        let fieldKeys = Dictionary<FieldId, StableKey>()
                        let caseKeys = Dictionary<CaseId, StableKey>()

                        let fieldSegment index (field: HirFieldDefinition) =
                            match field.Name with
                            | "" -> $"item{index}"
                            | "<representation>" -> "representation"
                            | name -> name

                        for definition in hirProgram.Types @ (hirProgram.TypeTemplates |> List.map _.Definition) do
                            let owner = typeKeys[definition.TypeId]

                            match definition.Kind with
                            | HirOpaque _ -> ()
                            | _ ->
                                for index, field in definition.Fields |> List.indexed do
                                    fieldKeys[field.FieldId] <-
                                        stable $"{StableKey.value owner}/field/{fieldSegment index field}"
                                        |> Result.defaultWith (fun _ -> invalidOp "invalid projected field key")

                            for case in definition.Cases do
                                let caseKey =
                                    stable $"{StableKey.value owner}/case/{case.Name}"
                                    |> Result.defaultWith (fun _ -> invalidOp "invalid projected case key")

                                caseKeys[case.CaseId] <- caseKey

                                for index, field in case.Fields |> List.indexed do
                                    fieldKeys[field.FieldId] <-
                                        stable $"{StableKey.value caseKey}/field/{fieldSegment index field}"
                                        |> Result.defaultWith (fun _ -> invalidOp "invalid projected field key")

                        let typeTemplates =
                            hirProgram.TypeTemplates
                            |> List.map (fun template -> template.Definition.TypeId, template.Definition)
                            |> Map.ofList

                        for application in hirProgram.TypeApplications do
                            match Map.tryFind application.TemplateTypeId typeTemplates with
                            | None -> ()
                            | Some template ->
                                let owner =
                                    resolveType application.TypeId
                                    |> Result.defaultWith (fun _ ->
                                        invalidOp "invalid projected type application key")

                                let appliedCases = application.CaseIds |> Map.ofList
                                let appliedFields = application.FieldIds |> Map.ofList

                                for index, field in template.Fields |> List.indexed do
                                    fieldKeys[appliedFields[field.FieldId]] <-
                                        stable $"{StableKey.value owner}/field/{fieldSegment index field}"
                                        |> Result.defaultWith (fun _ -> invalidOp "invalid projected field key")

                                for case' in template.Cases do
                                    let caseKey =
                                        stable $"{StableKey.value owner}/case/{case'.Name}"
                                        |> Result.defaultWith (fun _ -> invalidOp "invalid projected case key")

                                    caseKeys[appliedCases[case'.CaseId]] <- caseKey

                                    for index, field in case'.Fields |> List.indexed do
                                        fieldKeys[appliedFields[field.FieldId]] <-
                                            stable $"{StableKey.value caseKey}/field/{fieldSegment index field}"
                                            |> Result.defaultWith (fun _ -> invalidOp "invalid projected field key")

                        let genericHirBody (body: HirBody) =
                            let locals = Dictionary<LocalId, int64>()
                            let cleanups = Dictionary<CleanupId, int64>()

                            let ordinal (values: Dictionary<'id, int64>) value =
                                match values.TryGetValue value with
                                | true, index -> index
                                | false, _ ->
                                    let index = int64 values.Count
                                    values.Add(value, index)
                                    index

                            body.Parameters
                            |> List.iter (fun parameter -> ordinal locals parameter.LocalId |> ignore)

                            let local value = ordinal locals value
                            let cleanup value = ordinal cleanups value
                            let optionalCleanup = Option.map cleanup >> Option.defaultValue -1L
                            let unitKey = typeKeys[builtins.Unit]

                            let node kind typeKey keys numbers flags texts children =
                                { Kind = kind
                                  NodeTypeKey = typeKey
                                  Keys = keys
                                  Numbers = numbers
                                  Flags = flags
                                  Texts = texts
                                  Children = children }

                            let typed kind typeId keys numbers flags texts children =
                                resolveType typeId
                                |> Result.map (fun typeKey -> node kind typeKey keys numbers flags texts children)

                            let functionKey functionId =
                                Map.tryFind functionId functionKeys
                                |> Option.map Ok
                                |> Option.defaultValue (
                                    Error(VerificationFailed "BKI226 generic HIR call has no stable owner")
                                )

                            let interfaceKey interfaceId =
                                Map.tryFind interfaceId interfaceKeys
                                |> Option.map Ok
                                |> Option.defaultValue (
                                    Error(VerificationFailed "BKI212 generic HIR interface has no stable owner")
                                )

                            let fieldKey fieldId =
                                match fieldKeys.TryGetValue fieldId with
                                | true, value -> Ok value
                                | _ -> Error(VerificationFailed "BKI226 generic HIR field has no stable owner")

                            let caseKey caseId =
                                match caseKeys.TryGetValue caseId with
                                | true, value -> Ok value
                                | _ -> Error(VerificationFailed "BKI226 generic HIR case has no stable owner")

                            let mode =
                                function
                                | Look -> "look"
                                | Change -> "change"
                                | Take -> "take"

                            let unary =
                                function
                                | HirNegate -> "negate"
                                | HirNot -> "not"
                                | HirUSizeFromU8 -> "usize-from-u8"
                                | HirViewRead -> "view-read"
                                | HirStringByteCount -> "string-byte-count"
                                | HirBoxGet -> "box-get"
                                | HirBoxGetMut -> "box-get-mut"
                                | HirSpanCount -> "span-count"
                                | HirMutableSpanCount -> "mutable-span-count"
                                | HirMutableSpanAsSpan -> "mutable-span-as-span"
                                | HirStringAsBytes -> "string-as-bytes"
                                | HirSpanUtf8View -> "span-utf8-view"
                                | HirSpanIter -> "span-iter"
                                | HirMutableSpanIter -> "mutable-span-iter"
                                | HirMutableSpanMut -> "mutable-span-mut"
                                | HirSpanNext -> "span-next"
                                | HirMutableSpanNext -> "mutable-span-next"
                                | HirFixedArrayCount -> "fixed-array-count"
                                | HirFixedArrayAsSpan -> "fixed-array-as-span"
                                | HirFixedArrayAsMutableSpan -> "fixed-array-as-mutable-span"
                                | HirListCount -> "list-count"
                                | HirListCapacity -> "list-capacity"
                                | HirListIsEmpty -> "list-is-empty"
                                | HirListAsSpan -> "list-as-span"
                                | HirListAsMutableSpan -> "list-as-mutable-span"
                                | HirListIntoIter -> "list-into-iter"
                                | HirListNext -> "list-next"
                                | HirListDischargeRemaining -> "list-discharge-remaining"
                                | HirOwnedArrayFromList -> "owned-array-from-list"
                                | HirSmallListCreate -> "small-list-create"
                                | HirSmallListDischargeRemaining -> "small-list-discharge-remaining"
                                | HirSmallListCount -> "small-list-count"
                                | HirSmallListCapacity -> "small-list-capacity"
                                | HirSmallListClear -> "small-list-clear"
                                | HirSmallListIntoIter -> "small-list-into-iter"
                                | HirSmallListAsSpan -> "small-list-as-span"
                                | HirSmallListAsMutableSpan -> "small-list-as-mutable-span"

                            let binary =
                                function
                                | HirAdd -> "add"
                                | HirSubtract -> "subtract"
                                | HirMultiply -> "multiply"
                                | HirDivide -> "divide"
                                | HirRemainder -> "remainder"
                                | HirEqual -> "equal"
                                | HirNotEqual -> "not-equal"
                                | HirLess -> "less"
                                | HirLessEqual -> "less-equal"
                                | HirGreater -> "greater"
                                | HirGreaterEqual -> "greater-equal"
                                | HirStringGetByteChecked -> "string-get-byte-checked"
                                | HirSpanPrefix -> "span-prefix"
                                | HirSpanGetChecked -> "span-get-checked"
                                | HirMutableSpanGetChecked -> "mutable-span-get-checked"
                                | HirMutableSpanGetMutChecked -> "mutable-span-get-mut-checked"
                                | HirFixedArrayGetChecked -> "fixed-array-get-checked"
                                | HirFixedArrayGetMutChecked -> "fixed-array-get-mut-checked"
                                | HirFixedArrayIndex -> "fixed-array-index"
                                | HirFixedArrayIntoIter -> "fixed-array-into-iter"
                                | HirListGetChecked -> "list-get-checked"
                                | HirListAddReserved -> "list-add-reserved"
                                | HirSmallListRemove -> "small-list-remove"
                                | HirSmallListDrain -> "small-list-drain"

                            let failure =
                                function
                                | HirCapture -> Ok(node "failure.capture" unitKey [] [] [] [] [])
                                | HirPropagate HirFailureIdentity ->
                                    Ok(node "failure.identity" unitKey [] [] [] [] [])
                                | HirPropagate(HirFailureFrom functionId) ->
                                    functionKey functionId
                                    |> Result.map (fun key -> node "failure.from" unitKey [ key ] [] [] [] [])

                            let rec pattern value =
                                match value with
                                | HirWildcard -> Ok(node "pattern.wildcard" unitKey [] [] [] [] [])
                                | HirBinding localId ->
                                    Ok(node "pattern.binding" unitKey [] [ local localId ] [] [] [])
                                | HirInt32Pattern value ->
                                    Ok(node "pattern.i32" unitKey [] [ int64 value ] [] [] [])
                                | HirInt32RangePattern(lower, upper, inclusive) ->
                                    Ok(
                                        node
                                            "pattern.i32-range"
                                            unitKey
                                            []
                                            [ int64 lower; int64 upper ]
                                            [ inclusive ]
                                            []
                                            []
                                    )
                                | HirBooleanPattern value -> Ok(node "pattern.bool" unitKey [] [] [ value ] [] [])
                                | HirCasePattern(typeId, caseId, payload) ->
                                    resolveType typeId
                                    |> Result.bind (fun typeKey ->
                                        caseKey caseId
                                        |> Result.bind (fun caseKey ->
                                            payload
                                            |> List.map pattern
                                            |> collect
                                            |> Result.map (fun children ->
                                                node
                                                    "pattern.case"
                                                    unitKey
                                                    [ typeKey; caseKey ]
                                                    []
                                                    []
                                                    []
                                                    children)))
                                | HirProductPattern(typeId, fields) ->
                                    resolveType typeId
                                    |> Result.bind (fun typeKey ->
                                        fields
                                        |> List.map (fun (fieldId, value) ->
                                            fieldKey fieldId
                                            |> Result.bind (fun key ->
                                                pattern value
                                                |> Result.map (fun child ->
                                                    node "pattern.field" unitKey [ key ] [] [] [] [ child ])))
                                        |> collect
                                        |> Result.map (fun children ->
                                            node "pattern.product" unitKey [ typeKey ] [] [] [] children))

                            and expression (value: HirExpression) =
                                let typed' kind keys numbers flags texts children =
                                    typed kind value.Type keys numbers flags texts children

                                let expressions values =
                                    values |> List.map expression |> collect

                                match value.Kind with
                                | HirInt32Constant number -> typed' "i32" [] [ int64 number ] [] [] []
                                | HirInt64Constant number -> typed' "i64" [] [ number ] [] [] []
                                | HirUnsignedConstant number -> typed' "unsigned" [] [] [] [ string number ] []
                                | HirStringConstant bytes ->
                                    typed' "string" [] (bytes |> Array.map int64 |> Array.toList) [] [] []
                                | HirBooleanConstant boolean -> typed' "bool" [] [] [ boolean ] [] []
                                | HirUnitConstant -> typed' "unit" [] [] [] [] []
                                | HirLocal localId -> typed' "local" [] [ local localId ] [] [] []
                                | HirFunctionAddress target ->
                                    functionKey target
                                    |> Result.bind (fun key -> typed' "function.address" [ key ] [] [] [] [])
                                | HirTransfer(retires, disarm, child) ->
                                    expression child
                                    |> Result.bind (fun child ->
                                        typed' "transfer" [] [ optionalCleanup disarm ] [ retires ] [] [ child ])
                                | HirPass(index, passing, retires, disarm, child) ->
                                    expression child
                                    |> Result.bind (fun child ->
                                        typed'
                                            "pass"
                                            []
                                            [ int64 index; optionalCleanup disarm ]
                                            [ retires ]
                                            [ mode passing ]
                                            [ child ])
                                | HirCall(target, failureType, callFailure, arguments) ->
                                    functionKey target
                                    |> Result.bind (fun targetKey ->
                                        (match failureType with
                                         | Some typeId -> resolveType typeId |> Result.map Some
                                         | None -> Ok None)
                                        |> Result.bind (fun failureTypeKey ->
                                            (match callFailure with
                                             | Some callFailure ->
                                                 failure callFailure |> Result.map List.singleton
                                             | None -> Ok [])
                                            |> Result.bind (fun failureNode ->
                                                expressions arguments
                                                |> Result.bind (fun arguments ->
                                                    typed'
                                                        "call"
                                                        (targetKey :: Option.toList failureTypeKey)
                                                        []
                                                        [ failureTypeKey.IsSome; callFailure.IsSome ]
                                                        []
                                                        (failureNode @ arguments)))))
                                | HirBoxCreate(payload, callFailure, arguments) ->
                                    resolveType payload
                                    |> Result.bind (fun payloadKey ->
                                        failure callFailure
                                        |> Result.bind (fun failureNode ->
                                            expressions arguments
                                            |> Result.bind (fun arguments ->
                                                typed'
                                                    "box-create"
                                                    [ payloadKey ]
                                                    []
                                                    []
                                                    []
                                                    (failureNode :: arguments))))
                                | HirListReserve(receiver, additional, callFailure) ->
                                    failure callFailure
                                    |> Result.bind (fun failureNode ->
                                        expressions [ receiver; additional ]
                                        |> Result.bind (fun arguments ->
                                            typed' "list-reserve" [] [] [] [] (failureNode :: arguments)))
                                | HirListAdd(smallList,
                                             receiver,
                                             value,
                                             rejectedType,
                                             valueField,
                                             errorField,
                                             callFailure) ->
                                    resolveType rejectedType
                                    |> Result.bind (fun rejectedKey ->
                                        fieldKey valueField
                                        |> Result.bind (fun valueFieldKey ->
                                            fieldKey errorField
                                            |> Result.bind (fun errorFieldKey ->
                                                failure callFailure
                                                |> Result.bind (fun failureNode ->
                                                    expressions [ receiver; value ]
                                                    |> Result.bind (fun arguments ->
                                                        typed'
                                                            "list-add"
                                                            [ rejectedKey; valueFieldKey; errorFieldKey ]
                                                            []
                                                            [ smallList ]
                                                            []
                                                            (failureNode :: arguments))))))
                                | HirSmallListSet(receiver,
                                                  index,
                                                  value,
                                                  rejectedType,
                                                  valueField,
                                                  errorField,
                                                  callFailure) ->
                                    resolveType rejectedType
                                    |> Result.bind (fun rejectedKey ->
                                        fieldKey valueField
                                        |> Result.bind (fun valueFieldKey ->
                                            fieldKey errorField
                                            |> Result.bind (fun errorFieldKey ->
                                                failure callFailure
                                                |> Result.bind (fun failureNode ->
                                                    expressions [ receiver; index; value ]
                                                    |> Result.bind (fun arguments ->
                                                        typed'
                                                            "small-list-set"
                                                            [ rejectedKey; valueFieldKey; errorFieldKey ]
                                                            []
                                                            []
                                                            []
                                                            (failureNode :: arguments))))))
                                | HirInterfaceCall(subject, interfaceId, target, failureType, callFailure, arguments) ->
                                    resolveType subject
                                    |> Result.bind (fun subjectKey ->
                                        interfaceKey interfaceId
                                        |> Result.bind (fun interfaceKey ->
                                            functionKey target
                                            |> Result.bind (fun targetKey ->
                                                (match failureType with
                                                 | Some typeId -> resolveType typeId |> Result.map Some
                                                 | None -> Ok None)
                                                |> Result.bind (fun failureTypeKey ->
                                                    (match callFailure with
                                                     | Some callFailure ->
                                                         failure callFailure |> Result.map List.singleton
                                                     | None -> Ok [])
                                                    |> Result.bind (fun failureNode ->
                                                        expressions arguments
                                                        |> Result.bind (fun arguments ->
                                                            typed'
                                                                "interface-call"
                                                                ([ subjectKey; interfaceKey; targetKey ]
                                                                 @ Option.toList failureTypeKey)
                                                                []
                                                                [ failureTypeKey.IsSome; callFailure.IsSome ]
                                                                []
                                                                (failureNode @ arguments)))))))
                                | HirOpaquePack(implementer, child) ->
                                    resolveType implementer
                                    |> Result.bind (fun key ->
                                        expression child
                                        |> Result.bind (fun child ->
                                            typed' "opaque-pack" [ key ] [] [] [] [ child ]))
                                | HirErasedPack(implementer, interfaceId, child) ->
                                    resolveType implementer
                                    |> Result.bind (fun implementerKey ->
                                        interfaceKey interfaceId
                                        |> Result.bind (fun interfaceKey ->
                                            expression child
                                            |> Result.bind (fun child ->
                                                typed'
                                                    "erased-pack"
                                                    [ implementerKey; interfaceKey ]
                                                    []
                                                    []
                                                    []
                                                    [ child ])))
                                | HirUnary(operation, child) ->
                                    expression child
                                    |> Result.bind (fun child ->
                                        typed' ("unary." + unary operation) [] [] [] [] [ child ])
                                | HirBinary(left, operation, right) ->
                                    expressions [ left; right ]
                                    |> Result.bind (typed' ("binary." + binary operation) [] [] [] [])
                                | HirProduct(typeId, fields) ->
                                    resolveType typeId
                                    |> Result.bind (fun typeKey ->
                                        fields
                                        |> List.map (fun (fieldId, value) ->
                                            fieldKey fieldId
                                            |> Result.bind (fun key ->
                                                expression value
                                                |> Result.map (fun value ->
                                                    node "field" unitKey [ key ] [] [] [] [ value ])))
                                        |> collect
                                        |> Result.bind (typed' "product" [ typeKey ] [] [] []))
                                | HirFixedArray values ->
                                    expressions values |> Result.bind (typed' "fixed-array" [] [] [] [])
                                | HirFixedArrayRepeat(value, length) ->
                                    expression value
                                    |> Result.bind (fun value ->
                                        typed' "fixed-array-repeat" [] [] [] [ string length ] [ value ])
                                | HirField(receiver, fieldId) ->
                                    fieldKey fieldId
                                    |> Result.bind (fun key ->
                                        expression receiver
                                        |> Result.bind (fun receiver ->
                                            typed' "field-get" [ key ] [] [] [] [ receiver ]))
                                | HirSumCase(typeId, caseId, values) ->
                                    resolveType typeId
                                    |> Result.bind (fun typeKey ->
                                        caseKey caseId
                                        |> Result.bind (fun caseKey ->
                                            expressions values
                                            |> Result.bind (typed' "sum-case" [ typeKey; caseKey ] [] [] [])))
                                | HirMatch(subject, subjectLocal, arms, resultLocal) ->
                                    expression subject
                                    |> Result.bind (fun subject ->
                                        arms
                                        |> List.map (fun arm ->
                                            pattern arm.Pattern
                                            |> Result.bind (fun pattern ->
                                                (match arm.Condition with
                                                 | Some condition ->
                                                     expression condition |> Result.map List.singleton
                                                 | None -> Ok [])
                                                |> Result.bind (fun condition ->
                                                    expression arm.Value
                                                    |> Result.map (fun value ->
                                                        node
                                                            "match-arm"
                                                            unitKey
                                                            []
                                                            []
                                                            [ arm.Condition.IsSome ]
                                                            []
                                                            (pattern :: condition @ [ value ])))))
                                        |> collect
                                        |> Result.bind (fun arms ->
                                            typed'
                                                "match"
                                                []
                                                [ local subjectLocal; local resultLocal ]
                                                []
                                                []
                                                (subject :: arms)))
                                | HirIs(subject, subjectLocal, valuePattern, resultLocal) ->
                                    expression subject
                                    |> Result.bind (fun subject ->
                                        pattern valuePattern
                                        |> Result.bind (fun pattern ->
                                            typed'
                                                "is"
                                                []
                                                [ local subjectLocal; local resultLocal ]
                                                []
                                                []
                                                [ subject; pattern ]))
                                | HirFail(localId, child, failureType, callFailure) ->
                                    resolveType failureType
                                    |> Result.bind (fun failureKey ->
                                        expression child
                                        |> Result.bind (fun child ->
                                            failure callFailure
                                            |> Result.bind (fun failureNode ->
                                                typed'
                                                    "fail"
                                                    [ failureKey ]
                                                    [ local localId ]
                                                    []
                                                    []
                                                    [ child; failureNode ])))
                                | HirCatch(value, localId, handler, resultLocal) ->
                                    expressions [ value; handler ]
                                    |> Result.bind (typed' "catch" [] [ local localId; local resultLocal ] [] [])
                                | HirAttempt(value, success, failureCase, payloadLocal, resultLocal) ->
                                    caseKey success
                                    |> Result.bind (fun successKey ->
                                        caseKey failureCase
                                        |> Result.bind (fun failureKey ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                typed'
                                                    "attempt"
                                                    [ successKey; failureKey ]
                                                    [ local payloadLocal; local resultLocal ]
                                                    []
                                                    []
                                                    [ value ])))
                                | HirTryResult(value,
                                               success,
                                               successField,
                                               failureCase,
                                               failureField,
                                               payloadLocal,
                                               failureType,
                                               callFailure) ->
                                    [ caseKey success
                                      fieldKey successField
                                      caseKey failureCase
                                      fieldKey failureField ]
                                    |> collect
                                    |> Result.bind (fun keys ->
                                        resolveType failureType
                                        |> Result.bind (fun failureKey ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                failure callFailure
                                                |> Result.bind (fun failureNode ->
                                                    typed'
                                                        "try-result"
                                                        (keys @ [ failureKey ])
                                                        [ local payloadLocal ]
                                                        []
                                                        []
                                                        [ value; failureNode ]))))
                                | HirPanic -> typed' "panic" [] [] [] [] []
                                | HirTrap -> typed' "trap" [] [] [] [] []

                            let rec statement value =
                                let statements values = values |> List.map statement |> collect

                                let statementNode kind numbers flags texts children =
                                    node kind unitKey [] numbers flags texts children

                                match value with
                                | HirLocalDeclaration(localId, mutable', value, _) ->
                                    expression value
                                    |> Result.map (fun value ->
                                        statementNode "statement.local" [ local localId ] [ mutable' ] [] [ value ])
                                | HirAssignment(localId, value, _) ->
                                    expression value
                                    |> Result.map (fun value ->
                                        statementNode "statement.assign" [ local localId ] [] [] [ value ])
                                | HirFieldAssignment(target, value, _) ->
                                    [ target; value ]
                                    |> List.map expression
                                    |> collect
                                    |> Result.map (statementNode "statement.field-assign" [] [] [])
                                | HirExpressionStatement(value, _) ->
                                    expression value
                                    |> Result.map (fun value ->
                                        statementNode "statement.expression" [] [] [] [ value ])
                                | HirReturn(localId, value, _) ->
                                    expression value
                                    |> Result.map (fun value ->
                                        statementNode "statement.return" [ local localId ] [] [] [ value ])
                                | HirIf(condition, yes, no, _) ->
                                    expression condition
                                    |> Result.bind (fun condition ->
                                        statements yes
                                        |> Result.bind (fun yes ->
                                            statements no
                                            |> Result.map (fun no ->
                                                statementNode
                                                    "statement.if"
                                                    [ int64 yes.Length ]
                                                    []
                                                    []
                                                    (condition :: yes @ no))))
                                | HirWhile(condition, body, _) ->
                                    expression condition
                                    |> Result.bind (fun condition ->
                                        statements body
                                        |> Result.map (fun body ->
                                            statementNode "statement.while" [] [] [] (condition :: body)))
                                | HirLoop(body, _) ->
                                    statements body |> Result.map (statementNode "statement.loop" [] [] [])
                                | HirBreak _ -> Ok(statementNode "statement.break" [] [] [] [])
                                | HirContinue _ -> Ok(statementNode "statement.continue" [] [] [] [])
                                | HirDefer(cleanupId, target, captures, _) ->
                                    functionKey target
                                    |> Result.bind (fun targetKey ->
                                        captures
                                        |> List.map (fun (localId, passing, typeId, disarm) ->
                                            resolveType typeId
                                            |> Result.map (fun typeKey ->
                                                node
                                                    "capture"
                                                    unitKey
                                                    [ typeKey ]
                                                    [ local localId; optionalCleanup disarm ]
                                                    []
                                                    [ mode passing ]
                                                    []))
                                        |> collect
                                        |> Result.map (fun captures ->
                                            { statementNode "statement.defer" [ cleanup cleanupId ] [] [] captures with
                                                Keys = [ targetKey ] }))
                                | HirUse(cleanupId, localId, target, value, _) ->
                                    functionKey target
                                    |> Result.bind (fun targetKey ->
                                        expression value
                                        |> Result.map (fun value ->
                                            { statementNode
                                                  "statement.use"
                                                  [ cleanup cleanupId; local localId ]
                                                  []
                                                  []
                                                  [ value ] with
                                                Keys = [ targetKey ] }))
                                | HirBlock(body, _) ->
                                    statements body |> Result.map (statementNode "statement.block" [] [] [])

                            body.Statements |> List.map statement |> collect

                        let compileGenericDefinition (template: SemanticFunctionTemplate) =
                            let projectedBody =
                                Map.tryFind template.Function.FunctionId hirTemplates
                                |> Option.map (_.Body >> genericHirBody)
                                |> Option.defaultValue (
                                    Error(VerificationFailed "BKI228 generic HIR template body is unavailable")
                                )

                            let takeFailureDispositions =
                                template.Function.TakeFailureDispositions
                                |> List.map (fun (index, dispositions) ->
                                    dispositions
                                    |> List.map (function
                                        | Returned -> Ok ReturnedContract
                                        | Transferred typeId ->
                                            resolveType typeId |> Result.map TransferredContract
                                        | Discharged functionId ->
                                            Map.tryFind functionId functionKeys
                                            |> Option.map (DischargedContract >> Ok)
                                            |> Option.defaultValue (
                                                Error(
                                                    VerificationFailed
                                                        "BKI224 unresolved take-failure discharge identity"
                                                )
                                            )
                                        | Committed functionId ->
                                            Map.tryFind functionId functionKeys
                                            |> Option.map (CommittedContract >> Ok)
                                            |> Option.defaultValue (
                                                Error(
                                                    VerificationFailed
                                                        "BKI224 unresolved take-failure commit identity"
                                                )
                                            ))
                                    |> collect
                                    |> Result.map (fun dispositions -> index, dispositions))
                                |> collect

                            template.Parameters
                            |> List.map (fun parameter -> resolveType parameter.TypeId)
                            |> collect
                            |> Result.bind (fun genericParameters ->
                                genericConstraints template
                                |> Result.bind (fun constraints ->
                                    functionParameters template.Function.Parameters
                                    |> Result.bind (fun parameters ->
                                        resolveType template.Function.ResultType
                                        |> Result.bind (fun resultType ->
                                            (match template.Function.FailureType with
                                             | None -> Ok None
                                             | Some failure -> resolveType failure |> Result.map Some)
                                            |> Result.bind (fun failureType ->
                                                takeFailureDispositions
                                                |> Result.bind (fun takeFailureDispositions ->
                                                    projectedBody
                                                    |> Result.map (fun projectedBody ->
                                                        { DefinitionKey =
                                                            functionKeys[template.Function.FunctionId]
                                                          GenericParameters = genericParameters
                                                          Constraints = constraints
                                                          Parameters = parameters
                                                          ResultType = resultType
                                                          FailureType = failureType
                                                          IsCleanup = template.Function.IsCleanup
                                                          Pure = template.Function.Pure
                                                          NoAlloc = template.Function.NoAlloc
                                                          MayPanic =
                                                            panicFunctions.Contains
                                                                template.Function.FunctionId
                                                          MayTrap =
                                                            trapFunctions.Contains
                                                                template.Function.FunctionId
                                                          Execution = DirectContract
                                                          Relations =
                                                            if
                                                                RelationDescriptor.relations
                                                                    template.Function.Relations
                                                                |> List.isEmpty
                                                            then
                                                                []
                                                            else
                                                                [ relationHash template.Function.Relations ]
                                                          TakeFailureDispositions = takeFailureDispositions
                                                          Body = projectedBody })))))))

                        boundModule.FunctionTemplates
                        |> List.filter (fun template -> template.Function.Exported)
                        |> List.map (fun template ->
                            let referencedFunctions = HashSet<FunctionId>()
                            let referencedTypes = HashSet<TypeId>()
                            let visitedTemplates = HashSet<FunctionId>()
                            let pendingTemplates = Queue<SemanticFunctionTemplate>()
                            pendingTemplates.Enqueue template

                            while pendingTemplates.Count > 0 do
                                let current = pendingTemplates.Dequeue()

                                if visitedTemplates.Add current.Function.FunctionId then
                                    let directFunctions = HashSet<FunctionId>()

                                    current.Function.Body.Statements
                                    |> List.iter (statementFacts directFunctions referencedTypes)

                                    for functionId in directFunctions do
                                        referencedFunctions.Add functionId |> ignore

                                        let templateId = templateFunctionId functionId

                                        match Map.tryFind templateId templatesById with
                                        | Some nested when
                                            not nested.Function.Exported
                                            || nested.Function.FunctionId = template.Function.FunctionId
                                            ->
                                            pendingTemplates.Enqueue nested
                                        | Some _ -> ()
                                        | None -> ()

                            let relationInputs =
                                if RelationDescriptor.relations template.Function.Relations |> List.isEmpty then
                                    []
                                else
                                    [ relationHash template.Function.Relations ]

                            let definition = functionKeys[template.Function.FunctionId]

                            let definitions =
                                visitedTemplates
                                |> Seq.choose (fun functionId -> Map.tryFind functionId templatesById)
                                |> Seq.distinctBy _.Function.FunctionId
                                |> Seq.map compileGenericDefinition
                                |> Seq.toList
                                |> collect

                            let applications =
                                referencedFunctions
                                |> Seq.choose (fun functionId -> Map.tryFind functionId applicationContracts)
                                |> Seq.toList
                                |> List.distinctBy _.ApplicationKey

                            definitions
                            |> Result.map (fun definitions ->
                                let bodyShape =
                                    definitions
                                    |> List.find (_.DefinitionKey >> (=) definition)
                                    |> _.Body
                                    |> encodeGenericHir
                                    |> hashText

                                let body =
                                    stable $"{StableKey.value definition}/body/{ContentHash.value bodyShape}"
                                    |> Result.defaultWith (fun _ -> invalidOp "invalid body key")

                                let capsule =
                                    executableGenericCapsule
                                        definition
                                        body
                                        []
                                        relationInputs
                                        cohort
                                        definitions
                                        applications

                                genericCapsules <- Map.add template.Function.FunctionId capsule genericCapsules
                                capsule))
                        |> collect
                        |> Result.bind (fun _ ->
                            typeDefinitions
                            |> List.map typeDeclaration
                            |> collect
                            |> Result.bind (fun typeDeclarations ->
                                let takeFailureDispositions values =
                                    values
                                    |> List.map (fun (index, dispositions) ->
                                        dispositions
                                        |> List.map (function
                                            | Returned -> Ok ReturnedContract
                                            | Transferred typeId ->
                                                resolveType typeId |> Result.map TransferredContract
                                            | Discharged functionId ->
                                                Map.tryFind functionId functionKeys
                                                |> Option.map (DischargedContract >> Ok)
                                                |> Option.defaultValue (
                                                    Error(
                                                        VerificationFailed
                                                            "BKI224 unresolved take-failure discharge identity"
                                                    )
                                                )
                                            | Committed functionId ->
                                                Map.tryFind functionId functionKeys
                                                |> Option.map (CommittedContract >> Ok)
                                                |> Option.defaultValue (
                                                    Error(
                                                        VerificationFailed
                                                            "BKI224 unresolved take-failure commit identity"
                                                    )
                                                ))
                                        |> collect
                                        |> Result.map (fun values -> index, values))
                                    |> collect

                                let functionDeclarations =
                                    projectedFunctions
                                    |> List.map (fun (function': BoundFunction) ->
                                        let genericTemplate =
                                            boundModule.FunctionTemplates
                                            |> List.tryFind (fun template ->
                                                template.Function.FunctionId = function'.FunctionId)

                                        let genericParameters =
                                            genericTemplate
                                            |> Option.map (fun template ->
                                                template.Parameters
                                                |> List.map (fun parameter ->
                                                    parameter.Name, typeKeys[parameter.TypeId]))
                                            |> Option.defaultValue []

                                        genericTemplate
                                        |> Option.map genericConstraints
                                        |> Option.defaultValue (Ok [])
                                        |> Result.bind (fun constraints ->
                                            functionParameters function'.Parameters
                                            |> Result.bind (fun parameters ->
                                                resolveType function'.ResultType
                                                |> Result.bind (fun resultType ->
                                                    (match function'.FailureType with
                                                     | None -> Ok None
                                                     | Some failure -> resolveType failure |> Result.map Some)
                                                    |> Result.bind (fun failure ->
                                                        takeFailureDispositions
                                                            function'.TakeFailureDispositions
                                                        |> Result.map (fun takeFailureDispositions ->
                                                            { DeclarationKey =
                                                                functionKeys[function'.FunctionId]
                                                              ModuleKey =
                                                                stable prefix
                                                                |> Result.defaultWith (fun _ ->
                                                                    invalidOp "invalid module key")
                                                              Name = function'.Name
                                                              Shape =
                                                                FunctionDeclaration
                                                                    { GenericParameters = genericParameters
                                                                      Constraints = constraints
                                                                      IsCleanup = function'.IsCleanup
                                                                      HasReceiver = function'.HasReceiver
                                                                      Parameters = parameters
                                                                      ResultType = resultType
                                                                      FailureType = failure
                                                                      Pure = function'.Pure
                                                                      NoAlloc = function'.NoAlloc
                                                                      MayPanic =
                                                                        panicFunctions.Contains
                                                                            function'.FunctionId
                                                                      MayTrap =
                                                                        trapFunctions.Contains
                                                                            function'.FunctionId
                                                                      Execution = DirectContract
                                                                      TakeFailureDispositions =
                                                                        takeFailureDispositions }
                                                              Relations =
                                                                if
                                                                    RelationDescriptor.relations
                                                                        function'.Relations
                                                                    |> List.isEmpty
                                                                then
                                                                    []
                                                                else
                                                                    [ relationHash function'.Relations ]
                                                              GenericCapsule =
                                                                Map.tryFind
                                                                    function'.FunctionId
                                                                    genericCapsules
                                                                |> Option.map _.Hash
                                                              CodeSymbol =
                                                                if
                                                                    Map.containsKey
                                                                        function'.FunctionId
                                                                        genericCapsules
                                                                then
                                                                    None
                                                                else
                                                                    Some(
                                                                        codeSymbol
                                                                            functionKeys[function'.FunctionId]
                                                                    ) }))))))
                                    |> collect

                                functionDeclarations
                                |> Result.bind (fun functionDeclarations ->
                                    let interfaceDeclarations =
                                        boundModule.Interfaces
                                        |> List.map (fun interface' ->
                                            let associatedTypes =
                                                interface'.AssociatedTypes
                                                |> List.map (fun (name, typeId, defaultType) ->
                                                    resolveType typeId
                                                    |> Result.bind (fun typeKey ->
                                                        (match defaultType with
                                                         | None -> Ok None
                                                         | Some value -> resolveType value |> Result.map Some)
                                                        |> Result.map (fun defaultType ->
                                                            name, typeKey, defaultType)))

                                            let associatedConsts =
                                                interface'.AssociatedConsts
                                                |> List.map (fun (name, typeId, defaultValue) ->
                                                    resolveType typeId
                                                    |> Result.bind (fun typeKey ->
                                                        defaultValue
                                                        |> Option.map constContract
                                                        |> Option.defaultValue (Ok UnitConstantContract)
                                                        |> Result.map (fun value ->
                                                            name,
                                                            typeKey,
                                                            if defaultValue.IsSome then Some value else None)))

                                            let associatedRelations =
                                                interface'.AssociatedRelations
                                                |> List.map (fun (name, relation) ->
                                                    match relation with
                                                    | ExactRelation descriptor ->
                                                        let hash = relationHash descriptor
                                                        Ok(name, hash)
                                                    | ForwardedRelation ->
                                                        Error(
                                                            VerificationFailed
                                                                "BKI214 forwarded relation must normalize before projection"
                                                        ))

                                            let methods =
                                                interface'.Methods
                                                |> List.map (fun method' ->
                                                    [ 0 .. method'.ParameterNames.Length - 1 ]
                                                    |> List.map (fun index ->
                                                        resolveType method'.ParameterTypes[index]
                                                        |> Result.map (fun typeKey ->
                                                            { Name = method'.ParameterNames[index]
                                                              Role = method'.ParameterRoles[index]
                                                              Mode = method'.ParameterModes[index]
                                                              TypeKey = typeKey }))
                                                    |> collect
                                                    |> Result.bind (fun parameters ->
                                                        resolveType method'.ResultType
                                                        |> Result.bind (fun resultType ->
                                                            (match method'.FailureType with
                                                             | None -> Ok None
                                                             | Some failure ->
                                                                 resolveType failure |> Result.map Some)
                                                            |> Result.bind (fun failureType ->
                                                                takeFailureDispositions
                                                                    method'.TakeFailureDispositions
                                                                |> Result.map
                                                                    (fun takeFailureDispositions ->
                                                                        let relations =
                                                                            if
                                                                                RelationDescriptor.relations
                                                                                    method'.Relations
                                                                                |> List.isEmpty
                                                                            then
                                                                                []
                                                                            else
                                                                                [ relationHash
                                                                                      method'.Relations ]

                                                                        { MemberKey =
                                                                            functionKeys[method'.FunctionId]
                                                                          Name = method'.Name
                                                                          GenericParameters =
                                                                            method'.GenericParameters
                                                                            |> List.map (fun parameter ->
                                                                                parameter.Name,
                                                                                typeKeys[parameter.TypeId])
                                                                          HasReceiver = method'.HasReceiver
                                                                          Parameters = parameters
                                                                          ResultType = resultType
                                                                          FailureType = failureType
                                                                          TakeFailureDispositions =
                                                                            takeFailureDispositions
                                                                          Pure = method'.Pure
                                                                          NoAlloc = method'.NoAlloc
                                                                          NoPanic = method'.NoPanic
                                                                          NoTrap = method'.NoTrap
                                                                          Execution = DirectContract
                                                                          Relations = relations
                                                                          RelationApplications =
                                                                            method'.RelationApplications
                                                                            |> List.map
                                                                                (fun application ->
                                                                                    { Name =
                                                                                        application.Name
                                                                                      Target =
                                                                                        application.Target
                                                                                      Source =
                                                                                        application.Source }) })))))

                                            associatedTypes
                                            |> collect
                                            |> Result.bind (fun associatedTypes ->
                                                associatedConsts
                                                |> collect
                                                |> Result.bind (fun associatedConsts ->
                                                    associatedRelations
                                                    |> collect
                                                    |> Result.bind (fun associatedRelations ->
                                                        methods
                                                        |> collect
                                                        |> Result.bind (fun methods ->
                                                            interface'.Constraints
                                                            |> List.map (fun constraint' ->
                                                                resolveType constraint'.Subject
                                                                |> Result.bind (fun subject ->
                                                                    match
                                                                        Map.tryFind
                                                                            constraint'.InterfaceId
                                                                            interfaceKeys
                                                                    with
                                                                    | None ->
                                                                        Error(
                                                                            VerificationFailed
                                                                                "BKI212 interface constraint has no stable owner"
                                                                        )
                                                                    | Some interfaceKey ->
                                                                        constraint'.Arguments
                                                                        |> List.map resolveType
                                                                        |> collect
                                                                        |> Result.map (fun arguments ->
                                                                            { SubjectTypeKey = subject
                                                                              InterfaceKey = interfaceKey
                                                                              ArgumentTypeKeys =
                                                                                arguments })))
                                                            |> collect
                                                            |> Result.map (fun constraints ->
                                                                { DeclarationKey =
                                                                    interfaceKeys[interface'.InterfaceId]
                                                                  ModuleKey =
                                                                    stable prefix
                                                                    |> Result.defaultWith (fun _ ->
                                                                        invalidOp "invalid module key")
                                                                  Name = interface'.Name
                                                                  Shape =
                                                                    InterfaceDeclaration
                                                                        { SelfTypeKey =
                                                                            typeKeys[interface'.SelfTypeId]
                                                                          GenericParameters =
                                                                            interface'.Parameters
                                                                            |> List.map (fun parameter ->
                                                                                parameter.Name,
                                                                                typeKeys[parameter.TypeId])
                                                                          Constraints = constraints
                                                                          AssociatedTypes = associatedTypes
                                                                          AssociatedConsts =
                                                                            associatedConsts
                                                                          AssociatedRelations =
                                                                            associatedRelations
                                                                          Methods = methods }
                                                                  Relations =
                                                                    ((associatedRelations |> List.map snd)
                                                                     @ (methods |> List.collect _.Relations))
                                                                    |> List.distinct
                                                                    |> List.sort
                                                                  GenericCapsule = None
                                                                  CodeSymbol = None }))))))
                                        |> collect

                                    interfaceDeclarations
                                    |> Result.bind (fun interfaceDeclarations ->
                                        boundModule.Conformances
                                        |> List.map (fun (conformance: SemanticConformance) ->
                                            match Map.tryFind conformance.InterfaceId interfaceKeys with
                                            | None ->
                                                Error(
                                                    VerificationFailed
                                                        "BKI212 conformance interface has no stable owner"
                                                )
                                            | Some interfaceKey ->
                                                resolveType conformance.TargetTypeId
                                                |> Result.bind (fun target ->
                                                    let associatedTypes =
                                                        conformance.AssociatedTypes
                                                        |> List.map (fun (name, typeId) ->
                                                            resolveType typeId
                                                            |> Result.map (fun typeKey ->
                                                                name, AssociatedTypeContract typeKey))

                                                    let associatedRelations =
                                                        conformance.AssociatedRelations
                                                        |> List.map (fun (name, value) ->
                                                            match value with
                                                            | ExactRelation descriptor ->
                                                                Ok(
                                                                    name,
                                                                    AssociatedRelationContract(
                                                                        relationHash descriptor
                                                                    )
                                                                )
                                                            | ForwardedRelation ->
                                                                Error(
                                                                    VerificationFailed
                                                                        "BKI214 forwarded relation must normalize before projection"
                                                                ))

                                                    let associatedConsts =
                                                        conformance.AssociatedConsts
                                                        |> List.map (fun (name, value) ->
                                                            constContract value
                                                            |> Result.map (fun value ->
                                                                name, AssociatedConstContract value))

                                                    associatedTypes @ associatedRelations @ associatedConsts
                                                    |> collect
                                                    |> Result.bind (fun associated ->
                                                        conformance.MethodBindings
                                                        |> List.map (fun (contract, bound) ->
                                                            match
                                                                Map.tryFind contract functionKeys,
                                                                Map.tryFind bound functionKeys
                                                            with
                                                            | Some contract, Some bound ->
                                                                Ok(contract, bound)
                                                            | _ ->
                                                                Error(
                                                                    VerificationFailed
                                                                        "BKI224 unresolved conformance member identity"
                                                                ))
                                                        |> collect
                                                        |> Result.map (fun members ->
                                                            { ConformanceKey =
                                                                conformanceKeys[conformance.ConformanceId]
                                                              TargetTypeKey = target
                                                              InterfaceKey = interfaceKey
                                                              InterfaceArguments =
                                                                conformance.InterfaceArguments
                                                                |> List.map (fun typeId -> typeKeys[typeId])
                                                              AssociatedItems = associated
                                                              MemberBindings = members }))))
                                        |> collect
                                        |> Result.bind (fun conformances ->
                                            boundModule.TypeApplications
                                            |> List.map (fun application ->
                                                resolveType application.TypeId
                                                |> Result.bind (fun typeKey ->
                                                    resolveType application.TemplateTypeId
                                                    |> Result.bind (fun templateKey ->
                                                        application.Arguments
                                                        |> List.map resolveType
                                                        |> collect
                                                        |> Result.map (fun argumentKeys ->
                                                            { TypeKey = typeKey
                                                              TemplateKey = templateKey
                                                              ArgumentKeys = argumentKeys }))))
                                            |> collect
                                            |> Result.bind (fun typeApplications ->
                                                boundModule.FixedArrays
                                                |> List.map (fun array ->
                                                    resolveType array.TypeId
                                                    |> Result.bind (fun typeKey ->
                                                        resolveType array.ElementTypeId
                                                        |> Result.map (fun elementTypeKey ->
                                                            { TypeKey = typeKey
                                                              ElementTypeKey = elementTypeKey
                                                              Length = array.Length })))
                                                |> collect
                                                |> Result.map (fun fixedArrays ->
                                                    typeApplications, fixedArrays))
                                            |> Result.map (fun (typeApplications, fixedArrays) ->
                                                let expandedApplications = ResizeArray(typeApplications)
                                                let expandedFixedArrays = ResizeArray(fixedArrays)

                                                let applicationsByKey =
                                                    Dictionary<StableKey, TypeApplicationContract>(
                                                        typeApplications
                                                        |> Seq.map (fun application ->
                                                            KeyValuePair(application.TypeKey, application))
                                                    )

                                                let applicationsByShape =
                                                    Dictionary<StableKey * StableKey list, StableKey>(
                                                        typeApplications
                                                        |> Seq.map (fun application ->
                                                            KeyValuePair(
                                                                (application.TemplateKey,
                                                                 application.ArgumentKeys),
                                                                application.TypeKey
                                                            ))
                                                    )

                                                let fixedArraysByKey =
                                                    Dictionary<StableKey, FixedArrayContract>(
                                                        fixedArrays
                                                        |> Seq.map (fun array ->
                                                            KeyValuePair(array.TypeKey, array))
                                                    )

                                                let fixedArraysByShape =
                                                    Dictionary<StableKey * uint64, StableKey>(
                                                        fixedArrays
                                                        |> Seq.map (fun array ->
                                                            KeyValuePair(
                                                                (array.ElementTypeKey, array.Length),
                                                                array.TypeKey
                                                            ))
                                                    )

                                                let pendingApplications = Queue(typeApplications)

                                                let substituteApplication substitution root =
                                                    let resolved = Dictionary<StableKey, StableKey>()
                                                    let active = HashSet<StableKey>()
                                                    let pending = Stack<StableKey * bool>()
                                                    pending.Push(root, false)

                                                    let value key =
                                                        match resolved.TryGetValue key with
                                                        | true, replacement -> replacement
                                                        | false, _ -> key

                                                    while pending.Count > 0 do
                                                        let key, expanded = pending.Pop()

                                                        match Map.tryFind key substitution with
                                                        | Some replacement -> resolved[key] <- replacement
                                                        | None when resolved.ContainsKey key -> ()
                                                        | None when expanded ->
                                                            active.Remove key |> ignore

                                                            match
                                                                applicationsByKey.TryGetValue key,
                                                                fixedArraysByKey.TryGetValue key
                                                            with
                                                            | (false, _), (false, _) -> resolved[key] <- key
                                                            | (false, _), (true, array) ->
                                                                let element = value array.ElementTypeKey

                                                                match
                                                                    fixedArraysByShape.TryGetValue(
                                                                        (element, array.Length)
                                                                    )
                                                                with
                                                                | true, existing -> resolved[key] <- existing
                                                                | false, _ ->
                                                                    let typeKey =
                                                                        fixedArrayKey element array.Length

                                                                    let concrete =
                                                                        { TypeKey = typeKey
                                                                          ElementTypeKey = element
                                                                          Length = array.Length }

                                                                    fixedArraysByKey[typeKey] <- concrete

                                                                    fixedArraysByShape[(element, array.Length)] <-
                                                                        typeKey

                                                                    expandedFixedArrays.Add concrete
                                                                    resolved[key] <- typeKey
                                                            | (true, application), _ ->
                                                                let arguments =
                                                                    application.ArgumentKeys |> List.map value

                                                                match
                                                                    applicationsByShape.TryGetValue(
                                                                        (application.TemplateKey, arguments)
                                                                    )
                                                                with
                                                                | true, existing -> resolved[key] <- existing
                                                                | false, _ ->
                                                                    let typeKey =
                                                                        typeApplicationKey
                                                                            application.TemplateKey
                                                                            arguments

                                                                    let concrete =
                                                                        { TypeKey = typeKey
                                                                          TemplateKey =
                                                                            application.TemplateKey
                                                                          ArgumentKeys = arguments }

                                                                    applicationsByKey[typeKey] <- concrete

                                                                    applicationsByShape[(application.TemplateKey,
                                                                                         arguments)] <-
                                                                        typeKey

                                                                    expandedApplications.Add concrete
                                                                    pendingApplications.Enqueue concrete
                                                                    resolved[key] <- typeKey
                                                        | None when active.Add key ->
                                                            pending.Push(key, true)

                                                            match
                                                                applicationsByKey.TryGetValue key,
                                                                fixedArraysByKey.TryGetValue key
                                                            with
                                                            | (true, application), _ ->
                                                                application.ArgumentKeys
                                                                |> List.rev
                                                                |> List.iter (fun dependency ->
                                                                    pending.Push(dependency, false))
                                                            | (false, _), (true, array) ->
                                                                pending.Push(array.ElementTypeKey, false)
                                                            | _ -> ()
                                                        | None -> resolved[key] <- key

                                                    value root

                                                while pendingApplications.Count > 0 do
                                                    let application = pendingApplications.Dequeue()

                                                    typeDeclarations
                                                    |> List.tryFind (fun declaration ->
                                                        declaration.DeclarationKey = application.TemplateKey)
                                                    |> Option.iter (fun declaration ->
                                                        match declaration.Shape with
                                                        | TypeDeclaration shape when
                                                            shape.GenericParameters.Length = application.ArgumentKeys.Length
                                                            ->
                                                            let substitution =
                                                                List.zip
                                                                    (shape.GenericParameters |> List.map snd)
                                                                    application.ArgumentKeys
                                                                |> Map.ofList

                                                            [ yield! shape.Fields |> List.map _.TypeKey
                                                              yield!
                                                                  shape.Cases
                                                                  |> List.collect (fun case' ->
                                                                      case'.Fields |> List.map _.TypeKey) ]
                                                            |> List.iter (
                                                                substituteApplication substitution >> ignore
                                                            )
                                                        | _ -> ())

                                                let functionDeclarations =
                                                    functionDeclarations
                                                    |> List.map (fun declaration ->
                                                        match declaration.Shape with
                                                        | FunctionDeclaration shape ->
                                                            typeApplications
                                                            |> List.tryPick (fun application ->
                                                                let prefix =
                                                                    StableKey.value application.TypeKey
                                                                    + "/member/"

                                                                if
                                                                    (StableKey.value
                                                                        declaration.DeclarationKey)
                                                                        .StartsWith(
                                                                            prefix,
                                                                            StringComparison.Ordinal
                                                                        )
                                                                then
                                                                    typeDeclarations
                                                                    |> List.tryPick (fun template ->
                                                                        match template.Shape with
                                                                        | TypeDeclaration type' when
                                                                            template.DeclarationKey = application.TemplateKey
                                                                            && type'.GenericParameters.Length = application.ArgumentKeys.Length
                                                                            ->
                                                                            Some(
                                                                                List.zip
                                                                                    (type'.GenericParameters
                                                                                     |> List.map snd)
                                                                                    application.ArgumentKeys
                                                                                |> Map.ofList
                                                                            )
                                                                        | _ -> None)
                                                                else
                                                                    None)
                                                            |> Option.map (fun substitution ->
                                                                let replace =
                                                                    substituteApplication substitution

                                                                { declaration with
                                                                    Shape =
                                                                        FunctionDeclaration
                                                                            { shape with
                                                                                Parameters =
                                                                                    shape.Parameters
                                                                                    |> List.map
                                                                                        (fun parameter ->
                                                                                            { parameter with
                                                                                                TypeKey =
                                                                                                    replace
                                                                                                        parameter.TypeKey })
                                                                                ResultType =
                                                                                    replace shape.ResultType
                                                                                FailureType =
                                                                                    shape.FailureType
                                                                                    |> Option.map replace
                                                                                Constraints =
                                                                                    shape.Constraints
                                                                                    |> List.map
                                                                                        (fun constraint' ->
                                                                                            { constraint' with
                                                                                                SubjectTypeKey =
                                                                                                    replace
                                                                                                        constraint'.SubjectTypeKey
                                                                                                ArgumentTypeKeys =
                                                                                                    constraint'.ArgumentTypeKeys
                                                                                                    |> List.map
                                                                                                        replace }) } })
                                                            |> Option.defaultValue declaration
                                                        | _ -> declaration)

                                                let typeApplications =
                                                    expandedApplications
                                                    |> Seq.distinctBy _.TypeKey
                                                    |> Seq.toList

                                                let fixedArrays =
                                                    expandedFixedArrays
                                                    |> Seq.distinctBy _.TypeKey
                                                    |> Seq.toList

                                                let exportedKeys =
                                                    [ yield!
                                                          typeDefinitions
                                                          |> List.filter _.Exported
                                                          |> List.map (fun definition ->
                                                              typeKeys[definition.TypeId])
                                                      yield!
                                                          projectedFunctions
                                                          |> List.filter _.Exported
                                                          |> List.map (fun function' ->
                                                              functionKeys[function'.FunctionId])
                                                      yield!
                                                          boundModule.Interfaces
                                                          |> List.filter _.Exported
                                                          |> List.map (fun interface' ->
                                                              interfaceKeys[interface'.InterfaceId]) ]
                                                    |> Set.ofList

                                                let allDeclarations =
                                                    externalDeclarations
                                                    @ typeDeclarations
                                                    @ functionDeclarations
                                                    @ interfaceDeclarations

                                                let publicConformances =
                                                    conformances
                                                    |> List.filter (fun conformance ->
                                                        exportedKeys.Contains conformance.TargetTypeKey
                                                        && exportedKeys.Contains conformance.InterfaceKey)

                                                let publicKeys =
                                                    publicConformances
                                                    |> List.collect _.MemberBindings
                                                    |> List.map snd
                                                    |> Set.ofList
                                                    |> Set.union exportedKeys

                                                let nodeReferences nodes =
                                                    let rec node (value: GenericHirNode) =
                                                        value.NodeTypeKey :: value.Keys
                                                        @ (value.Children |> List.collect node)

                                                    nodes |> List.collect node

                                                let declarationReferences declaration =
                                                    match declaration.Shape with
                                                    | TypeDeclaration shape ->
                                                        (match shape.Kind with
                                                         | OpaqueContract key -> [ key ]
                                                         | _ -> [])
                                                        @ (shape.GenericParameters |> List.map snd)
                                                        @ (shape.Fields |> List.map _.TypeKey)
                                                        @ (shape.Cases
                                                           |> List.collect (fun case' ->
                                                               case'.Fields |> List.map _.TypeKey))
                                                    | FunctionDeclaration shape ->
                                                        shape.ResultType
                                                        :: (shape.FailureType |> Option.toList)
                                                        @ (shape.GenericParameters |> List.map snd)
                                                        @ (shape.Constraints
                                                           |> List.collect (fun constraint' ->
                                                               constraint'.SubjectTypeKey
                                                               :: constraint'.InterfaceKey
                                                               :: constraint'.ArgumentTypeKeys))
                                                        @ (shape.Parameters |> List.map _.TypeKey)
                                                        @ (shape.TakeFailureDispositions
                                                           |> List.collect (fun (_, dispositions) ->
                                                               dispositions
                                                               |> List.choose (function
                                                                   | ReturnedContract -> None
                                                                   | TransferredContract key
                                                                   | DischargedContract key
                                                                   | CommittedContract key -> Some key)))
                                                    | InterfaceDeclaration shape ->
                                                        shape.SelfTypeKey
                                                        :: (shape.GenericParameters |> List.map snd)
                                                        @ (shape.Constraints
                                                           |> List.collect (fun constraint' ->
                                                               constraint'.SubjectTypeKey
                                                               :: constraint'.InterfaceKey
                                                               :: constraint'.ArgumentTypeKeys))
                                                        @ (shape.AssociatedTypes
                                                           |> List.collect (fun (_, key, value) ->
                                                               key :: Option.toList value))
                                                        @ (shape.AssociatedConsts
                                                           |> List.map (fun (_, key, _) -> key))
                                                        @ (shape.Methods
                                                           |> List.collect (fun method' ->
                                                               method'.MemberKey
                                                               :: method'.ResultType
                                                               :: (method'.FailureType |> Option.toList)
                                                               @ (method'.GenericParameters |> List.map snd)
                                                               @ (method'.Parameters |> List.map _.TypeKey)))

                                                let publicTypeReferences = HashSet<StableKey>(publicKeys)

                                                allDeclarations
                                                |> List.filter (fun declaration ->
                                                    publicKeys.Contains declaration.DeclarationKey)
                                                |> List.collect declarationReferences
                                                |> List.iter (publicTypeReferences.Add >> ignore)

                                                let mutable publicTypesChanged = true

                                                while publicTypesChanged do
                                                    publicTypesChanged <- false

                                                    for application in typeApplications do
                                                        if
                                                            publicTypeReferences.Contains application.TypeKey
                                                        then
                                                            for key in
                                                                application.TemplateKey
                                                                :: application.ArgumentKeys do
                                                                publicTypesChanged <-
                                                                    publicTypeReferences.Add key
                                                                    || publicTypesChanged

                                                            typeDeclarations
                                                            |> List.tryFind (fun declaration ->
                                                                declaration.DeclarationKey = application.TemplateKey)
                                                            |> Option.iter (fun declaration ->
                                                                match declaration.Shape with
                                                                | TypeDeclaration shape when
                                                                    shape.GenericParameters.Length = application.ArgumentKeys.Length
                                                                    ->
                                                                    let substitution =
                                                                        List.zip
                                                                            (shape.GenericParameters
                                                                             |> List.map snd)
                                                                            application.ArgumentKeys
                                                                        |> Map.ofList

                                                                    [ yield!
                                                                          shape.Fields |> List.map _.TypeKey
                                                                      yield!
                                                                          shape.Cases
                                                                          |> List.collect (fun case' ->
                                                                              case'.Fields
                                                                              |> List.map _.TypeKey) ]
                                                                    |> List.iter (fun key ->
                                                                        publicTypesChanged <-
                                                                            publicTypeReferences.Add(
                                                                                substituteApplication
                                                                                    substitution
                                                                                    key
                                                                            )
                                                                            || publicTypesChanged)
                                                                | _ -> ())

                                                    for array in fixedArrays do
                                                        if publicTypeReferences.Contains array.TypeKey then
                                                            publicTypesChanged <-
                                                                publicTypeReferences.Add array.ElementTypeKey
                                                                || publicTypesChanged

                                                    for declaration in allDeclarations do
                                                        if
                                                            publicTypeReferences.Contains
                                                                declaration.DeclarationKey
                                                        then
                                                            for key in declarationReferences declaration do
                                                                publicTypesChanged <-
                                                                    publicTypeReferences.Add key
                                                                    || publicTypesChanged

                                                let publicTypeApplications =
                                                    typeApplications
                                                    |> List.filter (fun application ->
                                                        publicTypeReferences.Contains application.TypeKey)

                                                let publicTypeApplicationKeys =
                                                    publicTypeApplications |> List.map _.TypeKey |> Set.ofList

                                                let publicFixedArrays =
                                                    fixedArrays
                                                    |> List.filter (fun array ->
                                                        publicTypeReferences.Contains array.TypeKey)

                                                let publicFixedArrayKeys =
                                                    publicFixedArrays |> List.map _.TypeKey |> Set.ofList

                                                let closeCapsule capsule =
                                                    let references =
                                                        HashSet<StableKey>(capsule.PrivateClosure)

                                                    for definition in capsule.Definitions do
                                                        references.Add definition.DefinitionKey |> ignore

                                                        definition.GenericParameters
                                                        |> List.iter (references.Add >> ignore)

                                                        definition.Parameters
                                                        |> List.iter (fun parameter ->
                                                            references.Add parameter.TypeKey |> ignore)

                                                        references.Add definition.ResultType |> ignore

                                                        definition.FailureType
                                                        |> Option.iter (references.Add >> ignore)

                                                        definition.TakeFailureDispositions
                                                        |> List.collect (fun (_, dispositions) ->
                                                            dispositions
                                                            |> List.choose (function
                                                                | ReturnedContract -> None
                                                                | TransferredContract key
                                                                | DischargedContract key
                                                                | CommittedContract key -> Some key))
                                                        |> List.iter (references.Add >> ignore)

                                                        for constraint' in definition.Constraints do
                                                            references.Add constraint'.SubjectTypeKey
                                                            |> ignore

                                                            references.Add constraint'.InterfaceKey |> ignore

                                                            constraint'.ArgumentTypeKeys
                                                            |> List.iter (references.Add >> ignore)

                                                        nodeReferences definition.Body
                                                        |> List.iter (references.Add >> ignore)

                                                    for application in capsule.Applications do
                                                        references.Add application.ApplicationKey |> ignore
                                                        references.Add application.TemplateKey |> ignore

                                                        application.ArgumentKeys
                                                        |> List.iter (references.Add >> ignore)

                                                    let mutable changed = true

                                                    while changed do
                                                        changed <- false

                                                        for application in typeApplications do
                                                            if references.Contains application.TypeKey then
                                                                for key in
                                                                    application.TemplateKey
                                                                    :: application.ArgumentKeys do
                                                                    changed <- references.Add key || changed

                                                        for array in fixedArrays do
                                                            if references.Contains array.TypeKey then
                                                                changed <-
                                                                    references.Add array.ElementTypeKey
                                                                    || changed

                                                        for declaration in allDeclarations do
                                                            if
                                                                references.Contains declaration.DeclarationKey
                                                            then
                                                                for key in declarationReferences declaration do
                                                                    changed <- references.Add key || changed

                                                        for conformance in conformances do
                                                            if
                                                                references.Contains conformance.ConformanceKey
                                                                || ((references.Contains
                                                                         conformance.TargetTypeKey
                                                                     || publicKeys.Contains
                                                                         conformance.TargetTypeKey)
                                                                    && references.Contains
                                                                        conformance.InterfaceKey)
                                                            then
                                                                changed <-
                                                                    references.Add conformance.ConformanceKey
                                                                    || changed

                                                                changed <-
                                                                    references.Add conformance.TargetTypeKey
                                                                    || changed

                                                                changed <-
                                                                    references.Add conformance.InterfaceKey
                                                                    || changed

                                                                conformance.InterfaceArguments
                                                                |> List.iter (fun key ->
                                                                    changed <- references.Add key || changed)

                                                                conformance.AssociatedItems
                                                                |> List.iter (fun (_, item) ->
                                                                    match item with
                                                                    | AssociatedTypeContract key ->
                                                                        changed <-
                                                                            references.Add key || changed
                                                                    | AssociatedRelationContract _
                                                                    | AssociatedConstContract _ -> ())

                                                                conformance.MemberBindings
                                                                |> List.iter (fun (contract, bound) ->
                                                                    changed <-
                                                                        references.Add contract || changed

                                                                    changed <-
                                                                        references.Add bound || changed)

                                                    let privateDeclarations =
                                                        let definitionKeys =
                                                            capsule.Definitions
                                                            |> List.map _.DefinitionKey
                                                            |> Set.ofList

                                                        allDeclarations
                                                        |> List.filter (fun declaration ->
                                                            not (
                                                                publicKeys.Contains
                                                                    declaration.DeclarationKey
                                                            )
                                                            && not (
                                                                definitionKeys.Contains
                                                                    declaration.DeclarationKey
                                                            )
                                                            && references.Contains declaration.DeclarationKey)

                                                    let privateTypeApplications =
                                                        typeApplications
                                                        |> List.filter (fun application ->
                                                            references.Contains application.TypeKey
                                                            && not (
                                                                publicTypeApplicationKeys.Contains
                                                                    application.TypeKey
                                                            ))

                                                    let privateFixedArrays =
                                                        fixedArrays
                                                        |> List.filter (fun array ->
                                                            references.Contains array.TypeKey
                                                            && not (
                                                                publicFixedArrayKeys.Contains array.TypeKey
                                                            ))

                                                    let privateConformances =
                                                        conformances
                                                        |> List.filter (fun conformance ->
                                                            references.Contains conformance.ConformanceKey
                                                            && not (
                                                                publicKeys.Contains conformance.TargetTypeKey
                                                                && publicKeys.Contains
                                                                    conformance.InterfaceKey
                                                            ))

                                                    let value =
                                                        let privateClosure =
                                                            [ yield!
                                                                  privateDeclarations
                                                                  |> List.map _.DeclarationKey
                                                              yield!
                                                                  privateTypeApplications
                                                                  |> List.map _.TypeKey
                                                              yield! privateFixedArrays |> List.map _.TypeKey
                                                              yield!
                                                                  privateConformances
                                                                  |> List.map _.ConformanceKey
                                                              yield!
                                                                  capsule.Definitions
                                                                  |> List.choose (fun definition' ->
                                                                      if
                                                                          definition'.DefinitionKey = capsule.DefinitionKey
                                                                      then
                                                                          None
                                                                      else
                                                                          Some definition'.DefinitionKey)
                                                              yield!
                                                                  capsule.Applications
                                                                  |> List.map _.ApplicationKey ]
                                                            |> List.distinct
                                                            |> List.sort

                                                        let privateRelationInputs =
                                                            privateConformances
                                                            |> List.collect (fun conformance ->
                                                                conformance.AssociatedItems
                                                                |> List.choose (function
                                                                    | _, AssociatedRelationContract hash ->
                                                                        Some hash
                                                                    | _ -> None))

                                                        { capsule with
                                                            PrivateClosure = privateClosure
                                                            RelationInputs =
                                                                capsule.RelationInputs @ privateRelationInputs
                                                                |> List.distinct
                                                                |> List.sort
                                                            PrivateDeclarations = privateDeclarations
                                                            PrivateTypeApplications = privateTypeApplications
                                                            PrivateFixedArrays = privateFixedArrays
                                                            PrivateConformances = privateConformances }

                                                    { value with
                                                        Hash = encodeGeneric value |> ContentHash.ofBytes }

                                                let generics =
                                                    genericCapsules
                                                    |> Map.values
                                                    |> Seq.map closeCapsule
                                                    |> Seq.toList

                                                let genericHashes =
                                                    generics
                                                    |> List.map (fun capsule ->
                                                        capsule.DefinitionKey, capsule.Hash)
                                                    |> Map.ofList

                                                let publicDeclarations =
                                                    let localTypeKeys =
                                                        typeDeclarations
                                                        |> List.map _.DeclarationKey
                                                        |> Set.ofList

                                                    allDeclarations
                                                    |> List.filter (fun declaration ->
                                                        publicKeys.Contains declaration.DeclarationKey
                                                        || (localTypeKeys.Contains declaration.DeclarationKey
                                                            && publicTypeReferences.Contains
                                                                declaration.DeclarationKey))
                                                    |> List.map (fun declaration ->
                                                        match
                                                            Map.tryFind
                                                                declaration.DeclarationKey
                                                                genericHashes
                                                        with
                                                        | Some hash ->
                                                            { declaration with
                                                                GenericCapsule = Some hash }
                                                        | None -> declaration)

                                                { Package = package
                                                  Cohort = cohort
                                                  Declarations = publicDeclarations
                                                  TypeApplications = publicTypeApplications
                                                  FixedArrays = publicFixedArrays
                                                  Conformances = publicConformances
                                                  Relations = relationSummaries.Values |> Seq.toList
                                                  Generics = generics
                                                  Targets = targets
                                                  Tooling = tooling
                                                  Native = native }))))))))))

    let projectModuleWithClosure
        externalDeclarations
        package
        cohort
        builtins
        (boundModule: BoundModule)
        (verified: VerifiedHir)
        targets
        tooling
        native
        =
        let hir: HirProgram = Hir.value verified
        let panicFunctions, trapFunctions = Hir.exitFacts verified

        let projectionEntry =
            boundModule.Functions
            |> List.tryHead
            |> Option.orElseWith (fun () -> boundModule.FunctionTemplates |> List.tryHead |> Option.map _.Function)

        let reproduced =
            projectionEntry
            |> Option.map (fun entry -> Hir.lower { Module = boundModule; Main = entry } |> Hir.verifyLibrary builtins)

        match reproduced with
        | None -> Error(VerificationFailed "BKI222 projection requires a verified semantic body")
        | Some(Error problem) -> Error(VerificationFailed problem)
        | Some(Ok reproduced) when Hir.value reproduced <> hir ->
            Error(VerificationFailed "BKI221 projection input does not match verified HIR")
        | Some(Ok _) ->
            let bodyRelations =
                (hir.Bodies |> List.map (fun (body: HirBody) -> body.FunctionId, body.Relations))
                @ (hir.FunctionTemplates
                   |> List.map (fun (template: HirFunctionTemplate) ->
                       template.Body.FunctionId, template.Body.Relations))
                |> Map.ofList

            let interfaces =
                hir.Interfaces |> List.map (fun value -> value.InterfaceId, value) |> Map.ofList

            let conformances =
                hir.Conformances
                |> List.map (fun value -> value.ConformanceId, value)
                |> Map.ofList

            let normalizeFunction (function': BoundFunction) =
                { function' with
                    Relations = bodyRelations[function'.FunctionId] }

            let normalized =
                { boundModule with
                    Functions = boundModule.Functions |> List.map normalizeFunction
                    FunctionTemplates =
                        boundModule.FunctionTemplates
                        |> List.map (fun template ->
                            { template with
                                Function = normalizeFunction template.Function })
                    Interfaces =
                        boundModule.Interfaces
                        |> List.map (fun interface' ->
                            let verifiedInterface = interfaces[interface'.InterfaceId]

                            let methods =
                                verifiedInterface.Methods
                                |> List.map (fun method' -> method'.FunctionId, method')
                                |> Map.ofList

                            { interface' with
                                AssociatedRelations = verifiedInterface.AssociatedRelations
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        let verifiedMethod = methods[method'.FunctionId]

                                        { method' with
                                            Relations = verifiedMethod.Relations
                                            RelationApplications = verifiedMethod.RelationApplications }) })
                    Conformances =
                        boundModule.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedRelations = conformances[conformance.ConformanceId].AssociatedRelations }) }

            projectBoundModule
                package
                cohort
                builtins
                externalDeclarations
                panicFunctions
                trapFunctions
                hir
                normalized
                targets
                tooling
                native

    let projectModule package cohort builtins boundModule verified targets tooling native =
        projectModuleWithClosure [] package cohort builtins boundModule verified targets tooling native

    let emit (trustKey: byte array) (path: string) (input: ProjectionInput) =
        let semanticIndex =
            verifySemanticIndex
                (fun hash -> input.Relations |> List.exists (fun relation -> relation.Hash = hash))
                (fun hash -> input.Generics |> List.exists (fun generic -> generic.Hash = hash))
                Set.empty
                input.Declarations
                input.TypeApplications
                input.FixedArrays
                input.Conformances

        let realizedArrays =
            realizedFixedArrayKeys input.Declarations input.TypeApplications input.FixedArrays

        let targetTypes =
            (input.Declarations
             |> List.choose (fun declaration ->
                 match declaration.Shape with
                 | TypeDeclaration { Kind = OpaqueContract _ } -> None
                 | TypeDeclaration _ -> Some declaration.DeclarationKey
                 | _ -> None))
            @ (input.TypeApplications |> List.map _.TypeKey)
            @ (input.FixedArrays
               |> List.choose (fun array ->
                   if realizedArrays.Contains array.TypeKey then
                       Some array.TypeKey
                   else
                       None))
            |> Set.ofList

        let invalidTargetCoverage =
            input.Targets
            |> List.exists (fun target ->
                target.Layouts |> List.map fst |> Set.ofList <> targetTypes
                || not (
                    validFixedArrayLayouts
                        (input.FixedArrays
                         |> List.filter (fun array -> realizedArrays.Contains array.TypeKey))
                        target
                ))

        if isNull trustKey || trustKey.Length < 32 then
            Error(AuthenticationFailed "BKI401 trust key must contain at least 32 bytes")
        elif Result.isError semanticIndex then
            semanticIndex |> Result.map (fun () -> ContentHash.ofString "")
        elif invalidTargetCoverage then
            Error(VerificationFailed "BKI218 target layout coverage differs from the public ABI type set")
        elif
            input.Relations
            |> List.exists (fun value -> ContentHash.ofBytes (encodeRelation value) <> value.Hash)
            || input.Generics
               |> List.exists (fun value -> ContentHash.ofBytes (encodeGeneric value) <> value.Hash)
            || input.Targets
               |> List.exists (fun value ->
                   ContentHash.ofBytes (encodeTarget value) <> value.Hash
                   || not (validTriple value.Triple)
                   || (value.PointerBits <> 32 && value.PointerBits <> 64)
                   || value.Layouts |> List.exists (snd >> validLayout >> not))
            || input.Tooling
               |> Option.exists (fun value -> ContentHash.ofBytes (encodeTooling value) <> value.Hash)
            || input.Native
               |> Option.exists (fun value -> ContentHash.ofBytes (encodeNative value) <> value.Hash)
        then
            Error(VerificationFailed "BKI206 companion identity does not match canonical content")
        else
            let declarations = encodeDeclarations input.Declarations
            let typeApplications = encodeTypeApplications input.TypeApplications
            let fixedArrays = encodeFixedArrays input.FixedArrays
            let conformances = encodeConformances input.Conformances

            let payloads =
                [ yield "declarations", declarations
                  yield "type-applications", typeApplications
                  yield "fixed-arrays", fixedArrays
                  yield "conformances", conformances

                  for relation in input.Relations do
                      yield $"relations/{ContentHash.value relation.Hash}", encodeRelation relation

                  for capsule in input.Generics do
                      yield $"generics/{ContentHash.value capsule.Hash}", encodeGeneric capsule

                  for target in input.Targets do
                      yield $"targets/{target.Triple}/{ContentHash.value target.Hash}", encodeTarget target

                  match input.Tooling with
                  | Some tooling -> yield $"tooling/{ContentHash.value tooling.Hash}", encodeTooling tooling
                  | None -> ()

                  match input.Native with
                  | Some native -> yield $"native/{ContentHash.value native.Hash}", encodeNative native
                  | None -> () ]

            let references =
                payloads
                |> List.map (fun (name, bytes) -> name, ContentHash.ofBytes bytes)
                |> List.sortBy fst

            let publicRelationHashes =
                (input.Declarations |> List.collect _.Relations)
                @ (input.Conformances
                   |> List.collect (fun conformance ->
                       conformance.AssociatedItems
                       |> List.choose (function
                           | _, AssociatedRelationContract hash -> Some hash
                           | _, (AssociatedTypeContract _ | AssociatedConstContract _) -> None)))

            let publicContract =
                publicContractHash
                    input.Declarations
                    input.TypeApplications
                    input.FixedArrays
                    conformances
                    publicRelationHashes

            let manifest =
                encodeManifest trustKey input.Package input.Cohort publicContract references

            writeArchive path (("manifest", manifest) :: payloads)
            |> Result.map (fun () -> publicContract)

    let openBundle (path: string) =
        try
            let info = FileInfo path

            if not info.Exists then
                Error(Malformed $"BKI126 bundle does not exist: {path}")
            elif info.Length > maxArchiveBytes then
                Error(Malformed "BKI127 bundle exceeds size limit")
            else
                use stream =
                    new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)

                if readExact stream magic.Length <> magic then
                    Error(Malformed "BKI128 invalid bundle magic")
                else
                    let count = BinaryPrimitives.ReadInt32LittleEndian(readExact stream 4)

                    if count < 1 || count > maxSections then
                        Error(Malformed "BKI129 invalid section count")
                    else
                        let entries = ResizeArray<SectionEntry>()

                        for _ in 1..count do
                            let nameLength = int (BinaryPrimitives.ReadUInt16LittleEndian(readExact stream 2))

                            if nameLength < 1 || nameLength > 240 then
                                raise (InvalidDataException "BKI130 invalid section name length")

                            let name = utf8.GetString(readExact stream nameLength)
                            let offset = BinaryPrimitives.ReadInt64LittleEndian(readExact stream 8)
                            let length = BinaryPrimitives.ReadInt32LittleEndian(readExact stream 4)
                            let hashText = utf8.GetString(readExact stream 64)

                            match contentHash hashText with
                            | Error _ -> raise (InvalidDataException "BKI131 invalid directory hash")
                            | Ok hash ->
                                entries.Add
                                    { Name = name
                                      Offset = offset
                                      Length = length
                                      Hash = hash }

                        let payloadStart = stream.Position
                        let ordered = entries |> Seq.toList

                        if
                            ordered |> List.map _.Name
                            <> (ordered
                                |> List.map _.Name
                                |> List.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right)))
                            || ordered |> List.distinctBy _.Name |> List.length <> ordered.Length
                            || ordered
                               |> List.exists (fun entry ->
                                   not (validateSectionName entry.Name)
                                   || entry.Length < 0
                                   || entry.Length > maxSectionBytes)
                        then
                            Error(Malformed "BKI132 noncanonical or invalid directory")
                        else
                            let mutable expectedOffset = payloadStart
                            let mutable valid = true

                            for entry in ordered do
                                valid <- valid && entry.Offset = expectedOffset
                                expectedOffset <- expectedOffset + int64 entry.Length

                            if not valid || expectedOffset <> info.Length then
                                Error(Malformed "BKI133 overlapping, gapped, or truncated sections")
                            else
                                let parsed =
                                    { ArchivePath = info.FullName
                                      Entries = ordered |> List.map (fun entry -> entry.Name, entry) |> Map.ofList
                                      Manifest = Unchecked.defaultof<_>
                                      Loaded = HashSet<string>(StringComparer.Ordinal) }

                                loadSection parsed "manifest"
                                |> Result.bind decodeManifest
                                |> Result.bind (fun manifest ->
                                    let directoryRefs =
                                        ordered
                                        |> List.filter (fun entry -> entry.Name <> "manifest")
                                        |> List.map (fun entry -> entry.Name, entry.Hash)

                                    if manifest.Sections <> directoryRefs then
                                        Error(HashMismatch "BKI302 manifest/directory references differ")
                                    else
                                        Ok { parsed with Manifest = manifest })
        with
        | :? DecoderFallbackException -> Error(Malformed "BKI104 invalid UTF-8")
        | :? EndOfStreamException -> Error(Malformed "BKI134 truncated bundle")
        | :? InvalidDataException as problem -> Error(Malformed problem.Message)
        | :? IOException as problem -> Error(Malformed $"BKI125 {problem.Message}")

    let authenticate
        (trustKey: byte array)
        (expectedPackage: StableKey)
        (expectedCohort: string)
        (parsed: ParsedBundle)
        =
        if isNull trustKey || trustKey.Length < 32 then
            Error(AuthenticationFailed "BKI401 trust key must contain at least 32 bytes")
        elif parsed.Manifest.Package <> expectedPackage then
            Error(AuthenticationFailed "BKI402 package identity mismatch")
        elif parsed.Manifest.Cohort <> expectedCohort then
            Error(WrongCohort $"BKI403 expected cohort '{expectedCohort}'")
        else
            let unsigned =
                manifestUnsigned
                    parsed.Manifest.Package
                    parsed.Manifest.Cohort
                    parsed.Manifest.PublicContract
                    parsed.Manifest.Sections

            let expected = receipt trustKey unsigned

            if
                not (
                    CryptographicOperations.FixedTimeEquals(
                        utf8.GetBytes expected,
                        utf8.GetBytes parsed.Manifest.Receipt
                    )
                )
            then
                Error(AuthenticationFailed "BKI404 receipt authentication failed")
            else
                Ok(AuthenticatedBundle parsed)

    let verify (AuthenticatedBundle parsed) =
        loadSection parsed "declarations"
        |> Result.bind decodeDeclarations
        |> Result.bind (fun declarations ->
            loadSection parsed "type-applications"
            |> Result.bind decodeTypeApplications
            |> Result.bind (fun typeApplications ->
                loadSection parsed "fixed-arrays"
                |> Result.bind decodeFixedArrays
                |> Result.bind (fun fixedArrays ->
                    loadSection parsed "conformances"
                    |> Result.bind decodeConformances
                    |> Result.bind (fun conformances ->
                        let duplicateKeys values =
                            values |> List.countBy id |> List.exists (snd >> (<) 1)

                        let declarationKeys = declarations |> List.map _.DeclarationKey
                        let conformanceKeys = conformances |> List.map _.ConformanceKey

                        if duplicateKeys declarationKeys || duplicateKeys conformanceKeys then
                            Error(VerificationFailed "BKI203 duplicate semantic identity")
                        else
                            verifySemanticIndex
                                (fun hash -> parsed.Entries.ContainsKey $"relations/{ContentHash.value hash}")
                                (fun hash -> parsed.Entries.ContainsKey $"generics/{ContentHash.value hash}")
                                Set.empty
                                declarations
                                typeApplications
                                fixedArrays
                                conformances
                            |> Result.bind (fun () ->
                                let relationReferences =
                                    (declarations |> List.collect _.Relations)
                                    @ (conformances
                                       |> List.collect (fun conformance ->
                                           conformance.AssociatedItems
                                           |> List.choose (function
                                               | _, AssociatedRelationContract hash -> Some hash
                                               | _, (AssociatedTypeContract _ | AssociatedConstContract _) -> None)))

                                let missingRelation =
                                    relationReferences
                                    |> List.distinct
                                    |> List.tryFind (fun relationHash ->
                                        not (
                                            parsed.Entries.ContainsKey
                                                $"relations/{ContentHash.value relationHash}"
                                        ))

                                let actualPublicContract =
                                    publicContractHash
                                        declarations
                                        typeApplications
                                        fixedArrays
                                        (encodeConformances conformances)
                                        relationReferences

                                match missingRelation with
                                | Some relation -> Error(MissingSection $"relations/{ContentHash.value relation}")
                                | None when actualPublicContract <> parsed.Manifest.PublicContract ->
                                    Error(HashMismatch "BKI308 public contract identity mismatch")
                                | None ->
                                    Ok
                                        { Parsed = parsed
                                          Manifest = parsed.Manifest
                                          Declarations = declarations
                                          TypeApplications = typeApplications
                                          FixedArrays = fixedArrays
                                          Conformances = conformances })))))

    let declarations (verified: VerifiedBundle) = verified.Declarations
    let typeApplications (verified: VerifiedBundle) = verified.TypeApplications
    let fixedArrays (verified: VerifiedBundle) = verified.FixedArrays
    let conformances (verified: VerifiedBundle) = verified.Conformances
    let publicContract (verified: VerifiedBundle) = verified.Manifest.PublicContract

    let loadedSections (verified: VerifiedBundle) =
        verified.Parsed.Loaded |> Seq.sort |> Seq.toList

    let targetHashes (verified: VerifiedBundle) =
        verified.Parsed.Entries
        |> Map.keys
        |> Seq.choose (fun name ->
            if name.StartsWith("targets/", StringComparison.Ordinal) then
                let index = name.LastIndexOf('/')
                ContentHash.tryParse (name.Substring(index + 1))
            else
                None)
        |> Seq.toList

    let findDeclaration (key: StableKey) (verified: VerifiedBundle) =
        verified.Declarations |> List.tryFind (fun value -> value.DeclarationKey = key)

    let loadRelation (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"relations/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind decodeRelation
        |> Result.bind (fun descriptor ->
            let actual =
                encodeRelation { Hash = hash; Descriptor = descriptor } |> ContentHash.ofBytes

            if actual <> hash then
                Error(HashMismatch $"BKI303 relation identity mismatch for '{name}'")
            else
                Ok { Hash = hash; Descriptor = descriptor })

    let loadGeneric (hash: ContentHash) (expectedCohort: string) (verified: VerifiedBundle) =
        let name = $"generics/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI304 generic capsule identity mismatch for '{name}'")
            else
                decodeGeneric hash bytes)
        |> Result.bind (fun capsule ->
            let rec nodes values =
                values |> List.collect (fun value -> value :: nodes value.Children)

            let nestedKey prefix category name =
                StableKey.create $"{StableKey.value prefix}/{category}/{name}"
                |> Result.toOption

            let declarationKeys (declaration: DeclarationContract) =
                let nested =
                    match declaration.Shape with
                    | TypeDeclaration shape ->
                        [ yield! shape.GenericParameters |> List.map snd
                          for field in shape.Fields do
                              yield! nestedKey declaration.DeclarationKey "field" field.Name |> Option.toList
                          for case' in shape.Cases do
                              match nestedKey declaration.DeclarationKey "case" case'.Name with
                              | None -> ()
                              | Some caseKey ->
                                  yield caseKey

                                  for field in case'.Fields do
                                      yield! nestedKey caseKey "field" field.Name |> Option.toList ]
                    | InterfaceDeclaration shape ->
                        shape.SelfTypeKey :: (shape.GenericParameters |> List.map snd)
                        @ (shape.AssociatedTypes |> List.map (fun (_, key, _) -> key))
                        @ (shape.Methods
                           |> List.collect (fun method' ->
                               method'.MemberKey :: (method'.GenericParameters |> List.map snd)))
                    | FunctionDeclaration shape -> shape.GenericParameters |> List.map snd

                declaration.DeclarationKey :: nested

            let declarationReferences (declaration: DeclarationContract) =
                declaration.Relations |> ignore

                match declaration.Shape with
                | TypeDeclaration shape ->
                    (match shape.Kind with
                     | OpaqueContract key -> [ key ]
                     | _ -> [])
                    @ (shape.Fields |> List.map _.TypeKey)
                    @ (shape.Cases |> List.collect (fun case' -> case'.Fields |> List.map _.TypeKey))
                | FunctionDeclaration shape ->
                    shape.ResultType :: (shape.FailureType |> Option.toList)
                    @ (shape.GenericParameters |> List.map snd)
                    @ (shape.Constraints
                       |> List.collect (fun constraint' ->
                           constraint'.SubjectTypeKey
                           :: constraint'.InterfaceKey
                           :: constraint'.ArgumentTypeKeys))
                    @ (shape.Parameters |> List.map _.TypeKey)
                    @ (shape.TakeFailureDispositions
                       |> List.collect (fun (_, dispositions) ->
                           dispositions
                           |> List.choose (function
                               | ReturnedContract -> None
                               | TransferredContract key
                               | DischargedContract key
                               | CommittedContract key -> Some key)))
                | InterfaceDeclaration shape ->
                    shape.SelfTypeKey
                    :: (shape.Constraints
                        |> List.collect (fun constraint' ->
                            constraint'.SubjectTypeKey
                            :: constraint'.InterfaceKey
                            :: constraint'.ArgumentTypeKeys))
                    @ (shape.AssociatedTypes
                       |> List.collect (fun (_, key, value) -> key :: Option.toList value))
                    @ (shape.AssociatedConsts |> List.map (fun (_, key, _) -> key))
                    @ (shape.Methods
                       |> List.collect (fun method' ->
                           method'.ResultType :: (method'.FailureType |> Option.toList)
                           @ (method'.Parameters |> List.map _.TypeKey)))

            let allDeclarations = verified.Declarations @ capsule.PrivateDeclarations

            let allTypeApplications =
                (verified.TypeApplications @ capsule.PrivateTypeApplications)

            let allFixedArrays = verified.FixedArrays @ capsule.PrivateFixedArrays

            let allConformances = (verified.Conformances @ capsule.PrivateConformances)

            let duplicate key values =
                values |> List.countBy key |> List.exists (fun (_, count) -> count <> 1)

            let publicDeclarationKeys =
                verified.Declarations |> List.collect declarationKeys |> Set.ofList

            let publicSemanticKeys =
                Set.unionMany
                    [ publicDeclarationKeys
                      verified.TypeApplications |> List.map _.TypeKey |> Set.ofList
                      verified.FixedArrays |> List.map _.TypeKey |> Set.ofList
                      verified.Conformances |> List.map _.ConformanceKey |> Set.ofList ]

            let privateDeclarationKeys =
                capsule.PrivateDeclarations |> List.collect declarationKeys |> Set.ofList

            let definitionKeys = capsule.Definitions |> List.map _.DefinitionKey |> Set.ofList

            let applicationKeys =
                capsule.Applications |> List.map _.ApplicationKey |> Set.ofList

            let invalidIdentity =
                duplicate (fun (value: GenericDefinition) -> value.DefinitionKey) capsule.Definitions
                || duplicate (fun (value: GenericFunctionApplication) -> value.ApplicationKey) capsule.Applications
                || duplicate (fun (value: DeclarationContract) -> value.DeclarationKey) capsule.PrivateDeclarations
                || duplicate (fun (value: TypeApplicationContract) -> value.TypeKey) capsule.PrivateTypeApplications
                || duplicate (fun (value: FixedArrayContract) -> value.TypeKey) capsule.PrivateFixedArrays
                || duplicate (fun (value: ConformanceContract) -> value.ConformanceKey) capsule.PrivateConformances
                || not (Set.intersect publicSemanticKeys privateDeclarationKeys).IsEmpty
                || capsule.PrivateTypeApplications
                   |> List.exists (fun application ->
                       publicSemanticKeys.Contains application.TypeKey
                       || privateDeclarationKeys.Contains application.TypeKey)
                || capsule.PrivateFixedArrays
                   |> List.exists (fun array ->
                       publicSemanticKeys.Contains array.TypeKey
                       || privateDeclarationKeys.Contains array.TypeKey)
                || capsule.PrivateConformances
                   |> List.exists (fun conformance ->
                       publicSemanticKeys.Contains conformance.ConformanceKey
                       || privateDeclarationKeys.Contains conformance.ConformanceKey)
                || not (Set.intersect definitionKeys applicationKeys).IsEmpty
                || capsule.Definitions
                   |> List.exists (fun definition ->
                       privateDeclarationKeys.Contains definition.DefinitionKey
                       || (publicDeclarationKeys.Contains definition.DefinitionKey
                           && definition.DefinitionKey <> capsule.DefinitionKey))

            let referenced =
                (capsule.Definitions
                 |> List.collect (fun definition ->
                     definition.DefinitionKey :: definition.GenericParameters
                     @ (definition.Parameters |> List.map _.TypeKey)
                     @ [ definition.ResultType ]
                     @ (definition.FailureType |> Option.toList)
                     @ (definition.Constraints
                        |> List.collect (fun constraint' ->
                            constraint'.SubjectTypeKey
                            :: constraint'.InterfaceKey
                            :: constraint'.ArgumentTypeKeys))
                     @ (definition.TakeFailureDispositions
                        |> List.collect (fun (_, dispositions) ->
                            dispositions
                            |> List.choose (function
                                | ReturnedContract -> None
                                | TransferredContract key
                                | DischargedContract key
                                | CommittedContract key -> Some key)))
                     @ (definition.Body
                        |> nodes
                        |> List.collect (fun node -> node.NodeTypeKey :: node.Keys))))
                @ (capsule.Applications
                   |> List.collect (fun application ->
                       application.ApplicationKey
                       :: application.TemplateKey
                       :: application.ArgumentKeys))
                @ (capsule.PrivateDeclarations
                   |> List.collect (fun declaration -> declarationKeys declaration @ declarationReferences declaration))
                @ (capsule.PrivateTypeApplications
                   |> List.collect (fun application ->
                       application.TypeKey :: application.TemplateKey :: application.ArgumentKeys))
                @ (capsule.PrivateFixedArrays
                   |> List.collect (fun array -> [ array.TypeKey; array.ElementTypeKey ]))
                @ (capsule.PrivateConformances
                   |> List.collect (fun conformance ->
                       conformance.ConformanceKey
                       :: conformance.TargetTypeKey
                       :: conformance.InterfaceKey
                       :: conformance.InterfaceArguments
                       @ (conformance.MemberBindings
                          |> List.collect (fun (left, right) -> [ left; right ]))))
                |> Set.ofList

            let allowed =
                let applicationKeys =
                    allTypeApplications
                    |> List.collect (fun application ->
                        allDeclarations
                        |> List.tryFind (fun declaration -> declaration.DeclarationKey = application.TemplateKey)
                        |> Option.map (fun declaration ->
                            match declaration.Shape with
                            | TypeDeclaration shape ->
                                [ for field in shape.Fields do
                                      yield! nestedKey application.TypeKey "field" field.Name |> Option.toList
                                  for case' in shape.Cases do
                                      match nestedKey application.TypeKey "case" case'.Name with
                                      | None -> ()
                                      | Some caseKey ->
                                          yield caseKey

                                          for field in case'.Fields do
                                              yield! nestedKey caseKey "field" field.Name |> Option.toList ]
                            | _ -> [])
                        |> Option.defaultValue [])

                Set.unionMany
                    [ allDeclarations |> List.collect declarationKeys |> Set.ofList
                      (allTypeApplications |> List.map _.TypeKey) @ applicationKeys |> Set.ofList
                      allFixedArrays |> List.map _.TypeKey |> Set.ofList
                      allConformances |> List.map _.ConformanceKey |> Set.ofList
                      capsule.Definitions |> List.map _.DefinitionKey |> Set.ofList
                      capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList
                      capsule.Applications |> List.map _.ApplicationKey |> Set.ofList ]

            let definitions =
                capsule.Definitions
                |> List.map (fun definition -> definition.DefinitionKey, definition)
                |> Map.ofList

            let invalidRootContract =
                match
                    verified.Declarations
                    |> List.tryFind (fun declaration -> declaration.DeclarationKey = capsule.DefinitionKey),
                    Map.tryFind capsule.DefinitionKey definitions
                with
                | Some { Shape = FunctionDeclaration contract
                         GenericCapsule = Some contractCapsule
                         CodeSymbol = None
                         Relations = relations },
                  Some definition ->
                    contractCapsule <> hash
                    || (contract.GenericParameters |> List.map snd) <> definition.GenericParameters
                    || contract.Constraints <> definition.Constraints
                    || contract.Parameters <> definition.Parameters
                    || contract.ResultType <> definition.ResultType
                    || contract.FailureType <> definition.FailureType
                    || contract.IsCleanup <> definition.IsCleanup
                    || contract.HasReceiver
                       <> (definition.Parameters
                           |> List.tryHead
                           |> Option.exists (fun parameter -> parameter.Name = "self"))
                    || contract.Pure <> definition.Pure
                    || contract.NoAlloc <> definition.NoAlloc
                    || contract.MayPanic <> definition.MayPanic
                    || contract.MayTrap <> definition.MayTrap
                    || contract.Execution <> definition.Execution
                    || contract.TakeFailureDispositions <> definition.TakeFailureDispositions
                    || relations <> definition.Relations
                | _ -> true

            let invalidDefinition =
                capsule.Definitions
                |> List.exists (fun definition ->
                    definition.Body.IsEmpty
                    || ((definition.Parameters
                         |> List.filter (fun parameter -> parameter.Role = StorageDestination)
                         |> List.length) > 1)
                    || (definition.Parameters
                        |> List.exists (fun parameter ->
                            let allocator = StableKey.value parameter.TypeKey = "buk.builtin/Allocator"

                            match parameter.Role with
                            | Ordinary -> allocator && parameter.Mode <> Look
                            | UsingCapability -> allocator || parameter.Mode <> Look
                            | StorageDestination -> not allocator || parameter.Mode <> Look)))

            let invalidDefinitionRelations =
                capsule.Definitions
                |> List.exists (fun definition ->
                    definition.Relations
                    |> List.map (fun hash -> loadRelation hash verified)
                    |> collect
                    |> Result.bind (
                        List.collect (_.Descriptor >> RelationDescriptor.relations)
                        >> RelationDescriptor.create
                        >> Result.map ignore
                        >> Result.mapError (fun _ -> VerificationFailed "BKI205 invalid generic relation composition")
                    )
                    |> Result.isError)

            let privateIndex =
                verifySemanticIndex
                    (fun relation ->
                        match loadRelation relation verified with
                        | Ok _ -> true
                        | Error _ -> false)
                    (fun generic ->
                        generic = hash
                        || verified.Parsed.Entries.ContainsKey $"generics/{ContentHash.value generic}")
                    (capsule.Definitions |> List.collect _.GenericParameters |> Set.ofList)
                    allDeclarations
                    allTypeApplications
                    allFixedArrays
                    allConformances

            let invalidPrivateConformance =
                capsule.PrivateConformances
                |> List.map (
                    verifyConformanceSemantics
                        (fun relation -> loadRelation relation verified |> Result.toOption |> Option.map _.Descriptor)
                        allDeclarations
                        allTypeApplications
                )
                |> collect
                |> Result.isError

            if capsule.Cohort <> expectedCohort || capsule.Cohort <> verified.Manifest.Cohort then
                Error(WrongCohort "BKI405 generic capsule cohort mismatch")
            elif
                capsule.PrivateClosure |> List.distinct |> List.length
                <> capsule.PrivateClosure.Length
            then
                Error(VerificationFailed "BKI204 duplicate generic private closure identity")
            elif
                capsule.RelationInputs @ (capsule.Definitions |> List.collect _.Relations)
                |> List.distinct
                |> List.exists (fun relation ->
                    match loadRelation relation verified with
                    | Ok _ -> false
                    | Error _ -> true)
            then
                Error(VerificationFailed "BKI205 generic capsule references an unverified relation")
            elif capsule.PrivateClosure |> List.exists (referenced.Contains >> not) then
                Error(VerificationFailed "BKI208 generic capsule private closure is not closed by verified IR")
            elif not (definitions.ContainsKey capsule.DefinitionKey) || invalidDefinition then
                Error(VerificationFailed "BKI229 generic capsule has invalid executable definitions")
            elif invalidRootContract then
                Error(VerificationFailed "BKI229 generic public contract disagrees with its executable definition")
            elif invalidDefinitionRelations then
                Error(VerificationFailed "BKI205 generic capsule has invalid relation composition")
            elif invalidIdentity then
                Error(VerificationFailed "BKI217 generic capsule has duplicate or colliding semantic identity")
            elif Result.isError privateIndex then
                privateIndex |> Result.map (fun () -> capsule)
            elif invalidPrivateConformance then
                Error(VerificationFailed "BKI202 generic capsule private conformance contract mismatch")
            elif
                referenced
                |> Set.exists (fun key ->
                    not (allowed.Contains key)
                    && not ((StableKey.value key).StartsWith("buk.builtin/", StringComparison.Ordinal))
                    && (StableKey.value key)
                        .StartsWith(StableKey.value verified.Manifest.Package + "/", StringComparison.Ordinal))
            then
                let undeclared =
                    referenced
                    |> Set.filter (fun key ->
                        not (allowed.Contains key)
                        && not ((StableKey.value key).StartsWith("buk.builtin/", StringComparison.Ordinal))
                        && (StableKey.value key)
                            .StartsWith(StableKey.value verified.Manifest.Package + "/", StringComparison.Ordinal))
                    |> Set.toList
                    |> List.map StableKey.value
                    |> String.concat ", "

                Error(
                    VerificationFailed $"BKI217 generic capsule references undeclared semantic identity: {undeclared}"
                )
            else
                Ok capsule)

    let rehydrateGenericBody
        (resolveType: StableKey -> TypeId option)
        (resolveFunction: StableKey -> FunctionId option)
        (resolveInterface: StableKey -> InterfaceId option)
        (resolveField: StableKey -> FieldId option)
        (resolveCase: StableKey -> CaseId option)
        (allocateLocal: unit -> LocalId)
        (allocateCleanup: unit -> CleanupId)
        (parameters: HirParameter list)
        (body: GenericHirNode list)
        =
        let locals = Dictionary<int64, LocalId>()
        let cleanups = Dictionary<int64, CleanupId>()

        parameters
        |> List.iteri (fun index parameter -> locals[int64 index] <- parameter.LocalId)

        let local index =
            if index < 0L || index > int64 maxRows then
                Error(VerificationFailed "BKI229 generic HIR local ordinal is invalid")
            else
                match locals.TryGetValue index with
                | true, value -> Ok value
                | false, _ ->
                    let value = allocateLocal ()
                    locals.Add(index, value)
                    Ok value

        let cleanup index =
            if index < 0L || index > int64 maxRows then
                Error(VerificationFailed "BKI229 generic HIR cleanup ordinal is invalid")
            else
                match cleanups.TryGetValue index with
                | true, value -> Ok value
                | false, _ ->
                    let value = allocateCleanup ()
                    cleanups.Add(index, value)
                    Ok value

        let optionalCleanup index =
            if index = -1L then
                Ok None
            else
                cleanup index |> Result.map Some

        let required resolver label key =
            resolver key
            |> Option.map Ok
            |> Option.defaultValue (
                Error(VerificationFailed $"BKI229 generic HIR {label} identity '{StableKey.value key}' is unavailable")
            )

        let origin = TextRange.create 0 0

        let mode =
            function
            | "look" -> Ok Look
            | "change" -> Ok Change
            | "take" -> Ok Take
            | _ -> Error(VerificationFailed "BKI229 generic HIR passing mode is invalid")

        let unary =
            function
            | "negate" -> Some HirNegate
            | "not" -> Some HirNot
            | "usize-from-u8" -> Some HirUSizeFromU8
            | "view-read" -> Some HirViewRead
            | "string-byte-count" -> Some HirStringByteCount
            | "box-get" -> Some HirBoxGet
            | "box-get-mut" -> Some HirBoxGetMut
            | "span-count" -> Some HirSpanCount
            | "mutable-span-count" -> Some HirMutableSpanCount
            | "mutable-span-as-span" -> Some HirMutableSpanAsSpan
            | "string-as-bytes" -> Some HirStringAsBytes
            | "span-utf8-view" -> Some HirSpanUtf8View
            | "span-iter" -> Some HirSpanIter
            | "mutable-span-iter" -> Some HirMutableSpanIter
            | "mutable-span-mut" -> Some HirMutableSpanMut
            | "span-next" -> Some HirSpanNext
            | "mutable-span-next" -> Some HirMutableSpanNext
            | "fixed-array-count" -> Some HirFixedArrayCount
            | "fixed-array-as-span" -> Some HirFixedArrayAsSpan
            | "fixed-array-as-mutable-span" -> Some HirFixedArrayAsMutableSpan
            | "list-count" -> Some HirListCount
            | "list-capacity" -> Some HirListCapacity
            | "list-is-empty" -> Some HirListIsEmpty
            | "list-as-span" -> Some HirListAsSpan
            | "list-as-mutable-span" -> Some HirListAsMutableSpan
            | "list-into-iter" -> Some HirListIntoIter
            | "list-next" -> Some HirListNext
            | "owned-array-from-list" -> Some HirOwnedArrayFromList
            | "small-list-create" -> Some HirSmallListCreate
            | "small-list-discharge-remaining" -> Some HirSmallListDischargeRemaining
            | "list-discharge-remaining" -> Some HirListDischargeRemaining
            | "small-list-count" -> Some HirSmallListCount
            | "small-list-capacity" -> Some HirSmallListCapacity
            | "small-list-clear" -> Some HirSmallListClear
            | "small-list-into-iter" -> Some HirSmallListIntoIter
            | "small-list-as-span" -> Some HirSmallListAsSpan
            | "small-list-as-mutable-span" -> Some HirSmallListAsMutableSpan
            | _ -> None

        let binary =
            function
            | "add" -> Some HirAdd
            | "subtract" -> Some HirSubtract
            | "multiply" -> Some HirMultiply
            | "divide" -> Some HirDivide
            | "remainder" -> Some HirRemainder
            | "equal" -> Some HirEqual
            | "not-equal" -> Some HirNotEqual
            | "less" -> Some HirLess
            | "less-equal" -> Some HirLessEqual
            | "greater" -> Some HirGreater
            | "greater-equal" -> Some HirGreaterEqual
            | "string-get-byte-checked" -> Some HirStringGetByteChecked
            | "span-prefix" -> Some HirSpanPrefix
            | "span-get-checked" -> Some HirSpanGetChecked
            | "mutable-span-get-checked" -> Some HirMutableSpanGetChecked
            | "mutable-span-get-mut-checked" -> Some HirMutableSpanGetMutChecked
            | "fixed-array-get-checked" -> Some HirFixedArrayGetChecked
            | "fixed-array-get-mut-checked" -> Some HirFixedArrayGetMutChecked
            | "fixed-array-index" -> Some HirFixedArrayIndex
            | "fixed-array-into-iter" -> Some HirFixedArrayIntoIter
            | "list-get-checked" -> Some HirListGetChecked
            | "list-add-reserved" -> Some HirListAddReserved
            | "small-list-remove" -> Some HirSmallListRemove
            | "small-list-drain" -> Some HirSmallListDrain
            | _ -> None

        let rec pattern node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "pattern.wildcard", [], [], [], [], [] -> Ok HirWildcard
            | "pattern.binding", [], [ index ], [], [], [] -> local index |> Result.map HirBinding
            | "pattern.i32", [], [ value ], [], [], [] when
                value >= int64 Int32.MinValue && value <= int64 Int32.MaxValue
                ->
                Ok(HirInt32Pattern(int32 value))
            | "pattern.i32-range", [], [ lower; upper ], [ inclusive ], [], [] when
                lower >= int64 Int32.MinValue
                && lower <= int64 Int32.MaxValue
                && upper >= int64 Int32.MinValue
                && upper <= int64 Int32.MaxValue
                ->
                Ok(HirInt32RangePattern(int32 lower, int32 upper, inclusive))
            | "pattern.bool", [], [], [ value ], [], [] -> Ok(HirBooleanPattern value)
            | "pattern.case", [ typeKey; caseKey ], [], [], [], children ->
                required resolveType "type" typeKey
                |> Result.bind (fun typeId ->
                    required resolveCase "case" caseKey
                    |> Result.bind (fun caseId ->
                        children
                        |> List.map pattern
                        |> collect
                        |> Result.map (fun values -> HirCasePattern(typeId, caseId, values))))
            | "pattern.product", [ typeKey ], [], [], [], children ->
                required resolveType "type" typeKey
                |> Result.bind (fun typeId ->
                    children
                    |> List.map (fun child ->
                        match child.Kind, child.Keys, child.Numbers, child.Flags, child.Texts, child.Children with
                        | "pattern.field", [ fieldKey ], [], [], [], [ value ] ->
                            required resolveField "field" fieldKey
                            |> Result.bind (fun fieldId -> pattern value |> Result.map (fun value -> fieldId, value))
                        | _ -> Error(VerificationFailed "BKI229 malformed generic HIR product pattern"))
                    |> collect
                    |> Result.map (fun fields -> HirProductPattern(typeId, fields)))
            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR pattern")

        and failure node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "failure.capture", [], [], [], [], [] -> Ok HirCapture
            | "failure.identity", [], [], [], [], [] -> Ok(HirPropagate HirFailureIdentity)
            | "failure.from", [ key ], [], [], [], [] ->
                required resolveFunction "function" key
                |> Result.map (HirFailureFrom >> HirPropagate)
            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR failure")

        and expression node =
            required resolveType "type" node.NodeTypeKey
            |> Result.bind (fun typeId ->
                let finish kind =
                    Ok
                        { Kind = kind
                          Type = typeId
                          Origin = origin }

                match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
                | "i32", [], [ value ], [], [], [] when value >= int64 Int32.MinValue && value <= int64 Int32.MaxValue ->
                    finish (HirInt32Constant(int32 value))
                | "i64", [], [ value ], [], [], [] -> finish (HirInt64Constant value)
                | "unsigned", [], [], [], [ value ], [] ->
                    match UInt64.TryParse value with
                    | true, value -> finish (HirUnsignedConstant value)
                    | _ -> Error(VerificationFailed "BKI229 malformed generic unsigned constant")
                | "string", [], bytes, [], [], [] when bytes |> List.forall (fun value -> value >= 0L && value <= 255L) ->
                    finish (HirStringConstant(bytes |> List.map byte |> List.toArray))
                | "bool", [], [], [ value ], [], [] -> finish (HirBooleanConstant value)
                | "unit", [], [], [], [], [] -> finish HirUnitConstant
                | "local", [], [ index ], [], [], [] -> local index |> Result.bind (HirLocal >> finish)
                | "function.address", [ key ], [], [], [], [] ->
                    required resolveFunction "function" key
                    |> Result.bind (HirFunctionAddress >> finish)
                | "transfer", [], [ disarm ], [ retires ], [], [ child ] ->
                    optionalCleanup disarm
                    |> Result.bind (fun disarm ->
                        expression child
                        |> Result.bind (fun child -> finish (HirTransfer(retires, disarm, child))))
                | "pass", [], [ index; disarm ], [ retires ], [ passing ], [ child ] when
                    index >= int64 Int32.MinValue && index <= int64 Int32.MaxValue
                    ->
                    mode passing
                    |> Result.bind (fun passing ->
                        optionalCleanup disarm
                        |> Result.bind (fun disarm ->
                            expression child
                            |> Result.bind (fun child ->
                                finish (HirPass(int index, passing, retires, disarm, child)))))
                | "call", target :: optionalFailureType, [], [ hasFailureType; hasFailure ], [], children ->
                    required resolveFunction "function" target
                    |> Result.bind (fun target ->
                        (match hasFailureType, optionalFailureType with
                         | false, [] -> Ok None
                         | true, [ failureType ] -> required resolveType "failure type" failureType |> Result.map Some
                         | _ -> Error(VerificationFailed "BKI229 malformed generic call failure type"))
                        |> Result.bind (fun failureType ->
                            (match hasFailure, children with
                             | false, children -> Ok(None, children)
                             | true, failureNode :: children ->
                                 failure failureNode |> Result.map (fun failure -> Some failure, children)
                             | _ -> Error(VerificationFailed "BKI229 malformed generic call failure"))
                            |> Result.bind (fun (callFailure, arguments) ->
                                arguments
                                |> List.map expression
                                |> collect
                                |> Result.bind (fun arguments ->
                                    finish (HirCall(target, failureType, callFailure, arguments))))))
                | "box-create", [ payloadKey ], [], [], [], failureNode :: arguments ->
                    required resolveType "payload type" payloadKey
                    |> Result.bind (fun payload ->
                        failure failureNode
                        |> Result.bind (fun callFailure ->
                            arguments
                            |> List.map expression
                            |> collect
                            |> Result.bind (fun arguments -> finish (HirBoxCreate(payload, callFailure, arguments)))))
                | "list-reserve", [], [], [], [], [ failureNode; receiver; additional ] ->
                    failure failureNode
                    |> Result.bind (fun callFailure ->
                        expression receiver
                        |> Result.bind (fun receiver ->
                            expression additional
                            |> Result.bind (fun additional ->
                                finish (HirListReserve(receiver, additional, callFailure)))))
                | "list-add",
                  [ rejectedKey; valueFieldKey; errorFieldKey ],
                  [],
                  [ smallList ],
                  [],
                  [ failureNode; receiver; value ] ->
                    required resolveType "rejected type" rejectedKey
                    |> Result.bind (fun rejectedType ->
                        required resolveField "rejected value field" valueFieldKey
                        |> Result.bind (fun valueField ->
                            required resolveField "rejected error field" errorFieldKey
                            |> Result.bind (fun errorField ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    expression receiver
                                    |> Result.bind (fun receiver ->
                                        expression value
                                        |> Result.bind (fun value ->
                                            finish (
                                                HirListAdd(
                                                    smallList,
                                                    receiver,
                                                    value,
                                                    rejectedType,
                                                    valueField,
                                                    errorField,
                                                    callFailure
                                                )
                                            )))))))
                | "small-list-set",
                  [ rejectedKey; valueFieldKey; errorFieldKey ],
                  [],
                  [],
                  [],
                  [ failureNode; receiver; index; value ] ->
                    required resolveType "rejected type" rejectedKey
                    |> Result.bind (fun rejectedType ->
                        required resolveField "rejected value field" valueFieldKey
                        |> Result.bind (fun valueField ->
                            required resolveField "rejected error field" errorFieldKey
                            |> Result.bind (fun errorField ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    expression receiver
                                    |> Result.bind (fun receiver ->
                                        expression index
                                        |> Result.bind (fun index ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                finish (
                                                    HirSmallListSet(
                                                        receiver,
                                                        index,
                                                        value,
                                                        rejectedType,
                                                        valueField,
                                                        errorField,
                                                        callFailure
                                                    )
                                                ))))))))
                | "interface-call",
                  subjectKey :: interfaceKey :: targetKey :: optionalFailureType,
                  [],
                  [ hasFailureType; hasFailure ],
                  [],
                  children ->
                    required resolveType "subject type" subjectKey
                    |> Result.bind (fun subject ->
                        required resolveInterface "interface" interfaceKey
                        |> Result.bind (fun interfaceId ->
                            required resolveFunction "function" targetKey
                            |> Result.bind (fun target ->
                                (match hasFailureType, optionalFailureType with
                                 | false, [] -> Ok None
                                 | true, [ failureType ] ->
                                     required resolveType "failure type" failureType |> Result.map Some
                                 | _ ->
                                     Error(
                                         VerificationFailed "BKI229 malformed generic interface-call failure type"
                                     ))
                                |> Result.bind (fun failureType ->
                                    (match hasFailure, children with
                                     | false, children -> Ok(None, children)
                                     | true, failureNode :: children ->
                                         failure failureNode |> Result.map (fun failure -> Some failure, children)
                                     | _ ->
                                         Error(
                                             VerificationFailed "BKI229 malformed generic interface-call failure"
                                         ))
                                    |> Result.bind (fun (callFailure, arguments) ->
                                        arguments
                                        |> List.map expression
                                        |> collect
                                        |> Result.bind (fun arguments ->
                                            finish (
                                                HirInterfaceCall(
                                                    subject,
                                                    interfaceId,
                                                    target,
                                                    failureType,
                                                    callFailure,
                                                    arguments
                                                )
                                            )))))))
                | "opaque-pack", [ implementerKey ], [], [], [], [ child ] ->
                    required resolveType "implementer type" implementerKey
                    |> Result.bind (fun implementer ->
                        expression child
                        |> Result.bind (fun child -> finish (HirOpaquePack(implementer, child))))
                | "erased-pack", [ implementerKey; interfaceKey ], [], [], [], [ child ] ->
                    required resolveType "implementer type" implementerKey
                    |> Result.bind (fun implementer ->
                        required resolveInterface "interface" interfaceKey
                        |> Result.bind (fun interfaceId ->
                            expression child
                            |> Result.bind (fun child -> finish (HirErasedPack(implementer, interfaceId, child)))))
                | kind, [], [], [], [], [ child ] when kind.StartsWith("unary.", StringComparison.Ordinal) ->
                    match unary (kind.Substring("unary.".Length)) with
                    | Some operation ->
                        expression child
                        |> Result.bind (fun child -> finish (HirUnary(operation, child)))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR unary operation")
                | kind, [], [], [], [], [ left; right ] when kind.StartsWith("binary.", StringComparison.Ordinal) ->
                    match binary (kind.Substring("binary.".Length)) with
                    | Some operation ->
                        expression left
                        |> Result.bind (fun left ->
                            expression right
                            |> Result.bind (fun right -> finish (HirBinary(left, operation, right))))
                    | None -> Error(VerificationFailed "BKI229 malformed generic HIR binary operation")
                | "product", [ typeKey ], [], [], [], fields ->
                    required resolveType "product type" typeKey
                    |> Result.bind (fun owner ->
                        fields
                        |> List.map (fun field ->
                            match
                                field.Kind, field.Keys, field.Numbers, field.Flags, field.Texts, field.Children
                            with
                            | "field", [ fieldKey ], [], [], [], [ value ] ->
                                required resolveField "field" fieldKey
                                |> Result.bind (fun fieldId ->
                                    expression value |> Result.map (fun value -> fieldId, value))
                            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR product field"))
                        |> collect
                        |> Result.bind (fun fields -> finish (HirProduct(owner, fields))))
                | "fixed-array", [], [], [], [], values ->
                    values
                    |> List.map expression
                    |> collect
                    |> Result.bind (fun values -> finish (HirFixedArray values))
                | "fixed-array-repeat", [], [], [], [ length ], [ value ] ->
                    match System.UInt64.TryParse length with
                    | true, length ->
                        expression value
                        |> Result.bind (fun value -> finish (HirFixedArrayRepeat(value, length)))
                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR fixed-array repeat")
                | "field-get", [ fieldKey ], [], [], [], [ receiver ] ->
                    required resolveField "field" fieldKey
                    |> Result.bind (fun fieldId ->
                        expression receiver
                        |> Result.bind (fun receiver -> finish (HirField(receiver, fieldId))))
                | "sum-case", [ typeKey; caseKey ], [], [], [], values ->
                    required resolveType "sum type" typeKey
                    |> Result.bind (fun owner ->
                        required resolveCase "case" caseKey
                        |> Result.bind (fun caseId ->
                            values
                            |> List.map expression
                            |> collect
                            |> Result.bind (fun values -> finish (HirSumCase(owner, caseId, values)))))
                | "match", [], [ subjectLocal; resultLocal ], [], [], subject :: arms ->
                    local subjectLocal
                    |> Result.bind (fun subjectLocal ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression subject
                            |> Result.bind (fun subject ->
                                arms
                                |> List.map (fun arm ->
                                    match arm.Kind, arm.Keys, arm.Numbers, arm.Flags, arm.Texts, arm.Children with
                                    | "match-arm", [], [], [ false ], [], [ patternNode; value ] ->
                                        pattern patternNode
                                        |> Result.bind (fun pattern ->
                                            expression value
                                            |> Result.map (fun value ->
                                                { Pattern = pattern
                                                  Condition = None
                                                  Value = value
                                                  Origin = origin }))
                                    | "match-arm", [], [], [ true ], [], [ patternNode; condition; value ] ->
                                        pattern patternNode
                                        |> Result.bind (fun pattern ->
                                            expression condition
                                            |> Result.bind (fun condition ->
                                                expression value
                                                |> Result.map (fun value ->
                                                    { Pattern = pattern
                                                      Condition = Some condition
                                                      Value = value
                                                      Origin = origin })))
                                    | _ -> Error(VerificationFailed "BKI229 malformed generic HIR match arm"))
                                |> collect
                                |> Result.bind (fun arms ->
                                    finish (HirMatch(subject, subjectLocal, arms, resultLocal))))))
                | "is", [], [ subjectLocal; resultLocal ], [], [], [ subject; patternNode ] ->
                    local subjectLocal
                    |> Result.bind (fun subjectLocal ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression subject
                            |> Result.bind (fun subject ->
                                pattern patternNode
                                |> Result.bind (fun valuePattern ->
                                    finish (HirIs(subject, subjectLocal, valuePattern, resultLocal))))))
                | "fail", [ failureTypeKey ], [ localIndex ], [], [], [ child; failureNode ] ->
                    required resolveType "failure type" failureTypeKey
                    |> Result.bind (fun failureType ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression child
                            |> Result.bind (fun child ->
                                failure failureNode
                                |> Result.bind (fun callFailure ->
                                    finish (HirFail(localId, child, failureType, callFailure))))))
                | "catch", [], [ localIndex; resultLocal ], [], [], [ value; handler ] ->
                    local localIndex
                    |> Result.bind (fun localId ->
                        local resultLocal
                        |> Result.bind (fun resultLocal ->
                            expression value
                            |> Result.bind (fun value ->
                                expression handler
                                |> Result.bind (fun handler ->
                                    finish (HirCatch(value, localId, handler, resultLocal))))))
                | "attempt", [ successKey; failureKey ], [ payloadLocal; resultLocal ], [], [], [ value ] ->
                    required resolveCase "success case" successKey
                    |> Result.bind (fun success ->
                        required resolveCase "failure case" failureKey
                        |> Result.bind (fun failureCase ->
                            local payloadLocal
                            |> Result.bind (fun payloadLocal ->
                                local resultLocal
                                |> Result.bind (fun resultLocal ->
                                    expression value
                                    |> Result.bind (fun value ->
                                        finish (
                                            HirAttempt(value, success, failureCase, payloadLocal, resultLocal)
                                        ))))))
                | "try-result",
                  [ successKey; successFieldKey; failureKey; failureFieldKey; failureTypeKey ],
                  [ payloadLocal ],
                  [],
                  [],
                  [ value; failureNode ] ->
                    required resolveCase "success case" successKey
                    |> Result.bind (fun success ->
                        required resolveField "success field" successFieldKey
                        |> Result.bind (fun successField ->
                            required resolveCase "failure case" failureKey
                            |> Result.bind (fun failureCase ->
                                required resolveField "failure field" failureFieldKey
                                |> Result.bind (fun failureField ->
                                    required resolveType "failure type" failureTypeKey
                                    |> Result.bind (fun failureType ->
                                        local payloadLocal
                                        |> Result.bind (fun payloadLocal ->
                                            expression value
                                            |> Result.bind (fun value ->
                                                failure failureNode
                                                |> Result.bind (fun callFailure ->
                                                    finish (
                                                        HirTryResult(
                                                            value,
                                                            success,
                                                            successField,
                                                            failureCase,
                                                            failureField,
                                                            payloadLocal,
                                                            failureType,
                                                            callFailure
                                                        )
                                                    )))))))))
                | "panic", [], [], [], [], [] -> finish HirPanic
                | "trap", [], [], [], [], [] -> finish HirTrap
                | _ -> Error(VerificationFailed $"BKI229 unsupported generic HIR expression '{node.Kind}'"))

        let rec statement node =
            match node.Kind, node.Keys, node.Numbers, node.Flags, node.Texts, node.Children with
            | "statement.return", [], [ returnLocal ], [], [], [ value ] ->
                local returnLocal
                |> Result.bind (fun returnLocal ->
                    expression value
                    |> Result.map (fun value -> HirReturn(returnLocal, value, origin)))
            | "statement.expression", [], [], [], [], [ value ] ->
                expression value
                |> Result.map (fun value -> HirExpressionStatement(value, origin))
            | "statement.local", [], [ localIndex ], [ mutable' ], [], [ value ] ->
                local localIndex
                |> Result.bind (fun localId ->
                    expression value
                    |> Result.map (fun value -> HirLocalDeclaration(localId, mutable', value, origin)))
            | "statement.assign", [], [ localIndex ], [], [], [ value ] ->
                local localIndex
                |> Result.bind (fun localId ->
                    expression value
                    |> Result.map (fun value -> HirAssignment(localId, value, origin)))
            | "statement.field-assign", [], [], [], [], [ target; value ] ->
                expression target
                |> Result.bind (fun target ->
                    expression value
                    |> Result.map (fun value -> HirFieldAssignment(target, value, origin)))
            | "statement.if", [], [ yesCount ], [], [], condition :: children when
                yesCount >= 0L && yesCount <= int64 children.Length
                ->
                expression condition
                |> Result.bind (fun condition ->
                    let yesNodes, noNodes = children |> List.splitAt (int yesCount)

                    yesNodes
                    |> List.map statement
                    |> collect
                    |> Result.bind (fun yes ->
                        noNodes
                        |> List.map statement
                        |> collect
                        |> Result.map (fun no -> HirIf(condition, yes, no, origin))))
            | "statement.while", [], [], [], [], condition :: body ->
                expression condition
                |> Result.bind (fun condition ->
                    body
                    |> List.map statement
                    |> collect
                    |> Result.map (fun body -> HirWhile(condition, body, origin)))
            | "statement.loop", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirLoop(body, origin))
            | "statement.break", [], [], [], [], [] -> Ok(HirBreak origin)
            | "statement.continue", [], [], [], [], [] -> Ok(HirContinue origin)
            | "statement.defer", [ targetKey ], [ cleanupIndex ], [], [], captures ->
                required resolveFunction "defer function" targetKey
                |> Result.bind (fun target ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        captures
                        |> List.map (fun capture ->
                            match
                                capture.Kind,
                                capture.Keys,
                                capture.Numbers,
                                capture.Flags,
                                capture.Texts,
                                capture.Children
                            with
                            | "capture", [ typeKey ], [ localIndex; disarmIndex ], [], [ passing ], [] ->
                                local localIndex
                                |> Result.bind (fun localId ->
                                    mode passing
                                    |> Result.bind (fun passing ->
                                        required resolveType "capture type" typeKey
                                        |> Result.bind (fun typeId ->
                                            optionalCleanup disarmIndex
                                            |> Result.map (fun disarm -> localId, passing, typeId, disarm))))
                            | _ -> Error(VerificationFailed "BKI229 malformed generic HIR defer capture"))
                        |> collect
                        |> Result.map (fun captures -> HirDefer(cleanupId, target, captures, origin))))
            | "statement.use", [ targetKey ], [ cleanupIndex; localIndex ], [], [], [ value ] ->
                required resolveFunction "use function" targetKey
                |> Result.bind (fun target ->
                    cleanup cleanupIndex
                    |> Result.bind (fun cleanupId ->
                        local localIndex
                        |> Result.bind (fun localId ->
                            expression value
                            |> Result.map (fun value -> HirUse(cleanupId, localId, target, value, origin)))))
            | "statement.block", [], [], [], [], body ->
                body
                |> List.map statement
                |> collect
                |> Result.map (fun body -> HirBlock(body, origin))
            | _ -> Error(VerificationFailed $"BKI229 unsupported generic HIR statement '{node.Kind}'")

        body |> List.map statement |> collect

    let loadTarget (hash: ContentHash) (triple: string) (verified: VerifiedBundle) =
        let suffix = "/" + ContentHash.value hash

        let matches =
            verified.Parsed.Entries
            |> Map.keys
            |> Seq.filter (fun name ->
                name.StartsWith("targets/", StringComparison.Ordinal)
                && name.EndsWith(suffix, StringComparison.Ordinal))
            |> Seq.toList

        match matches with
        | [ name ] ->
            loadSection verified.Parsed name
            |> Result.bind (fun bytes ->
                if ContentHash.ofBytes bytes <> hash then
                    Error(HashMismatch $"BKI305 target overlay identity mismatch for '{name}'")
                else
                    decodeTarget hash bytes)
            |> Result.bind (fun overlay ->
                let realizedArrays =
                    realizedFixedArrayKeys verified.Declarations verified.TypeApplications verified.FixedArrays

                if overlay.Triple <> triple then
                    Error(WrongTarget $"BKI501 target overlay is for '{overlay.Triple}'")
                elif
                    overlay.Layouts |> List.map fst |> Set.ofList
                    <> ((verified.Declarations
                         |> List.choose (fun declaration ->
                             match declaration.Shape with
                             | TypeDeclaration { Kind = OpaqueContract _ } -> None
                             | TypeDeclaration _ -> Some declaration.DeclarationKey
                             | _ -> None))
                        @ (verified.TypeApplications |> List.map _.TypeKey)
                        @ (verified.FixedArrays
                           |> List.choose (fun array ->
                               if realizedArrays.Contains array.TypeKey then
                                   Some array.TypeKey
                               else
                                   None))
                        |> Set.ofList)
                then
                    Error(VerificationFailed "BKI218 target layout coverage differs from the public ABI type set")
                elif
                    not (
                        validFixedArrayLayouts
                            (verified.FixedArrays
                             |> List.filter (fun array -> realizedArrays.Contains array.TypeKey))
                            overlay
                    )
                then
                    Error(VerificationFailed "BKI218 invalid fixed-array target layout")
                else
                    Ok overlay)
        | [] -> Error(MissingSection $"target/{ContentHash.value hash}")
        | _ -> Error(VerificationFailed "BKI207 duplicate target overlay identity")

    let loadTooling (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"tooling/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI306 tooling identity mismatch for '{name}'")
            else
                decodeTooling hash bytes)

    let loadNative (hash: ContentHash) (verified: VerifiedBundle) =
        let name = $"native/{ContentHash.value hash}"

        loadSection verified.Parsed name
        |> Result.bind (fun bytes ->
            if ContentHash.ofBytes bytes <> hash then
                Error(HashMismatch $"BKI307 native identity mismatch for '{name}'")
            else
                decodeNative hash bytes)

    let semanticDiff (before: DeclarationContract list) (after: DeclarationContract list) =
        let index (values: DeclarationContract list) =
            values |> List.map (fun value -> value.DeclarationKey, value) |> Map.ofList

        let before = index before
        let after = index after

        let keys =
            Set.union (before |> Map.keys |> Set.ofSeq) (after |> Map.keys |> Set.ofSeq)

        keys
        |> Seq.choose (fun key ->
            match Map.tryFind key before, Map.tryFind key after with
            | None, Some _ -> Some(Added key)
            | Some _, None -> Some(Removed key)
            | Some(left: DeclarationContract), Some(right: DeclarationContract) ->
                let kind =
                    function
                    | TypeDeclaration value -> box value.Kind
                    | FunctionDeclaration _ -> box "function"
                    | InterfaceDeclaration _ -> box "interface"

                let ownership =
                    function
                    | TypeDeclaration value -> box (value.MoveOnlyRoot, value.MustDropRoot)
                    | FunctionDeclaration value -> box (value.Parameters |> List.map (fun parameter -> parameter.Mode))
                    | InterfaceDeclaration _ -> box "nominal-static"

                let failure =
                    function
                    | FunctionDeclaration value -> box (value.FailureType, value.TakeFailureDispositions)
                    | _ -> box None

                let execution =
                    function
                    | FunctionDeclaration value -> Some value.Execution
                    | _ -> None

                let signature =
                    function
                    | TypeDeclaration value ->
                        box (
                            value.GenericParameters,
                            value.Fields,
                            value.Cases,
                            match value.Kind with
                            | OpaqueContract key -> Some key
                            | _ -> None
                        )
                    | FunctionDeclaration value ->
                        box (
                            value.GenericParameters,
                            value.Constraints,
                            value.IsCleanup,
                            value.HasReceiver,
                            value.Parameters
                            |> List.map (fun parameter -> parameter.Name, parameter.Role, parameter.TypeKey),
                            value.ResultType,
                            value.Pure,
                            value.NoAlloc,
                            value.MayPanic,
                            value.MayTrap
                        )
                    | InterfaceDeclaration value -> box value

                let changes =
                    [ if kind left.Shape <> kind right.Shape then
                          "kind"
                      if signature left.Shape <> signature right.Shape then
                          "signature"
                      if ownership left.Shape <> ownership right.Shape then
                          "ownership"
                      if failure left.Shape <> failure right.Shape then
                          "failure"
                      if execution left.Shape <> execution right.Shape then
                          "execution"
                      if left.Relations <> right.Relations then
                          "relation" ]

                if changes.IsEmpty then
                    None
                else
                    Some(Changed(key, changes))
            | None, None -> None)
        |> Seq.toList

    let semanticPackageDiff
        beforeDeclarations
        beforeFixedArrays
        beforeConformances
        afterDeclarations
        afterFixedArrays
        afterConformances
        =
        let declarationChanges = semanticDiff beforeDeclarations afterDeclarations

        let fixedArrayIndex (values: FixedArrayContract list) =
            values |> List.map (fun value -> value.TypeKey, value) |> Map.ofList

        let beforeArrays = fixedArrayIndex beforeFixedArrays
        let afterArrays = fixedArrayIndex afterFixedArrays

        let fixedArrayChanges =
            Set.union (beforeArrays |> Map.keys |> Set.ofSeq) (afterArrays |> Map.keys |> Set.ofSeq)
            |> Seq.choose (fun key ->
                match Map.tryFind key beforeArrays, Map.tryFind key afterArrays with
                | None, Some _ -> Some(Added key)
                | Some _, None -> Some(Removed key)
                | Some left, Some right when left <> right -> Some(Changed(key, [ "native-array" ]))
                | _ -> None)
            |> Seq.toList

        let index (values: ConformanceContract list) =
            values |> List.map (fun value -> value.ConformanceKey, value) |> Map.ofList

        let before = index beforeConformances
        let after = index afterConformances

        let conformanceChanges =
            Set.union (before |> Map.keys |> Set.ofSeq) (after |> Map.keys |> Set.ofSeq)
            |> Seq.choose (fun key ->
                match Map.tryFind key before, Map.tryFind key after with
                | None, Some _ -> Some(Added key)
                | Some _, None -> Some(Removed key)
                | Some left, Some right when left <> right -> Some(Changed(key, [ "conformance" ]))
                | _ -> None)
            |> Seq.toList

        declarationChanges @ fixedArrayChanges @ conformanceChanges

    let synthesizeDeclaration fixedArrays (declaration: DeclarationContract) =
        let arrays =
            fixedArrays |> List.map (fun array -> array.TypeKey, array) |> Map.ofList

        let rec renderType visiting key =
            match Map.tryFind key arrays with
            | Some array when not (Set.contains key visiting) ->
                $"[{renderType (Set.add key visiting) array.ElementTypeKey}; {array.Length}]"
            | _ ->
                let name = StableKey.value key
                let builtin = "buk.builtin/"

                if name.StartsWith(builtin, StringComparison.Ordinal) then
                    name[builtin.Length ..]
                else
                    name

        let typeName = renderType Set.empty

        let mode =
            function
            | Look -> "look"
            | Change -> "change"
            | Take -> "take"

        let execution =
            function
            | DirectContract -> "Direct"
            | SelectableContract -> "Selectable"
            | SuspendingContract -> "Suspending"

        let generics values =
            values
            |> List.map fst
            |> function
                | [] -> ""
                | values -> "[" + String.concat ", " values + "]"

        let constraints values =
            values
            |> List.map (fun constraint' ->
                let arguments =
                    constraint'.ArgumentTypeKeys
                    |> List.map typeName
                    |> function
                        | [] -> ""
                        | values -> "[" + String.concat ", " values + "]"

                typeName constraint'.SubjectTypeKey
                + ": "
                + typeName constraint'.InterfaceKey
                + arguments)
            |> function
                | [] -> ""
                | values -> " requires " + String.concat ", " values

        let parameters values =
            values
            |> List.map (fun parameter ->
                (match parameter.Role with
                 | Ordinary -> ""
                 | UsingCapability -> "using "
                 | StorageDestination -> "in: ")
                + mode parameter.Mode
                + " "
                + typeName parameter.TypeKey
                + " "
                + parameter.Name)
            |> String.concat ", "

        let failure value =
            value
            |> Option.map (fun key -> " fails " + typeName key)
            |> Option.defaultValue ""

        let constant =
            function
            | Int32ConstantContract value -> string value
            | UnsignedConstantContract value -> string value
            | BooleanConstantContract value -> if value then "true" else "false"
            | UnitConstantContract -> "()"

        let effects isPure noAlloc mayPanic mayTrap =
            " effects["
            + String.concat
                ", "
                [ if isPure then "Pure" else "Impure"
                  if noAlloc then "NoAlloc" else "MayAlloc"
                  if mayPanic then "MayPanic" else "NoPanic"
                  if mayTrap then "MayTrap" else "NoTrap" ]
            + "]"

        let interfaceEffects isPure noAlloc noPanic noTrap =
            effects isPure noAlloc (not noPanic) (not noTrap)

        let dispositions values =
            values
            |> List.map (fun (index, values) ->
                string index
                + "="
                + (values
                   |> List.map (function
                       | ReturnedContract -> "Returned"
                       | TransferredContract key -> "Transferred(" + typeName key + ")"
                       | DischargedContract key -> "Discharged(" + typeName key + ")"
                       | CommittedContract key -> "Committed(" + typeName key + ")")
                   |> String.concat "|"))
            |> function
                | [] -> ""
                | values -> " take_failure[" + String.concat ", " values + "]"

        let relations values =
            values
            |> List.map ContentHash.value
            |> function
                | [] -> ""
                | values -> " relations[" + String.concat ", " values + "]"

        match declaration.Shape with
        | TypeDeclaration value ->
            let kind =
                match value.Kind with
                | StructContract -> "struct"
                | ViewStructContract -> "view struct"
                | EnumContract -> "enum"
                | FlagsEnumContract -> "flags enum"
                | UnionContract -> "union"
                | OpaqueContract _ -> "opaque"

            let members =
                value.Fields
                |> List.map (fun field -> typeName field.TypeKey + " " + field.Name)
                |> fun fields ->
                    fields
                    @ (value.Cases
                       |> List.map (fun case' ->
                           case'.Name
                           + (case'.Fields
                              |> List.map (fun field -> typeName field.TypeKey + " " + field.Name)
                              |> function
                                  | [] -> ""
                                  | fields -> "(" + String.concat ", " fields + ")")))

            let ownership =
                [ if value.MoveOnlyRoot then
                      "move_only"
                  if value.MustDropRoot then
                      "must_drop" ]
                |> function
                    | [] -> ""
                    | values -> " [" + String.concat ", " values + "]"

            let members = String.concat "; " members
            $"{kind} {declaration.Name}{generics value.GenericParameters}{ownership} {{ {members} }}{relations declaration.Relations}"
        | FunctionDeclaration value ->
            let cleanup = if value.IsCleanup then "@cleanup " else ""
            $"{cleanup}func {declaration.Name}{generics value.GenericParameters}({parameters value.Parameters}): {typeName value.ResultType}{failure value.FailureType}{constraints value.Constraints} // {execution value.Execution}{effects value.Pure value.NoAlloc value.MayPanic value.MayTrap}{dispositions value.TakeFailureDispositions}{relations declaration.Relations}"
        | InterfaceDeclaration value ->
            let associated =
                [ yield!
                      value.AssociatedTypes
                      |> List.map (fun (name, key, default') ->
                          "type "
                          + name
                          + ": "
                          + typeName key
                          + (default'
                             |> Option.map (fun value -> " = " + typeName value)
                             |> Option.defaultValue ""))
                  yield!
                      value.AssociatedConsts
                      |> List.map (fun (name, key, value) ->
                          "const "
                          + name
                          + ": "
                          + typeName key
                          + (value |> Option.map (constant >> (+) " = ") |> Option.defaultValue ""))
                  yield!
                      value.AssociatedRelations
                      |> List.map (fun (name, hash) -> "relation " + name + " = " + ContentHash.value hash) ]

            let members =
                value.Methods
                |> List.map (fun method' ->
                    let applications =
                        method'.RelationApplications
                        |> List.map (fun application ->
                            application.Name
                            + "("
                            + relationPlace application.Target
                            + " <- "
                            + relationPlace application.Source
                            + ")")
                        |> function
                            | [] -> ""
                            | values -> " applies[" + String.concat ", " values + "]"

                    $"func {method'.Name}{generics method'.GenericParameters}({parameters method'.Parameters}): {typeName method'.ResultType}{failure method'.FailureType} // {execution method'.Execution}{interfaceEffects method'.Pure method'.NoAlloc method'.NoPanic method'.NoTrap}{dispositions method'.TakeFailureDispositions}{applications}{relations method'.Relations}")
                |> fun members -> associated @ members
                |> String.concat "; "

            $"interface {declaration.Name}{generics value.GenericParameters}{constraints value.Constraints} {{ {members} }}{relations declaration.Relations}"

    let describeRelation descriptor =
        match RelationDescriptor.relations descriptor with
        | [] -> "independent"
        | relations -> relations |> List.map relationAtom |> String.concat "; "
