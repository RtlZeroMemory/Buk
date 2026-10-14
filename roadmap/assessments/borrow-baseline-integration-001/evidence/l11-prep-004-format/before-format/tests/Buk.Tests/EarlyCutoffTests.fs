// What this file is:
// Early cutoff tests of library and executable compile keys (PERF-PRODUCTS-001 T2.3, decision
// ECUT1). `EarlyCutoffTests` is one xUnit class.
// What it does:
// Builds a base -> mid -> top -> app graph in process through one memo with a private persistent
// store, edits the base package privately, publicly, inside a generic capsule and by shifting
// source offsets, and checks which libraries and which root object recompile, that every
// executable equals a clean build of the same tree, and that a transitive grant scope separates
// library keys. An in-memory session edit must carry a fresh load's identities and key.
// Why and how:
// Keys bind each dependency's produced interface vector and authority scope across the whole
// transitive closure instead of its input key, so an edit that leaves the base image unchanged
// recompiles only the base and relinks. Any consumer output that differs from a clean build is
// the task's KILL criterion, so every case compares against a build with no memo or store.
namespace Buk.Tests

open System.Collections.Generic
open System.IO
open Buk.Base
open Buk.Compiler
open Buk.Semantics
open Xunit

module private CutoffFixture =
    let write root (relative: string) (text: string) =
        let path = Path.Combine(root, relative)
        Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
        File.WriteAllText(path, text)

    let library name dependency =
        let dependencies =
            match dependency with
            | Some(alias, path) -> $"[dependencies]\n{alias} = {{ path = \"{path}\" }}\n"
            | None -> ""

        $"[package]\nname = \"{name}\"\nkind = \"library\"\nroot = \"src\"\n{dependencies}"

    // Plan is private and non-generic: its body never reaches the base image. Keep is a generic
    // capsule that cut-mid's own capsule calls, so cut-top, which depends only on cut-mid,
    // instantiates the base capsule transitively (adversarial A1).
    let baseSource =
        "module Cut.Base;\n"
        + "func Plan(width: i32, length: i32): i32 { var padding: i32 = 0; if width > length { padding = width - length; } return padding; }\n"
        + "export func Pad(width: i32): i32 { return Plan(width, 2); }\n"
        + "export func Keep[T](value: T): T requires T: Copy { return value; }\n"

    let create () =
        let root = Helpers.testArtifactRoot "early-cutoff"
        write root "base/buk.toml" (library "cut-base" None)
        write root "base/src/base.buk" baseSource
        write root "mid/buk.toml" (library "cut-mid" (Some("base", "../base")))

        write
            root
            "mid/src/mid.buk"
            "module Cut.Mid; import Cut.Base.{Pad, Keep}; export func Mid[T](value: T): T requires T: Copy { return Keep[T](value); } export func Width(): i32 { return Pad(42); }"

        write root "top/buk.toml" (library "cut-top" (Some("mid", "../mid")))

        write
            root
            "top/src/top.buk"
            "module Cut.Top; import Cut.Mid.{Mid, Width}; export func Top(): i32 { return Mid(Width()) + 2; }"

        write
            root
            "app/buk.toml"
            "[package]\nname = \"cut-app\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\ntop = { path = \"../top\" }\n"

        write root "app/src/main.buk" "module Main; import Cut.Top.{Top}; export func Main(): i32 { return Top(); }"
        root

    let manifest root = Path.Combine(root, "app", "buk.toml")

    // One memo per test: it keeps every compiled library of the test in memory. Builds run as a
    // CLI request whose private store (cache, keys under the test root) enables executable (root
    // object) reuse.
    let memoWithStore (_: string) = LibraryCompilationMemo.create 32

    let request root =
        let request = BuildRequest.ofProcess ()

        let variables =
            Dictionary<string, string>(request.Environment, BuildRequest.environmentComparer)

        variables["BUK_CACHE_DIR"] <- Path.Combine(root, "cache")
        variables["BUK_CACHE_KEY_DIR"] <- Path.Combine(root, "keys")
        variables.Remove "BUK_CACHE_MAX_BYTES" |> ignore

        { request with
            Environment =
                BuildRequest.environment (variables |> Seq.map (fun pair -> pair.Key, pair.Value))
                |> Helpers.get
            UserStore = true }

    let build memo root output =
        NativeBuild.buildWithSessionMeasured
            memo
            { Inspect = false }
            (PackageCompilation.createSessionWithPolicyMeasured (request root) QueryLimits.defaults (manifest root) true)
            true
            (Path.Combine(root, output))
            WorkMeasure.Measured
        |> Helpers.get

    let calls name (queries: QueryExecutor) =
        queries.PhaseRecords()
        |> List.filter (fun phase -> phase.Name = name)
        |> List.sumBy _.CallCount

    /// Every published file of a build except interfaces, which carry this process's
    /// signature: objects and the executable, by name.
    let outputs (artifact: BuildArtifact) =
        let directory = Path.GetDirectoryName artifact.ExecutablePath

        Directory.GetFiles directory
        |> Array.filter (fun path -> Path.GetExtension path <> ".bki")
        |> Array.sort
        |> Array.map (fun path -> Path.GetFileName path, File.ReadAllBytes path)
        |> Array.toList

    // A clean build of the current tree: no memo, no store.
    let clean root output =
        build (LibraryCompilationMemo.create 0) root output |> fst

    /// Builds the edited tree and returns (library misses, library hits, root object hit).
    /// The executable and every object must equal a clean build's (the KILL criterion), and the
    /// program must still return 42.
    let rebuild memo root name =
        let artifact, queries = build memo root name
        let expected = clean root (name + "-clean")
        Assert.Equal<(string * byte array) list>(outputs expected, outputs artifact)
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rootHit =
            match calls "executable-cache-hit" queries, calls "executable-cache-miss" queries with
            | 1L, 0L -> true
            | 0L, 1L -> false
            | hits, misses -> failwithf "%s: executable cache %d hits, %d misses" name hits misses

        calls "library-cache-miss" queries, calls "library-cache-hit" queries, rootHit

    let edit root (relative: string) (before: string) (after: string) =
        let path = Path.Combine(root, relative)
        let text = File.ReadAllText path
        Assert.Contains(before, text)
        File.WriteAllText(path, text.Replace(before, after))

