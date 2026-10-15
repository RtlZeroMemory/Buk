// What this file is:
// PackageSources, the composed source space of one package's member files.
// What it does:
// Orders member files, gives each a distinct SourceFileId and a base offset in one package-wide
// text, and maps package-space ranges back to the member file and its local range.
// Why and how:
// A package is one module graph bound as one unit, so syntax ranges from every member must stay
// distinct through binding, HIR, MIR and borrow reporting. Each member is parsed file-relative and
// placed at its base offset (`Parser.rebase`), and the composed text is the members joined by one
// separator, so every existing range consumer can slice the composed text. Diagnostics are
// localized to member file ids at publication.
// A one-member package is its member exactly: base zero, the member's own file id and text.
namespace Buk.SourceSyntax

open System
open System.Text
open Buk.Base

/// One member file of a package. `RelativePath` uses forward slashes and is relative to the
/// package manifest directory; `Base` is the member's first offset in the package source space.
type SourceMember =
    { Path: string
      RelativePath: string
      Source: SourceText
      Base: int }

type PackageSources =
    private
        { Manifest: string
          Members: SourceMember list
          Text: SourceText
          Primary: int
          Identity: ContentHash }

[<RequireQualifiedAccess>]
module PackageSources =
    /// The file id of the composed space of a package with more than one member. Member files
    /// are numbered from one in member order.
    let compositeFileId = SourceFileId.create 0

    let private memberLength (value: SourceMember) = (Text.content value.Source).Length

    // Identity covers every member path and content in member order, so renaming, adding,
    // removing or editing any member changes it.
    let private identityOf (members: SourceMember list) =
        members
        |> List.map (fun value ->
            $"{value.RelativePath.Length}:{value.RelativePath}:{ContentHash.value (Text.hash value.Source)}")
        |> String.concat "\n"
        |> ContentHash.ofString

    let private compose (members: SourceMember list) =
        match members with
        | [ single ] -> Ok single.Source
        | _ ->
            members
            |> List.map (fun value -> Text.content value.Source)
            |> String.concat "\n"
            |> Encoding.UTF8.GetBytes
            |> Text.admit compositeFileId

    // Places already admitted members, in the given order, at consecutive base offsets.
    let private assemble manifest (primary: string option) (ordered: (string * string * SourceText) list) =
        let rec place offset remaining =
            match remaining with
            | [] -> []
            | (path, relative, source) :: rest ->
                let value =
                    { Path = path
                      RelativePath = relative
                      Source = source
                      Base = offset }

                value :: place (offset + memberLength value + 1) rest

        match ordered with
        | [] -> Error "a package needs at least one source file"
        | _ ->
            let members = place 0 ordered

            let primaryIndex =
                match primary with
                | None -> Ok 0
                | Some relative ->
                    match members |> List.tryFindIndex (fun value -> value.RelativePath = relative) with
                    | Some index -> Ok index
                    | None -> Error $"primary source is not a package member: {relative}"

            primaryIndex
            |> Result.bind (fun primaryIndex ->
                compose members
                |> Result.map (fun text ->
                    { Manifest = manifest
                      Members = members
                      Text = text
                      Primary = primaryIndex
                      Identity = identityOf members }))

    /// Builds the package source space from (full path, relative path, bytes) of every member.
    /// Members are ordered by ordinal relative path and numbered from one in that order here, so
    /// neither order nor file ids depend on filesystem enumeration. `primary` names the relative
    /// path of the executable entry, or None for a library, whose primary member is the first one.
    /// A file that is not UTF-8 is reported with its path; a problem of the member set (a duplicate
    /// path, a primary that is not a member) is reported with the manifest.
    let create manifest (primary: string option) (files: (string * string * byte array) list) =
        let ordered =
            files
            |> List.sortWith (fun (_, left, _) (_, right, _) -> String.CompareOrdinal(left, right))

        let duplicate =
            ordered
            |> List.pairwise
            |> List.tryPick (fun ((_, left, _), (path, right, _)) -> if left = right then Some path else None)

        match duplicate with
        | Some path -> Error(manifest, $"a package member path is listed twice: {path}")
        | None ->
            ordered
            |> List.mapi (fun index (path, relative, bytes) ->
                Text.admit (SourceFileId.create (index + 1)) bytes
                |> Result.map (fun source -> path, relative, source)
                |> Result.mapError (fun problem -> path, problem))
            |> List.fold
                (fun state item ->
                    state
                    |> Result.bind (fun values -> item |> Result.map (fun value -> value :: values)))
                (Ok [])
            |> Result.bind (
                List.rev
                >> assemble manifest primary
                >> Result.mapError (fun problem -> manifest, problem)
            )

    /// A one-member package whose only file is the admitted `source` (its file id is kept); used by
    /// single-source entry points.
    let single manifest relative source =
        assemble manifest None [ manifest, relative, source ]
        |> Result.defaultWith (fun problem -> invalidOp problem)

    /// The manifest path of the package, or the name a single-source entry point gave it.
    let manifest sources = sources.Manifest

    let members sources = sources.Members
    let text sources = sources.Text
    let fileId sources = Text.fileId sources.Text
    let primary sources = sources.Members[sources.Primary]
    let identity sources = sources.Identity
    let isComposite sources = sources.Members.Length > 1

    /// The member whose extent contains `offset`; a member's zero-width end position belongs to it.
    let tryMemberAt offset sources =
        sources.Members
        |> List.tryFind (fun value -> offset >= value.Base && offset <= value.Base + memberLength value)

    let tryMemberByFileId fileId sources =
        sources.Members |> List.tryFind (fun value -> Text.fileId value.Source = fileId)

    /// Maps a package-space range to its member file id and local range. A range outside every
    /// member, or one that crosses a member boundary, is returned unchanged with None.
    let localize (range: TextRange) sources =
        if not (isComposite sources) then
            Some(sources.Members.Head, range)
        else
            tryMemberAt range.Start sources
            |> Option.filter (fun value -> TextRange.finish range <= value.Base + memberLength value)
            |> Option.map (fun value -> value, TextRange.create (range.Start - value.Base) range.Length)

    /// Replaces the member at `relative` with `source` (same file id), recomputing bases.
    let replace relative (source: SourceText) sources =
        sources.Members
        |> List.map (fun value ->
            value.Path,
            value.RelativePath,
            if value.RelativePath = relative then
                source
            else
                value.Source)
        |> assemble sources.Manifest (Some (primary sources).RelativePath)
