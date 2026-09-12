namespace Buk.Tests

open System
open System.Diagnostics
open System.IO
open Buk.Project
open Xunit

[<Trait("Category", "Async")>]
type RuntimeScopeTests() =
    let buildAndRun (name: string) (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", name + "-" + Guid.NewGuid().ToString("N"))

        let output = Path.Combine(root, "out")

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let memory =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Memory")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nmemory = {{ path = \"{memory}\", version = \"0.1.0\" }}\nruntime = {{ path = \"{runtime}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.runtimeAuthorityPackages
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) output
        |> Helpers.get
        |> _.ExecutablePath
        |> Helpers.run

    let buildThread (name: string) (source: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", name + "-" + Guid.NewGuid().ToString("N"))

        let kernel =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Kernel")).Replace('\\', '/')

        let thread =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Thread")).Replace('\\', '/')

        let scheduling =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sys.Scheduling")).Replace('\\', '/')

        let sync =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Sync")).Replace('\\', '/')

        let runtime =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Runtime")).Replace('\\', '/')

        let memory =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", "Std.Memory")).Replace('\\', '/')

        Directory.CreateDirectory(Path.Combine(root, "src")) |> ignore

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"[package]\nname = \"{name}\"\nversion = \"0.1.0\"\nkind = \"executable\"\nroot = \"src\"\nentry = \"src/main.buk\"\n[dependencies]\nkernel = {{ path = \"{kernel}\", version = \"0.1.0\" }}\nthread = {{ path = \"{thread}\", version = \"0.1.0\" }}\nmemory = {{ path = \"{memory}\", version = \"0.1.0\" }}\nscheduling = {{ path = \"{scheduling}\", version = \"0.1.0\" }}\nsync = {{ path = \"{sync}\", version = \"0.1.0\" }}\nruntime = {{ path = \"{runtime}\", version = \"0.1.0\" }}\n"
        )

        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source)

        Buk.Compiler.Service.grantResolvedAuthority (Path.Combine(root, "buk.toml")) Helpers.threadAuthorityPackages
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))

    let buildAndRunThreadWithNative name (source: string) nativeSource =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let root =
            Path.Combine(repository, "artifacts", "tests", name + "-" + Guid.NewGuid().ToString("N"))

        let sourceRoot = Path.Combine(root, "src")
        let vendor = Path.Combine(root, "vendor")
        Directory.CreateDirectory sourceRoot |> ignore
        Directory.CreateDirectory vendor |> ignore

        let target = Target.admittedHost () |> Helpers.get

        let objectName =
            if OperatingSystem.IsWindows() then
                "thread.obj"
            else
                "thread.o"

        let cSource = Path.Combine(vendor, "thread.c")
        let cObject = Path.Combine(vendor, objectName)

        let nativeSource =
            if OperatingSystem.IsLinux() then
                """#define align(value) aligned(value)
#define __declspec(attribute) __attribute__((attribute))
"""
                + nativeSource
                + """

__attribute__((visibility("hidden"))) void* malloc(unsigned long bytes) {
    return HeapAlloc(GetProcessHeap(), 0, (SIZE_T)bytes);
}
__attribute__((visibility("hidden"))) void* realloc(void* value, unsigned long bytes) {
    return HeapReAlloc(GetProcessHeap(), 0, value, (SIZE_T)bytes);
}
__attribute__((visibility("hidden"))) void free(void* value) {
    if (!HeapFree(GetProcessHeap(), 0, value)) __builtin_trap();
}
"""
            else
                nativeSource

        File.WriteAllText(cSource, nativeSource)

        let start =
            ProcessStartInfo(
                Helpers.executableOnPath (if OperatingSystem.IsWindows() then "clang.exe" else "clang"),
                UseShellExecute = false,
                RedirectStandardError = true
            )

        for argument in [ $"--target={target.Triple}"; "-c"; cSource; "-o"; cObject ] do
            start.ArgumentList.Add argument

        use compiler = Process.Start start
        let error = compiler.StandardError.ReadToEnd()
        compiler.WaitForExit()
        Assert.True(compiler.ExitCode = 0, error)

        let dependency package =
            Path.GetRelativePath(root, Path.Combine(repository, "lib", package)).Replace('\\', '/')

        let thread = dependency "Std.Thread"
        let scheduling = dependency "Std.Sys.Scheduling"
        let sync = dependency "Std.Sync"
        let runtime = dependency "Std.Runtime"
        let memory = dependency "Std.Memory"

        File.WriteAllText(Path.Combine(sourceRoot, "main.buk"), source)

        File.WriteAllText(
            Path.Combine(root, "buk.toml"),
            $"""[package]
name = "{name}"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
thread = {{ path = "{thread}" }}
memory = {{ path = "{memory}" }}
scheduling = {{ path = "{scheduling}" }}
sync = {{ path = "{sync}" }}
runtime = {{ path = "{runtime}" }}

[unsafe]
reasons = "strict"
raw_ffi = "audited"
raw_ffi_modules = ["Main"]

[native.test]
headers = []
include_roots = []
defines = []
clang_options = []
treaties = []

[native.test.targets."{target.Triple}"]
order = [{{ input = "thread" }}]

[native.test.targets."{target.Triple}".inputs.thread]
kind = "object-file"
path = "vendor/{objectName}"
"""
        )

        Buk.Compiler.Service.grantResolvedAuthority
            (Path.Combine(root, "buk.toml"))
            (name :: Helpers.threadAuthorityPackages)
        |> Helpers.get
        |> ignore

        Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        |> Helpers.get
        |> _.ExecutablePath
        |> Helpers.run

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``Runtime Scope rejects suspending work until scheduled children are implemented``() =
        match
            buildThread
                "runtime-scope-suspending-work"
                "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, Scope, ScopePolicy}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Work[C](Runtime[C] runtime): i32 { await runtime.Yield(); return 42; } func Serve[C](Runtime[C] runtime): i32 fails i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| await Work(runtime)) { .Started(child) => match await child.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; } export func Main(in: Allocator storage): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Serve(runtime), in: storage) catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("HIR058", message)
        | result -> failwithf "expected suspending Scope work rejection, got %A" result

    [<Theory;
      InlineData("return 42;", "value");
      InlineData("if true { return 42; } else { return 41; }", "value");
      InlineData("if false { return 41; } else { return 42; }", "value");
      InlineData("if false { return panic; } return 42;", "value");
      InlineData("if true { return 42; } return panic;", "value");
      InlineData("var total = 0; while total < 42 { total = total + 1; } return total;", "value");
      InlineData("", "42");
      InlineData("return;", "42");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread block result inference executes exact return contracts``(body: string, completed: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in: Allocator storage): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => {completed}, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact = buildThread "thread-block-result" source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("return true;", "match value { true => 42, false => 0, }");
      InlineData("return Identity(42);", "value");
      InlineData("if false { return fail 21; } return 42;", "value");
      InlineData("if true { return fail 42; } return 0;", "value");
      InlineData("if false { return match true { true => panic, false => panic, }; } return 42;", "value");
      InlineData("let inner = Bool(|| { return true; }); if inner { return 42; } return 0;", "value");
      InlineData("var count = 41; return Increment(change count);", "value");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread block result inference isolates nested and failure results``(body: string, completed: string) =
        let outcome =
            if body = "if true { return fail 42; } return 0;" then
                ".Failed(error) => error, .Completed(value) => 0"
            else
                ".Completed(value) => " + completed + ", .Failed(error) => 0"

        let source =
            $"module Main; import Std.Thread.{{Spawn}}; func Identity[T](T value): T {{ return value; }} func Bool(func action(): bool): bool {{ return action(); }} func Increment(change i32 count): i32 {{ count = count + 1; return count; }} export func Main(in: Allocator storage): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ {outcome}, .Panicked(report) => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact = buildThread "thread-block-result-neighbors" source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``Thread block result inference transports a taken owner``(diverging: bool) =
        let body =
            if diverging then
                "if false { return Make(panic); } return Resource { Value: 42 };"
            else
                "use resource = Resource { Value: 42 }; return take resource;"

        let source =
            $"module Main; import Std.Thread.{{Spawn}}; @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Make(i32 value): Resource {{ return Resource {{ Value: value }}; }} func Consume(take Resource resource): i32 {{ let value = resource.Value; resource.Close(); return value; }} export func Main(in: Allocator storage): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => Consume(take value), .Failed(error) => 0, .Panicked(report) => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact = buildThread "thread-block-owned-result" source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("return 21;");
      InlineData("fail 21;");
      InlineData("panic;");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread inferred block capture cleans once on each controlled exit``(ending: string) =
        let outcome =
            match ending with
            | "return 21;" -> ".Completed(value) => value"
            | "fail 21;" -> ".Failed(error) => error"
            | _ -> ".Panicked(report) => 21"

        let source =
            $"module Main; import Std.Sync.{{LoadOrder, RmwOrder}}; import Std.Thread.{{Spawn}}; func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }} struct State {{ Atomic[i32] Count; }} @must_drop struct Resource {{ Shared[State] State; func Create(Shared[State] state): Resource {{ return Resource {{ State: state.Retain() }}; }} @cleanup func Close(take self) {{ let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; }} }} func Check(): i32 fails i32 {{ {ending} }} func Run(in: Allocator storage): i32 fails AllocError {{ use state = Shared[State].Create(State {{ Count: Atomic[i32].Create(0) }}); use resource = Resource.Create(state); let joined = match Spawn(|| {{ use owned = take resource; return Check(); }}, in: storage) {{ .Started(thread) => match thread.Join() {{ {outcome}, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; if joined == 21 {{ if state.Get().Count.Load(LoadOrder.SeqCst) == 1 {{ return 42; }} }} return 0; }} export func Main(in: Allocator storage): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact = buildThread "thread-block-capture-cleanup" source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "Native")>]
    [<InlineData("Pass(take thread)")>]
    [<InlineData("(match true { true => Pass(take thread), false => Pass(take thread), })")>]
    [<InlineData("((match Check() { _ => Pass(take thread), }) catch { _ => Pass(take thread), })")>]
    member _.``Thread general method receiver consumes nested handle once``(receiver: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; import Std.Thread.{{ThreadHandle}}; func Pass[T,E](take ThreadHandle[T,E] handle): ThreadHandle[T,E] {{ return take handle; }} func Check(): i32 fails i32 {{ return 42; }} export func Main(in: Allocator storage): i32 {{ return match Spawn(|| 42, in: storage) {{ .Started(thread) => match {receiver}.Join() {{ .Completed(value) => value, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact = buildThread "thread-nested-receiver" source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        if receiver = "Pass(take thread)" then
            // Recompile from published contracts and objects in a directory with no sources.
            // This API receives no manifest or source resolver for the producer packages.
            let published = Path.GetDirectoryName artifact.ExecutablePath
            let isolated = Path.Combine(published, "source-free")
            Directory.CreateDirectory isolated |> ignore

            let packages =
                [ "Buk.Std.Kernel"
                  "Buk.Std.Memory"
                  "Buk.Std.Sys.Scheduling"
                  "Buk.Std.Sys.Time"
                  "Buk.Std.Sys.Sync.Mutex"
                  "Buk.Std.Sys.Sync.RwLock"
                  "Buk.Std.Sys.Threading"
                  "Buk.Std.Sync"
                  "Buk.Std.Runtime"
                  "Buk.Std.Thread" ]

            let objectExtension = if OperatingSystem.IsWindows() then ".obj" else ".o"

            for package in packages do
                for extension in [ ".bki"; objectExtension ] do
                    File.Copy(Path.Combine(published, package + extension), Path.Combine(isolated, package + extension))

            Assert.Empty(Directory.EnumerateFiles(isolated, "*.buk", SearchOption.AllDirectories))
            let target = Target.admittedHost () |> Helpers.get

            let compilation =
                Buk.Compiler.Service.compilePublishedSourceFree
                    target
                    (Buk.Base.SourceFileId.create 906)
                    (System.Text.Encoding.UTF8.GetBytes source)
                    (packages
                     |> List.map (fun package ->
                         Buk.Semantics.StableKey.create package |> Helpers.get,
                         Path.Combine(isolated, package + ".bki"),
                         (if package = "Buk.Std.Thread" then
                              [ "Spawn"; "ThreadHandle" ]
                          else
                              [])))
                |> Helpers.get

            let consumerObject = Path.Combine(isolated, "consumer.obj")
            let executable = Path.Combine(isolated, "consumer.exe")
            File.WriteAllBytes(consumerObject, compilation.Artifact.ObjectBytes)

            let plan =
                Buk.Compiler.Service.createLinkPlanMany
                    target
                    (Helpers.nativeLinker ())
                    (consumerObject
                     :: (packages
                         |> List.map (fun package -> Path.Combine(isolated, package + objectExtension))))
                    executable
                |> Buk.Compiler.Service.verifyLinkPlan
                |> Helpers.get
                |> Buk.Codegen.LinkPlan.value

            let start =
                ProcessStartInfo(
                    plan.LinkerPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                )

            plan.Arguments |> List.iter start.ArgumentList.Add
            use link = Process.Start start
            let output = link.StandardOutput.ReadToEndAsync()
            let errors = link.StandardError.ReadToEndAsync()

            if not (link.WaitForExit(30000)) then
                link.Kill(true)
                failwith "source-free receiver link timed out"

            Assert.True(link.ExitCode = 0, output.Result + errors.Result)
            Assert.Equal(42, Helpers.run executable)

    [<Fact; Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``Thread block result witnesses include syntactically checked returns``() =
        let source =
            "module Main; import Std.Thread.{Spawn}; export func Main(in: Allocator storage): i32 { return match Spawn(|| { panic; return 42; }, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 42, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"

        let artifact = buildThread "thread-block-syntactic-result" source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("return Seed { Value: 42 };", "", "SEM297");
      InlineData("return span.Count();", "let values = [42]; let span = values.AsSpan();", "SEM227");
      Trait("Category", "Callable")>]
    member _.``Thread inferred block results preserve crossing restrictions``
        (body: string, setup: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; @no_send struct Seed {{ i32 Value; }} export func Main(in: Allocator storage): i32 {{ {setup} return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => 42, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match buildThread "thread-block-crossing" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun value -> value.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Theory;
      InlineData("if true { return 42; }", "SEM030");
      InlineData("if true { return 42; } else { return false; }", "SEM026");
      InlineData("if true { return false; } else { return 42; }", "SEM026");
      InlineData("if true { return; } else { return 42; }", "SEM026");
      InlineData("panic;", "SEM227");
      InlineData("return panic;", "SEM227");
      InlineData("return 42; return false;", "SEM026");
      InlineData("fail 42;", "SEM227");
      Trait("Category", "Callable")>]
    member _.``Thread block result inference rejects missing or conflicting witnesses``
        (body: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in: Allocator storage): i32 {{ return match Spawn(|| {{ {body} }}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => 42, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match buildThread "thread-block-result-rejection" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Spawn transfers owned work into one joinable native handle``() =
        let artifact =
            buildThread
                "thread-spawn"
                "module Main; import Std.Thread.{Spawn}; @move_only struct Work { i32 Value; } export func Main(in: Allocator storage): i32 { let work = Work { Value: 42 }; return match Spawn([take work] || work.Value, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData("Spawn[i64,Unit]")>]
    [<InlineData("Spawn[_,Unit]")>]
    [<InlineData("Spawn")>]
    member _.``Thread Spawn uses generic and expected context on the retained path``(call: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn,ThreadSpawn}}; func Check(i64 value): i32 {{ if value == 42 {{ return 42; }} return 0; }} func Finish(take ThreadSpawn[i64,Unit] result): i32 {{ return match result {{ .Started(thread) => match thread.Join() {{ .Completed(value) => Check(value), _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} export func Main(in: Allocator storage): i32 {{ return Finish(take {call}(|| 42, in: storage)); }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        let artifact = buildThread "thread-contextual-spawn" source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency")>]
    [<InlineData("Spawn[i32,Unit]", "|| value")>]
    [<InlineData("Spawn[bool,Unit]", "|| 42")>]
    member _.``Thread Spawn explicit arguments preserve crossing and result checks``(call: string, work: string) =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; export func Main(in: Allocator storage): i32 {{ let value = 42; use result = {call}({work}, in: storage); return 0; }}"

        match buildThread "thread-explicit-spawn-rejection" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) -> Assert.NotEmpty diagnostics
        | Ok _ -> failwith "retained capture or callback result was incorrectly admitted"
        | Error failure -> failwithf "unexpected retained callback failure: %A" failure

    [<Fact; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Spawn accepts an explicit Copy snapshot without retiring its source``() =
        let artifact =
            buildThread
                "thread-copy-snapshot"
                "module Main; import Std.Thread.{Spawn}; struct Seed { i32 Value; } export func Main(in: Allocator storage): i32 { var seed = Seed { Value: 21 }; let result = match Spawn([copy seed] || seed.Value, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; seed.Value = seed.Value + 21; if seed.Value == 42 { return result + 21; } return 0; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("", "", "seed.Value", "SEM227");
      InlineData("", "[seed]", "seed.Value", "SEM227");
      InlineData("", "[change seed]", "Change(change seed)", "SEM227");
      InlineData("@move_only", "[copy seed]", "seed.Value", "SEM227");
      InlineData("@no_send", "[copy seed]", "seed.Value", "SEM297");
      Trait("Category", "Callable");
      Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Copy does not grant borrowed or NoSend authority``
        (attribute: string, capture: string, expression: string, diagnosticId: string)
        =
        let source =
            $"module Main; import Std.Thread.{{Spawn}}; {attribute} struct Seed {{ i32 Value; }} func Change(change Seed seed): i32 {{ seed.Value = seed.Value + 1; return seed.Value; }} export func Main(in: Allocator storage): i32 {{ var seed = Seed {{ Value: 42 }}; return match Spawn({capture} || {expression}, in: storage) {{ .Started(thread) => match thread.Join() {{ .Completed(value) => value, _ => 0, }}, .NotStarted(failure) => Discard(take failure.Work), }}; }} func Discard[T,E](func take work(): T fails E): i32 {{ use rejected = take work; return 0; }}"

        match buildThread "thread-copy-authority" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = diagnosticId)
        | result -> failwithf "expected %s, got %A" diagnosticId result

    [<Fact; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Copy cannot detach a borrowed span from its backing``() =
        let source =
            "module Main; import Std.Thread.{Spawn}; export func Main(in: Allocator storage): i32 { let values = [42]; let span = values.AsSpan(); return match Spawn([copy span] || span.Count(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 42, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"

        match buildThread "thread-copy-borrowed-span" source with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected borrowed crossing rejection, got %A" result

    [<Fact; Trait("Category", "Callable"); Trait("Category", "MIR")>]
    member _.``later argument failure rejects an unprotected block capture``() =
        let source =
            "module Main; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Dispatch(func take action(): i32 fails i32, i32 seed): i32 fails i32 { return action(); } func Fail(): i32 fails i32 { fail 21; } func Work(take Resource owner): i32 fails i32 { return Dispatch(|| { owner.Close(); return 42; }, Fail()); } export func Main(): i32 { return Work(Resource { Value: 42 }) catch { error => error, }; }"

        let bound = Helpers.bind source |> Helpers.get

        Buk.Semantics.Hir.lower bound
        |> Buk.Semantics.Hir.verify (Helpers.builtins bound.Module.Context)
        |> Helpers.get
        |> ignore

        match buildThread "block-before-entry" source with
        | Error(Buk.Compiler.InfrastructureFailure message) ->
            Assert.Contains("MIR057 fallible Take owner escapes failure", message)
        | result -> failwithf "expected pre-entry ownership rejection, got %A" result

    [<Theory;
      InlineData("success", false);
      InlineData("success", true);
      InlineData("failure", false);
      InlineData("failure", true);
      InlineData("use-return", false);
      InlineData("use-return", true);
      InlineData("use-failure", false);
      InlineData("use-failure", true);
      InlineData("panic", false);
      InlineData("panic", true);
      InlineData("defer-return", false);
      InlineData("defer-return", true);
      InlineData("defer-failure", false);
      InlineData("defer-failure", true);
      Trait("Category", "Callable");
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Native")>]
    member _.``Thread mixed Copy and Take captures preserve one resource cleanup``(exit: string, block: bool) =
        let work, outcome =
            match exit with
            | "success" -> "resource.Close(); return seed;", ".Completed(value) => value"
            | "failure" -> "resource.Close(); fail seed;", ".Failed(error) => error"
            | "use-return" -> "use owned = take resource; return seed;", ".Completed(value) => value"
            | "use-failure" -> "use owned = take resource; fail seed;", ".Failed(error) => error"
            | "defer-return" -> "defer { resource.Close(); } return seed;", ".Completed(value) => value"
            | "defer-failure" -> "defer { resource.Close(); } fail seed;", ".Failed(error) => error"
            | _ -> "use owned = take resource; if seed == 21 { panic; } return 0;", ".Panicked(report) => 21"

        let work =
            if block then
                "return Dispatch(|| { " + work + " });"
            else
                work

        let source =
            $"module Main; import Std.Sync.{{LoadOrder, RmwOrder}}; import Std.Thread.{{Spawn}}; import Std.Thread.{{ThreadStartFailure}}; struct State {{ Atomic[i32] Count; }} @must_drop struct Resource {{ Shared[State] State; func Create(Shared[State] state): Resource {{ return Resource {{ State: state.Retain() }}; }} @cleanup func Close(take self) {{ let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; }} }} func Dispatch(func take action(): i32 fails i32): i32 fails i32 {{ return action(); }} func Work(take Resource resource, i32 seed): i32 fails i32 {{ {work} }} func Invoke(func take work(): i32 fails i32) {{ let ignored = work() catch {{ _ => 0, }}; return; }} func Recover(take ThreadStartFailure[i32,i32] failure): i32 {{ Invoke(take failure.Work); return 0; }} func Start(take Resource resource, in: Allocator storage): i32 {{ let seed = 21; return match Spawn([take resource, copy seed] || Work(take resource, seed), in: storage) {{ .Started(thread) => match thread.Join() {{ {outcome}, _ => 0, }}, .NotStarted(failure) => Recover(take failure), }}; }} func Run(in: Allocator storage): i32 fails AllocError {{ use state = Shared[State].Create(State {{ Count: Atomic[i32].Create(0) }}); use resource = Resource.Create(state); let result = Start(take resource); let cleaned = state.Get().Count.Load(LoadOrder.SeqCst); if result == 21 {{ if cleaned == 1 {{ return 42; }} }} return 0; }} export func Main(in: Allocator storage): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact = buildThread ("thread-mixed-copy-" + exit) source |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope preallocates starts joins and returns ordered events``() =
        let artifact =
            buildThread
                "thread-scope-native"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Ignore() { return; } func Child(): Unit fails i32 { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func Body(change ThreadScope[i32] scope) fails i32 { match scope.Spawn(|| Child()) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; } func Count(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); if events.Count() == 2 { return 2; } return 0; } func Run(in: Allocator storage): i32 fails AllocError { return Count(take Scope[i32](1, Body, in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(2, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope joins two children before a failing body returns``() =
        let artifact =
            buildThread
                "thread-scope-outcomes"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Ignore() { return; } func FailedChild(): Unit fails i32 { fail 7; } func PanicChild(): Unit fails i32 { panic; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func Body(change ThreadScope[i32] scope) fails i32 { match scope.Spawn(|| FailedChild()) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; match scope.Spawn(|| PanicChild()) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; fail 5; } func Count(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); if events.Count() == 3 { return 42; } return 0; } func Run(in: Allocator storage): i32 fails AllocError { return Count(take Scope[i32](2, Body, in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope capacity rejection returns work without an event``() =
        let artifact =
            buildThread
                "thread-scope-capacity"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ScopedCapacityFailure, ScopedStartFailure, ThreadScope, ThreadScopeOutcome}; func Ignore() { return; } func Child(): Unit fails i32 { return; } func InvokeWork(func take work() fails i32): i32 { work() catch { _ => Ignore(), }; return 41; } func Invoke(take ScopedCapacityFailure[i32] failure): i32 { return InvokeWork(take failure.Work); } func Reject(take ScopedStartFailure[i32] failure): i32 { return InvokeWork(take failure.Work); } func Body(change ThreadScope[i32] scope) fails i32 { let value = match scope.Spawn(|| Child()) { .Capacity(failure) => Invoke(take failure), .Started => 0, .NotStarted(failure) => Reject(take failure), }; if value != 41 { fail 90; } } func Count(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); if events.Count() == 1 { return 1; } return 0; } func Run(in: Allocator storage): i32 fails AllocError { return Count(take Scope[i32](0, Body, in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(1, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope allocation failure discharges the uninvoked body``() =
        let result =
            buildAndRunThreadWithNative
                "thread-scope-allocation-rejected"
                "@link(test) module Main; import Std.Memory.{Discharge}; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; export extern unsafe func body_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func cleanup_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func mark_body(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func mark_cleanup(): i32 [noalloc, no_panic, no_trap]; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { let marked = unsafe \"observe rejected body cleanup\" { mark_cleanup() }; return; } } enum BodyDischarge { Value } conform BodyDischarge to Discharge[scoped func take(change ThreadScope[i32]) fails i32] { func Discharge(take (scoped func take(change ThreadScope[i32]) fails i32) body) [noalloc, no_panic, no_trap] { use rejected = take body; return; } } func Body(take Resource resource) fails i32 { let marked = unsafe \"observe body invocation\" { mark_body() }; resource.Close(); } func Consume(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); return 0; } func Counts(): i32 { let body = unsafe \"observe body invocation\" { body_count() }; let cleanup = unsafe \"observe body discharge\" { cleanup_count() }; return body * 10 + cleanup; } func Run(in: Allocator storage): i32 fails AllocError { let policy = BodyDischarge.Value; use resource = Resource { Value: 0 }; return Consume(take Scope[i32](1, [take resource] |change scope| Body(take resource), bodyDischarge: policy, in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => Counts(), }; }"
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int bodies; static int cleanups; int body_count(void) { return bodies; } int cleanup_count(void) { return cleanups; } int mark_body(void) { bodies += 1; return bodies; } int mark_cleanup(void) { cleanups += 1; return cleanups; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; (void)bytes; return (void*)0; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; return 1; }"

        Assert.Equal(1, result)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope start rejection returns work and records one ordered event``() =
        let native =
            if OperatingSystem.IsWindows() then
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char first[16384]; __declspec(align(16)) static unsigned char second[16384]; static int allocations; static int starts; static int frees; static int works; int start_count(void) { return starts; } int free_count(void) { return frees; } int work_count(void) { return works; } int mark_work(void) { works += 1; return works; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(first)) return (void*)0; allocations += 1; return allocations == 1 ? first : second; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; } void* CreateThread(void* attributes, SIZE_T stack, void* entry, void* context, DWORD flags, DWORD* id) { (void)attributes; (void)stack; (void)entry; (void)context; (void)flags; (void)id; starts += 1; return (void*)0; } DWORD GetLastError(void) { return 1234; }"
            else
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char first[16384]; __declspec(align(16)) static unsigned char second[16384]; static int allocations; static int starts; static int frees; static int works; int start_count(void) { return starts; } int free_count(void) { return frees; } int work_count(void) { return works; } int mark_work(void) { works += 1; return works; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(first)) return (void*)0; allocations += 1; return allocations == 1 ? first : second; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; } int pthread_create(unsigned long* thread, const void* attributes, void* (*entry)(void*), void* context) { (void)thread; (void)attributes; (void)entry; (void)context; starts += 1; return 77; }"

        let result =
            buildAndRunThreadWithNative
                "thread-scope-start-rejected"
                "@link(test) module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; export extern unsafe func start_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func work_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func mark_work(): i32 [noalloc, no_panic, no_trap]; func Ignore() { return; } func Child(): Unit fails i32 { let marked = unsafe \"observe returned work\" { mark_work() }; return; } func Invoke(func take work() fails i32) { work() catch { _ => Ignore(), }; } func Body(change ThreadScope[i32] scope) fails i32 { match scope.Spawn(|| Child()) { .Started => Ignore(), .NotStarted(failure) => Invoke(take failure.Work), .Capacity(failure) => Invoke(take failure.Work), }; } func Consume(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); if events.Count() == 2 { return 2; } return 0; } func Run(in: Allocator storage): i32 fails AllocError { return Consume(take Scope[i32](1, Body, in: storage)); } export func Main(in: Allocator storage): i32 { let events = Run() catch { _ => 0, }; let starts = unsafe \"observe rejected start\" { start_count() }; let frees = unsafe \"observe scope storage reclaim\" { free_count() }; let works = unsafe \"observe returned work invocation\" { work_count() }; return events * 1000 + starts * 100 + frees * 10 + works; }"
                native

        Assert.Equal((if OperatingSystem.IsWindows() then 2121 else 73), result)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Join returns the worker typed failure``() =
        let artifact =
            buildThread
                "thread-typed-failure"
                "module Main; import Std.Thread.{Spawn}; struct Fault { i32 Code; } func Fail(): i32 fails Fault { fail Fault { Code: 42 }; } func Run(in: Allocator storage): i32 fails Fault { return match Spawn(|| Fail(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, .Failed(error) => error.Code, .Panicked(report) => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in: Allocator storage): i32 { return Run() catch { error => error.Code, }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread root contains Panic as the canonical PanicReport``() =
        let artifact =
            buildThread
                "thread-panic-report"
                "module Main; import Std.Thread.{Spawn}; export func Main(in: Allocator storage): i32 { return match Spawn(|| panic, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 42, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread allocation rejection returns invokable Work without starting a child``(snapshot: bool) =
        let source =
            "@link(test) module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartError, ThreadStartFailure}; export extern unsafe func allocation_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; @move_only struct Work { i32 Value; } func Run(take Work work): i32 { return work.Value; } func Invoke(func take work(): i32 fails Unit): i32 fails Unit { return work(); } func Recover(take ThreadStartFailure[i32,Unit] failure): i32 { let allocation = match failure.Error { .Allocation(error) => 1, .Platform(error) => 0, }; let value = Invoke(take failure.Work) catch { _ => 0, }; let allocations = unsafe \"observe the selected allocator rejection\" { allocation_count() }; let frees = unsafe \"no backing existed to reclaim\" { free_count() }; if allocation == 1 { if allocations == 1 { if frees == 0 { return value; } } } return 0; } export func Main(in: Allocator storage): i32 { let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Recover(take failure), }; }"

        let source =
            if snapshot then
                source
                    .Replace(
                        "let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage)",
                        "var seed = 21; let work = Work { Value: 21 }; return match Spawn([take work, copy seed] || Run(take work) + seed, in: storage)"
                    )
                    .Replace(
                        "func Recover(take ThreadStartFailure",
                        "func Recover(change i32 seed, take ThreadStartFailure"
                    )
                    .Replace("failure): i32 {", "failure): i32 { seed = 99;")
                    .Replace("Recover(take failure)", "Recover(change seed, take failure)")
            else
                source

        let result =
            buildAndRunThreadWithNative
                "thread-allocation-rejected"
                source
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int allocations; static int frees; int allocation_count(void) { return allocations; } int free_count(void) { return frees; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; (void)bytes; allocations += 1; return (void*)0; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; (void)value; frees += 1; return 1; }"

        Assert.Equal(42, result)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread platform rejection returns Work and reclaims caller storage``(snapshot: bool) =
        let native =
            if OperatingSystem.IsWindows() then
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[4096]; static int starts; static int frees; int start_count(void) { return starts; } int free_count(void) { return frees; } int expected_error(void) { return 1234; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; if (value == backing) frees += 1; return 1; } void* CreateThread(void* attributes, SIZE_T stack, void* entry, void* context, DWORD flags, DWORD* id) { (void)attributes; (void)stack; (void)entry; (void)context; (void)flags; (void)id; starts += 1; return (void*)0; } DWORD GetLastError(void) { return 1234; }"
            else
                "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[4096]; static int starts; static int frees; int start_count(void) { return starts; } int free_count(void) { return frees; } int expected_error(void) { return 77; } void* GetProcessHeap(void) { return (void*)1; } void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { (void)heap; (void)flags; if (bytes > sizeof(backing)) return (void*)0; return backing; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { (void)heap; (void)flags; (void)value; (void)bytes; return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { (void)heap; (void)flags; if (value == backing) frees += 1; return 1; } int pthread_create(unsigned long* thread, const void* attributes, void* (*entry)(void*), void* context) { (void)thread; (void)attributes; (void)entry; (void)context; starts += 1; return 77; }"

        let source =
            "@link(test) module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; export extern unsafe func start_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func free_count(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func expected_error(): i32 [noalloc, no_panic, no_trap]; @move_only struct Work { i32 Value; } func Run(take Work work): i32 { return work.Value; } func Invoke(func take work(): i32 fails Unit): i32 fails Unit { return work(); } func Same(i32 left, i32 right): i32 { if left == right { return 1; } return 0; } func Recover(take ThreadStartFailure[i32,Unit] failure): i32 { let expected = unsafe \"read the platform fixture status\" { expected_error() }; let platform = match failure.Error { .Allocation(error) => 0, .Platform(error) => Same(error, expected), }; let value = Invoke(take failure.Work) catch { _ => 0, }; let starts = unsafe \"one native start was attempted\" { start_count() }; let frees = unsafe \"the rejected control block was reclaimed\" { free_count() }; if platform == 1 { if starts == 1 { if frees == 1 { return value; } } } return 0; } export func Main(in: Allocator storage): i32 { let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Recover(take failure), }; }"

        let source =
            if snapshot then
                source
                    .Replace(
                        "let work = Work { Value: 42 }; return match Spawn([take work] || Run(take work), in: storage)",
                        "var seed = 21; let work = Work { Value: 21 }; return match Spawn([take work, copy seed] || Run(take work) + seed, in: storage)"
                    )
                    .Replace(
                        "func Recover(take ThreadStartFailure",
                        "func Recover(change i32 seed, take ThreadStartFailure"
                    )
                    .Replace("failure): i32 {", "failure): i32 { seed = 99;")
                    .Replace("Recover(take failure)", "Recover(change seed, take failure)")
            else
                source

        let result = buildAndRunThreadWithNative "thread-platform-rejected" source native

        Assert.Equal(42, result)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("match", 1)>]
    [<InlineData("match", 0)>]
    [<InlineData("match", 2)>]
    [<InlineData("if", 1)>]
    [<InlineData("if", 0)>]
    [<InlineData("if", 2)>]
    [<InlineData("break", 1)>]
    [<InlineData("continue", 1)>]
    member _.``pattern branch and loop cleanup has an exact native trace``(control: string, choice: int) =
        let body =
            match control with
            | "match" -> "return match Make() { .Have(value) => Consume(take value), .None => 42, .Other => 42, };"
            | "if" -> "if Make() is .Have(value) { use owned = take value; return owned.Value; } return 42;"
            | exit ->
                $"while Make() is .Have(value) {{ use owned = take value; if owned.Value != 42 {{ return 0; }} {exit}; }} return 42;"

        let source =
            $"@link(test) module Main; export extern unsafe func cleaned(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func next_case(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func result(): i32 [noalloc, no_panic, no_trap]; @must_drop struct R {{ i32 Value; @cleanup func Close(take self) {{ let marked = unsafe \"record pattern cleanup\" {{ cleaned() }}; return; }} }} union Wrap {{ Have(R), None, Other }} func Make(): Wrap {{ let choice = unsafe \"select the finite pattern path\" {{ next_case() }}; if choice == 1 {{ return Wrap.Have(R {{ Value: 42 }}); }} if choice == 0 {{ return Wrap.None; }} return Wrap.Other; }} func Consume(take R value): i32 {{ use owned = take value; return owned.Value; }} func Run(): i32 {{ {body} }} export func Main(): i32 {{ let value = Run(); if value != 42 {{ return 0; }} return unsafe \"check cleanup after the control scope\" {{ result() }}; }}"

        let expectedCalls = if control = "continue" then 2 else 1
        let expectedCleanups = if choice = 1 then 1 else 0

        let native =
            $"typedef unsigned long DWORD; typedef unsigned long long SIZE_T; static int calls, cleans, bad_order; int cleaned(void) {{ cleans += 1; return 0; }} int next_case(void) {{ calls += 1; if (calls > 1 && cleans != 1) bad_order = 1; return calls == 1 ? {choice} : 0; }} int result(void) {{ return cleans == {expectedCleanups} && calls == {expectedCalls} && !bad_order ? 42 : 0; }} void* GetProcessHeap(void) {{ return (void*)1; }} void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) {{ return (void*)0; }} void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) {{ return (void*)0; }} int HeapFree(void* heap, DWORD flags, void* value) {{ return 1; }}"

        Assert.Equal(42, buildAndRunThreadWithNative "pattern-control-cleanup" source native)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread rejected Work cleans captured resource without invoking body``(platform: bool) =
        let source =
            "@link(test) module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; export extern unsafe func cleaned(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func invoked(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func result(): i32 [noalloc, no_panic, no_trap]; export extern unsafe func recovered(): i32 [noalloc, no_panic, no_trap]; @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { let marked = unsafe \"record capture cleanup\" { cleaned() }; return; } } func Run(take Resource resource): i32 { use owned = take resource; let marked = unsafe \"record unexpected body invocation\" { invoked() }; panic; } func Recover(take ThreadStartFailure[i32,Unit] failure): i32 { let observed = unsafe \"observe returned capture before disposal\" { recovered() }; use rejected = take failure.Work; return 0; } export func Main(in: Allocator storage): i32 { use resource = Resource { Value: 42 }; let ignored = match Spawn(|| Run(take resource), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => 0, .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Recover(take failure), }; return unsafe \"observe rejected work lifetime\" { result() }; }"

        let native =
            "typedef unsigned long DWORD; typedef unsigned long long SIZE_T; __declspec(align(16)) static unsigned char backing[4096]; static int cleans, bodies, allocations, starts, frees, returned_live; int recovered(void) { returned_live = cleans == 0 && bodies == 0; return 0; } int cleaned(void) { cleans += 1; return 0; } int invoked(void) { bodies += 1; return 0; } void* GetProcessHeap(void) { return (void*)1; } void* HeapReAlloc(void* heap, DWORD flags, void* value, SIZE_T bytes) { return (void*)0; } int HeapFree(void* heap, DWORD flags, void* value) { if (value == backing) frees += 1; return 1; } void* CreateThread(void* attributes, SIZE_T stack, void* entry, void* context, DWORD flags, DWORD* id) { starts += 1; return (void*)0; } DWORD GetLastError(void) { return 1234; } int pthread_create(unsigned long* thread, const void* attributes, void* (*entry)(void*), void* context) { starts += 1; return 77; }"
            + (if platform then
                   "void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { allocations += 1; return bytes <= sizeof(backing) ? backing : (void*)0; } int result(void) { return returned_live && cleans == 1 && bodies == 0 && allocations == 1 && starts == 1 && frees == 1 ? 42 : 0; }"
               else
                   "void* HeapAlloc(void* heap, DWORD flags, SIZE_T bytes) { allocations += 1; return (void*)0; } int result(void) { return returned_live && cleans == 1 && bodies == 0 && allocations == 1 && starts == 0 && frees == 0 ? 42 : 0; }")

        Assert.Equal(42, buildAndRunThreadWithNative "thread-rejected-capture-cleanup" source native)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Architecture")>]
    member _.``recursive Box source is rejected before Thread crossing classification``() =
        match
            buildThread
                "thread-recursive-box-crossing"
                "module Main; import Std.Thread.{Spawn}; @move_only struct Node { Box[Node] Next; } func Spawn(take Node node, in: Allocator storage): i32 { return match Spawn([take node] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(): i32 { return 42; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM150")
        | result -> failwithf "expected recursive Box storage rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread outcome identity ignores structural decoys``() =
        let artifact =
            buildThread
                "thread-outcome-decoy"
                "module Main; import Std.Thread.{Spawn}; union DecoyOutcome[T,E] { Completed(T), Failed(E), Panicked(i32), } func Seed(): DecoyOutcome[i32,Unit] { return DecoyOutcome[i32,Unit].Completed(1); } export func Main(in: Allocator storage): i32 { let seed = match Seed() { .Completed(value) => value, _ => 0, }; return match Spawn(|| 41, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value + seed, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects raw-pointer capture without crossing treaty``() =
        match
            buildThread
                "thread-spawn-raw-pointer"
                "module Main; import Std.Thread.{Spawn}; export unsafe func Main(in: Allocator storage): i32 { unsafe \"the raw pointer is deliberately unauthenticated crossing evidence\" { let raw = NullableMutPtr[C.Void].Null(); return match Spawn([take raw] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected crossing rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``Thread Spawn rejects a NoSend lock guard``() =
        match
            buildThread
                "thread-spawn-lock-guard"
                "module Main; import Std.Sync.{Mutex}; import Std.Thread.{Spawn}; struct Cell { i32 Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Run(take Mutex[Cell] incoming, in: Allocator storage): i32 { use mutex = Keep(take incoming); use guard = mutex.Lock(); return match Spawn([take guard] || 42, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in: Allocator storage): i32 { return match Mutex[Cell].Create(Cell { Value: 42 }) { .Created(mutex) => Run(take mutex), .NotCreated(failure) => 0, }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
        | result -> failwithf "expected NoSend guard rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Semantics")>]
    member _.``thread boundaries reject NoSend result and failure payloads``() =
        let sources =
            [ "thread-nosend-result",
              "module Main; import Std.Thread.{Spawn}; @no_send struct Payload { i32 Value; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(in: Allocator storage): i32 { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => value.Value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
              "thread-nosend-failure",
              "module Main; import Std.Thread.{Spawn}; @no_send struct Fault { i32 Value; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(in: Allocator storage): i32 fails Fault { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Failed(error) => error.Value, _ => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; } export func Main(in: Allocator storage): i32 { return Run() catch { error => error.Value, }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
              "scope-nosend-result",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Payload { i32 Value; } func Work(): Payload { return Payload { Value: 42 }; } export func Main(): i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Completed(value) => value.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; }"
              "scope-nosend-failure",
              "module Main; import Std.Runtime.{Scope, ScopePolicy}; @no_send struct Fault { i32 Value; } func Work(): i32 fails Fault { fail Fault { Value: 7 }; } func Run(): i32 fails Fault { use scope = Scope[Fault].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Failed(error) => error.Value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); return result; } export func Main(): i32 { return (await Run()) catch { error => error.Value, }; }" ]

        for name, source in sources do
            match buildThread name source with
            | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
                Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM297")
            | result -> failwithf "expected NoSend outcome rejection for '%s', got %A" name result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard live across await is rejected``() =
        match
            buildThread
                "lock-guard-await"
                "module Main; import Std.Runtime.{Operation}; import Std.Sync.{MutexGuard}; struct Cell { i32 Value; } func Cross(take MutexGuard[Cell] guard, take Operation[i32] operation): i32 { let marker = await operation.Await(); guard.Release(); return 42 + marker; } export func Main(): i32 { return 42; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR052", message)
        | result -> failwithf "expected NoSuspend guard rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency")>]
    member _.``lock guard views cannot escape or alias the protected owner``() =
        let sources =
            [ "lock-guard-escape",
              "module Main; import Std.Sync.{Mutex}; struct Cell { i32 Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Escape(take Mutex[Cell] incoming): MutView[Cell] { use mutex = Keep(take incoming); use guard = mutex.Lock(); return guard.Value(); } export func Main(): i32 { return 42; }"
              "lock-guard-owner-alias",
              "module Main; import Std.Sync.{Mutex}; union Error { Bad } struct Cell { i32 Value; } func Keep(take Mutex[Cell] value): Mutex[Cell] { return take value; } func Read(change Cell value): i32 fails Error [noalloc, nonblocking, no_panic, no_trap] { return value.Value; } func Alias(take Mutex[Cell] incoming): i32 fails Error { use mutex = Keep(take incoming); use guard = mutex.Lock(); let value = mutex.WithLock(Read); return value; } export func Main(): i32 { return 42; }" ]

        for name, source in sources do
            match buildThread name source with
            | Error _ -> ()
            | Ok _ -> failwith $"guard adversary '{name}' was admitted"

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``dropping an unjoined ThreadHandle is ownership rejected``() =
        match
            buildThread
                "thread-drop-rejected"
                "module Main; import Std.Thread.{Spawn}; import Std.Thread.{ThreadHandle}; func Keep(take ThreadHandle[i32,Unit] handle): ThreadHandle[i32,Unit] { return take handle; } func Drop(take ThreadHandle[i32,Unit] handle): i32 { use owned = Keep(take handle); return 42; } export func Main(in: Allocator storage): i32 { return match Spawn(|| 42, in: storage) { .Started(thread) => Drop(take thread), .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("HIR046", message)
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM165")
        | result -> failwithf "expected unjoined ThreadHandle rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``joining ThreadHandle transfers a completed payload exactly once``() =
        let artifact =
            buildThread
                "thread-drop-payload"
                "module Main; import Std.Sync.{LoadOrder, RmwOrder}; import Std.Thread.{Spawn}; struct State { Atomic[i32] Count; } @must_drop struct Resource { Shared[State] State; func Create(Shared[State] state): Resource { return Resource { State: state.Retain() }; } @cleanup func Close(take self) { let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; } } func Consume(take Resource resource): i32 { resource.Close(); return 0; } func Run(in: Allocator storage): i32 fails AllocError { use state = Shared[State].Create(State { Count: Atomic[i32].Create(0) }); use resource = Resource.Create(state); let joined = match Spawn([take resource] || take resource, in: storage) { .Started(thread) => match thread.Join() { .Completed(value) => Consume(take value), .Failed(error) => 0, .Panicked(report) => 0, }, .NotStarted(failure) => Discard(take failure.Work), }; if state.Get().Count.Load(LoadOrder.SeqCst) == 1 { return 42; } return joined; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 0; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope lends mutable state until every child is joined``() =
        let artifact =
            buildThread
                "thread-scope-change-capture"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScopeOutcome}; func Set(change i32 value) { value = 41; } func Ignore() { return; } func Consume(take ThreadScopeOutcome[i32] outcome) { use events = outcome.IntoEvents(); return; } func Run(in: Allocator storage): i32 fails AllocError { var value = 0; Consume(take Scope[i32](1, |scope| match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Discard(take failure.Work), .Capacity(failure) => Discard(take failure.Work), }, in: storage)); value = value + 1; return value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; } func Discard[T,E](func take work(): T fails E) { use rejected = take work; return; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData("", true)>]
    [<InlineData("[change scope, change value]", true)>]
    [<InlineData("[scope, change value]", false)>]
    member _.``nested closure captures the mutable Thread Scope receiver``(captures: string, admitted: bool) =
        let result =
            buildThread
                "thread-scope-captured-receiver"
                $"module Main; import Std.Thread.{{Scope}}; import Std.Thread.{{ThreadScopeOutcome}}; func Set(change i32 value) {{ value = 41; }} func Ignore() {{ return; }} func Within(func change action() fails i32) fails i32 {{ action(); }} func Consume(take ThreadScopeOutcome[i32] outcome) {{ use events = outcome.IntoEvents(); return; }} func Run(in: Allocator storage): i32 fails AllocError {{ var value = 0; Consume(take Scope[i32](1, |scope| Within({captures} || match scope.Spawn(|| Set(change value)) {{ .Started => Ignore(), .NotStarted(failure) => Discard(take failure.Work), .Capacity(failure) => Discard(take failure.Work), }}), in: storage)); return value + 1; }} export func Main(in: Allocator storage): i32 {{ return Run() catch {{ _ => 0, }}; }} func Discard[T,E](func take work(): T fails E) {{ use rejected = take work; return; }}"

        match result with
        | Ok artifact when admitted -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error(Buk.Compiler.UserDiagnostics diagnostics) when not admitted ->
            Assert.Contains(diagnostics, fun value -> value.Id = "SEM202")
        | result -> failwithf "unexpected scoped receiver capture result: %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects parent mutation while a mutable child is live``() =
        match
            buildThread
                "thread-scope-overlap"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Set(change i32 value) { value = 42; } func Ignore() { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func ConsumeOutcome(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); return 0; } func Body(change i32 value, change ThreadScope[i32] scope) fails i32 { match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; Set(change value); } func Run(in: Allocator storage): i32 fails AllocError { var value = 0; return ConsumeOutcome(take Scope[i32](1, |scope| Body(change value, change scope), in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR061", message)
        | result -> failwithf "expected live scoped mutation rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects overlapping mutable siblings``() =
        match
            buildThread
                "thread-scope-overlapping-siblings"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Set(change i32 value) { value = 42; } func Ignore() { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func ConsumeOutcome(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); return 0; } func Body(change i32 value, change ThreadScope[i32] scope) fails i32 { match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; match scope.Spawn(|| Set(change value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; } func Run(in: Allocator storage): i32 fails AllocError { var value = 0; return ConsumeOutcome(take Scope[i32](2, |scope| Body(change value, change scope), in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR061", message)
        | result -> failwithf "expected overlapping scoped siblings rejection, got %A" result

    [<Theory;
      InlineData(false, "none", false);
      InlineData(false, "none", true);
      InlineData(true, "none", false);
      InlineData(true, "none", true);
      InlineData(false, "same-half", false);
      InlineData(false, "same-half", true);
      InlineData(true, "same-half", false);
      InlineData(true, "same-half", true);
      InlineData(false, "parent-write", false);
      InlineData(false, "parent-write", true);
      InlineData(true, "parent-write", false);
      InlineData(true, "parent-write", true);
      Trait("Category", "AdvancedConcurrency");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Thread Scope accepts SplitAtMut siblings``(pinned: bool, conflict: string, block: bool) =
        let source =
            "module Main; import Std.Kernel.{Option}; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; struct Cell { i32 Value; } func Write(MutView[Cell] cell, i32 value) { cell.Value = value; return; } func Ignore() { return; } func Touch(change MutableSpan[Cell] span, i32 value) { match span.GetMutChecked(0) { .None => Ignore(), .Some(cell) => Write(cell, value), }; } func Consume(func take work() fails i32): i32 { work() catch { _ => Ignore(), }; return 0; } func WriteHalves(change MutableSpan[Cell] left, change MutableSpan[Cell] right, change i32 started, change ThreadScope[i32] scope) fails i32 { let first = match scope.Spawn([change left] || Touch(change left, 20)) { .Started => 1, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; let second = match scope.Spawn([change right] || Touch(change right, 22)) { .Started => 1, .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; started = first + second; } func ConsumeOutcome(take ThreadScopeOutcome[i32] outcome) { use events = outcome.IntoEvents(); return; } func Run(in: Allocator storage): i32 fails AllocError { var values: [Cell; 2] = [Cell { Value: 0 }, Cell { Value: 0 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(1); var started = 0; ConsumeOutcome(take Scope(2, [change left, change right, change started] |change scope| WriteHalves(change left, change right, change started, change scope), in: storage)); if started == 2 { if values[0].Value == 20 { if values[1].Value == 22 { return values[0].Value + values[1].Value; } } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let source =
            if conflict = "same-half" then
                source.Replace("[change right] || Touch(change right, 22)", "[change left] || Touch(change left, 22)")
            elif conflict = "parent-write" then
                source.Replace(
                    "let second = match scope.Spawn",
                    "Touch(change left, 99); let second = match scope.Spawn"
                )
            else
                source

        let source =
            if block then
                let start = source.IndexOf("func WriteHalves(", StringComparison.Ordinal)
                let bodyStart = source.IndexOf('{', start)
                let finish = source.IndexOf("func ConsumeOutcome", start, StringComparison.Ordinal)
                let body = source.Substring(bodyStart, finish - bodyStart).Trim()

                source
                    .Remove(start, finish - start)
                    .Replace("WriteHalves(change left, change right, change started, change scope)", body)
            else
                source

        let source =
            if pinned then
                source
            else
                source
                    .Replace("[change left] ||", "||")
                    .Replace("[change right] ||", "||")
                    .Replace("[change left, change right, change started] |change scope|", "|scope|")

        match buildThread "thread-scope-split-siblings" source with
        | Ok artifact when conflict = "none" -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error(Buk.Compiler.InfrastructureFailure message) when conflict <> "none" ->
            Assert.Contains("MIR061", message)
        | result -> failwithf "unexpected split child result: %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Scope lends shared state through join``() =
        let artifact =
            buildThread
                "thread-scope-look-capture"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScopeOutcome}; func Read(i32 value) { let observed = value; return; } func Ignore() { return; } func Consume(take ThreadScopeOutcome[i32] outcome) { use events = outcome.IntoEvents(); return; } func Run(in: Allocator storage): i32 fails AllocError { var value = 41; Consume(take Scope[i32](1, [value] |change scope| match scope.Spawn([value] || Read(value)) { .Started => Ignore(), .NotStarted(failure) => Discard(take failure.Work), .Capacity(failure) => Discard(take failure.Work), }, in: storage)); value = value + 1; return value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; } func Discard[T,E](func take work(): T fails E) { use rejected = take work; return; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "BorrowCore")>]
    member _.``Thread Scope rejects mutation while a shared child is live``() =
        match
            buildThread
                "thread-scope-look-conflict"
                "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Read(i32 value) { let observed = value; return; } func Set(change i32 value) { value = 42; } func Ignore() { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func ConsumeOutcome(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); return 0; } func Body(change i32 value, change ThreadScope[i32] scope) fails i32 { match scope.Spawn([value] || Read(value)) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; Set(change value); } func Run(in: Allocator storage): i32 fails AllocError { var value = 0; return ConsumeOutcome(take Scope[i32](1, |scope| Body(change value, change scope), in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
        with
        | Error(Buk.Compiler.UserDiagnostics diagnostics) ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error(Buk.Compiler.InfrastructureFailure message) -> Assert.Contains("MIR", message)
        | result -> failwithf "expected shared scoped mutation rejection, got %A" result

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread owned capture cleans up exactly once on typed failure``() =
        let artifact =
            buildThread
                "thread-owned-failure-panic"
                "module Main; import Std.Sync.{LoadOrder, RmwOrder}; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; struct State { Atomic[i32] Count; } @must_drop struct Resource { Shared[State] State; func Create(Shared[State] state): Resource { return Resource { State: state.Retain() }; } @cleanup func Close(take self) { let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; } } func FailWork(take Resource resource): i32 fails i32 { resource.Close(); fail 7; } func Invoke(func take work(): i32 fails i32) { let ignored = work() catch { _ => 0, }; return; } func Recover(take ThreadStartFailure[i32,i32] failure): i32 { Invoke(take failure.Work); return 0; } func Failed(take Resource resource, in: Allocator storage): i32 { return match Spawn(|| FailWork(take resource), in: storage) { .Started(thread) => match thread.Join() { .Failed(error) => 1, _ => 0, }, .NotStarted(failure) => Recover(take failure), }; } func Run(in: Allocator storage): i32 fails AllocError { use state = Shared[State].Create(State { Count: Atomic[i32].Create(0) }); use resource = Resource.Create(state); let outcome = Failed(take resource, in: storage); let cleaned = state.Get().Count.Load(LoadOrder.SeqCst); if outcome == 1 { if cleaned == 1 { return 42; } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread owned capture cleans up exactly once on Panic``() =
        let artifact =
            buildThread
                "thread-owned-panic"
                "module Main; import Std.Sync.{LoadOrder, RmwOrder}; import Std.Thread.{Spawn}; import Std.Thread.{ThreadStartFailure}; struct State { Atomic[i32] Count; } @must_drop struct Resource { Shared[State] State; func Create(Shared[State] state): Resource { return Resource { State: state.Retain() }; } @cleanup func Close(take self) { let previous = self.State.Get().Count.FetchAdd(1, RmwOrder.SeqCst); self.State.Release(); return; } } func PanicWork(take Resource resource): i32 { use owned = take resource; panic; } func Invoke(func take work(): i32 fails Unit) { let ignored = work() catch { _ => 0, }; return; } func Recover(take ThreadStartFailure[i32,Unit] failure): i32 { Invoke(take failure.Work); return 0; } func Panicked(take Resource resource, in: Allocator storage): i32 { return match Spawn(|| PanicWork(take resource), in: storage) { .Started(thread) => match thread.Join() { .Panicked(report) => 1, _ => 0, }, .NotStarted(failure) => Recover(take failure), }; } func Run(in: Allocator storage): i32 fails AllocError { use state = Shared[State].Create(State { Count: Atomic[i32].Create(0) }); use resource = Resource.Create(state); let outcome = Panicked(take resource, in: storage); let cleaned = state.Get().Count.Load(LoadOrder.SeqCst); if outcome == 1 { if cleaned == 1 { return 42; } } return 0; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    member _.``Thread Trap remains process fatal and never becomes Panicked``() =
        let artifact =
            buildThread
                "thread-trap-fatal"
                "module Main; import Std.Thread.{Spawn}; func Work(): i32 fails i32 { trap; } export func Main(in: Allocator storage): i32 { return match Spawn(|| Work(), in: storage) { .Started(thread) => match thread.Join() { .Panicked(report) => 42, _ => 41, }, .NotStarted(failure) => Discard(take failure.Work), }; } func Discard[T,E](func take work(): T fails E): i32 { use rejected = take work; return 40; }"
            |> Helpers.get

        let exitCode = Helpers.run artifact.ExecutablePath
        Assert.NotEqual(42, exitCode)
        Assert.NotEqual(41, exitCode)
        Assert.NotEqual(40, exitCode)

    [<Fact; Trait("Category", "Backend")>]
    member _.``native structured physical plans authenticate carriers and zero length alignment``() =
        let source =
            "module Main; import Std.Thread.{Scope}; import Std.Thread.{ThreadScope, ThreadScopeOutcome}; func Ignore() { return; } func Child(): Unit fails i32 { return; } func Consume(func take work() fails i32) { work() catch { _ => Ignore(), }; } func Body(change ThreadScope[i32] scope) fails i32 { match scope.Spawn(|| Child()) { .Started => Ignore(), .NotStarted(failure) => Consume(take failure.Work), .Capacity(failure) => Consume(take failure.Work), }; } func Count(take ThreadScopeOutcome[i32] outcome): i32 { use events = outcome.IntoEvents(); if events.Count() == 2 { return 2; } return 0; } func Run(in: Allocator storage): i32 fails AllocError { return Count(take Scope[i32](1, Body, in: storage)); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact = buildThread "structured-plan-authentication" source |> Helpers.get
        let output = Path.GetDirectoryName artifact.ExecutablePath

        // Reuse the build's authenticated interfaces through the existing source-free
        // compiler. A raw session query does not import these package declarations.
        let packages =
            [ "Buk.Std.Kernel", [ "Option" ]
              "Buk.Std.Sys.Threading", []
              "Buk.Std.Sys.Sync.Mutex", []
              "Buk.Std.Sys.Sync.RwLock", []
              "Buk.Std.Sync", []
              "Buk.Std.Memory", []
              "Buk.Std.Sys.Time", []
              "Buk.Std.Sys.Scheduling", []
              "Buk.Std.Runtime", []
              "Buk.Std.Thread", [ "Scope"; "ThreadScope"; "ThreadScopeOutcome" ] ]
            |> List.map (fun (package, names) ->
                Buk.Semantics.StableKey.create package |> Helpers.get, Path.Combine(output, package + ".bki"), names)

        let consumer =
            Buk.Compiler.Service.compilePublishedSourceFree
                Helpers.target
                (Buk.Base.SourceFileId.create 1)
                (System.Text.Encoding.UTF8.GetBytes source)
                packages
            |> Helpers.get

        let unit = Buk.Codegen.Abi.plan Helpers.target consumer.Mir |> Helpers.get

        Assert.True(Buk.Codegen.Abi.verify unit)

        let rejectRuntime runtime =
            Assert.False(Buk.Codegen.Abi.verify { unit with Runtime = runtime })

        Assert.NotEmpty unit.Runtime.StructuredSlots
        let scope, slot = unit.Runtime.StructuredSlots |> Map.toList |> List.head
        let nativePlan = unit.Abi.NativeThread.Value

        let rejectSlot slot =
            rejectRuntime
                { unit.Runtime with
                    StructuredSlots = Map.add scope slot unit.Runtime.StructuredSlots }

        Assert.Equal(0, slot.SlotFields[2].Size)
        Assert.Equal(slot.SlotAlignment, slot.HeaderAlignment)
        Assert.Equal(0, slot.HeaderFields[1].Size)
        Assert.Equal(slot.SlotAlignment, slot.HeaderFields[1].Alignment)

        for wrong in
            [ { slot with
                  SlotSize = slot.SlotSize + 1 }
              { slot with HeaderAlignment = 1 }
              { slot with
                  CaptureBytes = slot.CaptureBytes + 1 }
              { slot with
                  StateIndex = slot.NativeIndex }
              { slot with
                  EnvironmentIndex = slot.CaptureIndex }
              { slot with
                  HeaderSlotsIndex = slot.HeaderEventsIndex }
              { slot with
                  Environment = Buk.Codegen.RuntimeArray(Buk.Codegen.RuntimeI64, -1) }
              { slot with
                  Slot = Buk.Codegen.RuntimeArray(Buk.Codegen.RuntimeI64, System.Int32.MaxValue) }
              { slot with HeaderFields = [] }
              { slot with WorkType = None } ] do
            rejectSlot wrong

        let rejectNative nativePlan =
            Assert.False(
                Buk.Codegen.Abi.verify
                    { unit with
                        Abi =
                            { unit.Abi with
                                NativeThread = Some nativePlan } }
            )

        Assert.Equal((unit.Layout.Target.Triple = "x86_64-pc-windows-msvc"), nativePlan.CallbackReturnsI32)

        let wrongCallback =
            { nativePlan with
                CallbackReturnsI32 = not nativePlan.CallbackReturnsI32 }

        rejectNative wrongCallback

        let forgedCallback =
            { unit with
                Abi =
                    { unit.Abi with
                        NativeThread = Some wrongCallback } }

        Assert.True(Buk.Codegen.Abi.admit forgedCallback |> Option.isNone)

        match Buk.Backend.Llvm.Backend.render forgedCallback with
        | Error message -> Assert.StartsWith("LLVM001", message)
        | Ok _ -> failwith "forged callback result reached LLVM emission"

        let shape = nativePlan.StructuredScopeOwners[scope]

        rejectNative
            { nativePlan with
                StructuredScopeOwners =
                    Map.add
                        scope
                        { shape with
                            ScopeCapacityField = shape.ScopeAcceptedField }
                        nativePlan.StructuredScopeOwners }

        rejectNative
            { nativePlan with
                StructuredScopeOwners =
                    Map.add
                        scope
                        { shape with
                            Outcome =
                                { shape.Outcome with
                                    CompletedCase = shape.Outcome.FailedCase } }
                        nativePlan.StructuredScopeOwners }

        rejectNative
            { nativePlan with
                StructuredChildren = Map.empty }

        rejectNative
            { nativePlan with
                StructuredWork = Map.empty }

        rejectNative
            { nativePlan with
                StructuredBodies = Map.empty }

    [<Fact; Trait("Category", "Backend")>]
    member _.``Runtime Scope admits direct struct backed closed work``() =
        let source =
            "module Main; import Std.Runtime.{Runtime, RuntimeConfig, RuntimeHost, Scope, ScopePolicy}; func Config(): RuntimeConfig { return RuntimeConfig.Create(1, 4, 4, 4096) catch { _ => trap, }; } func Work(): i32 { return 42; } func Serve[C](Runtime[C] runtime): i32 fails i32 { use scope = Scope[i32].Create(ScopePolicy.CollectAll, 1); let result = match scope.Spawn(|| Work()) { .Started(child) => match await child.Join() { .Completed(value) => value, _ => 0, }, .Capacity(work) => 0, }; use outcome = await scope.Finish(); let ignored = outcome.Count(); return result; } export func Main(in: Allocator storage): i32 { let config = Config(); return RuntimeHost.Run(config, |runtime| await Serve(runtime), in: storage) catch { _ => 0, }; }"

        buildThread "runtime-scope-closed-work" source
        |> Helpers.get
        |> _.ExecutablePath
        |> Helpers.run
        |> fun exitCode -> Assert.Equal(42, exitCode)

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``Runtime Scope direct work completes its borrowed capture before parent resumes``
        (conflictingParent: bool)
        =
        let join =
            if conflictingParent then
                "await ConflictingJoin(take child, change value)"
            else
                "match await child.Join() { .Completed(item) => item, _ => 0, }"

        let source =
            $"module Main; import Std.Runtime.{{Runtime,RuntimeConfig,RuntimeHost,Scope,ScopePolicy,Child}}; func ConflictingJoin(take Child[i32,i32] child, change i32 value): i32 {{ value = 7; return match await child.Join() {{ .Completed(item) => item, _ => 0, }}; }} func Config(): RuntimeConfig {{ return RuntimeConfig.Create(1,8,8,4096) catch {{ _ => trap, }}; }} func Serve[C](Runtime[C] runtime): i32 fails i32 {{ var value = 0; use scope = Scope[i32].Create(ScopePolicy.CollectAll,1); let result = match scope.Spawn(|| {{ value = 42; return value; }}) {{ .Started(child) => {join}, .Capacity(work) => 0, }}; use outcome = await scope.Finish(); return result; }} export func Main(in: Allocator storage): i32 {{ return RuntimeHost.Run(Config(), |runtime| await Serve(runtime), in: storage) catch {{ _ => 0, }}; }}"

        match buildThread "runtime-scope-borrowed-work" source with
        | Ok artifact -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error failure -> failwithf "unexpected direct scoped capture failure: %A" failure

    [<Theory; Trait("Category", "Callable"); Trait("Category", "AdvancedConcurrency"); Trait("Category", "Native")>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    member _.``Runtime Scope direct work retires its Take capture at construction``(reuse: bool) =
        let result = if reuse then "resource.Value" else "result"

        let source =
            $"module Main; import Std.Runtime.{{Runtime,RuntimeConfig,RuntimeHost,Scope,ScopePolicy}}; @move_only struct Resource {{ i32 Value; }} func Consume(take Resource value): i32 {{ return value.Value; }} func Config(): RuntimeConfig {{ return RuntimeConfig.Create(1,4,4,4096) catch {{ _ => trap, }}; }} func Serve[C](Runtime[C] runtime): i32 fails i32 {{ let resource = Resource {{ Value: 42 }}; use scope = Scope[i32].Create(ScopePolicy.CollectAll,1); let result = match scope.Spawn(|| Consume(take resource)) {{ .Started(child) => match await child.Join() {{ .Completed(item) => item, _ => 0, }}, .Capacity(work) => 0, }}; use outcome = await scope.Finish(); return {result}; }} export func Main(in: Allocator storage): i32 {{ return RuntimeHost.Run(Config(), |runtime| await Serve(runtime), in: storage) catch {{ _ => 0, }}; }}"

        match buildThread "runtime-scope-take-work" source with
        | Ok artifact when not reuse -> Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Ok _ -> failwith "Runtime Scope restored a retired Take capture"
        | Error(Buk.Compiler.UserDiagnostics diagnostics) when reuse ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Error failure -> failwithf "unexpected scoped Take capture failure: %A" failure