[<Trait("Slice", "native"); Trait("Category", "EarlyCutoff")>]
type EarlyCutoffTests() =

    [<Fact>]
    member _.``a private base edit recompiles only the base and the root object hits``() =
        let root = CutoffFixture.create ()
        let memo = CutoffFixture.memoWithStore root
        let cold, coldQueries = CutoffFixture.build memo root "cold"
        Assert.Equal(42, Helpers.run cold.ExecutablePath)
        Assert.Equal(3L, CutoffFixture.calls "library-cache-miss" coldQueries)

        CutoffFixture.edit root "base/src/base.buk" "if width > length" "if length < width"

        let misses, hits, rootHit = CutoffFixture.rebuild memo root "private"
        Assert.Equal(1L, misses)
        Assert.Equal(2L, hits)
        Assert.True(rootHit, "the root object recompiled although no admitted image changed")

        // A private function inserted before every declaration shifts all source offsets; no admitted
        // image carries an offset (closure names too, see the offset-shifting case), so it cuts off.
        CutoffFixture.edit
            root
            "base/src/base.buk"
            "module Cut.Base;\n"
            "module Cut.Base;\nfunc Shift(): i32 { return 0; }\n"

        let misses, hits, rootHit = CutoffFixture.rebuild memo root "inserted"
        Assert.Equal(1L, misses)
        Assert.Equal(2L, hits)
        Assert.True(rootHit, "an offset shift outside closures changed an admitted image")

    [<Fact>]
    member _.``a public base edit recompiles every dependent and the root object``() =
        let root = CutoffFixture.create ()
        let memo = CutoffFixture.memoWithStore root
        CutoffFixture.build memo root "cold" |> ignore

        CutoffFixture.edit
            root
            "base/src/base.buk"
            "export func Pad("
            "export func Extra(): i32 { return 1; }\nexport func Pad("

        let misses, hits, rootHit = CutoffFixture.rebuild memo root "public"
        Assert.Equal(3L, misses)
        Assert.Equal(0L, hits)
        Assert.False(rootHit)

    // cut-top imports only cut-mid, yet instantiates cut-base's capsule through cut-mid's: it
    // and the root must miss even if cut-mid's own image stays unchanged.
    [<Fact>]
    member _.``a generic capsule edit recompiles its direct and transitive consumers``() =
        let root = CutoffFixture.create ()
        let memo = CutoffFixture.memoWithStore root
        CutoffFixture.build memo root "cold" |> ignore

        CutoffFixture.edit root "base/src/base.buk" "{ return value; }" "{ let copy = value; return copy; }"

        let misses, hits, rootHit = CutoffFixture.rebuild memo root "capsule"
        Assert.Equal(3L, misses)
        Assert.Equal(0L, hits)
        Assert.False(rootHit)

    // Closure names derive from their declaration's key and source order (decision ID1,
    // PERF-IDENTITY-001 T4.3), so a private function inserted before a capsule holding a closure
    // shifts no name: only the base recompiles and its image cuts off.
    [<Fact>]
    member _.``an offset-shifting private edit before a closure capsule cuts off``() =
        let root = CutoffFixture.create ()

        CutoffFixture.edit
            root
            "base/src/base.buk"
            "{ return value; }"
            "{ let read: func(): T = || value; return read(); }"

        let memo = CutoffFixture.memoWithStore root
        CutoffFixture.build memo root "cold" |> ignore

        CutoffFixture.edit
            root
            "base/src/base.buk"
            "module Cut.Base;\n"
            "module Cut.Base;\nfunc Shift(): i32 { return 0; }\n"

        let misses, hits, rootHit = CutoffFixture.rebuild memo root "shifted"
        Assert.Equal(1L, misses)
        Assert.Equal(2L, hits)
        Assert.True(rootHit, "an offset shift before a closure changed an admitted image")

    // cut-wrap requests no authority itself; only its dependency cut-trusted does. The grant scope
    // of that transitive package is a key input of cut-wrap: today it rode on the dependency's
    // input key, now each closure member's scope is bound explicitly.
    [<Fact; Trait("Category", "FFI")>]
    member _.``a transitive grant scope separates the dependent's library key``() =
        let root = Helpers.testArtifactRoot "early-cutoff-authority"

        CutoffFixture.write root "trusted/buk.toml" (CutoffFixture.library "cut-trusted" None)

        CutoffFixture.write
            root
            "trusted/src/trusted.buk"
            "module Cut.Trusted; export trusted func Boundary(value: i32): i32 { return value; }"

        CutoffFixture.write root "wrap/buk.toml" (CutoffFixture.library "cut-wrap" (Some("trusted", "../trusted")))

        CutoffFixture.write
            root
            "wrap/src/wrap.buk"
            "module Cut.Wrap; import Cut.Trusted.{Boundary}; export func Wrap(): i32 { return Boundary(42); }"

        let app name =
            CutoffFixture.write
                root
                $"{name}/buk.toml"
                $"[package]\nname = \"{name}\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nwrap = {{ path = \"../wrap\" }}\n"

            CutoffFixture.write
                root
                $"{name}/src/main.buk"
                "module Main; import Cut.Wrap.{Wrap}; export func Main(): i32 { return Wrap(); }"

            Path.Combine(root, name, "buk.toml")

        let granted = app "granted-app"
        let other = app "other-app"
        let ungranted = app "ungranted-app"

        for manifest in [ granted; other ] do
            Service.grantResolvedAuthority manifest [ "cut-trusted" ]
            |> Helpers.get
            |> ignore


        let work = Helpers.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

        // The same synthetic vector for cut-trusted in every key: only scopes differ.
        let vector: InterfaceVector =
            { PublicContract = ContentHash.ofString "public"
              Implementation = ContentHash.ofString "implementation"
              Companion = ContentHash.ofString "companion"
              Tooling = ContentHash.ofString "tooling"
              Codegen = ContentHash.ofString "codegen" }

        // The roots load exactly as a build loads them: a grant binds the real build environment.
        let wrapKey manifest =
            let app =
                PackageCompilation.createSessionWithPolicyMeasured
                    (BuildRequest.ofProcess ())
                    QueryLimits.defaults
                    manifest
                    false
                |> Helpers.get
                |> fst
                |> _.Snapshot

            let wrap = app.Dependencies |> List.exactlyOne |> snd
            let trusted = wrap.Dependencies |> List.exactlyOne |> snd

            let authorities =
                FfiBindgen.captureAuthorities work.Request work.Queries.Limits app
                |> Helpers.get

            // cut-wrap's own scope is empty under every root; only cut-trusted's differs.
            Assert.Equal((None, None, None), FfiBindgen.authoritiesFor authorities wrap)

            let _, trustedScope, _ = FfiBindgen.authoritiesFor authorities trusted
            Assert.Equal(manifest <> ungranted, trustedScope.IsSome)

            LibraryCompilationMemo.key
                app
                work
                wrap
                authorities
                [ { Alias = "trusted"
                    Snapshot = trusted
                    Vector = vector } ]
            |> LibraryCompilationMemo.keyValue

        Assert.Equal(wrapKey granted, wrapKey other)
        Assert.NotEqual(wrapKey granted, wrapKey ungranted)

    // A retained session edits sources in memory (document edits, repair candidates, measured
    // member edits). Keys bind OwnIdentity, so an edited snapshot must carry exactly the
    // identities a fresh load of the edited tree computes, and a different library key.
    [<Fact>]
    member _.``an edited session snapshot carries the identities and key of a fresh load``() =
        let root = CutoffFixture.create ()
        let manifest = Path.Combine(root, "base", "buk.toml")

        let document = Service.openSemanticDocument manifest |> Helpers.get
        let version, before = document.Capture()

        let edited =
            CutoffFixture.baseSource.Replace("if width > length", "if length < width")

        document.Update(version, System.Text.Encoding.UTF8.GetBytes edited)
        |> Helpers.get
        |> ignore

        let _, after = document.Capture()
        Assert.NotEqual(before.Identity, after.Identity)
        Assert.NotEqual(before.OwnIdentity, after.OwnIdentity)

        CutoffFixture.write root "base/src/base.buk" edited

        let _, fresh = (Service.openSemanticDocument manifest |> Helpers.get).Capture()

        Assert.Equal(fresh.Identity, after.Identity)
        Assert.Equal(fresh.OwnIdentity, after.OwnIdentity)

        let work = Helpers.compilationWork (BuildRequest.ofProcess ()) QueryLimits.defaults

        let key (snapshot: Buk.Project.WorkspaceSnapshot) =
            let authorities =
                FfiBindgen.captureAuthorities work.Request work.Queries.Limits snapshot
                |> Helpers.get

            LibraryCompilationMemo.key snapshot work snapshot authorities []
            |> LibraryCompilationMemo.keyValue

        Assert.NotEqual(key before, key after)
        Assert.Equal(key fresh, key after)
