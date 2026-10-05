// What this file is:
// CompilerBuildIdentity, the process-immutable compiler build identity owner.
// What it does:
// Names the loaded compiler assembly MVIDs and resolved dependency manifests for grants and caches.
// Why and how:
// Both trust scope and persistent products must change with the compiler/backend build. Missing
// dependency manifests make the identity process-unique, so no cross-process reuse is admitted.
namespace Buk.Compiler

open System
open Buk.Backend.Llvm
open Buk.Base
open Buk.Codegen
open Buk.Mir
open Buk.Project
open Buk.Semantics
open Buk.SourceSyntax

module internal CompilerBuildIdentity =
    let private dependencyManifests () =
        try
            // An embedding host may have its own .deps.json (xUnit, an editor, etc.).
            // That host is not the compiler build: bind the manifest beside the loaded
            // bukc assembly so a service-created grant also works in the same CLI build.
            let assembly = typeof<CompilerFailure>.Assembly.Location
            let path = IO.Path.ChangeExtension(assembly, "deps.json")

            if String.IsNullOrWhiteSpace assembly || not (IO.File.Exists path) then
                "unavailable:" + Guid.NewGuid().ToString("N")
            else
                ContentHash.ofBytes (IO.File.ReadAllBytes path) |> ContentHash.value
        with
        | :? IO.IOException
        | :? UnauthorizedAccessException -> "unavailable:" + Guid.NewGuid().ToString("N")

    let value =
        lazy
            (([ typeof<ContentHash>
                typeof<SourceText>
                typeof<WorkspaceSnapshot>
                typeof<QueryExecutor>
                typeof<VerifiedCodegenReady>
                typeof<CodegenUnit>
                typeof<BackendArtifact>
                typeof<CompilerFailure> ]
              |> List.map (fun marker ->
                  marker.Assembly.GetName().Name
                  + "="
                  + marker.Assembly.ManifestModule.ModuleVersionId.ToString("N")))
             @ [ "deps=" + dependencyManifests () ]
             |> String.concat ",")

    // Compilation products also depend on the embedding host's resolved packages.
    // Retain the memo's existing complete host-manifest guard without making authority
    // depend on unrelated editor/test-host packages. Both observations live in this owner.
    let hostDependencies =
        lazy
            (let files =
                match AppContext.GetData "APP_CONTEXT_DEPS_FILES" with
                | :? string as paths ->
                    paths.Split(IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                    |> Array.sort
                | _ -> [||]

             try
                 if files.Length = 0 then
                     "unavailable:" + Guid.NewGuid().ToString("N")
                 else
                     files
                     |> Array.map (fun path -> ContentHash.ofBytes (IO.File.ReadAllBytes path) |> ContentHash.value)
                     |> String.concat ";"
             with
             | :? IO.IOException
             | :? UnauthorizedAccessException -> "unavailable:" + Guid.NewGuid().ToString("N"))
