// What this file is:
// MemoryBorrowTests contains semantic explanation, memory and borrowing checks.
// What it does:
// Exercises source contracts and independently admitted HIR/MIR ownership facts.
// Why and how:
// Small source fixtures and malformed IR neighbors distinguish accepted relations
// from invalid authority, lifetime and representation claims at each boundary.
namespace Buk.Tests

open System
open System.IO
open System.Text
open Buk.Base
open Buk.Codegen
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Buk.SourceSyntax
open Xunit

type SemanticExplanationTests() =
    let publicExplanations (report: SemanticExplanationReportV1) =
        report.Explanations |> List.filter (fun value -> value.Witnesses.IsEmpty)

    [<Theory;
      InlineData("whole", true);
      InlineData("field", true);
      InlineData("branch", true);
      InlineData("alias", true);
      InlineData("nested", true);
      InlineData("separate", true);
      InlineData("invoke", true);
      InlineData("failure", true);
      InlineData("mixed", true);
      InlineData("changed-origin", true);
      InlineData("local-changed-origin", true);
      InlineData("local-call-origin", true);
      InlineData("local-field-origin", true);
      InlineData("local-callback-origin", true);
      InlineData("nested-callback-origin", true);
      InlineData("nested-callback-independent", false);
      InlineData("nested-return-origin", true);
      InlineData("nested-return-independent", false);
      InlineData("callback-index-origin", true);
      InlineData("callback-index-independent", false);
      InlineData("local-callback-independent", false);
      InlineData("local-callback-scalar", false);
      InlineData("local-uninvoked", false);
      InlineData("local-field-overwritten", false);
      InlineData("callback-alias", true);
      InlineData("callback-alias-overwritten", false);
      InlineData("callback-alias-scalar", false);
      InlineData("local-independent", false);
      InlineData("local-call-independent", false);
      InlineData("independent", false);
      InlineData("nested-independent", false);
      InlineData("nested-scalar", false);
      InlineData("scalar", false);
      InlineData("echo", false);
      Trait("Category", "BorrowCore")>]
    member _.``returned borrow does not authorize a separate parameter store``(shape: string, retain: bool) =
        let store =
            match shape with
            | "whole" -> "destination = Holder { Saved: borrowed, Count: 1 };"
            | "field" -> "destination.Saved = borrowed;"
            | "branch" -> "if destination.Count == 0 { destination.Saved = borrowed; }"
            | "alias" -> "let alias = borrowed; destination = Holder { Saved: alias, Count: 1 };"
            | "nested" ->
                "let outer = Outer { Inner: Holder { Saved: borrowed, Count: 1 } }; destination.Saved = outer.Inner.Saved;"
            | "separate" -> "destination.Saved = other;"
            | "invoke" -> "destination.Saved = borrowed; if destination.Count == 0 { fail 7; }"
            | "failure" -> "destination.Saved = borrowed; fail 7;"
            | "mixed" ->
                "var selected = borrowed; if destination.Count == 0 { selected = destination.Saved; } destination.Saved = selected;"
            | "changed-origin" -> "incoming.Count = 1; destination.Saved = incoming.Saved;"
            | "local-changed-origin" ->
                "var local = Holder { Saved: borrowed, Count: 0 }; local.Count = 1; destination = local;"
            | "local-call-origin" ->
                "var local = Holder { Saved: borrowed, Count: 0 }; Touch(change local); destination = local;"
            | "local-field-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; local.Saved = borrowed; destination = local;"
            | "local-callback-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { local = Holder { Saved: borrowed, Count: 1 }; return 0; }); destination = local;"
            | "nested-callback-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { Apply(|| { local = Holder { Saved: borrowed, Count: 1 }; return 0; }); return 0; }); destination = local;"
            | "nested-callback-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); return 0; }); destination = local;"
            | "nested-return-origin" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { return Apply(|| { local = Holder { Saved: borrowed, Count: 1 }; return 0; }); }); destination = local;"
            | "nested-return-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { return Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); }); destination = local;"
            | "callback-index-origin" ->
                "let outerIndex: usize = 0; var local = Holder { Saved: destination.Saved, Count: outerIndex }; Apply(|| { let index: usize = 1; let choices: [Holder; 2] = [Holder { Saved: destination.Saved, Count: 0 }, Holder { Saved: borrowed, Count: 1 }]; local = choices[index]; return 0; }); destination = local;"
            | "callback-index-independent" ->
                "let outerIndex: usize = 0; var local = Holder { Saved: destination.Saved, Count: outerIndex }; Apply(|| { let index: usize = 1; let choices: [Holder; 2] = [Holder { Saved: borrowed, Count: 0 }, Holder { Saved: destination.Saved, Count: 1 }]; local = choices[index]; return 0; }); destination = local;"
            | "local-callback-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { local = Holder { Saved: destination.Saved, Count: 1 }; return 0; }); destination = local;"
            | "local-callback-scalar" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { local = Holder { Saved: destination.Saved, Count: borrowed.Count() }; return 0; }); destination = local;"
            | "local-uninvoked" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; let unused: func change(): usize = || { local = Holder { Saved: borrowed, Count: 1 }; return 0; }; destination = local;"
            | "local-field-overwritten" ->
                "var local = Holder { Saved: borrowed, Count: 0 }; local.Saved = destination.Saved; destination = local;"
            | "callback-alias" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { let alias = borrowed; local = Holder { Saved: alias, Count: 1 }; return 0; }); destination = local;"
            | "callback-alias-overwritten" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { var alias = Holder { Saved: borrowed, Count: 0 }; alias = Holder { Saved: destination.Saved, Count: 1 }; local = alias; return 0; }); destination = local;"
            | "callback-alias-scalar" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Apply(|| { var alias = Holder { Saved: destination.Saved, Count: 0 }; alias.Count = borrowed.Count(); local = alias; return 0; }); destination = local;"
            | "local-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; local.Count = 1; destination = local;"
            | "local-call-independent" ->
                "var local = Holder { Saved: destination.Saved, Count: 0 }; Touch(change local); destination = local;"
            | "independent" -> "destination = Holder { Saved: destination.Saved, Count: 1 };"
            | "nested-independent" -> "let outer = Outer { Inner: destination }; destination.Saved = outer.Inner.Saved;"
            | "nested-scalar" -> "destination = Holder { Saved: destination.Saved, Count: incoming.Count };"
            | "scalar" -> "destination.Count = borrowed.Count();"
            | _ -> ""

        let failure =
            if shape = "invoke" || shape = "failure" then
                " fails i32"
            else
                ""

        let finish = if shape = "failure" then "" else "return borrowed;"

        let source =
            $"module Main; view struct Holder {{ Span[u8] Saved; usize Count; }} view struct Outer {{ Holder Inner; }} func Touch(change Holder value) {{ value.Count = 1; }} func Apply(func change action(): usize): usize {{ return action(); }} func Save(change Holder destination, Span[u8] borrowed, Span[u8] other, change Holder incoming): Span[u8]{failure} {{ {store} {finish} }} export func Main(): i32 {{ return 42; }}"

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let result =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if retain then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "returned relation authorized a separate retaining store"
        else
            result |> Helpers.get

    [<Theory;
      InlineData("direct", true);
      InlineData("receiver-replacement", true);
      InlineData("receiver-alias", true);
      InlineData("receiver-nested", true);
      InlineData("receiver-repeat", true);
      InlineData("receiver-failure", true);
      InlineData("receiver-conflict", true);
      InlineData("parameter-replacement", true);
      InlineData("parameter-failure", true);
      InlineData("receiver-independent", false);
      InlineData("receiver-overwritten-independent", false);
      InlineData("receiver-snapshot-before", true);
      InlineData("receiver-snapshot-after", false);
      InlineData("receiver-both-branches", false);
      InlineData("receiver-one-branch", true);
      InlineData("receiver-zero-loop", true);
      InlineData("receiver-after-loop", false);
      InlineData("receiver-returned-aggregate", true);
      InlineData("receiver-callback", true);
      InlineData("receiver-callback-independent", false);
      InlineData("receiver-uninvoked-callback", false);
      InlineData("receiver-nested-callback", true);
      InlineData("receiver-callback-scalar", false);
      InlineData("overwritten-field-independent", false);
      InlineData("receiver-selected-independent", false);
      InlineData("parameter-independent", false);
      InlineData("local-holder", false);
      InlineData("aggregate", true);
      InlineData("nested", true);
      InlineData("alias", true);
      InlineData("nested-alias", true);
      InlineData("repeat-first", true);
      InlineData("repeat-last", true);
      InlineData("selected", true);
      InlineData("scalar", false);
      InlineData("aggregate-scalar", false);
      InlineData("repeat-independent", false);
      InlineData("repeat-borrowed", true);
      Trait("Category", "BorrowCore");
      Trait("Category", "Native")>]
    member _.``Reader destination cannot be retained in mutable field storage``(shape: string, retain: bool) =
        let body =
            match shape with
            | "direct" -> "self.Saved = buffer.AsSpan(); return 0;"
            | "receiver-replacement"
            | "receiver-conflict" -> "self = Input { Saved: buffer.AsSpan(), Count: 1 }; return 0;"
            | "receiver-alias" ->
                "let replacement = Input { Saved: buffer.AsSpan(), Count: 1 }; let alias = replacement; self = alias; return 0;"
            | "receiver-nested" ->
                "let outer = Outer { Envelope: Envelope { Saved: buffer.AsSpan(), Count: 1 } }; self = Input { Saved: outer.Envelope.Saved, Count: 1 }; return 0;"
            | "receiver-repeat" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self = Input { Saved: copies[1].Saved, Count: 1 }; return 0;"
            | "receiver-failure" -> "self = Input { Saved: buffer.AsSpan(), Count: 1 }; fail 23;"
            | "parameter-replacement"
            | "parameter-failure"
            | "parameter-independent" -> "return Replace(change self, change buffer);"
            | "receiver-independent" -> "self = Input { Saved: self.Saved, Count: 1 }; return 0;"
            | "receiver-overwritten-independent" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; replacement = Input { Saved: self.Saved, Count: 1 }; self = replacement; return 0;"
            | "receiver-snapshot-before" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; let snapshot = replacement; replacement = Input { Saved: self.Saved, Count: 1 }; self = snapshot; return 0;"
            | "receiver-snapshot-after" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; replacement = Input { Saved: self.Saved, Count: 1 }; let snapshot = replacement; self = snapshot; return 0;"
            | "receiver-both-branches" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; if self.Count == 0 { replacement = Input { Saved: self.Saved, Count: 1 }; } else { replacement = Input { Saved: self.Saved, Count: 1 }; } self = replacement; return 0;"
            | "receiver-one-branch" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; if self.Count == 0 { replacement = Input { Saved: self.Saved, Count: 1 }; } self = replacement; return 0;"
            | "receiver-zero-loop" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; while self.Count > 0 { replacement = Input { Saved: self.Saved, Count: 1 }; break; } self = replacement; return 0;"
            | "receiver-after-loop" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; while self.Count > 0 { replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; break; } replacement = Input { Saved: self.Saved, Count: 1 }; self = replacement; return 0;"
            | "receiver-returned-aggregate" ->
                "let envelope = Observe(change buffer); let saved = envelope.Saved; self = Input { Saved: saved, Count: 1 }; return 0;"
            | "receiver-callback" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; Apply(|| { replacement = borrowed; return 0; }); self = replacement; return 0;"
            | "receiver-callback-independent" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let independent = Input { Saved: self.Saved, Count: 1 }; Apply(|| { replacement = independent; return 0; }); self = replacement; return 0;"
            | "receiver-uninvoked-callback" ->
                "var replacement = Input { Saved: self.Saved, Count: 1 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; let action: func change(): usize = || { replacement = borrowed; return 0; }; self = replacement; return 0;"
            | "receiver-nested-callback" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; var action: func change(): usize = || { replacement = borrowed; return 0; }; Apply(|| { return action(); }); self = replacement; return 0;"
            | "receiver-callback-scalar" ->
                "var replacement = Input { Saved: self.Saved, Count: 0 }; let borrowed = Input { Saved: buffer.AsSpan(), Count: 1 }; let independent = Input { Saved: self.Saved, Count: 1 }; Apply(|| { replacement = Input { Saved: independent.Saved, Count: borrowed.Count }; return 0; }); self = replacement; return 0;"
            | "overwritten-field-independent" ->
                "var replacement = Input { Saved: buffer.AsSpan(), Count: 0 }; replacement = Input { Saved: self.Saved, Count: 1 }; self.Saved = replacement.Saved; self.Count = 1; return 0;"
            | "receiver-selected-independent" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self = Input { Saved: copies[0].Independent, Count: 1 }; return 0;"
            | "local-holder" ->
                "var holder = Envelope { Saved: self.Saved, Count: 0 }; holder = Envelope { Saved: buffer.AsSpan(), Count: 1 }; let count = holder.Saved.Count(); let again = buffer.Mut(); self.Count = count; return 0;"
            | "aggregate" ->
                "let envelope = Envelope { Saved: buffer.AsSpan(), Count: 1 }; self.Saved = envelope.Saved; return 0;"
            | "nested" ->
                "let outer = Outer { Envelope: Envelope { Saved: buffer.AsSpan(), Count: 1 } }; self.Saved = outer.Envelope.Saved; return 0;"
            | "alias" ->
                "let envelope = Envelope { Saved: buffer.AsSpan(), Count: 1 }; let alias = envelope; self.Saved = alias.Saved; return 0;"
            | "nested-alias" ->
                "let outer = Outer { Envelope: Envelope { Saved: buffer.AsSpan(), Count: 1 } }; let alias = outer; self.Saved = alias.Envelope.Saved; return 0;"
            | "repeat-first" -> "let copies: [Span[u8]; 2] = [buffer.AsSpan(); 2]; self.Saved = copies[0]; return 0;"
            | "repeat-last" -> "let copies: [Span[u8]; 2] = [buffer.AsSpan(); 2]; self.Saved = copies[1]; return 0;"
            | "repeat-independent" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self.Saved = copies[0].Independent; self.Count = 1; return 0;"
            | "repeat-borrowed" ->
                "let copies: [Pair; 2] = [Pair { Saved: buffer.AsSpan(), Independent: self.Saved }; 2]; self.Saved = copies[1].Saved; return 0;"
            | "selected" -> "self.Saved = Envelope { Saved: buffer.AsSpan(), Count: 1 }.Saved; return 0;"
            | "aggregate-scalar" ->
                "let envelope = Envelope { Saved: buffer.AsSpan(), Count: 1 }; self.Count = envelope.Count; return 0;"
            | _ -> "self.Count = buffer.AsSpan().Count(); return 0;"

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let io =
            File
                .ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "io.buk"))
                .Replace("module Std.IO;", "module Main;")

        let source =
            io
            + $"""
view struct Envelope {{ Span[u8] Saved; usize Count; }}
view struct Outer {{ Envelope Envelope; }}
view struct Pair {{ Span[u8] Saved; Span[u8] Independent; }}
func Observe(change MutableSpan[u8] buffer): Envelope {{ return Envelope {{ Saved: buffer.AsSpan(), Count: 1 }}; }}
func Apply(func change action(): usize): usize {{ return action(); }}
view struct Input {{ Span[u8] Saved; usize Count; func Read(change self, change MutableSpan[u8] buffer): usize fails i32 {{ {body} }} }}
conform Input to Reader {{ type Error = i32; }}
export func Main(): i32 {{ var kept: [u8; 2] = [1, 1]; var target: [u8; 1] = [2]; let saved = kept.AsSpan(); var input = Input {{ Saved: saved, Count: 0 }}; var buffer = target.AsMutableSpan(); ReadUpTo(change input, change buffer) catch {{ _ => 99, }}; if input.Saved.Count() == 2 and input.Count == 1 {{ return 42; }} return 0; }}
"""

        let source =
            if shape.StartsWith("parameter-") then
                let saved = if retain then "buffer.AsSpan()" else "destination.Saved"

                let exit =
                    if shape = "parameter-failure" then
                        "fail 23;"
                    else
                        "return 0;"

                source
                + $"func Replace(change Input destination, change MutableSpan[u8] buffer): usize fails i32 {{ destination = Input {{ Saved: {saved}, Count: 1 }}; {exit} }}"
            else
                source

        let source =
            if shape = "receiver-conflict" then
                source.Replace("if input.Saved.Count()", "target = [3]; if input.Saved.Count()")
            else
                source

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let result =
            hir |> Pipeline.lower builtins |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if retain then
            match result with
            | Error problem ->
                let destination =
                    if shape.StartsWith("receiver-") || shape.StartsWith("parameter-") then
                        "whole Change storage"
                    else
                        "field storage"

                Assert.Contains($"MIR061 borrowed result cannot escape into {destination}", problem)
            | Ok _ -> failwith "Reader retained its call-only destination"
        else
            result |> Helpers.get
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan reborrow last use controls parent Change``(conflict: bool) =
        let body =
            if conflict then
                "Touch(change buffer); let count = child.Count();"
            else
                "let count = child.Count(); Touch(change buffer);"

        let source =
            $"module Main; func Touch(change MutableSpan[u8] buffer) {{ var again = buffer.Mut(); again.Count(); }} export func Main(): i32 {{ var bytes: [u8; 1] = [1]; var buffer = bytes.AsMutableSpan(); var child = buffer.Mut(); {body} if count == 1 {{ return 42; }} return 0; }}"

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let result =
            hir |> Pipeline.lower builtins |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if conflict then
            match result with
            | Error problem -> Assert.StartsWith("MIR061", problem)
            | Ok _ -> failwith "parent Change overlapped a live exclusive reborrow"
        else
            result |> Helpers.get
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData("ownership"); InlineData("api"); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``nested Take explanations distinguish construction cleanup from inner transfer``(subject: string) =
        let source =
            "module Main; // 😀 UTF-16 witnesses\n @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Consume(take Resource value): i32 { let result = value.Value; value.Close(); return result; } func Invoke(func take action(): i32): i32 { return action(); } export func Main(): i32 { use owner = Resource { Value: 42 }; return Invoke(|| Invoke(|| Consume(take owner))); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let report = Service.semanticExplanation subject manifest |> Helpers.get
        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let facts =
            report.Explanations
            |> List.filter (fun value -> value.Name = "closure capture owner")

        Assert.Equal(2, facts.Length)
        Assert.Equal(2, facts |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        for fact in facts do
            let properties = fact.Truth.Head.Properties
            Assert.Contains(("mode", "Take"), properties)
            Assert.Contains(("normalized-mode", "Take"), properties)
            Assert.Contains(("source", "inferred"), properties)
            Assert.Contains(("source-retires", "True"), properties)
            let nested = List.contains ("nested", "True") properties
            Assert.Contains(("armed-cleanup-transfers", string nested), properties)

            let closure = fact.Witnesses |> List.find (fun value -> value.Role = "closure")

            Assert.Equal(
                (if nested then
                     "|| Invoke(|| Consume(take owner))"
                 else
                     "|| Consume(take owner)"),
                source.Substring(closure.Range.Start, closure.Range.Length)
            )

            let witness =
                fact.Witnesses |> List.find (fun value -> value.Role = "authority-use")

            let spelling = source.Substring(witness.Range.Start, witness.Range.Length)

            if nested then
                Assert.Equal("|| Consume(take owner)", spelling)
                Assert.Contains("nested", fact.Cause)
            else
                Assert.Equal("take owner", spelling)

        Assert.Single(
            facts
            |> List.filter (fun fact -> List.contains ("nested", "True") fact.Truth.Head.Properties)
        )
        |> ignore

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory;
      InlineData("", "contextual");
      InlineData("take ", "explicit");
      Trait("Category", "Callable");
      Trait("Category", "Native")>]
    member _.``Take parameter explanations preserve contextual and explicit authority``
        (modifier: string, origin: string)
        =
        let source =
            $"module Main; // 😀 UTF-16 witnesses\n @must_drop struct Resource {{ i32 Value; @cleanup func Close(take self) {{ return; }} }} func Consume(take Resource value): i32 {{ let result = value.Value; value.Close(); return result; }} func With(take Resource value, func action(take Resource): i32): i32 {{ return action(take value); }} export func Main(): i32 {{ use owner = Resource {{ Value: 42 }}; return With(take owner, |{modifier}parameter| Consume(take parameter)); }}"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for subject in [ "ownership"; "api" ] do
            let report = Service.semanticExplanation subject manifest |> Helpers.get
            Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

            let fact =
                report.Explanations
                |> List.filter (fun value -> value.Name = "closure parameter parameter")
                |> Assert.Single

            Assert.Contains(("mode", "Take"), fact.Truth.Head.Properties)
            Assert.Contains(("normalized-mode", "Take"), fact.Truth.Head.Properties)
            Assert.Contains(("source", origin), fact.Truth.Head.Properties)

            Assert.DoesNotContain(
                fact.Truth.Head.Properties,
                fun (name, _) -> name = "source-retires" || name = "armed-cleanup-transfers"
            )

            let role = if modifier = "" then "parameter" else "authority-use"
            let witness = fact.Witnesses |> List.find (fun value -> value.Role = role)
            Assert.Equal(modifier + "parameter", source.Substring(witness.Range.Start, witness.Range.Length))

        let artifact = Service.build manifest (Path.Combine(root, "out")) |> Helpers.get
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``closure explanations preserve source authority choices and witnesses``() =
        let source =
            "module Main; struct Cell { i32 Value; } @must_drop struct Resource { i32 Value; @cleanup func Close(take self) { return; } } func Set(change i32 value): i32 { value = 42; return value; } func Consume(take Resource value): i32 { let result = value.Value; value.Close(); return result; } func Invoke(func take action(): i32): i32 { return action(); } func Apply(func change action(): i32): i32 { return action(); } func With(func action(change i32): i32): i32 { var value = 0; return action(change value); } export func Main(): i32 { var cell = Cell { Value: 0 }; let read: func(): i32 = || cell.Value; read(); var mutate: func change(): i32 = || Set(change cell.Value); mutate(); var nested: func change(): i32 = || cell.Value + Apply(|| Set(change cell.Value)); nested(); use owner = Resource { Value: 42 }; var value = 21; let snapshot: func(): i32 = [copy value] || value; value = 99; snapshot(); With(|parameter| Set(change parameter)); return Invoke(|| Consume(take owner)); }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let facts =
            report.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Equal(facts.Length, facts |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        let find properties =
            facts
            |> List.find (fun value ->
                properties
                |> List.forall (fun property -> List.contains property value.Truth.Head.Properties))

        find [ "name", "cell"; "mode", "Look"; "source", "inferred" ] |> ignore
        let changed = find [ "name", "cell"; "mode", "Change"; "nested", "False" ]

        let witness =
            changed.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Contains("cell.Value", source.Substring(witness.Range.Start, witness.Range.Length))
        let nested = find [ "name", "cell"; "mode", "Change"; "nested", "True" ]
        Assert.Contains("nested", nested.Cause)

        let nestedWitness =
            nested.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Equal(
            "|| Set(change cell.Value)",
            source.Substring(nestedWitness.Range.Start, nestedWitness.Range.Length)
        )

        for repair in report.Repairs do
            for fix in repair.Fixes do
                Assert.DoesNotContain(
                    facts,
                    fun fact ->
                        let closure = fact.Witnesses |> List.find (fun value -> value.Role = "closure")

                        fix.Range.Start < closure.Range.Start + closure.Range.Length
                        && closure.Range.Start < fix.Range.Start + fix.Range.Length
                )

        let taken =
            find
                [ "name", "owner"
                  "mode", "Take"
                  "source-retires", "True"
                  "armed-cleanup-transfers", "True" ]

        let witness =
            taken.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Contains("take owner", source.Substring(witness.Range.Start, witness.Range.Length))

        find
            [ "name", "value"
              "mode", "Copy"
              "normalized-mode", "Take"
              "source", "explicit"
              "source-retires", "False" ]
        |> ignore

        find
            [ "name", "parameter"
              "role", "parameter"
              "mode", "Change"
              "source", "contextual" ]
        |> ignore

        for value in facts do
            Assert.Contains(value.Cause, Service.renderSemanticExplanation false report)
            Assert.Contains(value.SubjectIdentity, Service.renderSemanticExplanation true report)

    [<Theory;
      InlineData("", "Look");
      InlineData("change ", "Change");
      InlineData("take ", "Take");
      Trait("Category", "SemanticCore");
      Trait("Category", "Callable")>]
    member _.``closure explanations preserve pinned source annotations``(modifier: string, mode: string) =
        let source =
            $"module Main; // 😀 source offsets are UTF-16\n export func Main(): i32 {{ var value = 42; let action: func take(): i32 = [{modifier}value] || value; return action(); }}"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.Empty(report.Diagnostics)

        let fact =
            report.Explanations
            |> List.find (fun value -> value.Name = "closure capture value")

        Assert.Contains(("mode", mode), fact.Truth.Head.Properties)
        Assert.Contains(("source", "explicit"), fact.Truth.Head.Properties)

        let witness =
            fact.Witnesses |> List.find (fun value -> value.Role = "authority-use")

        Assert.Equal(modifier + "value", source.Substring(witness.Range.Start, witness.Range.Length))

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``initializer explanations distinguish source and normalized parameter authority``() =
        let source =
            "module Main; func Run(in: Allocator storage): i32 fails AllocError { let values = OwnedArray[i32].Create(0, |index| 42); return 42; } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let fact =
            report.Explanations
            |> List.find (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Contains(("mode", "Look"), fact.Truth.Head.Properties)
        Assert.Contains(("normalized-mode", "Take"), fact.Truth.Head.Properties)
        Assert.Contains(("source", "contextual"), fact.Truth.Head.Properties)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Callable")>]
    member _.``closure explanation facts share the bounded traversal policy``() =
        let declarations =
            [ 0..79 ]
            |> List.map (fun index -> $"let action{index}: func(): i32 = || value;")
            |> String.concat " "

        let root =
            Helpers.tempSourcePackage
                $"module Main; export func Main(): i32 {{ let value = 0; {declarations} return action0(); }}"

        let manifest = Path.Combine(root, "buk.toml")

        let limits =
            { QueryLimits.defaults with
                MaxEvaluations = 50 }

        match
            Service.semanticExplanationRequest "ownership" manifest System.Threading.CancellationToken.None limits
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("explanation-work", capacity.Limit)
            Assert.Equal(51L, capacity.Observed)
        | other -> failwithf "expected bounded closure facts, got %A" other

        let report = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.Empty(report.Diagnostics)

        let facts =
            report.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "closure-authority"))

        Assert.Equal(80, facts.Length)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``accepted ownership and failure explanations retain resolved operation witnesses``() =
        let source =
            "module Main; union E { Bad } @must_drop struct R { i32 Value; @cleanup func Close(take self) { return; } } func Maybe(bool shouldFail): i32 fails E { if shouldFail { fail E.Bad; } return 1; } func Propagate(bool shouldFail): i32 fails E { return Maybe(shouldFail); } func Consume(i32 code, take R value): i32 { value.Close(); return code; } func Recover(take R value): i32 { value.Close(); return 42; } func Run(bool shouldFail): i32 { use owner = R { Value: 42 }; return Consume(Maybe(shouldFail), take owner) catch { .Bad => Recover(take owner), }; } export func Main(): i32 { return Run(false) + Run(true); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let ownership = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.True(ownership.Diagnostics.IsEmpty, Service.renderSemanticExplanation false ownership)

        let transfers =
            ownership.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "ownership-operation"))

        Assert.NotEmpty(transfers)
        Assert.Equal(transfers.Length, transfers |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        let transfer =
            transfers
            |> List.find (fun value -> List.contains ("callee", "Consume") value.Truth.Head.Properties)

        Assert.Contains(("armed-cleanup-transfers", "True"), transfer.Truth.Head.Properties)
        Assert.Contains("call entry", transfer.Cause)

        let operation =
            transfer.Witnesses |> List.find (fun witness -> witness.Role = "operation")

        Assert.Contains(
            "Consume(Maybe(shouldFail), take owner)",
            source.Substring(operation.Range.Start, operation.Range.Length)
        )

        Assert.Contains(transfer.Witnesses, fun witness -> witness.Role = "argument")
        let failure = Service.semanticExplanation "failure" manifest |> Helpers.get

        let continuations =
            failure.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "failure-operation"))

        Assert.Contains(
            continuations,
            fun value -> List.contains ("continuation", "captured") value.Truth.Head.Properties
        )

        Assert.Contains(
            continuations,
            fun value ->
                List.contains ("continuation", "propagated") value.Truth.Head.Properties
                && List.contains ("conversion", "identity") value.Truth.Head.Properties
        )

        for report in [ ownership; failure ] do
            Assert.Empty(report.Diagnostics)

            for value in report.Explanations |> List.filter (fun value -> not value.Witnesses.IsEmpty) do
                Assert.Contains(value.Cause, Service.renderSemanticExplanation false report)
                Assert.Contains(value.SubjectIdentity, Service.renderSemanticExplanation true report)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``explicit auxiliary storage explanations do not claim implicit forwarding``() =
        for parameters in [ "Allocator auxiliary"; "Allocator auxiliary, in: Allocator storage" ] do
            let source =
                $"module Main; func Needs(in: Allocator storage): i32 {{ return 42; }} func Forward({parameters}): i32 {{ return Needs(in: auxiliary); }} export func Main(): i32 {{ return 42; }}"

            let root = Helpers.tempSourcePackage source

            let report =
                Service.semanticExplanation "storage" (Path.Combine(root, "buk.toml"))
                |> Helpers.get

            Assert.Empty(report.Diagnostics)

            let selected =
                report.Explanations
                |> List.find (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "storage-operation"))

            Assert.Contains(("source", "explicit allocator value"), selected.Truth.Head.Properties)
            Assert.Contains("explicitly supplied allocator", selected.Consequence)
            Assert.DoesNotContain("omitted forwarding", selected.Consequence)
            Assert.DoesNotContain(selected.Witnesses, fun witness -> witness.Role = "destination")

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``source explanation requests bound traversal and honor cancellation``() =
        let statements = String.replicate 100 "42; "

        let root =
            Helpers.tempSourcePackage ($"module Main; export func Main(): i32 {{ {statements} return 42; }}")

        let manifest = Path.Combine(root, "buk.toml")

        let limits =
            { QueryLimits.defaults with
                MaxEvaluations = 50 }

        match Service.semanticExplanationRequest "api" manifest System.Threading.CancellationToken.None limits with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("explanation-work", capacity.Limit)
            Assert.Equal(51L, capacity.Observed)
        | other -> failwithf "expected explanation traversal capacity, got %A" other

        use cancelled = new System.Threading.CancellationTokenSource()
        cancelled.Cancel()

        Assert.Equal(
            Error CompilationCancelled,
            Service.semanticExplanationRequest "api" manifest cancelled.Token QueryLimits.defaults
        )

        let recovered = Service.semanticExplanation "api" manifest |> Helpers.get
        Assert.Empty(recovered.Diagnostics)
        Assert.True(recovered.PublicContractHash.IsSome)

        File.WriteAllText(
            Path.Combine(root, "src", "main.buk"),
            "module Main; func Identity[T](T value): T { return value; } export func Main(): i32 { return Identity[i32](42); }"
        )

        let repairLimits =
            { QueryLimits.defaults with
                MaxMirWork = 0 }

        match
            Service.semanticExplanationRequest "api" manifest System.Threading.CancellationToken.None repairLimits
        with
        | Error(CompilationCapacity capacity) -> Assert.Equal("mir-work", capacity.Limit)
        | other -> failwithf "expected repair preflight capacity, got %A" other

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``failure explanations preserve selected From and nested catch continuations``() =
        let source =
            "module Std.Kernel; export interface From[S] { func From(take S value): Self [pure, noalloc]; } union Low { Bad(i32) } union High { Low(Low) } conform High to From[Low] { func From(take Low value): High { return High.Low(value); } } func LowCall(): i32 fails Low { fail Low.Bad(42); } export func HighCall(): i32 fails High { return LowCall(); }"

        let root = Helpers.tempNamedSourcePackage "Buk.Std.Kernel" source
        let manifest = Path.Combine(root, "buk.toml")
        File.WriteAllText(manifest, "[package]\nname = \"Buk.Std.Kernel\"\nkind = \"library\"\nroot = \"src\"\n")

        Service.grantResolvedAuthority manifest [ "Buk.Std.Kernel" ]
        |> Helpers.get
        |> ignore

        let report = Service.semanticExplanation "failure" manifest |> Helpers.get
        Assert.True(report.Diagnostics.IsEmpty, Service.renderSemanticExplanation false report)

        let converted =
            report.Explanations
            |> List.find (fun value ->
                value.Truth
                |> List.exists (fun fact ->
                    fact.Kind = "failure-operation"
                    && fact.Properties
                       |> List.exists (fun (key, value) ->
                           key = "conversion" && value <> "identity" && value <> "none")))

        Assert.Contains("From", converted.Truth.Head.Properties |> List.find (fst >> (=) "conversion") |> snd)

        let operation =
            converted.Witnesses |> List.find (fun value -> value.Role = "operation")

        Assert.Equal("LowCall()", source.Substring(operation.Range.Start, operation.Range.Length))

        let nestedSource =
            "module Main; union E { Bad } func Maybe(): i32 fails E { fail E.Bad; } func Nested(bool choose): i32 fails E { return match choose { true => Maybe() catch { .Bad => Maybe(), }, false => Maybe(), }; } export func Main(): i32 { return 42; }"

        let nestedRoot = Helpers.tempSourcePackage nestedSource

        let nested =
            Service.semanticExplanation "failure" (Path.Combine(nestedRoot, "buk.toml"))
            |> Helpers.get

        Assert.True(nested.Diagnostics.IsEmpty, Service.renderSemanticExplanation false nested)

        let calls =
            nested.Explanations
            |> List.filter (fun value ->
                value.Witnesses
                |> List.exists (fun witness ->
                    witness.Role = "operation"
                    && nestedSource.Substring(witness.Range.Start, witness.Range.Length) = "Maybe()"))

        Assert.Equal(3, calls.Length)
        Assert.Equal(3, calls |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        Assert.Single(
            calls
            |> List.filter (fun value -> List.contains ("continuation", "captured") value.Truth.Head.Properties)
        )
        |> ignore

        Assert.Equal(
            2,
            calls
            |> List.filter (fun value -> List.contains ("conversion", "identity") value.Truth.Head.Properties)
            |> List.length
        )

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``OwnedArray descriptor is not an eager call but initializer body has operation witnesses``() =
        let source =
            "module Main; func Consume(take i32 value): i32 { return value; } func Initialize(i32 seed, usize index): i32 { return Consume(take seed); } func Run(in: Allocator storage): i32 fails AllocError { let seed = 42; let items = OwnedArray[i32].Create(2, |index| Initialize(seed, index)); return 42; } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let ownership = Service.semanticExplanation "ownership" manifest |> Helpers.get
        Assert.Empty(ownership.Diagnostics)

        let transfers =
            ownership.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "ownership-operation"))

        let transfer = Assert.Single(transfers)
        Assert.Contains(("callee", "Consume"), transfer.Truth.Head.Properties)

        let operation =
            transfer.Witnesses |> List.find (fun value -> value.Role = "operation")

        Assert.Equal("Consume(take seed)", source.Substring(operation.Range.Start, operation.Range.Length))
        let storage = Service.semanticExplanation "storage" manifest |> Helpers.get
        Assert.Empty(storage.Diagnostics)

        let destinations =
            storage.Explanations
            |> List.filter (fun value -> value.Truth |> List.exists (fun fact -> fact.Kind = "storage-operation"))

        Assert.Contains(("callee", "storage construction"), (Assert.Single destinations).Truth.Head.Properties)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``erased interface explanation explicitly reports unavailable contract semantics``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Cross(erased Waiter waiter): i32 { return await waiter.Wait(); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for subject in [ "ownership"; "failure"; "storage"; "borrow"; "execution"; "api" ] do
            let report = Service.semanticExplanation subject manifest |> Helpers.get
            Assert.Equal(None, report.PublicContractHash)
            Assert.Empty(report.Repairs)
            Assert.Empty(report.Explanations)
            Assert.Contains("erased-interface runtime dispatch", report.UnsupportedReason.Value)
            Assert.Contains(report.UnsupportedReason.Value, Service.renderSemanticExplanation false report)
            Assert.Contains(report.UnsupportedReason.Value, Service.renderSemanticExplanation true report)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``storage explanation preserves the contract across explicit and inferred forwarding``() =
        let source =
            "module Main; func Needs(in: Allocator storage): i32 { return 42; } export func Forward(in: Allocator storage): i32 { return Needs(); } export func Main(in: Allocator storage): i32 { return Forward(); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let inferred = Service.semanticExplanation "storage" manifest |> Helpers.get

        let forward =
            inferred.Explanations |> List.find (fun value -> value.Name = "Forward")

        let storage = forward.Truth |> List.find (fun value -> value.Kind = "storage")
        Assert.Contains(("parameter[0]", "StorageDestination"), storage.Properties)
        Assert.Contains("StorageDestination", Service.renderSemanticExplanation false inferred)
        Assert.Contains("StorageDestination", Service.renderSemanticExplanation true inferred)
        File.WriteAllText(inferred.FileIdentity.Value, source.Replace("Needs()", "Needs(in: storage)"))
        let explicit = Service.semanticExplanation "storage" manifest |> Helpers.get
        Assert.Equal(inferred.PublicContractHash, explicit.PublicContractHash)

        let explicitForward =
            explicit.Explanations |> List.find (fun value -> value.Name = "Forward")

        Assert.Equal<SemanticFactV1>(forward.Truth, explicitForward.Truth)

        let destination (report: SemanticExplanationReportV1) =
            report.Explanations
            |> List.find (fun value ->
                value.Truth
                |> List.exists (fun fact ->
                    fact.Kind = "storage-operation"
                    && List.contains ("callee", "Needs") fact.Properties))

        let inferredDestination = destination inferred
        let explicitDestination = destination explicit

        Assert.Equal<(string * string) list>(
            inferredDestination.Truth.Head.Properties,
            explicitDestination.Truth.Head.Properties
        )

        Assert.Contains(("source", "enclosing StorageDestination"), inferredDestination.Truth.Head.Properties)
        Assert.Contains(inferredDestination.Witnesses, fun witness -> witness.Role = "destination")
        Assert.NotEqual<string>(inferredDestination.SubjectIdentity, explicitDestination.SubjectIdentity)
        Assert.Empty(explicit.Diagnostics)

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("retained-backing",
                 "func Cross([i32; 1] values, func waiter(): i32 suspends always): usize { let span = values.AsSpan(); let waited = await waiter(); return span.Count(); }")>]
    [<InlineData("NoSuspend",
                 "@no_suspend struct Guard { i32 Value; } func Cross(Guard guard, func waiter(): i32 suspends always): i32 { let waited = await waiter(); return guard.Value + waited; }")>]
    member _.``execution explanation retains suspension cause and source witnesses``
        (requirement: string, body: string)
        =
        let source = "module Main; " + body + " export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "execution" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let conflict =
            report.Explanations
            |> List.find (fun value -> value.Name = "invalid suspension crossing")

        Assert.Contains(("requirement", requirement), conflict.Truth.Head.Properties)
        Assert.Contains(conflict.Witnesses, fun value -> value.Role = "live-value")

        let suspension =
            conflict.Witnesses |> List.find (fun value -> value.Role = "suspension")

        Assert.Contains("await", source.Substring(suspension.Range.Start, suspension.Range.Length))
        Assert.Contains(conflict.Cause, Service.renderSemanticExplanation false report)
        Assert.Contains("suspension-conflict", Service.renderSemanticExplanation true report)
        Assert.Empty(report.Repairs)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``generic suspension explanations retain distinct source locations and dead values do not conflict``() =
        let source =
            "module Main; @no_suspend struct Guard { i32 Value; } func Generic[T](T value, func waiter(): i32 suspends always): i32 { let first = await waiter(); let second = await waiter(); value; return first + second; } func Cross(Guard guard, func waiter(): i32 suspends always): i32 { return await Generic(guard, waiter); } export func Main(): i32 { return 42; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation "execution" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let conflicts =
            report.Explanations
            |> List.filter (fun value -> value.Name = "invalid suspension crossing")

        Assert.NotEmpty(conflicts)

        let locations =
            conflicts
            |> List.collect _.Witnesses
            |> List.filter (fun value -> value.Role = "suspension")
            |> List.map _.Range

        let covers offset (range: SemanticRangeV1) =
            range.Start <= offset && offset < range.Start + range.Length

        let first = locations |> List.find (covers (source.IndexOf("await waiter()")))
        let second = locations |> List.find (covers (source.LastIndexOf("await waiter()")))
        Assert.NotEqual(first.Start, second.Start)
        Assert.Equal(conflicts.Length, conflicts |> List.map _.SubjectIdentity |> Set.ofList |> Set.count)

        for conflict in conflicts do
            if
                conflict.Witnesses
                |> List.exists (fun value -> value.Role = "suspension" && (value.Range = first || value.Range = second))
            then
                Assert.Contains(conflict.Witnesses, fun value -> value.Role = "live-value")
            elif not (conflict.Witnesses |> List.exists (fun value -> value.Role = "live-value")) then
                Assert.Contains("source origin of the live value is unavailable", conflict.UnsupportedReason.Value)

        let valid =
            "module Main; @no_suspend struct Guard { i32 Value; } func Cross(Guard guard, func waiter(): i32 suspends always): i32 { let saved = guard.Value; return saved + await waiter(); } export func Main(): i32 { return 42; }"

        let validRoot = Helpers.tempSourcePackage valid

        let validReport =
            Service.semanticExplanation "execution" (Path.Combine(validRoot, "buk.toml"))
            |> Helpers.get

        Assert.DoesNotContain(validReport.Explanations, fun value -> value.Name = "invalid suspension crossing")

    [<Theory; Trait("Category", "SemanticCore")>]
    [<InlineData("failure",
                 "module Main; union E { Bad } @must_drop struct R { @cleanup func Close(take self) { return; } } func Bad(take R value): i32 fails E { fail E.Bad; } export func Main(): i32 { return 42; }")>]
    [<InlineData("ownership",
                 "module Main; @move_only struct Token { i32 Value; } func Consume(take Token value) { return; } export func Main(): i32 { let token = Token { Value: 42 }; Consume(take token); return token.Value; }")>]
    [<InlineData("storage",
                 "module Main; func Needs(in: Allocator storage): i32 { return 42; } export func Main(): i32 { return Needs(); }")>]
    member _.``rejection explanations retain compiler causes across semantic seams``(subject: string, source: string) =
        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticExplanation subject (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.NotEmpty(report.Diagnostics)
        Assert.Empty(report.Repairs)
        Assert.True(report.PublicContractHash.IsNone)

        for diagnostic in report.Diagnostics do
            let explanation =
                report.Explanations
                |> List.find (fun value -> value.Name = diagnostic.Id && value.Cause = diagnostic.Message)

            Assert.NotEmpty(explanation.Witnesses)
            Assert.Contains(diagnostic.Message, Service.renderSemanticExplanation false report)
            Assert.Contains(diagnostic.Id, Service.renderSemanticExplanation true report)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``single file repair rechecks equivalence and rejects stale conflicting or changed intent``() =
        let source =
            "module Main; func Identity[T](T value): T { return value; } export func Main(): i32 { return Identity[i32](42); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let report = Service.semanticReport "check" manifest |> Helpers.get
        let explanation = Service.semanticExplanation "api" manifest |> Helpers.get
        let fix = report.Fixes |> List.find (_.Id >> (=) "CAN004")
        Assert.Single(explanation.Repairs) |> ignore
        Assert.Equal("CAN004", explanation.Repairs.Head.Fixes.Head.Id)
        let renderedRepair = Service.renderSemanticExplanation false explanation
        Assert.Contains("replacement:", renderedRepair)
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(fix.Replacement), renderedRepair)

        let request =
            { SnapshotIdentity = explanation.SnapshotIdentity
              FileIdentity = explanation.FileIdentity.Value
              SourceFingerprint = report.SourceFingerprint
              ExpectedPublicContractHash = explanation.PublicContractHash.Value
              Fixes = [ fix ] }

        let repaired = Service.applySemanticRepair manifest request |> Helpers.get
        Assert.DoesNotContain("Identity[i32](42)", Encoding.UTF8.GetString repaired.Source)
        Assert.Equal(request.ExpectedPublicContractHash, repaired.PublicContractHash)
        Assert.Equal(source, File.ReadAllText request.FileIdentity)

        for invalid in
            [ { request with
                  SnapshotIdentity = "stale" }
              { request with
                  FileIdentity = request.FileIdentity + ".other" }
              { request with Fixes = [ fix; fix ] }
              { request with
                  Fixes =
                      [ { fix with
                            Replacement = "13"
                            Range =
                                { Start = source.IndexOf("42")
                                  Length = 2 } } ] }
              { request with
                  Fixes =
                      [ { fix with
                            Range = { Start = Int32.MaxValue; Length = 1 } } ] } ] do
            Assert.True(Service.applySemanticRepair manifest invalid |> Result.isError)
            Assert.Equal(source, File.ReadAllText request.FileIdentity)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``document repair commits once and preserves intervening edits``() =
        let source =
            "module Main; func Identity[T](T value): T { return value; } export func Main(): i32 { return Identity[i32](42); }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let document = Service.openSemanticDocument manifest |> Helpers.get

        let version, explanation =
            Service.semanticDocumentExplanation "api" document |> Helpers.get

        let request = Assert.Single(explanation.Repairs)
        let before = document.Read()
        before.Source[0] <- 0uy
        Assert.Equal(source, Encoding.UTF8.GetString(document.Read().Source))

        let invalid =
            { request with
                Fixes = request.Fixes @ request.Fixes }

        Assert.True(Service.applySemanticDocumentRepair document version invalid |> Result.isError)
        Assert.Equal(version, document.Read().Version)

        let repaired =
            Service.applySemanticDocumentRepair document version request |> Helpers.get

        Assert.NotEqual<string>(version, repaired.Version)
        Assert.DoesNotContain("Identity[i32](42)", Encoding.UTF8.GetString repaired.Source)
        let _, after = Service.semanticDocumentExplanation "api" document |> Helpers.get
        Assert.Equal(explanation.PublicContractHash, after.PublicContractHash)
        Assert.Empty(after.Repairs)
        Assert.True(Service.applySemanticDocumentRepair document version request |> Result.isError)

        // Returning to identical bytes must not make the original version current again.
        let restored =
            document.Update(repaired.Version, Encoding.UTF8.GetBytes source) |> Helpers.get

        Assert.NotEqual<string>(version, restored.Version)
        Assert.True(Service.applySemanticDocumentRepair document version request |> Result.isError)
        Assert.True(document.Update(repaired.Version, repaired.Source) |> Result.isError)
        Assert.Equal(source, Encoding.UTF8.GetString(document.Read().Source))

        let currentVersion, current =
            Service.semanticDocumentExplanation "api" document |> Helpers.get

        Service.applySemanticDocumentRepair document currentVersion (Assert.Single current.Repairs)
        |> Helpers.get
        |> ignore

        let contestedVersion = document.Read().Version

        let edits =
            [| Encoding.UTF8.GetBytes(source + " // first")
               Encoding.UTF8.GetBytes(source + " // second") |]

        let results =
            edits
            |> Array.Parallel.map (fun bytes -> document.Update(contestedVersion, bytes))

        Assert.Equal(1, results |> Array.filter Result.isOk |> Array.length)
        Assert.Equal(1, results |> Array.filter Result.isError |> Array.length)

        let winner =
            results
            |> Array.pick (function
                | Ok value -> Some value
                | Error _ -> None)

        Assert.Equal(winner.Version, document.Read().Version)
        Assert.Equal<byte>(winner.Source, document.Read().Source)
        Assert.Equal(source, File.ReadAllText request.FileIdentity)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``public explanations share source free facts and stable private edit hashes``() =
        let source =
            "module Main; export interface Readable { func Read(self): i32; } export struct Cell { i32 Value; func Read(self): i32 { return self.Value; } } conform Cell to Readable; export union E { Bad } export func Fallible(take i32 value): i32 fails E { fail E.Bad; } export func Store(in: Allocator storage): i32 { return 0; } export func Lend(Span[i32] values): Span[i32] { return values.Prefix(1); } export func Value(): i32 { return 9; } func Private(): i32 { let value = 1; let action: func(): i32 = || value; return action(); } export func Main(): i32 { return 42; }"

            + " @must_drop export struct Resource { i32 Value; @cleanup func Close(take self) { return; } } export struct Rejected[T,F] { T Value; F Error; } export func Reject(take Resource value): i32 fails Rejected[Resource,E] { fail Rejected[Resource,E] { Value: take value, Error: E.Bad }; } export func Dispose(take Resource value): i32 fails E { value.Close(); fail E.Bad; }"

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")
        let context = SemanticContext.create ()
        let builtins = SemanticContext.builtins context

        let bound =
            Helpers.parse source
            |> Binding.bindPackageModule "test" None None None context
            |> Helpers.get

        let hir =
            Hir.lower { Module = bound; Main = None }
            |> Hir.verifyLibrary builtins
            |> Helpers.get

        let package = StableKey.create "test" |> Helpers.get

        let projected =
            Projection.projectModule package ProjectionCohort.current builtins bound hir [] None None
            |> Helpers.get

        let signer, trust = ProjectionAuthority.createEphemeral ()
        let bundle = Path.Combine(root, "public.bki")
        let emittedHash = Projection.emit signer bundle projected |> Helpers.get
        Assert.Equal(emittedHash, Projection.inputPublicContract projected)

        let dependency =
            Service.loadSourceFreeDependency trust package ProjectionCohort.current bundle
            |> Helpers.get

        for subject in [ "ownership"; "failure"; "storage"; "borrow"; "execution"; "api" ] do
            let local = Service.semanticExplanation subject manifest |> Helpers.get
            let imported = Service.explainSourceFree subject dependency |> Helpers.get
            Assert.Empty(local.Diagnostics)
            Assert.Equal<SemanticExplanationV1 list>(publicExplanations local, imported.Explanations)
            Assert.All(imported.Explanations, fun value -> Assert.Empty(value.Witnesses))
            Assert.Equal(local.PublicContractHash, imported.PublicContractHash)
            let human = Service.renderSemanticExplanation false local
            let json = Service.renderSemanticExplanation true local

            if subject = "failure" then
                for name, disposition in
                    [ "Reject", "Returned"
                      "Dispose", "Discharged: test/Main/type/Resource/member/Close" ] do
                    let explanation = local.Explanations |> List.find (fun value -> value.Name = name)
                    let facts = explanation.Truth |> List.find (fun value -> value.Kind = "failure")
                    Assert.Contains(("parameter[0]", disposition), facts.Properties)
                    Assert.Contains(disposition, human)
                    Assert.Contains(disposition, json)

            for explanation in local.Explanations do
                Assert.Contains(explanation.SubjectIdentity, human)
                Assert.Contains(explanation.SubjectIdentity, json)

            for privateId in [ "LoanId"; "OriginId"; "RegionId"; "PointId" ] do
                Assert.DoesNotContain(privateId, human)
                Assert.DoesNotContain(privateId, json)

        let before = Service.semanticExplanation "api" manifest |> Helpers.get

        Assert.Contains(
            before.Explanations,
            fun (value: SemanticExplanationV1) -> value.Name.StartsWith("conformance ")
        )

        let cell = before.Explanations |> List.find (_.Name >> (=) "Cell")

        Assert.Contains(
            cell.Truth |> List.collect _.Properties,
            fun (name, value) -> name = "source-form" && value.Contains("Value")
        )

        File.Delete(Path.Combine(root, "src", "main.buk"))
        let timer = System.Diagnostics.Stopwatch.StartNew()

        let measuredDependency =
            Service.loadSourceFreeDependency trust package ProjectionCohort.current bundle
            |> Helpers.get

        let loadMilliseconds = timer.Elapsed.TotalMilliseconds
        let loadedBefore = Service.dependencyLoadedSections measuredDependency
        let queries = QueryExecutor()

        let request executor cancellation =
            Service.explainSourceFreeRequest "api" measuredDependency executor cancellation

        timer.Restart()

        let firstImported =
            request queries System.Threading.CancellationToken.None |> Helpers.get

        let firstMilliseconds = timer.Elapsed.TotalMilliseconds
        let firstStatistics = queries.Statistics()
        let loadedAfter = Service.dependencyLoadedSections measuredDependency
        queries.BeginRequest()
        timer.Restart()

        let repeatedImported =
            request queries System.Threading.CancellationToken.None |> Helpers.get

        let repeatMilliseconds = timer.Elapsed.TotalMilliseconds
        let repeatStatistics = queries.Statistics()
        Assert.Equal(3L, firstStatistics.ExecutedQueries)
        Assert.Equal(firstStatistics.ExecutedQueries, repeatStatistics.ExecutedQueries)
        Assert.Equal(1L, repeatStatistics.CacheHits)
        Assert.Equal(1L, repeatStatistics.RequestEvaluations)
        Assert.Equal(2, repeatStatistics.DependencyEdges)
        let importedBytes = firstStatistics.RequestWork["imported-bytes"]
        Assert.True(importedBytes > 0L)
        Assert.Empty(repeatStatistics.RequestWork)

        let exactBytes =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxImportedBytes = int importedBytes }
            )

        request exactBytes System.Threading.CancellationToken.None
        |> Helpers.get
        |> ignore

        Assert.Equal(importedBytes, exactBytes.Statistics().RequestWork["imported-bytes"])

        let byteLimitedDependency =
            Service.loadSourceFreeDependency trust package ProjectionCohort.current bundle
            |> Helpers.get

        let sectionsBeforeLimit = Service.dependencyLoadedSections byteLimitedDependency

        let byteLimited =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxImportedBytes = int importedBytes - 1 }
            )

        match
            Service.explainSourceFreeRequest
                "api"
                byteLimitedDependency
                byteLimited
                System.Threading.CancellationToken.None
        with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("imported-bytes", capacity.Limit)
            Assert.Equal(importedBytes, capacity.Observed)
        | other -> failwithf "expected imported byte capacity, got %A" other

        Assert.Equal<string list>(sectionsBeforeLimit, Service.dependencyLoadedSections byteLimitedDependency)
        Assert.Equal(1, byteLimited.Statistics().CacheEntries)
        use cancellation = new System.Threading.CancellationTokenSource()
        cancellation.Cancel()
        let cancelledQueries = QueryExecutor()
        Assert.Equal(Error CompilationCancelled, request cancelledQueries cancellation.Token)
        Assert.Equal(0, cancelledQueries.Statistics().CacheEntries)

        let limited =
            QueryExecutor(
                { QueryLimits.defaults with
                    MaxEvaluations = 2 }
            )

        match request limited System.Threading.CancellationToken.None with
        | Error(CompilationCapacity capacity) ->
            Assert.Equal("evaluations", capacity.Limit)
            Assert.Equal(3L, capacity.Observed)
        | other -> failwithf "expected source-free capacity, got %A" other

        Assert.Contains(limited.Records(), fun (record: QueryRecord) -> record.Disposition = CapacityRun)
        Assert.Equal(1, limited.Statistics().CacheEntries)

        Assert.Contains(
            limited.Records(),
            fun (record: QueryRecord) ->
                record.Key.StartsWith("SemanticExplanation:api:")
                && record.Disposition = CapacityRun
        )

        Assert.Equal<SemanticExplanationV1 list>(publicExplanations before, firstImported.Explanations)
        Assert.Equal<SemanticExplanationV1 list>(firstImported.Explanations, repeatedImported.Explanations)
        Assert.Equal<string list>(loadedAfter, Service.dependencyLoadedSections measuredDependency)

        let measurementDirectory =
            Path.Combine(Helpers.repositoryRoot AppContext.BaseDirectory, ".buk", "measurements", "core-query-001")

        Directory.CreateDirectory measurementDirectory |> ignore

        let measurements =
            {| sourceDeleted = true
               authenticateAndRehydrateMilliseconds = loadMilliseconds
               firstExplanationMilliseconds = firstMilliseconds
               retainedRepeatExplanationMilliseconds = repeatMilliseconds
               loadedSectionsBeforeExplanation = loadedBefore
               loadedSectionsAfterExplanation = loadedAfter
               explanationCount = firstImported.Explanations.Length
               firstCumulativeExecutions = firstStatistics.ExecutedQueries
               repeatCumulativeExecutions = repeatStatistics.ExecutedQueries
               repeatCumulativeHits = repeatStatistics.CacheHits
               repeatRequestEvaluations = repeatStatistics.RequestEvaluations
               dependencyEdges = repeatStatistics.DependencyEdges
               retainedSuccessfulEntries = repeatStatistics.CacheEntries
               retainedGenerations = "Unavailable: loaded-section names are not backing-generation accounting." |}

        File.WriteAllText(
            Path.Combine(measurementDirectory, "source-free-accounted.json"),
            System.Text.Json.JsonSerializer.Serialize(
                measurements,
                System.Text.Json.JsonSerializerOptions(WriteIndented = true)
            )
        )

        queries.Release()
        Assert.Equal(0, queries.Statistics().CacheEntries)
        Assert.Equal(0, queries.Statistics().DependencyEdges)

        let sourceFree = Service.explainSourceFree "api" dependency |> Helpers.get
        Assert.Equal<SemanticExplanationV1 list>(publicExplanations before, sourceFree.Explanations)
        File.WriteAllText(Path.Combine(root, "src", "main.buk"), source.Replace("let value = 1;", "let value = 2;"))
        let after = Service.semanticExplanation "api" manifest |> Helpers.get
        Assert.NotEqual<string>(before.SnapshotIdentity, after.SnapshotIdentity)
        Assert.Equal(before.PublicContractHash, after.PublicContractHash)
        Assert.Equal<SemanticExplanationV1 list>(publicExplanations before, publicExplanations after)

        let changedRoot = Helpers.tempSourcePackage (source.Replace("return 42;", "panic;"))
        let changedManifest = Path.Combine(changedRoot, "buk.toml")
        let changed = Service.semanticExplanation "api" changedManifest |> Helpers.get
        Assert.NotEqual<string option>(before.PublicContractHash, changed.PublicContractHash)

        let panic =
            changed.Explanations
            |> List.find (fun value -> value.Name = "controlled Panic operation")

        Assert.Contains("Panic", panic.Cause)
        Assert.NotEmpty(panic.Witnesses)

        let differences =
            Service.semanticApiDifference manifest changedManifest |> Helpers.get

        let main = differences.Explanations |> List.find (_.Name >> (=) "Main")
        Assert.Contains("Public contract changed", main.Consequence)

        Assert.Contains(
            main.Truth |> List.collect _.Properties,
            fun (name, value) -> name = "controlled-panic" && value = "True"
        )

        let widerRoot =
            Helpers.tempSourcePackage (source.Replace("Value(): i32", "Value(): i64"))

        let wider =
            Service.semanticApiDifference manifest (Path.Combine(widerRoot, "buk.toml"))
            |> Helpers.get

        let value = wider.Explanations |> List.find (_.Name >> (=) "Value")

        let result kind =
            value.Truth
            |> List.find (_.Kind >> (=) kind)
            |> _.Properties
            |> List.find (fst >> (=) "result")
            |> snd

        Assert.Contains("i32", result "previous.signature")
        Assert.Contains("i64", result "signature")

        for json in [ false; true ] do
            let rendered = Service.renderSemanticExplanation json wider
            Assert.Contains(result "previous.signature", rendered)
            Assert.Contains(result "signature", rendered)

        let removedRoot =
            Helpers.tempSourcePackage (source.Replace("export func Value(): i32 { return 9; }", ""))

        let removed =
            Service.semanticApiDifference manifest (Path.Combine(removedRoot, "buk.toml"))
            |> Helpers.get

        let removedValue = removed.Explanations |> List.find (_.Name >> (=) "Value")
        Assert.Contains("removed", removedValue.Consequence)
        Assert.NotEmpty(removedValue.Truth)
        Assert.All(removedValue.Truth, fun fact -> Assert.StartsWith("previous.", fact.Kind))
        Assert.Contains(removedValue.Truth, fun fact -> fact.Kind = "previous.signature")

        for json in [ false; true ] do
            let rendered = Service.renderSemanticExplanation json removed
            Assert.Contains("previous.signature", rendered)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``rejected explanation retains diagnostics without claiming a public contract``() =
        let root =
            Helpers.tempSourcePackage "module Main; export func Main(): i32 { return missing; }"

        let report =
            Service.semanticExplanation "ownership" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        Assert.NotEmpty(report.Diagnostics)
        Assert.Equal(report.Diagnostics.Length, report.Explanations.Length)

        for diagnostic in report.Diagnostics do
            Assert.Contains(
                report.Explanations,
                fun (value: SemanticExplanationV1) -> value.Cause = diagnostic.Message && value.Name = diagnostic.Id
            )

        Assert.True(report.PublicContractHash.IsNone)
        Assert.True(report.UnsupportedReason.IsSome)
        let human = Service.renderSemanticExplanation false report
        Assert.Contains(report.FileIdentity.Value, human)
        Assert.Contains("zero-based UTF-16", human)
        Assert.Contains("primary:", human)

type PrimitiveMemoryTests() =
    let source =
        "module Main; func Widen(u8 value): usize { return usize.From(value); } func Add(usize left, usize right): usize { return left + right; } export func Main(): i32 { let wide = Widen(40); let total = Add(wide, 2); if total == 42 { return 42; } return 0; }"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``u8 and usize use the normal native compiler path``() =
        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("zext i8", artifact.LlvmText)
        Assert.Contains("llvm.uadd.with.overflow.i64", artifact.LlvmText)
        Assert.Contains("icmp eq i64", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``u8 literal range fails closed``() =
        match Helpers.bind "module Main; func Bad(): u8 { return 256; } export func Main(): i32 { return 42; }" with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM006")
        | Ok _ -> failwith "out-of-range u8 literal reached HIR"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``crossing requirements use structural compiler evidence``() =
        let instantiate source =
            let context = Helpers.semanticContext ()

            Helpers.parse source
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable (Helpers.builtins context))
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get
            |> Pipeline.lower (Helpers.builtins context)
            |> Pipeline.instantiate

        instantiate
            "module Main; func Handoff(i32 value) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = 42; Handoff(value); return 42; }"
        |> Helpers.get
        |> ignore

        match
            instantiate
                "module Main; func Handoff(StringView value) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = \"borrowed\"; Handoff(value); return 42; }"
        with
        | Error problem when problem.StartsWith("MIR080 crossing requirement is not proven") -> ()
        | Error problem -> failwith $"wrong crossing rejection: {problem}"
        | Ok _ -> failwith "borrowed StringView forged Send"

        for source in
            [ "module Main; @no_send struct Guard { i32 Value; } func Handoff(Guard value) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = Guard { Value: 42 }; Handoff(value); return 42; }"
              "module Main; @no_send struct Guard { i32 Value; } struct Wrapper { Guard Value; } func Handoff(Wrapper value) [crossing_requirement(value, send)] { return; } export func Main(): i32 { let value = Wrapper { Value: Guard { Value: 42 } }; Handoff(value); return 42; }" ] do
            match instantiate source with
            | Error problem when problem.StartsWith("MIR080 crossing requirement is not proven") -> ()
            | Error problem -> failwith $"wrong NoSend crossing rejection: {problem}"
            | Ok _ -> failwith "@no_send type forged Send"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``compiler-known view layouts are address-shaped and non-fabricable``() =
        let ready =
            Helpers.codegenReadySource
                "module Main; func Shared(View[i32] value): i32 { return 42; } func Exclusive(change MutView[i32] value): i32 { return 42; } func Slice(Span[i32] value): i32 { return 42; } func Mutable(change MutableSpan[i32] value): i32 { return 42; } export func Main(): i32 { return 42; }"

        let builtins = Pipeline.builtins ready
        let unchecked = Pipeline.value ready
        let layouts = (Abi.plan Helpers.target ready |> Helpers.get).Layout.Types

        let sourcePoint = unchecked.SourcePoints.Head

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints = { sourcePoint with Index = -1 } :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourceBlocks =
                        unchecked.SourceBlocks
                        |> List.map (fun (functionId, blockId, count) ->
                            if functionId = sourcePoint.FunctionId && blockId = sourcePoint.BlockId then
                                functionId, blockId, System.Int32.MaxValue
                            else
                                functionId, blockId, count)
                    SourcePoints =
                        { sourcePoint with
                            Index = System.Int32.MaxValue }
                        :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints =
                        { sourcePoint with
                            Index = System.Int32.MaxValue }
                        :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        let localOrigin = unchecked.LocalOrigins.Head
        let forgedLocal = LocalId.create 999999

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourceLocals = (localOrigin.FunctionId, forgedLocal) :: unchecked.SourceLocals
                    LocalOrigins =
                        { localOrigin with
                            LocalId = forgedLocal }
                        :: unchecked.LocalOrigins }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    LocalOrigins =
                        match unchecked.LocalOrigins with
                        | origin :: rest ->
                            { origin with
                                LocalId = LocalId.create 999999 }
                            :: rest
                        | [] -> failwith "memory MIR has no local origins" }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitUnchecked
                builtins
                { unchecked with
                    SourcePoints =
                        { sourcePoint with
                            BlockId = BlockId.create 999 }
                        :: unchecked.SourcePoints.Tail }
            |> Result.isError
        )

        Assert.Equal(
            2,
            layouts
            |> List.filter (fun layout -> layout.Representation = PlannedAddress builtins.I32)
            |> List.length
        )

        Assert.Equal(
            2,
            layouts
            |> List.filter (fun layout -> layout.Representation = PlannedAddressCount builtins.I32)
            |> List.length
        )

        Assert.All(layouts, fun layout -> Assert.Equal(8, layout.Alignment))
        Assert.Equal<int list>([ 8; 8; 16; 16 ], layouts |> List.map _.Size |> List.sort)

        match
            Helpers.bind
                "module Main; func Forge(): View[i32] { return View[i32] { Value: 0 }; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM204")
        | Ok _ -> failwith "safe source fabricated View"

        for viewType in [ "View[Owner]"; "MutView[Owner]" ] do
            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ return take owner.Item; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM124")
            | Ok _ -> failwith $"{viewType} granted ownership of its underlying value"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ return owner.Item; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} implicitly transferred its underlying value"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ let stolen = owner.Item; return stolen; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} stored its underlying value as an owner"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Steal({viewType} owner): Payload {{ return match owner.Item {{ stolen => stolen, }}; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through a pattern"

            match
                Helpers.bind
                    $"module Main; union Option[T] {{ None, Some(T) }} @move_only struct Payload {{ i32 Value; }} struct Owner {{ Option[Payload] Item; }} func Steal({viewType} owner): Payload {{ if owner.Item is .Some(stolen) {{ return stolen; }} panic; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through an is-pattern"

            match
                Helpers.bind
                    $"module Main; union Option[T] {{ None, Some(T) }} @move_only struct Payload {{ i32 Value; }} struct Owner {{ Option[Payload] Item; }} func Steal({viewType} owner): Payload {{ return match true {{ true if owner.Item is .Some(stolen) => stolen, true => panic, false => panic, }}; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through a guarded pattern"

            match
                Helpers.bind
                    $"module Main; @move_only struct Payload {{ i32 Value; }} struct Owner {{ Payload Item; }} func Forward(Payload value): Payload {{ return value; }} func Steal({viewType} owner): Payload {{ return Forward(owner.Item); }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM207")
            | Ok _ -> failwith $"{viewType} laundered its underlying value through Look"

        match
            Helpers.bind
                "module Main; func FromInteger(usize address): View[i32] { return address; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM019")
        | Ok _ -> failwith "usize fabricated a safe View address"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``matching a viewed union lends its payload``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; union Holder { Empty, Item(Cell) } struct Cell { i32 Value; } struct Owner { Holder Value; } func Borrow(View[Holder] holder): View[Cell] { return match holder { .Empty => panic, .Item(value) => value, }; } export func Main(): i32 { let owner = Owner { Value: Holder.Item(Cell { Value: 42 }) }; return Borrow(owner.Value).Value; }"

        let artifact =
            Buk.Compiler.Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Box views read and mutate the original backing``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { i32 Value; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[Cell].Create(Cell { Value: 1 }); let shared = box.Get(); let before = shared.Value; var exclusive = box.GetMut(); exclusive.Value = 41; return before + exclusive.Value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("box_view", artifact.LlvmText)
        Assert.Contains("view_field", artifact.LlvmText)

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let liveShared =
            "module Main; struct Cell { i32 Value; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[Cell].Create(Cell { Value: 1 }); let shared = box.Get(); var exclusive = box.GetMut(); exclusive.Value = 41; return shared.Value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        match liveShared |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong live View conflict: {problem}"
        | Ok _ -> failwith "MutView overlapped a live shared View"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``nested MutView field mutation writes the original backing``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Inner { i32 Value; } struct Outer { Inner Item; } func Run(in: Allocator storage): i32 fails AllocError { var box = Box[Outer].Create(Outer { Item: Inner { Value: 1 } }); var exclusive = box.GetMut(); exclusive.Item.Value = 42; return exclusive.Item.Value; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        match
            Helpers.bind
                "module Main; struct Inner { i32 Value; } struct Outer { View[Inner] Item; } func Write(MutView[Outer] outer) { outer.Item.Value = 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "MutView wrote through a nested shared View"

        let nestedViewRoot =
            Helpers.tempSourcePackage
                "module Main; struct Inner { i32 Value; } struct Outer { MutView[Inner] Item; } func Write(MutView[Outer] outer) { outer.Item.Value = 42; } export func Main(): i32 { return 42; }"

        let nestedViewArtifact =
            Service.build (Path.Combine(nestedViewRoot, "buk.toml")) (Path.Combine(nestedViewRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run nestedViewArtifact.ExecutablePath)

type BorrowRelationTests() =
    let point value = PointId.create value
    let loan value = LoanId.create value
    let origin value = OriginId.create value

    let place local projections =
        { Root = LocalId.create local
          Projections = projections }

    let input points edges loans uses kills reservations accesses backings placeBackings invalidations =
        { Points = List.map point points
          Edges = edges |> List.map (fun (source, target) -> point source, point target)
          Loans = loans
          LoanUses = uses
          LoanKills = kills
          ChangeReservations = reservations
          Accesses = accesses
          DisjointPlaces = []
          AffineFacts = []
          DisjointLoans = []
          SharedStrongClaims = []
          SharedLoanBackings = []
          SharedBackingReleases = []
          LoanCarriers = []
          CrossingEvidence = []
          CrossingDemands = []
          SuspensionResumePolicy = SameExecutionContextSameNativeThread
          SuspensionDemands = []
          Backings = backings
          PlaceBackings = placeBackings
          Invalidations = invalidations
          RegionChildren = []
          Marks = []
          BackingsAfterMarks = []
          Rewinds = [] }

    let codegenReadySource source =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Result.mapError (sprintf "%A")
        |> Result.map Hir.lower
        |> Result.bind (Hir.verify builtins)
        |> Result.map (Pipeline.lower builtins)
        |> Result.bind Pipeline.instantiate
        |> Result.bind Pipeline.specialize
        |> Result.bind Pipeline.primitive
        |> Result.bind Pipeline.codegenReady

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``bounded affine disjointness proves only finite checked forms``() =
        let left = AffineLocal(LocalId.create 1)
        let right = AffineLocal(LocalId.create 2)

        let distinct, distinctTelemetry =
            MirDisjointness.proveDistinct [ AffineNotEqual(left, right) ] left right

        Assert.True distinct
        Assert.Equal(1, distinctTelemetry.AffineQueries)

        let ranges, rangeTelemetry =
            MirDisjointness.proveRanges
                []
                { Start = left
                  EndExclusive = AffineLocalPlusConstant(LocalId.create 1, 4L) }
                { Start = AffineLocalPlusConstant(LocalId.create 1, 4L)
                  EndExclusive = AffineLocalPlusConstant(LocalId.create 1, 7L) }

        Assert.True ranges
        Assert.InRange(rangeTelemetry.ProofDepth, 1, 2)

        let unknown, _ = MirDisjointness.proveDistinct [] left right

        let invalid, _ =
            MirDisjointness.proveRanges
                []
                { Start = AffineConstant System.UInt64.MaxValue
                  EndExclusive = AffineConstant 0UL }
                { Start = AffineConstant 0UL
                  EndExclusive = AffineConstant 1UL }

        Assert.False unknown
        Assert.False invalid

        let mid = AffineLocal(LocalId.create 3)
        let count = AffineLocal(LocalId.create 4)

        let splitFacts =
            [ AffineLessOrEqual(AffineConstant 0UL, mid); AffineLessOrEqual(mid, count) ]

        let split, _ =
            MirDisjointness.proveRanges
                splitFacts
                { Start = AffineConstant 0UL
                  EndExclusive = mid }
                { Start = mid; EndExclusive = count }

        Assert.True split

        let _, cutoff =
            MirDisjointness.proveDistinct (List.replicate 129 (AffineEqual(left, left))) left right

        Assert.Equal(1, cutoff.CutoffCount)

        let cutoffInput =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 10
                    Origin = origin 10
                    Place = place 10 [ AffineIndexProjection left ]
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = loan 11
                    Origin = origin 11
                    Place = place 10 [ AffineIndexProjection right ]
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ loan 10, point 1; loan 11, point 1 ]
                []
                []
                []
                []
                []
                []

        let cutoffSolution =
            Relations.solve
                { cutoffInput with
                    AffineFacts = [ point 0, AffineCutoff; point 1, AffineCutoff ] }

        Assert.NotEmpty cutoffSolution.Errors
        Assert.True(cutoffSolution.Telemetry.CutoffCount > 0)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation solver rejects quadratic retained fact inputs before allocation``() =
        let hostile =
            input
                [ 0..1499 ]
                []
                [ for index in 0..1499 ->
                      { Loan = loan index
                        Origin = origin index
                        Place = place index []
                        Kind = SharedLoan
                        Point = point 0 } ]
                []
                []
                []
                []
                []
                []
                []

        let problem =
            Assert.Throws<System.InvalidOperationException>(fun () -> Relations.solve hostile |> ignore)

        Assert.Equal("BND001 relation solving exceeds the admitted input/fact budget", problem.Message)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``crossing evidence is closed and requirements fail closed``() =
        let owner = place 1 []
        let at = point 0
        let baseInput = input [ 0 ] [] [] [] [] [] [] [] [] []

        let accepted =
            Relations.solve
                { baseInput with
                    CrossingEvidence =
                        [ { Place = owner; Fact = ShareRequired }
                          { Place = owner; Fact = SyncRequired } ]
                    CrossingDemands =
                        [ { Point = at
                            Place = owner
                            Fact = ShareRequired } ] }

        Assert.Empty accepted.Errors

        let forged =
            Relations.solve
                { baseInput with
                    CrossingEvidence =
                        [ { Place = owner; Fact = SendRequired }
                          { Place = owner; Fact = NoSendRequired } ]
                    CrossingDemands =
                        [ { Point = at
                            Place = owner
                            Fact = SyncRequired } ] }

        Assert.Contains(ContradictoryCrossingEvidence owner, forged.Errors)
        Assert.Contains(UnsatisfiedCrossingDemand(at, owner, SyncRequired), forged.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``NLL ends a shared loan at its last use across a loop``() =
        let root = place 1 []
        let borrowed = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 1; 2, 3 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                [ { Point = point 3
                    Place = root
                    Kind = WriteAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty solved.Errors
        Assert.Contains((borrowed, point 1), solved.LiveLoans)
        Assert.DoesNotContain((borrowed, point 3), solved.LiveLoans)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``mutually exclusive branch loans remain exclusive at their join``() =
        let root = place 1 []

        let solve edges =
            input
                [ 0; 1; 2; 3; 4 ]
                edges
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 1 }
                  { Loan = loan 2
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 2 } ]
                [ loan 1, point 3; loan 2, point 3 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Empty((solve [ 0, 1; 0, 2; 1, 3; 2, 3; 3, 4 ]).Errors)

        Assert.Contains(
            solve [ 0, 1; 1, 2; 2, 3; 3, 4 ] |> _.Errors,
            function
            | ConflictingLoans _ -> true
            | _ -> false
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``backing and invalidation loans preserve distinct access laws``() =
        let root = place 1 []

        let solve kind access =
            let borrowed = loan 1

            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = kind
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                []
                []
                [ { Point = point 1
                    Place = root
                    Kind = access } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty((solve BackingLoan WriteAccess).Errors)
        Assert.NotEmpty((solve BackingLoan MoveAccess).Errors)
        Assert.NotEmpty((solve InvalidationLoan WriteAccess).Errors)
        Assert.Empty((solve InvalidationLoan ReadAccess).Errors)

        let composite =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = loan 2
                    Origin = origin 2
                    Place = root
                    Kind = InvalidationLoan
                    Point = point 0 } ]
                [ loan 1, point 1; loan 2, point 1 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Empty composite.Errors

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``affine disjointness accepts only authenticated no-wrap addition``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let generic =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func ReadAdjacent(change Holder holder, usize index): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index + 1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let mutable admitted = None

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            admitted <- Some body
            body)
        |> Helpers.get
        |> ignore

        let raw = admitted.Value

        let checkedAdd =
            raw.Functions
            |> List.collect _.Blocks
            |> List.pick (fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(left, MirAdd, right, resultType, success, panic)) ->
                    Some(block.Id, left, right, resultType, success, panic)
                | _ -> None)

        let predecessor, left, right, resultType, success, panic = checkedAdd

        let forgeTerminator replacement (body: UncheckedMir) =
            let mutable changed = false

            let functions =
                body.Functions
                |> List.map (fun function' ->
                    { function' with
                        Blocks =
                            function'.Blocks
                            |> List.map (fun block ->
                                { block with
                                    Terminator =
                                        if block.Id = predecessor then
                                            changed <- true
                                            replacement block.Terminator
                                        else
                                            block.Terminator }) })

            Assert.True(changed)
            { body with Functions = functions }

        let uncheckedAdd _ =
            Some(
                MirBranch(
                    { Kind = MirBinary(left, MirAdd, right)
                      Type = resultType },
                    success,
                    panic
                )
            )

        match Pipeline.tryAdmitSemanticGenericUnchecked (forgeTerminator uncheckedAdd) generic with
        | Error _ -> ()
        | Ok _ -> failwith "forged unchecked usize addition minted affine disjointness"

        let panicResult _ =
            Some(MirCheckedBinary(left, MirAdd, right, resultType, panic, success))

        match Pipeline.tryAdmitSemanticGenericUnchecked (forgeTerminator panicResult) generic with
        | Error _ -> ()
        | Ok _ -> failwith "checked usize panic edge minted affine disjointness"

        Assert.Contains(raw.Functions |> List.collect _.Blocks, fun block -> block.Id = success && block.Id <> panic)

        Assert.Contains(
            raw.Functions |> List.collect _.Blocks,
            fun block -> block.Id = panic && block.Terminator = Some MirPanic
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``overlap is field-sensitive but roots overlap every projection``() =
        let left = place 1 [ FieldProjection(FieldId.create 1) ]
        let right = place 1 [ FieldProjection(FieldId.create 2) ]
        let root = place 1 []

        Assert.False(Relations.placeOverlaps left right)
        Assert.True(Relations.placeOverlaps root left)
        Assert.False(Relations.placeOverlaps (place 1 [ IndexProjection 0 ]) (place 1 [ IndexProjection 1 ]))

        Assert.False(
            Relations.placeOverlaps (place 1 [ RangeProjection(0UL, 4UL) ]) (place 1 [ RangeProjection(4UL, 8UL) ])
        )

        Assert.True(
            Relations.placeOverlaps (place 1 [ RangeProjection(0UL, 5UL) ]) (place 1 [ RangeProjection(4UL, 8UL) ])
        )

        let solved =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = loan 1
                    Origin = origin 1
                    Place = left
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ loan 1, point 1 ]
                []
                []
                [ { Point = point 1
                    Place = right
                    Kind = WriteAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Empty solved.Errors

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; let left = holder.Values.GetMutChecked(0); let right = holder.Values.GetMutChecked(1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let adjacent =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func ReadAdjacent(change Holder holder, usize index): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index + 1); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadAdjacent(change holder, 0); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        adjacent
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let nonlinearIndices =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func ReadNonlinear(change Holder holder, usize index): i32 { let left = holder.Values.GetMutChecked(index); let right = holder.Values.GetMutChecked(index * 2); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadNonlinear(change holder, 0); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match nonlinearIndices with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong nonlinear-index proof failure: {problem}"
        | Ok _ -> failwith "nonlinear indices minted an unproven disjointness fact"

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } view struct SplitView { MutView[Cell] Left; MutView[Cell] Right; } func SplitBoth(change Holder holder): SplitView [pure, noalloc, borrows(result.Left, holder), backed_by(result.Left, holder), borrows(result.Right, holder), backed_by(result.Right, holder), disjoint(result.Left, result.Right)] { let left = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; let right = match holder.Values.GetMutChecked(1) { .None => panic, .Some(value) => value, }; return SplitView { Left: left, Right: right }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; let split = SplitBoth(change holder); return split.Left.Value + split.Right.Value; }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let forgedSplit =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } view struct SplitView { MutView[Cell] Left; MutView[Cell] Right; } func SplitBoth(change Holder holder): SplitView [pure, noalloc, borrows(result.Left, holder), backed_by(result.Left, holder), borrows(result.Right, holder), backed_by(result.Right, holder), disjoint(result.Left, result.Right)] { let left = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; let right = match holder.Values.GetMutChecked(0) { .None => panic, .Some(value) => value, }; return SplitView { Left: left, Right: right }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        match
            forgedSplit
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong forged Disjoint failure: {problem}"
        | Ok _ -> failwith "declared Disjoint minted overlapping exclusive results"

        let dynamicIndices =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func ReadBoth(change Holder holder, usize leftIndex, usize rightIndex): i32 { let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadBoth(change holder, 0, 1); }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match dynamicIndices with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong dynamic-index proof failure: {problem}"
        | Ok _ -> failwith "dynamic indices minted an unproven disjointness fact"

        Helpers.bindKernelFixture
            context
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func ReadDistinct(change Holder holder, usize leftIndex, usize rightIndex): i32 { if leftIndex == rightIndex { return 0; } let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { var holder = Holder { Values: [Cell { Value: 20 }, Cell { Value: 22 }] }; return ReadDistinct(change holder, 0, 1); }"
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let changedIndex =
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } struct Holder { [Cell; 2] Values; } func Set(usize next, change usize value) { value = next; } func ReadDistinct(change Holder holder, change usize leftIndex, usize rightIndex): i32 { if leftIndex == rightIndex { return 0; } Set(value: change leftIndex, next: rightIndex); let left = holder.Values.GetMutChecked(leftIndex); let right = holder.Values.GetMutChecked(rightIndex); return match left { .None => 0, .Some(leftValue) => match right { .None => 0, .Some(rightValue) => leftValue.Value + rightValue.Value, }, }; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match changedIndex with
        | Error problem when problem.Contains("missing: distinct bounded indices") -> ()
        | Error problem -> failwith $"wrong changed-index proof failure: {problem}"
        | Ok _ -> failwith "a Change call left stale affine disjointness facts live"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``MutableSpan SplitAtMut creates checked disjoint mutable halves``() =
        let source =
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Write(MutView[Cell] item, i32 value): i32 { item.Value = value; return item.Value; } export func Main(): i32 { var values: [Cell; 2] = [Cell { Value: 1 }, Cell { Value: 2 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(1); let first = left.GetMutChecked(0); let second = right.GetMutChecked(0); let changedLeft = match first { .None => 0, .Some(item) => Write(item, 20), }; let changedRight = match second { .None => 0, .Some(item) => Write(item, 22), }; return changedLeft + changedRight; }"

        let context = Helpers.semanticContext ()

        let hir = Helpers.bindKernelFixture context source |> Helpers.get |> Hir.lower

        let verified =
            match Hir.verify (Helpers.builtins context) hir with
            | Ok verified -> verified
            | Error problem -> failwith $"{problem}\n{hir}"

        let generic = Pipeline.lower (Helpers.builtins context) verified
        let mutable lowered = None

        generic
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun body ->
            lowered <- Some body
            body)
        |> Helpers.get

        Assert.Contains(
            lowered.Value.Functions |> List.collect _.Blocks,
            fun block ->
                match block.Terminator with
                | Some(MirCheckedBinary(_, MirMutableSpanSplitAt, _, _, _, _)) -> true
                | _ -> false
        )

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_split_in_bounds", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``MutableSpan SplitAtMut consumes its source and supports nested partitions``() =
        let context = Helpers.semanticContext ()

        match
            Helpers.bindKernelFixture
                context
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } export func Main(): i32 { var values: [Cell; 2] = [Cell { Value: 1 }, Cell { Value: 2 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(1); let alias = span.GetMutChecked(0); return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM117")
        | Ok _ -> failwith "SplitAtMut left its source span available"

        let source =
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Write(MutView[Cell] item, i32 value): i32 { item.Value = value; return item.Value; } func Change(change MutableSpan[Cell] span, i32 value): i32 { return match span.GetMutChecked(0) { .None => 0, .Some(item) => Write(item, value), }; } export func Main(): i32 { var values: [Cell; 4] = [Cell { Value: 1 }, Cell { Value: 2 }, Cell { Value: 3 }, Cell { Value: 4 }]; var span = values.AsMutableSpan(); let (left, right) = span.SplitAtMut(2); let (first, second) = left.SplitAtMut(1); let (third, fourth) = right.SplitAtMut(1); return Change(change first, 9) + Change(change second, 10) + Change(change third, 11) + Change(change fourth, 12); }"

        Helpers.bindKernelFixture context source
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify (Helpers.builtins context)
        |> Helpers.get
        |> Pipeline.lower (Helpers.builtins context)
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``authenticated Disjoint discharges conservative overlap and forged loan facts fail closed``() =
        let root = place 1 []
        let left = loan 1
        let right = loan 2

        let conservative =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = left
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 }
                  { Loan = right
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ left, point 1; right, point 1 ]
                []
                []
                []
                []
                []
                []

        Assert.Contains(
            conservative |> Relations.solve |> _.Errors,
            fun error ->
                match error with
                | ConflictingLoans _ -> true
                | _ -> false
        )

        Assert.Empty(
            Relations.solve
                { conservative with
                    DisjointLoans = [ left, right ] }
            |> _.Errors
        )

        let forged = loan 99

        Assert.Contains(
            ContradictoryDisjointLoan(left, forged),
            Relations.solve
                { conservative with
                    DisjointLoans = [ left, forged ] }
            |> _.Errors
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Shared view follows the live strong claim set``() =
        let owner = place 1 []
        let sibling = place 2 []
        let view = loan 1
        let backing = BackingId.create 7

        let relationInput =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                [ { Loan = view
                    Origin = origin 1
                    Place = owner
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ view, point 3 ]
                []
                []
                [ { Point = point 2
                    Place = owner
                    Kind = MoveAccess } ]
                []
                []
                []

        let claim value place created discharged =
            { Claim = SharedClaimId.create value
              Backing = backing
              Place = place
              CreatedAt = point created
              DischargedAt = discharged |> Option.map point }

        Assert.Empty(
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim 1 owner 0 (Some 2); claim 2 sibling 1 None ]
                    SharedLoanBackings = [ view, backing ] }
            |> _.Errors
        )

        Assert.Contains(
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim 1 owner 0 (Some 2); claim 2 sibling 1 (Some 1) ]
                    SharedLoanBackings = [ view, backing ] }
            |> _.Errors,
            fun error ->
                match error with
                | ConflictingAccess _ -> true
                | _ -> false
        )

    [<Theory;
      InlineData("retained", true);
      InlineData("final-release", false);
      InlineData("simultaneous-release", false);
      InlineData("branch", false);
      InlineData("write", false);
      InlineData("unrelated", false);
      InlineData("wrong-point", false);
      Trait("Category", "BorrowCore")>]
    member _.``transferred Shared backing releases preserve exact claim identity``(scenario: string, accepted: bool) =
        let physical = place 1 []
        let owner = place 2 []
        let sibling = place 3 []
        let borrowed = loan 1
        let backing = BackingId.create 7

        let claim id source created discharged =
            { Claim = SharedClaimId.create id
              Backing = backing
              Place = source
              CreatedAt = point created
              DischargedAt = discharged |> Option.map point }

        let relationInput =
            input
                [ 0; 1; 2; 3; 4 ]
                (if scenario = "branch" then
                     [ 0, 1; 0, 2; 1, 2; 2, 3; 3, 4 ]
                 else
                     [ 0, 1; 1, 2; 2, 3; 3, 4 ])
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = physical
                    Kind = BackingLoan
                    Point = point 0 } ]
                [ borrowed, point 4 ]
                []
                []
                [ { Point = point 3
                    Place = physical
                    Kind = if scenario = "write" then InvalidateAccess else MoveAccess } ]
                []
                []
                []

        let retained =
            claim
                2
                sibling
                1
                (if scenario = "final-release" then Some 2
                 elif scenario = "simultaneous-release" then Some 3
                 else None)

        let result =
            Relations.solve
                { relationInput with
                    SharedStrongClaims =
                        [ claim 1 owner 0 (Some 3)
                          if scenario = "unrelated" then
                              { retained with
                                  Backing = BackingId.create 8 }
                          else
                              retained ]
                    SharedBackingReleases =
                        [ (point (if scenario = "wrong-point" then 2 else 3), physical, owner, backing) ] }

        if accepted then
            Assert.Empty result.Errors
        else
            Assert.Contains(
                result.Errors,
                fun error ->
                    match error with
                    | ConflictingAccess _ -> true
                    | _ -> false
            )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``suspension requires a live retained Shared backing``() =
        let owner = place 1 []
        let viewCarrier = place 2 []
        let backingLoan = loan 1
        let backing = BackingId.create 9
        let at = point 1

        let relationInput =
            { input
                  [ 0; 1; 2 ]
                  [ 0, 1; 1, 2 ]
                  [ { Loan = backingLoan
                      Origin = origin 1
                      Place = owner
                      Kind = BackingLoan
                      Point = point 0 } ]
                  [ backingLoan, point 2 ]
                  []
                  []
                  []
                  []
                  []
                  [] with
                SharedLoanBackings = [ backingLoan, backing ]
                LoanCarriers = [ backingLoan, viewCarrier ]
                SuspensionDemands =
                    [ { Point = at
                        Place = viewCarrier
                        Requirement = RetainedSharedBackingRequirement } ] }

        let claim discharged =
            { Claim = SharedClaimId.create 1
              Backing = backing
              Place = owner
              CreatedAt = point 0
              DischargedAt = discharged |> Option.map point }

        let retained =
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim None ] }

        Assert.Empty retained.Errors

        let released =
            Relations.solve
                { relationInput with
                    SharedStrongClaims = [ claim (Some 0) ] }

        Assert.Contains(MissingRetainedSuspensionBacking(at, viewCarrier), released.Errors)

        let raw =
            Relations.solve
                { relationInput with
                    SharedStrongClaims = []
                    SharedLoanBackings = [] }

        Assert.Contains(MissingRetainedSuspensionBacking(at, viewCarrier), raw.Errors)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``same context same native thread suspension preserves local affinity``() =
        let local = place 1 []
        let at = point 0

        let relationInput =
            { input [ 0 ] [] [] [] [] [] [] [] [] [] with
                SuspensionDemands =
                    [ { Point = at
                        Place = local
                        Requirement = ContextRequirement NoSendRequired }
                      { Point = at
                        Place = local
                        Requirement = ContextRequirement ThreadLocalRequired } ] }

        Assert.Empty((Relations.solve relationInput).Errors)

        let migrating =
            Relations.solve
                { relationInput with
                    SuspensionResumePolicy = MayRelocateExecutionContext }

        Assert.Contains(UnsatisfiedSuspensionContext(at, local, NoSendRequired), migrating.Errors)
        Assert.Contains(UnsatisfiedSuspensionContext(at, local, ThreadLocalRequired), migrating.Errors)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``Shared Get view crosses suspension while its strong claim remains live``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } struct Cell { i32 Value; } func Cross(Shared[Cell] owner, erased Waiter waiter): i32 { let borrowed = owner.Get(); let waited = await waiter.Wait(); return borrowed.Value + waited; } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Ok _ -> ()
        | Error problem -> failwithf "retained Shared backing failed suspension proof: %s" problem

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``raw fixed frame span cannot cross suspension``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } func Cross([i32; 1] values, erased Waiter waiter): usize { let span = values.AsSpan(); let waited = await waiter.Wait(); return span.Count(); } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Error problem -> Assert.StartsWith("MIR052 local #", problem)
        | Ok _ -> failwith "raw fixed-frame Span crossed suspension"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Async")>]
    member _.``released Shared claim cannot authorize a live view across suspension``() =
        let source =
            "module Main; interface Waiter { func Wait(self): i32 suspends always [pure, noalloc, no_panic, no_trap]; } struct Cell { i32 Value; } func Cross(take Shared[Cell] owner, erased Waiter waiter): i32 { let borrowed = owner.Get(); owner.Release(); let waited = await waiter.Wait(); return borrowed.Value + waited; } export func Main(): i32 { return 42; }"

        match codegenReadySource source with
        | Error problem -> Assert.True(problem.StartsWith("MIR052 local #") || problem.StartsWith("MIR061"), problem)
        | Ok _ -> failwith "released Shared claim authorized a live view across suspension"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``sum payload loans permit dead strong updates and reject live transitions``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let lower source =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        let source =
            "module Main; view struct TestView { i32 Value; } union Choice { Empty, Item(TestView) } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; var choice = Choice.Item(Borrow(cell)); let snapshot = match choice { .Empty => 0, .Item(item) => item.Value, }; choice = Choice.Empty; Edit(change cell); return snapshot + cell.Value; }"

        source |> lower |> Helpers.get |> ignore

        let live =
            source.Replace(
                "let snapshot = match choice { .Empty => 0, .Item(item) => item.Value, }; choice = Choice.Empty; Edit(change cell); return snapshot + cell.Value;",
                "let alias = match choice { .Empty => TestView { Value: 0 }, .Item(item) => item, }; choice = Choice.Empty; Edit(change cell); return alias.Value;"
            )

        match lower live with
        | Error problem when problem.StartsWith("MIR061") -> ()
        | Error problem -> failwith $"wrong strong-update proof failure: {problem}"
        | Ok _ -> failwith "live sum payload survived a discriminant transition"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``two-phase Change permits reads before activation and rejects them after``() =
        let root = place 1 []
        let change = loan 1

        let solved =
            input
                [ 0; 1; 2; 3 ]
                [ 0, 1; 1, 2; 2, 3 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 2)
                    CompletedAt = Some(point 3) } ]
                [ { Point = point 1
                    Place = root
                    Kind = ReadAccess }
                  { Point = point 2
                    Place = root
                    Kind = ReadAccess } ]
                []
                []
                []
            |> Relations.solve

        Assert.Contains((change, point 1), solved.ReservedChanges)
        Assert.Contains((change, point 2), solved.ActiveChanges)
        Assert.True(solved.Errors = [ ConflictingAccess(point 2, change, ReadAccess) ])

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``live backing rejects arena generation invalidation``() =
        let root = place 1 []
        let borrowed = loan 1
        let backing = BackingId.create 1
        let region = RegionId.create 1
        let generation = GenerationId.create 7

        let solved =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = backing
                    Region = region
                    Generation = generation } ]
                [ root, backing ]
                [ { Region = region
                    Generation = generation
                    Point = point 1 } ]
            |> Relations.solve

        Assert.True(solved.Errors = [ InvalidatedLiveBacking(point 1, borrowed, backing) ])

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``boundary descriptors normalize finite sources and reject movable self references``() =
        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        let parameter =
            { Root = ParameterRoot 0
              Path = [ "items" ] }

        let descriptor =
            RelationDescriptor.create
                [ SharedBorrow(result, [ parameter; receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        Assert.True(
            RelationDescriptor.relations descriptor =
                [ SharedBorrow(result, [ receiver; parameter ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.False(RelationDescriptor.flatMapCanStoreInner false descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner true descriptor)
        Assert.True(RelationDescriptor.flatMapCanStoreInner false RelationDescriptor.independent)

        Assert.True(RelationDescriptor.create [ BackedBy(result, []) ] = Error [ EmptyBoundarySources result ])

        let invalidatedOnly =
            RelationDescriptor.create [ InvalidatedBy(result, NextChange receiver) ]
            |> Helpers.get

        let generationOnly =
            RelationDescriptor.create [ GenerationBound(result, receiver) ] |> Helpers.get

        Assert.False(RelationDescriptor.flatMapCanStoreInner false invalidatedOnly)
        Assert.False(RelationDescriptor.flatMapCanStoreInner false generationOnly)

        let field = { result with Path = [ "Value" ] }
        let otherField = { result with Path = [ "Other" ] }

        let disjoint =
            RelationDescriptor.create [ Disjoint(otherField, field) ] |> Helpers.get

        Assert.Equal<BoundaryRelation list>([ Disjoint(otherField, field) ], RelationDescriptor.relations disjoint)

        Assert.Equal(
            Error [ ContradictoryBoundaryDisjoint(result, field) ],
            RelationDescriptor.create [ Disjoint(result, field) ]
        )

        Assert.Equal(
            Error [ ConflictingBoundaryBorrow result ],
            RelationDescriptor.create [ ExclusiveBorrow(result, receiver); SharedBorrow(field, [ parameter ]) ]
        )

        let resetEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Reset parameter) ]
            |> Helpers.get

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Look ] resetEffect
        )

        Assert.Empty(RelationDescriptor.validateSignature false [ Change ] resetEffect)

        let releaseEffect =
            RelationDescriptor.create [ InvalidatedBy(parameter, Release parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Take ] releaseEffect)

        Assert.Equal<RelationDescriptorError list>(
            [ BoundaryAuthorityMismatch parameter ],
            RelationDescriptor.validateSignature false [ Change ] releaseEffect
        )

        let resetDependency =
            RelationDescriptor.create [ InvalidatedBy(result, Reset parameter) ]
            |> Helpers.get

        Assert.Empty(RelationDescriptor.validateSignature false [ Look ] resetDependency)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``finite relation presentations normalize to exact atoms``() =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        let interface' =
            Helpers.parse
                "module Main; interface Lens { func Shared(self): Self [relation result = .SharedFrom(self)]; func Exclusive(change self): Self [relation result = .ExclusiveFrom(self)]; func SharedChange(change self): Self [relation result = .SharedUntilChange(self)]; func ExclusiveChange(change self): Self [relation result = .ExclusiveUntilChange(self)]; func Retained(take self): Self [relation result = .RetainedBy(self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Helpers.get
            |> _.Interfaces
            |> List.exactlyOne

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        let expected =
            Map.ofList
                [ "Shared", [ SharedBorrow(result, [ receiver ]); BackedBy(result, [ receiver ]) ]
                  "Exclusive", [ ExclusiveBorrow(result, receiver); BackedBy(result, [ receiver ]) ]
                  "SharedChange",
                  [ SharedBorrow(result, [ receiver ])
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "ExclusiveChange",
                  [ ExclusiveBorrow(result, receiver)
                    BackedBy(result, [ receiver ])
                    InvalidatedBy(result, NextChange receiver) ]
                  "Retained", [ RetainedUntil(result, Release receiver) ] ]
            |> Map.map (fun _ relations -> RelationDescriptor.create relations |> Helpers.get)

        for method' in interface'.Methods do
            Assert.True(RelationDescriptor.refines expected[method'.Name] method'.Relations)

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .ExclusiveFrom(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .Unknown(self)]; } export func Main(): i32 { return 42; }")>]
    [<InlineData("module Main; interface Bad { func Read(self): i32 [relation result = .SharedFrom(self) + .RetainedBy(self)]; } export func Main(): i32 { return 42; }")>]
    member _.``relation presentations reject invalid authority unknown names and composition``(source: string) =
        let context = Helpers.semanticContext ()
        Helpers.builtins context |> ignore

        source
        |> Helpers.parse
        |> Binding.bindModule context
        |> Result.isError
        |> Assert.True

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``borrow explanation reports inferred presentation and normalized truth``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Cell { i32 Value; } func Lend(Span[Cell] values): Span[Cell] { return values.Prefix(1); } export func Main(): i32 { return 42; }"

        let explanation =
            Service.explainBorrow (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains("inferred presentation:", explanation)
        Assert.Contains("result = .SharedFrom(parameter[0])", explanation)
        Assert.Contains("normalized truth:", explanation)
        Assert.Contains("source requirement:", explanation)
        Assert.Contains("none # body-bearing", explanation)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``versioned semantic reports share facts tests and fingerprinted fixes``() =
        let source =
            "module Main; union E { Bad } union Never {} union Option[T] { None, Some(T) } enum Choice { A, B, C } struct Cell { i32 Value; } interface LegacyLens { func Shared(self): Self [borrows(result, self), backed_by(result, self)]; } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { i32 Value; func Next(change self): Option[i32] { return Option[i32].None; } } conform Cursor to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; } func Lend(Span[Cell] values): Option[View[Cell]] [borrows(result.Some, values), backed_by(result.Some, values)] { return values.GetChecked(0); } func Identity[T](T value): T { return value; } func Fallible(take i32 value): i32 fails E { fail E.Bad; } func Forward(): i32 fails E { return Fallible(1) catch { error => fail error, }; } func UnitHelper() { return; } func Boolean(bool flag) { match flag { true => UnitHelper(), false => UnitHelper(), }; } func Merge(bool flag): i32 { var value = 0; if flag { value = 20; } else { value = 22; } return value; } func Ladder(Choice choice): i32 { if choice is .A { return 20; } else { if choice is .B { return 22; } else { return 0; } } } func Allocate(in: Allocator storage): i32 { return 0; } export func Main(): i32 { return Identity[i32](42); }"

        let source =
            source
                .Replace(" union Never {}", "")
                .Replace(
                    "interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } ",
                    "interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } "
                )
                .Replace(
                    "conform Cursor to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; }",
                    "conform Cursor to Iterator { type Item = i32; relation ItemRelation = .Independent; }"
                )
                .Replace(
                    "func Lend(Span[Cell] values): Option[View[Cell]] [borrows(result.Some, values), backed_by(result.Some, values)] { return values.GetChecked(0); }",
                    "func Lend(Span[Cell] values): Span[Cell] [borrows(result, values), backed_by(result, values)] { return values.Prefix(1); }"
                )

        let root = Helpers.tempSourcePackage source
        let manifest = Path.Combine(root, "buk.toml")

        for operation in [ "check"; "allocation"; "borrow"; "iterator"; "ownership"; "failure" ] do
            let report = Service.semanticReport operation manifest |> Helpers.get
            Assert.Equal(1, report.SchemaVersion)
            Assert.Equal(operation, report.Operation)
            Assert.NotEmpty(report.SourceFingerprint)
            Assert.Empty(report.Diagnostics)
            Assert.NotEmpty(report.Facts)

        let check = Service.semanticReport "check" manifest |> Helpers.get
        let fix = check.Fixes |> List.find (_.Id >> (=) "CAN004")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN001")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN002")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN003")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN005")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN006")
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN007")
        Assert.Equal(1, check.Fixes |> List.filter (fun fix -> fix.Id = "CAN008") |> List.length)
        Assert.Contains(check.Fixes, fun (fix: SemanticFixV1) -> fix.Id = "CAN009")

        let fixedSource =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix |> Helpers.get

        Assert.DoesNotContain("Identity[i32](42)", Encoding.UTF8.GetString fixedSource)
        Assert.Contains("\"schemaVersion\": 1", Service.renderSemanticReport check)

        let canonicalSource =
            Service.applySemanticFixes (Encoding.UTF8.GetBytes source) check.Fixes
            |> Helpers.get

        let canonicalRoot =
            Helpers.tempSourcePackage (Encoding.UTF8.GetString canonicalSource)

        Service.build (Path.Combine(canonicalRoot, "buk.toml")) (Path.Combine(canonicalRoot, "out"))
        |> Helpers.get
        |> ignore

        match Service.applySemanticFix (Encoding.UTF8.GetBytes(source + " ")) fix with
        | Error problem -> Assert.StartsWith("SVC003", problem)
        | Ok _ -> failwith "stale semantic fix was applied"

        let oldAllocator =
            "module Main; func Legacy(using Allocator storage): i32 { return 42; } export func Main(in: Allocator storage): i32 { return Legacy(); }"

        let oldRoot = Helpers.tempSourcePackage oldAllocator

        let migration =
            Service.semanticReport "check" (Path.Combine(oldRoot, "buk.toml"))
            |> Helpers.get

        Assert.Contains(migration.Diagnostics, fun diagnostic -> diagnostic.Id = "SEM148")
        let migrationFix = migration.Fixes |> List.exactlyOne
        Assert.Equal("CAN010", migrationFix.Id)

        let migrated =
            Service.applySemanticFix (Encoding.UTF8.GetBytes oldAllocator) migrationFix
            |> Helpers.get

        let migratedRoot = Helpers.tempSourcePackage (Encoding.UTF8.GetString migrated)

        Service.build (Path.Combine(migratedRoot, "buk.toml")) (Path.Combine(migratedRoot, "out"))
        |> Helpers.get
        |> ignore

        let tests = Service.semanticReport "test" manifest |> Helpers.get
        Assert.Equal("passed", tests.Tests |> List.exactlyOne |> _.Outcome)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``associated ItemRelation survives syntax binding HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable mirRelations = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            mirRelations <- mir.Interfaces.Head.AssociatedRelations
            mir)
        |> Helpers.get

        Assert.Equal(1, (Hir.value hir).Interfaces.Head.AssociatedRelations.Length)
        Assert.Equal(1, mirRelations.Length)

        match snd mirRelations.Head with
        | ExactRelation descriptor -> Assert.Empty(RelationDescriptor.relations descriptor)
        | ForwardedRelation -> failwith "Independent became Forwarded"

        let hirProgram = Hir.value hir

        let validApplication =
            hirProgram.Interfaces.Head.Methods.Head.RelationApplications.Head

        let forgeHirApplication application =
            { hirProgram with
                Interfaces =
                    hirProgram.Interfaces
                    |> List.map (fun interface' ->
                        { interface' with
                            Methods =
                                interface'.Methods
                                |> List.map (fun method' ->
                                    { method' with
                                        RelationApplications = [ application ] }) }) }

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Name = "Missing" })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target =
                            { Root = ResultRoot
                              Path = [ "Missing" ] } })
            |> Result.isError
        )

        Assert.True(
            Hir.verify
                builtins
                (forgeHirApplication
                    { validApplication with
                        Target = { Root = ParameterRoot 99; Path = [] } })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Name = "Missing" } ] }) }) })
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                Methods =
                                    interface'.Methods
                                    |> List.map (fun method' ->
                                        { method' with
                                            RelationApplications =
                                                [ { validApplication with
                                                      Target =
                                                          { Root = ResultRoot
                                                            Path = [ "Missing" ] } } ] }) }) })
            |> Result.isError
        )

        let result = { Root = ResultRoot; Path = [] }
        let receiver = { Root = ReceiverRoot; Path = [] }

        for name, preset in
            [ "Independent", RelationDescriptor.independent
              "StableShared", RelationDescriptor.stableShared
              "SharedLend", RelationDescriptor.sharedLend
              "ExclusiveLend", RelationDescriptor.exclusiveLend ] do
            let bound =
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .{name}; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; }} export func Main(): i32 {{ return 42; }}"
                |> Helpers.get

            let expected = RelationDescriptor.apply result receiver preset |> Helpers.get
            let interface' = bound.Module.Interfaces.Head
            Assert.Equal(ExactRelation preset, snd interface'.AssociatedRelations.Head)
            Assert.Empty(RelationDescriptor.relations interface'.Methods.Head.Relations)
            let application = Assert.Single(interface'.Methods.Head.RelationApplications)
            Assert.Equal("ItemRelation", application.Name)

            Assert.Equal(
                expected,
                RelationDescriptor.apply application.Target application.Source preset
                |> Helpers.get
            )

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith ".Borrowed reached semantic relations"

        let lendingSource =
            "module Main; union Option[T] { None, Some(T) } view struct TestView { i32 Value; } interface Iterator { type Item; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { TestView Current; func Next(change Cursor self): Option[TestView] [borrows(result.Some, self), backed_by(result.Some, self), invalidated_by(result.Some, next_change(self))] { return Option[TestView].Some(self.Current); } } conform Cursor to Iterator { type Item = TestView; relation ItemRelation = .ExclusiveLend; } export func Main(): i32 { return 42; }"

        let lendingBound =
            Helpers.parse lendingSource
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let lendingProgram = lendingBound |> Hir.lower

        let targetFunction =
            lendingProgram.Conformances.Head.MethodBindings.Head |> _.Target

        let actual =
            lendingProgram.Bodies
            |> List.find (fun body -> body.FunctionId = targetFunction)
            |> _.Relations

        let expected =
            RelationDescriptor.apply
                { Root = ResultRoot; Path = [ "Some" ] }
                { Root = ReceiverRoot; Path = [] }
                RelationDescriptor.exclusiveLend
            |> Result.bind RelationDescriptor.receiverAsFirstParameter
            |> Helpers.get

        Assert.Equal(expected, actual)

        let lending = lendingProgram |> Hir.verify builtins |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let inferredAccess =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } struct Config { i32 Value; } struct State { Config Config; i32 Counter; } func Bump(change State state) { state.Counter = state.Counter + 1; } func Borrow(State state): TestView [borrows(result, state.Config)] { return TestView { Value: state.Config.Value }; } export func Main(): i32 { var state = State { Config: Config { Value: 41 }, Counter: 0 }; let borrowed = Borrow(state); Bump(change state); return borrowed.Value + state.Counter; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let bump =
            inferredAccess
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.AccessSummary |> AccessSummary.accesses |> List.isEmpty |> not)

        Assert.Equal<BoundaryAccess list>(
            [ { AccessKind = AccessChange
                Target =
                  { Root = ParameterRoot 0
                    Path = [ "Counter" ] } } ],
            bump.AccessSummary |> AccessSummary.accesses
        )

        inferredAccess
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    SourcePoints =
                        match mir.SourcePoints with
                        | point :: rest -> { point with Index = -1 } :: rest
                        | [] -> failwith "lending MIR has no source points" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    FunctionOrigins =
                        match mir.FunctionOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no function origins" })
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    LocalOrigins =
                        match mir.LocalOrigins with
                        | origin :: rest ->
                            { origin with
                                Origin = TextRange.create -1 0 }
                            :: rest
                        | [] -> failwith "lending MIR has no local origins" })
            |> Result.isError
        )

        Assert.True(
            lendingSource.Replace(".ExclusiveLend", ".Forwarded")
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.isError
        )

        let forwardingSource =
            "module Std.Kernel; union Never {} union Option[T] { None, Some(T) } struct Cell { i32 Value; } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } func Lend(Span[Cell] values): Option[View[Cell]] { return values.GetChecked(0); } struct Cursor { Span[Cell] Values; func Next(change self): Option[View[Cell]] { return Lend(self.Values); } } conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; } export func Main(): i32 { return 42; }"

        let bindForwarding text =
            text
            |> Helpers.parse
            |> Binding.bindPackageModule
                "Buk.Std.Kernel"
                None
                None
                (Helpers.canonicalStdAuthority "Buk.Std.Kernel")
                context
            |> Result.map (fun module' -> { module' with Name = "Main" })
            |> Result.bind (EntryPoint.validateExecutable builtins)

        let forwarded =
            forwardingSource
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        let item = { Root = ResultRoot; Path = [] }

        let iterator =
            { Root = ReceiverRoot
              Path = [ "Values" ] }

        let forwardedDescriptor =
            RelationDescriptor.create [ SharedBorrow(item, [ iterator ]); BackedBy(item, [ iterator ]) ]
            |> Helpers.get

        Assert.True(
            forwarded.Conformances.Head.AssociatedRelations = [ "ItemRelation", ExactRelation forwardedDescriptor ]
        )

        let inferredForwarded =
            forwardingSource.Replace(
                "conform Cursor to Iterator { type Item = View[Cell]; relation ItemRelation = .Forwarded; }",
                "conform Cursor to Iterator;"
            )
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        Assert.Equal<(string * AssociatedRelationValue) list>(
            [ "ItemRelation", ExactRelation forwardedDescriptor ],
            inferredForwarded.Conformances.Head.AssociatedRelations
        )

        let aliasedForwarded =
            forwardingSource.Replace("return Lend(self.Values);", "let yielded = Lend(self.Values); return yielded;")
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        Assert.True(
            aliasedForwarded.Conformances.Head.AssociatedRelations =
                [ "ItemRelation", ExactRelation forwardedDescriptor ]
        )

        Assert.True(
            forwardingSource.Replace(
                "func Next(change self): Option[View[Cell]]",
                "func Next(change self): Option[View[Cell]] [borrows(result.Some, self.Values), backed_by(result.Some, self.Values), invalidated_by(result.Some, next_change(self.Values))]"
            )
            |> bindForwarding
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Result.isError
        )

        Assert.True(
            lending
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Conformances =
                        mir.Conformances
                        |> List.map (fun conformance ->
                            { conformance with
                                AssociatedRelations = [ "ItemRelation", ForwardedRelation ] }) })
            |> Result.isError
        )

        let unsupportedAssociated =
            RelationDescriptor.create [ Owned { Root = ResultRoot; Path = [] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Interfaces =
                        hirProgram.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) }
            |> Result.isError
        )

        Assert.True(
            hir
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Interfaces =
                        mir.Interfaces
                        |> List.map (fun interface' ->
                            { interface' with
                                AssociatedRelations = [ "ItemRelation", ExactRelation unsupportedAssociated ] }) })
            |> Result.isError
        )

        for applied in [ "Self.Missing"; "Bogus.ItemRelation"; "ItemRelation"; "Self..ItemRelation" ] do
            match
                Helpers.bind
                    $"module Main; interface Iterator {{ relation ItemRelation = .Independent; func Next(change self): i32 [applies({applied}, result, self)]; }} export func Main(): i32 {{ return 42; }}"
            with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid associated relation application reached HIR"

        let lending =
            Helpers.bindKernelFixture
                context
                "module Main; union Never { } union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Counter { i32 Value; func Next(change Counter self): Option[i32] fails Never { return Option[i32].None; } } conform Counter to Iterator { type Item = i32; type Error = Never; relation ItemRelation = .Independent; } export func Main(): i32 { return 42; }"
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        lending
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        match
            Helpers.bind
                "module Main; interface Iterator { relation ItemRelation = .Borrowed; func Next(change self): i32; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM198")
        | Ok _ -> failwith "unrecognized relation descriptor reached semantics"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``function relation contracts bind authority and survive MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let bound =
            Helpers.parse
                "module Main; struct Cell { i32 Left; i32 Right; } interface Lending { func View(self): i32 [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))]; func Mut(change self): i32 [borrows(result, self)]; func Separate(change Cell value) [disjoint(value.Left, value.Right)]; func Bump(change Cell value) [access change value.Left]; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get

        let hir = bound |> Hir.lower |> Hir.verify builtins |> Helpers.get

        let mutable methods = []

        hir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
            methods <- mir.Interfaces.Head.Methods
            mir)
        |> Helpers.get
        |> ignore

        let receiver = { Root = ReceiverRoot; Path = [] }
        let result = { Root = ResultRoot; Path = [] }

        Assert.True(
            RelationDescriptor.relations methods[0].Relations =
                [ SharedBorrow(result, [ receiver ])
                  BackedBy(result, [ receiver ])
                  InvalidatedBy(result, NextChange receiver) ]
        )

        Assert.True(RelationDescriptor.relations methods[1].Relations = [ ExclusiveBorrow(result, receiver) ])

        Assert.Equal<BoundaryRelation list>(
            [ Disjoint(
                  { Root = ParameterRoot 0
                    Path = [ "Left" ] },
                  { Root = ParameterRoot 0
                    Path = [ "Right" ] }
              ) ],
            RelationDescriptor.relations methods[2].Relations
        )

        Assert.Equal<BoundaryAccess list>(
            [ { AccessKind = AccessChange
                Target =
                  { Root = ParameterRoot 0
                    Path = [ "Left" ] } } ],
            methods[3].AccessSummary |> AccessSummary.accesses
        )

        match
            Helpers.bind
                "module Main; func Bad(i32 value): i32 [borrows(result, missing)] { return value; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
        | Ok _ -> failwith "malformed boundary contract reached semantics"

        Helpers.bind
            "module Main; struct Cell { i32 Value; } func View(Cell value): i32 [borrows(result, value.Value)] { return value.Value; } export func Main(): i32 { return 42; }"
        |> Helpers.get
        |> ignore

        let casePathHir =
            Helpers.parse
                "module Main; union Maybe { None, Some(i32) } func View(Maybe value): Maybe [borrows(result.Some, value.Some)] { return value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        casePathHir
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        // The second path first fails through the named union payload, then
        // succeeds through its implicit single-field payload. Both are admitted.
        for path in [ "Some.Item1.Item1.Value"; "Some.Item1.Value" ] do
            Helpers.bind
                $"module Main; struct Nested {{ i32 Value; }} struct Cell {{ Nested Item1; }} union Maybe {{ Some(Cell) }} interface Reader {{ func Read(Maybe value): i32 [borrows(result, value.{path})]; }} export func Main(): i32 {{ return 42; }}"
            |> Helpers.get
            |> ignore

        for source in
            [ "module Main; struct Cell { i32 Value; } func Bad(Cell value): i32 [borrows(result, value.Missing)] { return value.Value; } export func Main(): i32 { return 42; }"
              "module Main; struct Cell { i32 Value; } union Maybe { Some(Cell) } interface Reader { func Read(Maybe value): i32 [borrows(result, value.Some.Missing)]; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(i32 value): i32 [applies(result, value)] { return value; } export func Main(): i32 { return 42; }"
              "module Main; func Bad(change i32 left, change i32 right): i32 [borrows(result, left), borrows(result, right)] { return left; } export func Main(): i32 { return 42; }" ] do
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
            | Ok _ -> failwith "invalid boundary contract reached semantics"

        match
            Helpers.bind
                "module Main; struct Cell { i32 Value; } interface Bad { func Forge(change Cell value) [disjoint(value, value.Value)]; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM201")
        | Ok _ -> failwith "contradictory disjoint relation reached semantics"

        Helpers.parse
            "module Main; view struct TestView { i32 Value; } struct Config { i32 Value; } struct State { Config Config; i32 Counter; } interface StateOps { func Bump(change State state) [access change state.Counter]; } conform State to StateOps { func Bump(change State state) { state.Counter = state.Counter + 1; } } func Borrow(State state): TestView [borrows(result, state.Config)] { return TestView { Value: state.Config.Value }; } func Use[T](change State state): i32 requires T: StateOps { let borrowed = Borrow(state); T.Bump(change state); return borrowed.Value + state.Counter; } export func Main(): i32 { var state = State { Config: Config { Value: 41 }, Counter: 0 }; return Use[State](change state); }"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let invalidAccessHir =
            Helpers.parse
                "module Main; struct Config { i32 Value; } struct State { Config Config; i32 Counter; } interface StateOps { func Bump(change State state) [access change state.Counter]; } conform State to StateOps { func Bump(change State state) { state.Config.Value = 42; } } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Assert.True(Hir.verify builtins invalidAccessHir |> Result.isError)

        let invalidRelations =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 99; Path = [] } ]) ]
            |> Helpers.get

        let validMir = hir |> Pipeline.lower builtins

        let invalidPathRelations =
            RelationDescriptor.create
                [ Owned
                      { Root = ResultRoot
                        Path = [ "Missing" ] } ]
            |> Helpers.get

        let hirProgram = Hir.value hir

        Assert.True(
            Hir.verify
                builtins
                { hirProgram with
                    Bodies =
                        hirProgram.Bodies
                        |> List.map (fun body ->
                            if body.FunctionId = hirProgram.MainFunctionId.Value then
                                { body with
                                    Relations = invalidPathRelations }
                            else
                                body) }
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId.Value then
                                    { function' with
                                        Relations = invalidRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.FunctionId = mir.MainFunctionId.Value then
                                    { function' with
                                        Relations = invalidPathRelations }
                                else
                                    function') })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``Iterator conformance infers exact protocol facts from Next``() =
        let infer relation next =
            let context = Helpers.semanticContext ()

            let bound =
                Helpers.bindKernelFixture
                    context
                    $"module Main; union Never {{}} union Option[T] {{ None, Some(T) }} struct Item {{ i32 Value; }} interface Iterator {{ type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; }} struct Cursor {{ Item Current; {next} }} conform Cursor to Iterator; export func Main(): i32 {{ return 42; }}"
                |> Helpers.get

            bound
            |> Hir.lower
            |> Hir.verify (Helpers.builtins context)
            |> Helpers.get
            |> Hir.value
            |> _.Conformances.Head.AssociatedRelations.Head
            |> snd
            |> fun actual -> Assert.Equal<AssociatedRelationValue>(ExactRelation relation, actual)

        infer
            RelationDescriptor.independent
            "func Next(change self): Option[Item] { return Option[Item].Some(Item { Value: 42 }); }"

        infer
            RelationDescriptor.stableShared
            "func Next(change self): Option[Item] [relation result.Some = .SharedFrom(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.sharedLend
            "func Next(change self): Option[Item] [relation result.Some = .SharedUntilChange(self)] { return Option[Item].Some(self.Current); }"

        infer
            RelationDescriptor.exclusiveLend
            "func Next(change self): Option[Item] [relation result.Some = .ExclusiveUntilChange(self)] { return Option[Item].Some(self.Current); }"

        let fallible =
            let context = Helpers.semanticContext ()

            "module Main; union Never {} union Option[T] { None, Some(T) } union StepError { Failed } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { i32 Value; func Next(change self): Option[i32] fails StepError { return Option[i32].Some(self.Value); } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"
            |> Helpers.bindKernelFixture context
            |> Helpers.get

        Assert.Equal(
            fallible.Module.Types |> List.find (_.Name >> (=) "StepError") |> _.TypeId,
            fallible.Module.Conformances.Head.AssociatedTypes |> List.item 1 |> snd
        )

        let ambiguous =
            "module Main; union Never {} union Option[T] { None, Some(T) } interface Iterator { type Item; type Error = Never; relation ItemRelation = .Independent; func Next(change self): Option[Self.Item] fails Self.Error [applies(Self.ItemRelation, result.Some, self)]; } struct Cursor { func Next(change self): Option[i32] { return Option[i32].None; } func Next(change self): Option[bool] { return Option[bool].None; } } conform Cursor to Iterator; export func Main(): i32 { return 42; }"

        match Helpers.bindKernelFixture (Helpers.semanticContext ()) ambiguous with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM003")
        | Ok _ -> failwith "ambiguous Iterator Item was inferred"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``inferred infallible Iterator survives the native pipeline``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; import Std.Kernel.{Iterator}; struct Counter { i32 Value; func Next(change self): Option[i32] { self.Value = self.Value + 1; return Option[i32].Some(self.Value); } } conform Counter to Iterator; export func Main(): i32 { var counter = Counter { Value: 41 }; let next = counter.Next(); return match next { .None => 0, .Some(value) => value, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``generic interface specialization applies exclusive ItemRelation``() =
        let prefix =
            "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32 [applies(Self.ItemRelation, result, self)]; } struct Cursor { i32 Value; func Next(change Cursor self): i32 [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] { self.Value = self.Value + 1; return self.Value; } } conform Cursor to Iterator { relation ItemRelation = .ExclusiveLend; }"

        let accepted =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); first; let second = T.Next(change value); second; return 2; } export func Main(): i32 { var cursor = Cursor { Value: 0 }; return Twice[Cursor](change cursor); }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(2, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); let second = T.Next(change value); first; second; return 2; } export func Main(): i32 { var cursor = Cursor { Value: 0 }; return Twice[Cursor](change cursor); }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics
                |> List.tryFind (fun diagnostic ->
                    diagnostic.Id = "SEM202"
                    && diagnostic.Message.Contains("source place 'value'")
                    && diagnostic.Message.Contains("yielded item 'first'"))
                |> Option.defaultWith (fun () ->
                    diagnostics |> List.map Diagnostics.render |> String.concat "\n" |> failwith)

            Assert.Equal("borrow", diagnostic.Stage)
            Assert.True(diagnostic.Range.IsSome)
            Assert.NotEmpty(diagnostic.Related)
            Assert.Contains("yielded item 'first'", diagnostic.Message)
            Assert.Contains(diagnostic.Notes, fun note -> note = "authenticated relation source: value")
            Assert.Contains(diagnostic.Notes, fun note -> note = "storage backing: value")
            Assert.Contains(diagnostic.Notes, fun note -> note.StartsWith "witness use: related source span")
            Assert.Contains(diagnostic.Notes, fun note -> note = "conflicting activation: primary source span")
            Assert.DoesNotContain(diagnostic.Notes, fun note -> note.Contains("solver point"))
        | Error problem -> failwith $"borrow conflict was not source-linked: {problem}"
        | Ok _ -> failwith "generic exclusive ItemRelation allowed a conflicting Next"

        let explanation =
            Service.explainBorrow (Path.Combine(rejectedRoot, "buk.toml")) |> Helpers.get

        Assert.Contains("source place 'value'", explanation)
        Assert.Contains("yielded item 'first'", explanation)
        Assert.Contains("authenticated relation source: value", explanation)
        Assert.Contains("storage backing: value", explanation)
        Assert.Contains("witness use: related source span", explanation)
        Assert.Contains("conflicting activation: primary source span", explanation)
        Assert.DoesNotContain("solver point", explanation)

        let acceptedExplanation =
            Service.explainBorrow (Path.Combine(root, "buk.toml")) |> Helpers.get

        Assert.Contains("normalized associated relations", acceptedExplanation)
        Assert.Contains("ItemRelation =", acceptedExplanation)
        Assert.Contains("ExclusiveBorrow", acceptedExplanation)

    [<Theory; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    [<InlineData(".SharedLend")>]
    member _.``generic interface applies shared and forwarded ItemRelation``(selection: string) =
        let prefix =
            $"module Main; view struct TestView {{ i32 Value; }} interface Iterator {{ relation ItemRelation = .Independent; func Next(change self): TestView [applies(Self.ItemRelation, result, self)]; }} struct Cursor {{ TestView Current; func Next(change Cursor self): TestView [borrows(result, self), backed_by(result, self), invalidated_by(result, next_change(self))] {{ return self.Current; }} }} conform Cursor to Iterator {{ relation ItemRelation = {selection}; }}"

        let accepted =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); let snapshot = first.Value; let second = T.Next(change value); return snapshot + second.Value; } export func Main(): i32 { var cursor = Cursor { Current: TestView { Value: 21 } }; return Twice[Cursor](change cursor); }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Twice[T](change T value): i32 requires T: Iterator { let first = T.Next(change value); let second = T.Next(change value); return first.Value + second.Value; } export func Main(): i32 { var cursor = Cursor { Current: TestView { Value: 21 } }; return Twice[Cursor](change cursor); }"

        let rejectedRoot = Helpers.tempSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error(UserDiagnostics diagnostics) -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Error problem -> failwith $"shared lending conflict was not source-linked: {problem}"
        | Ok _ -> failwith $"{selection} allowed a live item across the next Change"

    [<Theory; Trait("Category", "BorrowCore")>]
    [<InlineData("reset", "Reset")>]
    [<InlineData("rewind", "Rewind")>]
    member _.``borrow diagnostics name arena generation invalidators``(event: string, operation: string) =
        let source =
            $"module Main; view struct TestView {{ i32 Value; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [invalidated_by(result, {event}(source))] {{ return TestView {{ Value: source.Value }}; }} func {operation}(change Cell source) [invalidated_by(source, {event}(source))] {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {operation}(change cell); return borrowed.Value; }}"

        let root = Helpers.tempSourcePackage source

        let explanation =
            Service.semanticExplanation "borrow" (Path.Combine(root, "buk.toml"))
            |> Helpers.get

        let conflict =
            explanation.Explanations
            |> List.find (_.Name >> (=) "conflicting borrow activation")

        Assert.NotEmpty(conflict.Witnesses)
        Assert.True(conflict.UnsupportedReason.IsSome)
        Assert.Contains("borrow-conflict", Service.renderSemanticExplanation false explanation)
        Assert.Contains(conflict.SubjectIdentity, Service.renderSemanticExplanation true explanation)
        let human = Service.renderSemanticExplanation false explanation

        for field in
            [ "activation:"
              "borrow-issued:"
              "later-use:"
              "source-place:"
              "borrowed-item:"
              "cell"
              "borrowed"
              event ] do
            Assert.Contains(field, human)

        match Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out")) with
        | Error(UserDiagnostics diagnostics) ->
            let diagnostic =
                diagnostics |> List.find (fun diagnostic -> diagnostic.Id = "SEM202")

            Assert.Contains($"conflicting {event} on source place 'cell'", diagnostic.Message)
            Assert.Contains("yielded item 'borrowed'", diagnostic.Message)
            Assert.True(diagnostic.Range.IsSome)
            Assert.NotEmpty(diagnostic.Related)
        | Error problem -> failwith $"{event} conflict was not source-linked: {problem}"
        | Ok _ -> failwith $"{event} accepted while a generation-bound item remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span checked access crosses HIR and MIR``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let source =
            "module Main; union Option[T] { None, Some(T) } func Read(Span[i32] values, usize index): Option[View[i32]] [borrows(result.Some, values), backed_by(result.Some, values)] { let count = values.Count(); return values.GetChecked(index); } func Mut(change MutableSpan[i32] values, usize index): Option[MutView[i32]] [borrows(result.Some, values), backed_by(result.Some, values), invalidated_by(result.Some, next_change(values))] { let count = values.Count(); let shared = values.AsSpan(); return values.GetMutChecked(index); } func ListRead(List[i32] values, usize index): Option[View[i32]] [borrows(result.Some, values), backed_by(result.Some, values), invalidated_by(result.Some, next_change(values))] { return values.GetChecked(index); } func ListShape(change List[i32] values): usize { let count = values.Count(); let capacity = values.Capacity(); let empty = values.IsEmpty(); let shared = values.AsSpan(); shared.Count(); let mutable = values.AsMutableSpan(); mutable.Count(); return count + capacity; } export func Main(): i32 { return 42; }"

        Helpers.bindKernelFixture context source
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> Pipeline.lower builtins
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        let root = Helpers.tempKernelSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_checked", artifact.LlvmText)
        Assert.Contains("list_span_address", artifact.LlvmText)

        match
            Helpers.bind
                "module Main; func Read(Span[i32] values, usize index): i32 { let item = values.GetChecked(index); return 42; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM206")
        | Ok _ -> failwith "Span.GetChecked fabricated a non-Option result"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List Create owns contiguous capacity and reclaims it``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; func Run(in: Allocator storage): i32 fails AllocError { let values = List[i32].Create(4); if values.Count() == 0 { if values.Capacity() == 4 { if values.IsEmpty() { return 42; } } } return 1; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 2, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("list_capacity_value", artifact.LlvmText)

        Assert.Contains(
            (if System.OperatingSystem.IsWindows() then
                 "@HeapFree"
             else
                 "@free"),
            artifact.LlvmText
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List AddReserved initializes address backed Span elements``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); let selected = span.GetChecked(1); return match selected { .None => 0, .Some(value) => value.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("list_add_reserved", artifact.LlvmText)
        Assert.Contains("span_checked", artifact.LlvmText)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List Reserve grows captured storage and preserves elements``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.AddReserved(Cell { Value: 20 }); values.Reserve(2); values.AddReserved(Cell { Value: 22 }); let first = values.GetChecked(0); let second = values.GetChecked(1); let left = match first { .None => 0, .Some(value) => value.Value, }; let right = match second { .None => 0, .Some(value) => value.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let resizeCall =
            if OperatingSystem.IsWindows() then
                "call ptr @HeapReAlloc"
            else
                "call ptr @realloc"

        Assert.Contains(resizeCall, artifact.LlvmText)

    [<Fact; Trait("Category", "StdCore"); Trait("Category", "Native")>]
    member _.``List Add grows through captured storage``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Rejected[T,E] { T Value; E Error; } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Ignore() { return; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.Add(Cell { Value: 20 }) catch { _ => Ignore(), }; values.Add(Cell { Value: 22 }) catch { _ => Ignore(), }; let first = values.GetChecked(0); let second = values.GetChecked(1); let left = match first { .None => 0, .Some(value) => value.Value, }; let right = match second { .None => 0, .Some(value) => value.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let resizeCall =
            if OperatingSystem.IsWindows() then
                "call ptr @HeapReAlloc"
            else
                "call ptr @realloc"

        Assert.Contains(resizeCall, artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``List mutation waits for checked View last use``() =
        let prefix =
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; }"

        let accepted =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 42 }); let item = values.GetChecked(0); let snapshot = match item { .None => 0, .Some(borrowed) => borrowed.Value, }; values.AddReserved(Cell { Value: 1 }); return snapshot; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let acceptedRoot = Helpers.tempKernelSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(acceptedRoot, "buk.toml")) (Path.Combine(acceptedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 42 }); let item = values.GetChecked(0); values.AddReserved(Cell { Value: 1 }); return match item { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let rejectedRoot = Helpers.tempKernelSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "List.AddReserved accepted while a checked View remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan checked mutation writes original backing``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func MutableShape(Option[MutView[Cell]] item): i32 { return 0; } func SharedShape(Option[View[Cell]] item): i32 { return 0; } func Write(MutView[Cell] item): i32 { item.Value = 42; return item.Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(1); values.AddReserved(Cell { Value: 1 }); var span = values.AsMutableSpan(); let selected = span.GetMutChecked(0); let changed = match selected { .None => 0, .Some(borrowed) => Write(borrowed), }; let shared = values.GetChecked(0); return match shared { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_element", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``source Span iterator lends address backed Views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } interface Iterator { relation ItemRelation = .Independent; func Next(change self): Option[View[Cell]] [applies(Self.ItemRelation, result.Some, self)]; } func Lend(Span[Cell] values, usize index): Option[View[Cell]] { return values.GetChecked(index); } view struct CellSpanIterator { Span[Cell] Values; usize Index; func Next(change self): Option[View[Cell]] { let values = self.Values; let index = self.Index; self.Index = index + 1; return Lend(values, index); } } conform CellSpanIterator to Iterator { relation ItemRelation = .Forwarded; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); var iterator = CellSpanIterator { Values: span, Index: 0 }; let first = iterator.Next(); return match first { .None => 0, .Some(borrowed) => borrowed.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(20, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span Iter advances a stable shared cursor``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); let span = values.AsSpan(); var iterator = span.Iter(); let first = iterator.Next(); let second = iterator.Next(); let left = match first { .None => 0, .Some(item) => item.Value, }; let right = match second { .None => 0, .Some(item) => item.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(62, Helpers.run artifact.ExecutablePath)
        Assert.Contains("span_next_cursor_count", artifact.LlvmText)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Iter lends stable shared Views``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func Shape(Option[View[Cell]] item): i32 { return 0; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 42 }); var span = values.AsMutableSpan(); var iterator = span.Iter(); let first = iterator.Next(); let second = iterator.Next(); let left = match first { .None => 0, .Some(item) => item.Value, }; let right = match second { .None => 0, .Some(item) => item.Value, }; return left + right; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(62, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``MutableSpan Mut advances after exclusive item last use``() =
        let accepted =
            "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func MutableShape(Option[MutView[Cell]] item): i32 { return 0; } func SharedShape(Option[View[Cell]] item): i32 { return 0; } func Write(MutView[Cell] item, i32 value): i32 { item.Value = value; return item.Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 1 }); values.AddReserved(Cell { Value: 2 }); var span = values.AsMutableSpan(); var iterator = span.Mut(); let first = iterator.Next(); let changed = match first { .None => 0, .Some(item) => Write(item, 20), }; let second = iterator.Next(); let changedAgain = match second { .None => 0, .Some(item) => Write(item, 42), }; let shared = values.AsSpan(); let selected = shared.GetChecked(1); return match selected { .None => 0, .Some(item) => item.Value, }; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempKernelSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let rejected =
            accepted.Replace(
                "let changed = match first { .None => 0, .Some(item) => Write(item, 20), }; let second = iterator.Next();",
                "let second = iterator.Next(); let changed = match first { .None => 0, .Some(item) => Write(item, 20), };"
            )

        let rejectedRoot = Helpers.tempKernelSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "MutableSpan.Mut advanced while an exclusive item remained live"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List Iter and Mut use the lending span cursors``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } struct Cell { i32 Value; } func SharedShape(Option[View[Cell]] item): i32 { return 0; } func MutableShape(Option[MutView[Cell]] item): i32 { return 0; } func Write(MutView[Cell] item): i32 { item.Value = item.Value + 1; return item.Value; } func Run(in: Allocator storage): i32 fails AllocError { var values = List[Cell].Create(2); values.AddReserved(Cell { Value: 20 }); values.AddReserved(Cell { Value: 41 }); var shared = values.Iter(); let first = shared.Next(); let observed = match first { .None => 0, .Some(item) => item.Value, }; var mutable = values.Mut(); let second = mutable.Next(); let changed = match second { .None => 0, .Some(item) => Write(item), }; return observed + changed; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(41, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``List IntoIter transfers ordered owned items``() =
        let prefix =
            "module Main; union Option[T] { None, Some(T) } func Shape(Option[i32] item): i32 { return 0; }"

        let accepted =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(3); values.AddReserved(20); values.AddReserved(22); var iterator = take values.IntoIter(); let first = iterator.Next(); let second = iterator.Next(); let end = iterator.Next(); let left = match first { .None => 0, .Some(item) => item, }; let right = match second { .None => 0, .Some(item) => item, }; let finished = match end { .None => 0, .Some(item) => item, }; return left + right + finished; } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let root = Helpers.tempKernelSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        Assert.Contains(
            (if System.OperatingSystem.IsWindows() then
                 "@HeapFree"
             else
                 "@free"),
            artifact.LlvmText
        )

        let rejected =
            prefix
            + " func Run(in: Allocator storage): i32 fails AllocError { var values = List[i32].Create(1); var iterator = take values.IntoIter(); return values.Count(); } export func Main(in: Allocator storage): i32 { return Run() catch { _ => 1, }; }"

        let rejectedRoot = Helpers.tempKernelSourcePackage rejected

        match Service.build (Path.Combine(rejectedRoot, "buk.toml")) (Path.Combine(rejectedRoot, "out")) with
        | Error _ -> ()
        | Ok _ -> failwith "List.IntoIter left the transferred owner available"

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``nested Copy fields mutate through Change places``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; struct Inner { i32 Value; } struct Outer { Inner Item; } func Set(change Outer value) { value.Item.Value = 42; } export func Main(): i32 { var value = Outer { Item: Inner { Value: 0 } }; Set(change value); return value.Item.Value; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let aliasingRoot =
            Helpers.tempSourcePackage
                "module Main; struct Duo { i32 Left; i32 Right; } func Touch(change Duo value): i32 { value.Right = 42; return 1; } export func Main(): i32 { var value = Duo { Left: 0, Right: 0 }; value.Left = Touch(change value); return value.Right; }"

        let aliasingArtifact =
            Service.build (Path.Combine(aliasingRoot, "buk.toml")) (Path.Combine(aliasingRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run aliasingArtifact.ExecutablePath)

        match
            Helpers.bind
                "module Main; struct Cell { i32 Value; } export func Main(): i32 { let value = Cell { Value: 0 }; value.Value = 42; return value.Value; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM202")
        | Ok _ -> failwith "immutable field assignment reached HIR"

        match
            Helpers.bind
                "module Main; @move_only struct Token { i32 Value; } struct Holder { Token Item; } func Replace(change Holder holder, take Token item) { holder.Item = item; } export func Main(): i32 { return 42; }"
        with
        | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM203")
        | Ok _ -> failwith "non-Copy field replacement reached HIR"

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``HIR and MIR independently reject non-Copy field stores``() =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            Helpers.parse
                "module Main; struct Token { i32 Value; } struct Holder { Token Item; } func Replace(change Holder holder, Token item) { holder.Item = item; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        let makeTokenMoveOnly (definition: HirTypeDefinition) =
            if definition.Name = "Token" then
                { definition with MoveOnlyRoot = true }
            else
                definition

        let forgedHir =
            { hir with
                Types = hir.Types |> List.map makeTokenMoveOnly }

        Assert.True(Hir.verify builtins forgedHir |> Result.isError)

        let validMir = hir |> Hir.verify builtins |> Helpers.get |> Pipeline.lower builtins

        Assert.True(
            Pipeline.tryAdmitSemanticGenericUnchecked
                (fun mir ->
                    { mir with
                        Types =
                            mir.Types
                            |> List.map (fun definition ->
                                if definition.Name = "Token" then
                                    { definition with MoveOnlyRoot = true }
                                else
                                    definition) })
                validMir
            |> Result.isError
        )

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``boundary return loans import into MIR NLL``() =
        let accepted =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value; }"

        let root = Helpers.tempSourcePackage accepted

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let lower source =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let assertConflict source =
            let hir =
                source
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins

            match hir with
            | Error problem when problem.StartsWith("HIR053") -> ()
            | Error problem -> failwith $"unexpected HIR conflict {problem}: {source}"
            | Ok verified ->
                match
                    verified
                    |> Pipeline.lower builtins
                    |> Pipeline.tryAdmitSemanticGenericUnchecked id
                with
                | Error problem when problem.StartsWith("MIR061") -> ()
                | Error problem -> failwith $"unexpected MIR conflict {problem}: {source}"
                | Ok _ -> failwith $"expected imported boundary conflict: {source}"

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return borrowed.Value + cell.Value;"
        )
        |> assertConflict

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "let alias = borrowed; Edit(change cell); return alias.Value + cell.Value;"
        )
        |> assertConflict

        accepted.Replace(
            "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
            "var alias = borrowed; Edit(change cell); return alias.Value + cell.Value;"
        )
        |> assertConflict

        accepted
            .Replace(", no_panic, no_trap", "")
            .Replace(
                "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;",
                "Edit(change cell); return borrowed.Value + cell.Value;"
            )
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(change Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return cell.Value + borrowed.Value; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } interface Lending { func Borrow(Self source): TestView [borrows(result, source)]; func Edit(change Self source); } struct Cell { i32 Value; } conform Cell to Lending { func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) { source.Value = 42; } } func Use[T](change T source): i32 requires T: Lending { let borrowed = T.Borrow(source); T.Edit(change source); return borrowed.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; return Use[Cell](change cell); }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Read(TestView borrowed, change Cell source): i32 [pure, noalloc, no_panic, no_trap] { return borrowed.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; return Read(Borrow(cell), change cell); }"
        |> assertConflict

        for source in
            [ "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source): TestView [pure, noalloc, no_panic, no_trap] { return Borrow(source); } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source): TestView [pure, noalloc, no_panic, no_trap] { let borrowed = Borrow(source); return borrowed; } export func Main(): i32 { return 42; }" ] do
            match source |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Ok _ -> ()
            | Error problem -> failwith $"inferred call relation rejected: {problem}"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Identity(TestView value): TestView [pure, noalloc, no_panic, no_trap] { return value; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Identity(borrowed); Edit(change cell); return forwarded.Value; }"
        |> assertConflict

        let forwarded =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return source; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Forward(borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value; }"

        match forwarded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"forwarded relation rejected: {problem}"

        let forwardedRoot = Helpers.tempSourcePackage forwarded

        let forwardedArtifact =
            Service.build (Path.Combine(forwardedRoot, "buk.toml")) (Path.Combine(forwardedRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run forwardedArtifact.ExecutablePath)

        let inferredForwarded =
            forwarded.Replace(
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)]",
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap]"
            )

        match inferredForwarded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred forwarding rejected: {problem}"

        inferredForwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let genericForwarded =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Identity[T](T value): T { return value; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Identity[TestView](borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value; }"

        let genericRoot = Helpers.tempSourcePackage genericForwarded

        let genericArtifact =
            Service.build (Path.Combine(genericRoot, "buk.toml")) (Path.Combine(genericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run genericArtifact.ExecutablePath)

        genericForwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let genericAlias =
            genericForwarded.Replace(
                "func Identity[T](T value): T { return value; }",
                "func Identity[T](T value): T { let alias = value; return alias; }"
            )

        let genericAliasRoot = Helpers.tempSourcePackage genericAlias

        let genericAliasArtifact =
            Service.build (Path.Combine(genericAliasRoot, "buk.toml")) (Path.Combine(genericAliasRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run genericAliasArtifact.ExecutablePath)

        let projectedGenericRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } view struct Holder[T] { T Item; } func Get[T](Holder[T] holder): T { return holder.Item; } export func Main(): i32 { let holder = Holder[TestView] { Item: TestView { Value: 42 } }; let picked = Get[TestView](holder); return picked.Value; }"

        let projectedGenericArtifact =
            Service.build (Path.Combine(projectedGenericRoot, "buk.toml")) (Path.Combine(projectedGenericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run projectedGenericArtifact.ExecutablePath)

        let changedGenericRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } func Identity[T](change T value): T { return value; } export func Main(): i32 { var value = TestView { Value: 42 }; return Identity[TestView](change value).Value; }"

        let changedGenericArtifact =
            Service.build (Path.Combine(changedGenericRoot, "buk.toml")) (Path.Combine(changedGenericRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run changedGenericArtifact.ExecutablePath)

        let initializedChangeRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } func Identity(change TestView value): TestView { var unrelated = 0; return value; } export func Main(): i32 { var value = TestView { Value: 42 }; let result = Identity(change value); return result.Value; }"

        let initializedChangeArtifact =
            Service.build (Path.Combine(initializedChangeRoot, "buk.toml")) (Path.Combine(initializedChangeRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run initializedChangeArtifact.ExecutablePath)

        let ownedSeverRoot =
            Helpers.tempSourcePackage
                "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Detach(TestView ignored): TestView { return TestView { Value: 42 }; } func Edit(change Cell source) { source.Value = 1; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let detached = Detach(borrowed); Edit(change cell); return detached.Value; }"

        let ownedSeverArtifact =
            Service.build (Path.Combine(ownedSeverRoot, "buk.toml")) (Path.Combine(ownedSeverRoot, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run ownedSeverArtifact.ExecutablePath)

        let dishonest =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Wrong(TestView left, TestView right): TestView [borrows(result, left)] { return right; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins

        match dishonest with
        | Error problem when problem.StartsWith("HIR053") -> ()
        | Error problem -> failwith $"wrong dishonest-summary firewall: {problem}"
        | Ok _ -> failwith "dishonest body relation summary reached MIR"

        let inferredIdentity =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Identity(TestView value): TestView { return value; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let inferredRelations =
            inferredIdentity
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.ResultType <> builtins.I32)
            |> _.Relations
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            inferredRelations
        )

        let assertHirSummaryRejected source =
            let result =
                source
                |> Helpers.parse
                |> Binding.bindModule context
                |> Result.bind (EntryPoint.validateExecutable builtins)
                |> Helpers.get
                |> Hir.lower
                |> Hir.verify builtins

            match result with
            | Error problem when problem.StartsWith("HIR053") -> ()
            | Error problem -> failwith $"wrong irreducible-summary firewall: {problem}"
            | Ok _ -> failwith "irreducible view summary reached MIR"

        let mutableInference =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Mutable(TestView source): TestView { var alias = source; return alias; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let mutableRelations =
            mutableInference
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.ResultType <> builtins.I32)
            |> _.Relations
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            mutableRelations
        )

        let aggregateInference =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrap(TestView source): Holder { return Holder { Item: source }; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let aggregateRelations =
            aggregateInference
            |> Hir.value
            |> _.Bodies
            |> List.find (fun body -> body.ResultType <> builtins.I32)
            |> _.Relations
            |> RelationDescriptor.relations

        Assert.Equal<BoundaryRelation list>(
            [ SharedBorrow({ Root = ResultRoot; Path = [ "Item" ] }, [ { Root = ParameterRoot 0; Path = [] } ]) ],
            aggregateRelations
        )

        for source in
            [ "module Main; view struct TestView { i32 Value; } union Holder { Empty, Item(TestView) } func Wrap(TestView source): Holder { return Holder.Item(source); } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } union Holder { Empty, Item(TestView) } func Pick(Holder source): TestView { return match source { .Empty => TestView { Value: 42 }, .Item(item) => item, }; } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } func Make(): TestView { return TestView { Value: 42 }; } func Forward(): TestView { let made = Make(); return made; } export func Main(): i32 { return Forward().Value; }"
              "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrap(TestView source): Holder { return Holder { Item: source }; } func Forward(TestView source): Holder { let holder = Wrap(source); return holder; } export func Main(): i32 { return 42; }"
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source, bool again): TestView { if again { return Forward(source, false); } return Borrow(source); } export func Main(): i32 { return 42; }" ] do
            match source |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Ok _ -> ()
            | Error problem -> failwith $"sum/match relation inference rejected: {problem}"

        Helpers.parse
            "module Main; view struct TestView { i32 Value; } func Make(): TestView { let value = TestView { Value: 42 }; return value; } export func Main(): i32 { return 42; }"
        |> Binding.bindModule context
        |> Result.bind (EntryPoint.validateExecutable builtins)
        |> Helpers.get
        |> Hir.lower
        |> Hir.verify builtins
        |> Helpers.get
        |> ignore

        "module Main; view struct TestView { i32 Value; } func Pick(change TestView left, change TestView right): TestView { if true { return left; } return right; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Rewrite(change Holder holder, TestView replacement): TestView { holder.Item = replacement; return holder.Item; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; union E { Bad } view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Rewrite(change Holder holder): i32 fails E { holder.Item = TestView { Value: 1 }; fail E.Bad; } func Hidden(change Holder holder): TestView { let ignored = Rewrite(change holder) catch { .Bad => 0, }; return holder.Item; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Left; TestView Right; } func Duplicate(change TestView source): Pair { return Pair { Left: source, Right: source }; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrong(TestView left, TestView right): Holder [borrows(result.Item, left)] { return Holder { Item: right }; } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } interface Choose { func Choose(Self left, TestView right): TestView [borrows(result, left)]; } conform Holder to Choose { func Choose(Holder left, TestView right): TestView [borrows(result, left)] { return right; } } export func Main(): i32 { return 42; }"
        |> assertHirSummaryRejected

        let twoSourceIdentity =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func First(TestView left, TestView right): TestView { return left; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let forgedSource =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 1; Path = [] } ]) ]
            |> Helpers.get

        match
            twoSourceIdentity
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations = forgedSource }
                            else
                                function') })
        with
        | Error _ -> ()
        | Ok _ -> failwith "forged direct source admitted"

        let aggregateForgery =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Wrap(TestView left, TestView right): Holder { return Holder { Item: left }; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let forgedAggregateSource =
            RelationDescriptor.create
                [ SharedBorrow({ Root = ResultRoot; Path = [ "Item" ] }, [ { Root = ParameterRoot 1; Path = [] } ]) ]
            |> Helpers.get

        match
            aggregateForgery
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations = forgedAggregateSource }
                            else
                                function') })
        with
        | Error _ -> ()
        | Ok _ -> failwith "forged aggregate source admitted"

        let terminatorMutation =
            Helpers.parse
                "module Main; union E { Bad } view struct TestView { i32 Value; } view struct Holder { TestView Item; } func Observe(Holder holder): i32 fails E { return holder.Item.Value; } func Identity(change Holder holder): TestView { let ignored = Observe(holder) catch { .Bad => 0, }; return holder.Item; } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let changeArgument (value: MirValue) =
            match value.Kind with
            | MirPass(index, Look, retires, disarm, nested) ->
                { value with
                    Kind = MirPass(index, Change, retires, disarm, nested) }
            | MirPass _ -> value
            | _ ->
                { value with
                    Kind = MirPass(0, Change, false, None, value) }

        let changeTerminator =
            function
            | MirInvoke(target, arguments, success, failure) ->
                MirInvoke(target, arguments |> List.map changeArgument, success, failure)
            | MirInvokeNoPanic(target, arguments, success) ->
                MirInvokeNoPanic(target, arguments |> List.map changeArgument, success)
            | MirInvokePanic(target, arguments, success, panic) ->
                MirInvokePanic(target, arguments |> List.map changeArgument, success, panic)
            | MirInvokeFailurePanic(target, arguments, success, failure, panic) ->
                MirInvokeFailurePanic(target, arguments |> List.map changeArgument, success, failure, panic)
            | terminator -> terminator

        let terminatorForgery =
            terminatorMutation
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                function'.ResultType <> builtins.I32
                                && function'.Parameters |> List.exists (fun parameter -> parameter.Mode = Change)
                            then
                                { function' with
                                    Blocks =
                                        function'.Blocks
                                        |> List.map (fun block ->
                                            { block with
                                                Terminator = block.Terminator |> Option.map changeTerminator }) }
                            elif function'.ResultType = builtins.I32 && function'.Parameters.Length = 1 then
                                { function' with
                                    Parameters =
                                        function'.Parameters
                                        |> List.map (fun parameter -> { parameter with Mode = Change }) }
                            else
                                function') })

        match terminatorForgery with
        | Error problem when problem.StartsWith("MIR062") -> ()
        | Error problem -> failwith $"wrong terminator-mutation firewall: {problem}"
        | Ok _ -> failwith "terminator-side Change mutation authenticated an exclusive return"

        forwarded.Replace(
            "let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let inferredCallForwarding =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Forward2(Cell source): TestView { return Forward1(source); } func Forward1(Cell source): TestView { return Borrow(source); } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let forwarded = Forward2(cell); Edit(change cell); return forwarded.Value; }"

        inferredCallForwarding |> assertConflict

        match
            inferredCallForwarding.Replace(
                "Edit(change cell); return forwarded.Value;",
                "let snapshot = forwarded.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred call forwarding rejected after last use: {problem}"

        let inferredMatch =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(TestView left, TestView right, bool first): TestView { let selected = match first { true => left, false => right, }; return selected; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; let right = Cell { Value: 1 }; let leftView = Borrow(left); let rightView = Borrow(right); let selected = Select(leftView, rightView, true); Edit(change left); return selected.Value; }"

        inferredMatch |> assertConflict

        match
            inferredMatch.Replace(
                "Edit(change left); return selected.Value;",
                "let snapshot = selected.Value; Edit(change left); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred match relation rejected after last use: {problem}"

        let inferredCatch =
            "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Maybe(TestView source): TestView fails E { if false { fail E.Bad; } return source; } func Recover(TestView success, TestView fallback): TestView { let recovered = Maybe(success) catch { .Bad => fallback, }; return recovered; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let fallback = Cell { Value: 1 }; let borrowed = Borrow(cell); let fallbackView = Borrow(fallback); let recovered = Recover(borrowed, fallbackView); Edit(change cell); return recovered.Value; }"

        inferredCatch |> assertConflict

        match
            inferredCatch.Replace(
                "Edit(change cell); return recovered.Value;",
                "let snapshot = recovered.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred catch relation rejected after last use: {problem}"

        for unwrap in
            [ "func Unwrap(TestView source): TestView { return match Wrap(source) { .Empty => source, .Item(item) => item, }; }"
              "func Unwrap(TestView source): TestView { let holder = Wrap(source); return match holder { .Empty => source, .Item(item) => item, }; }" ] do
            $"module Main; view struct TestView {{ i32 Value; }} union Holder {{ Empty, Item(TestView) }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} func Wrap(TestView source): Holder {{ return Holder.Item(source); }} {unwrap} func Edit(change Cell source) {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let unwrapped = Unwrap(Borrow(cell)); Edit(change cell); return unwrapped.Value; }}"
            |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(i32 left, i32 right, bool first): TestView { let selected = match first { true => left, false => right, }; return Lend(selected); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; let right = Cell { Value: 1 }; let selected = Select(left.Value, right.Value, true); Edit(change left); return selected.Value; }"
        |> assertConflict

        for source in
            [ "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(TestView source, bool first): TestView { return match first { true => source, false => panic, }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let selected = Select(Borrow(cell), true); Edit(change cell); return selected.Value; }"
              "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Recover(TestView fallback): TestView { return (fail E.Bad) catch { .Bad => fallback, }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let recovered = Recover(Borrow(cell)); Edit(change cell); return recovered.Value; }"
              "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(i32 source, bool first): TestView fails E { return Lend(match first { true => source, false => fail E.Bad, }); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let selected = Select(cell.Value, true) catch { .Bad => TestView { Value: 0 }, }; Edit(change cell); return selected.Value; }"
              "module Main; union E { Bad } view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Keep(bool ignored, TestView fallback): TestView { return fallback; } func Recover(TestView fallback): TestView { return Keep((fail E.Bad == true) catch { .Bad => false, }, fallback); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let recovered = Recover(Borrow(cell)); Edit(change cell); return recovered.Value; }" ] do
            source |> assertConflict

        for joined, alias in
            [ "view struct Pair { TestView Item; } func Select(Pair alias, TestView other, bool first): TestView { let joined = match first { true => alias, false => Pair { Item: other }, }; return joined.Item; }",
              "Pair { Item: Borrow(left) }"
              "union Pair { Item(TestView) } func Select(Pair alias, TestView other, bool first): TestView { let joined = match first { true => alias, false => Pair.Item(other), }; return match joined { .Item(item) => item, }; }",
              "Pair.Item(Borrow(left))" ] do
            let source =
                $"module Main; view struct TestView {{ i32 Value; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} {joined} func Edit(change Cell source) {{ source.Value = 42; }} export func Main(): i32 {{ var left = Cell {{ Value: 0 }}; var right = Cell {{ Value: 1 }}; let alias = {alias}; let selected = Select(alias, Borrow(right), true); Edit(change left); return selected.Value; }}"

            source |> assertConflict
            source.Replace("Edit(change left)", "Edit(change right)") |> assertConflict

        let projectedScalarJoin =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Item; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(Pair alias, i32 other, bool first): TestView { let joined = match first { true => alias, false => Pair { Item: alias.Item, Other: other }, }; return Lend(joined.Other); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let alias = Pair { Item: Borrow(left), Other: left.Value }; let selected = Select(alias, right.Value, true); Edit(change left); return selected.Value; }"

        projectedScalarJoin |> assertConflict

        projectedScalarJoin.Replace("Edit(change left)", "Edit(change right)")
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Pair { i32 Other; } struct Cell { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(Pair alias): TestView { return Lend(alias.Other); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let alias = Pair { Other: cell.Value }; let selected = Select(alias); Edit(change cell); return selected.Value; }"
        |> assertConflict

        let ownedScalarSnapshot =
            "module Main; view struct TestView { i32 Value; } struct Snapshot { i32 Other; } struct Cell { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(Snapshot snapshot): TestView { return Lend(snapshot.Other); } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let snapshot = Snapshot { Other: cell.Value }; let selected = Select(snapshot); Edit(change cell); return selected.Value; }"

        match ownedScalarSnapshot |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"owning scalar snapshot inherited its initializer loan: {problem}"

        let fatalGuard =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Select(TestView unreachable, TestView reachable, bool first): TestView { return match first { true if panic => unreachable, true => reachable, false => reachable, }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let leftView = Borrow(left); let rightView = Borrow(right); let selected = Select(leftView, rightView, true); Edit(change left); return selected.Value; }"

        match fatalGuard |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"fatal match guard invented a loan: {problem}"

        fatalGuard.Replace("Edit(change left)", "Edit(change right)") |> assertConflict

        let fatalPrefix =
            "module Main; union E { Bad } view struct TestView { i32 Value; } func Keep(i32 left, i32 right): TestView { return TestView { Value: 0 }; } func Dead(TestView fallback): TestView { return Keep(panic, fail E.Bad) catch { .Bad => fallback, }; } export func Main(): i32 { return 42; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Hir.value

        let dead = fatalPrefix.Bodies |> List.find (fun body -> body.Parameters.Length = 1)
        Assert.Empty(RelationDescriptor.relations dead.Relations)

        let scalarJoin =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } func Lend(i32 source): TestView [borrows(result, source)] { return TestView { Value: source }; } func Select(i32 left, i32 right, bool first): TestView { let selected = match first { true => left, false => right, }; return Lend(selected); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        for forged in
            [ [ Owned { Root = ResultRoot; Path = [] } ]
              [ SharedBorrow({ Root = ResultRoot; Path = [] }, [ { Root = ParameterRoot 0; Path = [] } ]) ] ] do
            match
                scalarJoin
                |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                    { mir with
                        Functions =
                            mir.Functions
                            |> List.map (fun function' ->
                                if function'.Parameters.Length = 3 then
                                    { function' with
                                        Relations = RelationDescriptor.create forged |> Helpers.get }
                                else
                                    function') })
            with
            | Error problem when problem.StartsWith("MIR062") -> ()
            | Error problem -> failwith $"wrong scalar-join summary firewall: {problem}"
            | Ok _ -> failwith "forged scalar-join summary admitted"

        let inferredGenericCall =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Identity[T](T value): T { return value; } func Through[T](T value): T { let forwarded = Identity[T](value); return forwarded; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Through[TestView](borrowed); Edit(change cell); return forwarded.Value; }"

        inferredGenericCall |> assertConflict

        match
            inferredGenericCall.Replace(
                "Edit(change cell); return forwarded.Value;",
                "let snapshot = forwarded.Value; Edit(change cell); return snapshot;"
            )
            |> lower
            |> Pipeline.instantiate
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred generic call rejected after last use: {problem}"

        let inferredGenericScc =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Rotate[T](T left, T right, bool recurse): T { if recurse { return Rotate[T](right, left, false); } return left; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var left = Cell { Value: 0 }; var right = Cell { Value: 1 }; let selected = Rotate[TestView](Borrow(left), Borrow(right), true); Edit(change left); return selected.Value; }"

        inferredGenericScc |> assertConflict

        inferredGenericScc.Replace("Edit(change left)", "Edit(change right)")
        |> assertConflict

        match
            inferredGenericScc.Replace(
                "Edit(change left); return selected.Value;",
                "let snapshot = selected.Value; Edit(change left); return snapshot;"
            )
            |> lower
            |> Pipeline.instantiate
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inferred generic SCC rejected after last use: {problem}"

        forwarded.Replace(
            "let forwarded = Forward(borrowed); let snapshot = forwarded.Value; Edit(change cell); return snapshot + cell.Value;",
            "let alias = borrowed; let forwarded = Forward(alias); Edit(change cell); return forwarded.Value;"
        )
        |> assertConflict

        let weakened =
            forwarded.Replace(
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)]",
                "func Forward(TestView source): TestView [pure, noalloc, no_panic, no_trap, backed_by(result, source)]"
            )
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins

        match weakened with
        | Error problem when problem.StartsWith("HIR053") -> ()
        | Error problem -> failwith $"wrong weakened-summary firewall: {problem}"
        | Ok _ -> failwith "weakened body relation summary reached MIR"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [backed_by(result, source), invalidated_by(result, next_change(source))] { return TestView { Value: source.Value }; } func Forward(TestView source): TestView [backed_by(result, source)] { return source; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let forwarded = Forward(borrowed); Edit(change cell); return forwarded.Value; }"
        |> assertConflict

        let downgraded =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(change Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Downgrade(TestView source): TestView [borrows(result, source)] { return source; } export func Main(): i32 { var cell = Cell { Value: 42 }; let exclusive = Borrow(change cell); let shared = Downgrade(exclusive); return shared.Value; }"

        match downgraded |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive downgrade rejected: {problem}"

        downgraded
            .Replace("let exclusive =", "var exclusive =")
            .Replace("export func Main", "func Touch(change TestView source) { return; } export func Main")
            .Replace("return shared.Value;", "Touch(change exclusive); return shared.Value;")
        |> assertConflict

        downgraded
            .Replace("export func Main", "func Edit(change Cell source) { source.Value = 0; } export func Main")
            .Replace("return shared.Value;", "Edit(change cell); return shared.Value;")
        |> assertConflict

        match
            downgraded
                .Replace("export func Main", "func Edit(change Cell source) { source.Value = 0; } export func Main")
                .Replace("return shared.Value;", "let value = shared.Value; Edit(change cell); return value;")
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive parent rejected after shared last use: {problem}"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source)] { return TestView { Value: source.Value }; } func Forward(Cell source): TestView [borrows(result, source.Value)] { return Borrow(source); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(Pair pair): TestView [borrows(result, pair)] { return pair.Borrowed; } func Escape(Cell source): TestView [borrows(result, source)] { let pair = Borrow(source); return Pick(pair); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(Pair pair): TestView [borrows(result, pair)] { return pair.Borrowed; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let picked = Pick(pair); Edit(change cell); return picked.Value; }"
        |> assertConflict

        let projectedForward =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Pick(Pair pair): TestView [borrows(result, pair.Borrowed)] { return pair.Borrowed; } export func Main(): i32 { let cell = Cell { Value: 42 }; let pair = Borrow(cell); let picked = Pick(pair); return picked.Value; }"

        projectedForward
        |> lower
        |> Pipeline.tryAdmitSemanticGenericUnchecked id
        |> Helpers.get
        |> ignore

        "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Ref(i32 value): TestView [borrows(result, value)] { return TestView { Value: value }; } func Escape(Cell source): TestView [borrows(result, source)] { let pair = Borrow(source); return Ref(pair.Other); } export func Main(): i32 { return 42; }"
        |> assertConflict

        let extractedView =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [borrows(result, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let inner = pair.Borrowed; Edit(change cell); return inner.Value; }"

        extractedView |> assertConflict

        match
            extractedView.Replace(
                "let inner = pair.Borrowed; Edit(change cell); return inner.Value;",
                "let snapshot = pair.Other; Edit(change cell); return snapshot + cell.Value;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"scalar aggregate projection rejected: {problem}"

        "module Main; view struct TestView[T] { T Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView[i32] [borrows(result, source)] { return TestView[i32] { Value: source.Value }; } func Escape(Cell source): i32 fails TestView[i32] [borrows(result, source)] { fail Borrow(source); } export func Main(): i32 { return 42; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Wrap(TestView value): Holder [pure, noalloc, no_panic, no_trap] { return Holder { Item: value }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let holder = Wrap(borrowed); Edit(change cell); return holder.Item.Value; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } union Holder { Empty, Item(TestView) } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Wrap(TestView value): Holder [pure, noalloc, no_panic, no_trap] { return Holder.Item(value); } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let holder = Wrap(borrowed); Edit(change cell); return match holder { .Empty => cell.Value, .Item(item) => item.Value + cell.Value, }; }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Observe(Holder holder, change Cell source): i32 [pure, noalloc, no_panic, no_trap] { source.Value = 1; return holder.Item.Value; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); return Observe(Holder { Item: borrowed }, change cell); }"
        |> assertConflict

        "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } struct Store { Holder Saved; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Save(Holder holder, change Store store): i32 [pure, noalloc, no_panic, no_trap] { store.Saved = holder; return 0; } export func Main(): i32 { let cell = Cell { Value: 0 }; var store = Store { Saved: Holder { Item: TestView { Value: 0 } } }; let borrowed = Borrow(cell); return Save(Holder { Item: borrowed }, change store); }"
        |> assertConflict

        for binding in [ "let"; "var" ] do
            $"module Main; view struct TestView {{ i32 Value; }} view struct Holder {{ TestView Item; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] {{ return TestView {{ Value: source.Value }}; }} func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] {{ source.Value = 42; }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {binding} holder = Holder {{ Item: borrowed }}; Edit(change cell); return holder.Item.Value; }}"
            |> assertConflict

        "module Main; view struct TestView { i32 Value; } struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } export func Main(): i32 { let cell = Cell { Value: 0 }; var holder = Holder { Item: TestView { Value: 0 } }; holder.Item = Borrow(cell); return holder.Item.Value; }"
        |> assertConflict

        let backingOnly =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, backed_by(result, source)] { return TestView { Value: source.Value }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Edit(change cell); return borrowed.Value + cell.Value; }"

        match backingOnly |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"backing-only mutation rejected: {problem}"

        backingOnly
            .Replace(
                "func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; }",
                "func Consume(take Cell source): i32 [pure, noalloc, no_panic, no_trap] { return source.Value; }"
            )
            .Replace(
                "Edit(change cell); return borrowed.Value + cell.Value;",
                "let consumed = Consume(take cell); return borrowed.Value + consumed;"
            )
        |> assertConflict

        let invalidatedByChange =
            backingOnly.Replace(
                "backed_by(result, source)",
                "backed_by(result, source), invalidated_by(result, next_change(source))"
            )

        invalidatedByChange |> assertConflict

        match
            invalidatedByChange.Replace(
                "Edit(change cell); return borrowed.Value + cell.Value;",
                "let snapshot = borrowed.Value; Edit(change cell); return snapshot + cell.Value;"
            )
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"next-change remained live after last use: {problem}"

        for event, operation, otherEvent, otherOperation in
            [ "reset", "Reset", "rewind", "Rewind"
              "rewind", "Rewind", "reset", "Reset"
              "release", "Release", "reset", "Reset" ] do
            let mode = if event = "release" then "take" else "change"
            let otherMode = if otherEvent = "release" then "take" else "change"

            let eventSource =
                $"module Main; view struct TestView {{ i32 Value; }} struct Cell {{ i32 Value; }} func Borrow(Cell source): TestView [invalidated_by(result, {event}(source))] {{ return TestView {{ Value: source.Value }}; }} func {operation}({mode} Cell source) [invalidated_by(source, {event}(source))] {{ }} export func Main(): i32 {{ var cell = Cell {{ Value: 0 }}; let borrowed = Borrow(cell); {operation}({mode} cell); return borrowed.Value; }}"

            eventSource |> assertConflict

            let afterLastUse =
                eventSource.Replace(
                    $"{operation}({mode} cell); return borrowed.Value;",
                    $"let snapshot = borrowed.Value; {operation}({mode} cell); return snapshot;"
                )
                |> lower
                |> Pipeline.tryAdmitSemanticGenericUnchecked id

            match afterLastUse with
            | Ok _ -> ()
            | Error problem -> failwith $"{event} remained live after last use: {problem}"

            let inverseEvent =
                eventSource
                    .Replace($"func {operation}", $"func {otherOperation}")
                    .Replace($"({mode} Cell source)", $"({otherMode} Cell source)")
                    .Replace($"{operation}({mode} cell)", $"{otherOperation}({otherMode} cell)")
                    .Replace(
                        $"invalidated_by(source, {event}(source))",
                        $"invalidated_by(source, {otherEvent}(source))"
                    )
                |> lower
                |> Pipeline.tryAdmitSemanticGenericUnchecked id

            match inverseEvent with
            | Ok _ -> ()
            | Error problem -> failwith $"{event} dependency confused with {otherEvent}: {problem}"

        let resetOnly =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Edit(change Cell source) { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Edit(change cell); return borrowed.Value; }"

        match resetOnly |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"reset dependency confused with ordinary Change: {problem}"

        let retainedRelease =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [retained_until(result, release(source))] { return TestView { Value: source.Value }; } func Release(take Cell source) [invalidated_by(source, release(source))] { } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Release(take cell); return borrowed.Value; }"

        retainedRelease |> assertConflict

        let generationReset =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [generation_bound(result, source)] { return TestView { Value: source.Value }; } func Reset(change Cell source) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); Reset(change cell); return borrowed.Value; }"

        generationReset |> assertConflict

        let resetAuthority =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset(change Cell source) [invalidated_by(source, reset(source))] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Reset(change cell); return snapshot; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let forgeResetEffect transform =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ParameterRoot _ }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    Relations = transform function'.Relations }
                            else
                                function') })

        match forgeResetEffect (fun _ -> RelationDescriptor.independent) with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong deleted-effect firewall: {problem}"
        | Ok _ -> failwith "deleted reset effect crossed MIR authority"

        match
            forgeResetEffect (fun relations ->
                RelationDescriptor.relations relations
                |> List.map (function
                    | InvalidatedBy(target, Reset source) -> InvalidatedBy(target, Rewind source)
                    | relation -> relation)
                |> RelationDescriptor.create
                |> Helpers.get)
        with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong retagged-effect firewall: {problem}"
        | Ok _ -> failwith "retagged reset effect crossed MIR authority"

        let forgeResetDependency transform =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ResultRoot }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    Relations = transform function'.Relations }
                            else
                                function') })

        match forgeResetDependency (fun _ -> RelationDescriptor.independent) with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong deleted-dependency firewall: {problem}"
        | Ok _ -> failwith "deleted reset dependency crossed MIR authority"

        match
            forgeResetDependency (fun relations ->
                RelationDescriptor.relations relations
                |> List.map (function
                    | InvalidatedBy(target, Reset source) -> InvalidatedBy(target, Rewind source)
                    | relation -> relation)
                |> RelationDescriptor.create
                |> Helpers.get)
        with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong retagged-dependency firewall: {problem}"
        | Ok _ -> failwith "retagged reset dependency crossed MIR authority"

        let renamedEffect =
            resetAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if
                                RelationDescriptor.relations function'.Relations
                                |> List.exists (function
                                    | InvalidatedBy({ Root = ParameterRoot _ }, Reset _) -> true
                                    | _ -> false)
                            then
                                { function' with
                                    FunctionId = FunctionId.create 999999 }
                            else
                                function') })

        match renamedEffect with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong renamed-effect firewall: {problem}"
        | Ok _ -> failwith "renamed reset effect crossed MIR identity authority"

        let unexportedReset =
            Helpers.parse
                "module Main; struct Cell { i32 Value; } func Reset(change Cell source) [invalidated_by(source, reset(source))] { } func Forward(change Cell source) { Reset(change source); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match unexportedReset with
        | Error problem when problem.StartsWith("MIR064") -> ()
        | Error problem -> failwith $"wrong unexported-event firewall: {problem}"
        | Ok _ -> failwith "unexported reset wrapper reached callers"

        let transferredRelease export =
            $"module Main; @move_only struct Cell {{ i32 Value; }} func Release(take Cell source) [invalidated_by(source, release(source))] {{ }} func Forward(take Cell source) {export} {{ let owned = source; Release(take owned); }} export func Main(): i32 {{ return 42; }}"
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match transferredRelease "" with
        | Error problem when problem.StartsWith("MIR064") -> ()
        | Error problem -> failwith $"wrong transferred-release firewall: {problem}"
        | Ok _ -> failwith "unexported transferred release reached callers"

        match transferredRelease "[invalidated_by(source, release(source))]" with
        | Ok _ -> ()
        | Error problem -> failwith $"exported transferred release was rejected: {problem}"

        match
            "module Main; @move_only struct Cell { i32 Value; } union Holder { Empty, Item(Cell) } func Release(take Cell source): i32 [invalidated_by(source, release(source))] { return 0; } func Forward(take Holder source): i32 [invalidated_by(source.Item.Item1, release(source.Item.Item1))] { return match source { .Empty => 0, .Item(item) => Release(take item), }; } export func Main(): i32 { return 42; }"
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"union-payload event export was rejected: {problem}"

        let familyAuthority =
            Helpers.parse
                "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [borrows(result, source), retained_until(result, release(source))] { return TestView { Value: source.Value }; } func Escape(Cell source, i32 ignored): TestView [borrows(result, source), retained_until(result, release(source))] { return Borrow(source); } export func Main(): i32 { return 42; }"
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins

        let familyForgery =
            familyAuthority
            |> Pipeline.tryAdmitSemanticGenericUnchecked (fun mir ->
                { mir with
                    Functions =
                        mir.Functions
                        |> List.map (fun function' ->
                            if function'.Parameters.Length = 2 then
                                { function' with
                                    Relations =
                                        RelationDescriptor.relations function'.Relations
                                        |> List.map (function
                                            | RetainedUntil(target, Release source) ->
                                                InvalidatedBy(target, Release source)
                                            | relation -> relation)
                                        |> RelationDescriptor.create
                                        |> Helpers.get }
                            else
                                function') })

        match familyForgery with
        | Error problem when problem.StartsWith("MIR063") -> ()
        | Error problem -> failwith $"wrong family-authority firewall: {problem}"
        | Ok _ -> failwith "retention provenance authenticated as invalidation"

        for nativeSource, liveSource in
            [ "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset[T](change T source) [invalidated_by(source, reset(source))] { } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Reset[Cell](change cell); return snapshot; }",
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Reset[T](change T source) [invalidated_by(source, reset(source))] { } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); Reset[Cell](change cell); return borrowed.Value; }"
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } interface Resettable { func Reset(change self) [invalidated_by(self, reset(self))]; } conform Cell to Resettable { func Reset(change self) [invalidated_by(self, reset(self))] { } } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Apply[T](change T source) [invalidated_by(source, reset(source))] requires T: Resettable { T.Reset(change source); } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); let snapshot = borrowed.Value; Apply[Cell](change cell); return snapshot; }",
              "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } interface Resettable { func Reset(change self) [invalidated_by(self, reset(self))]; } conform Cell to Resettable { func Reset(change self) [invalidated_by(self, reset(self))] { } } func Borrow(Cell source): TestView [invalidated_by(result, reset(source))] { return TestView { Value: source.Value }; } func Apply[T](change T source) [invalidated_by(source, reset(source))] requires T: Resettable { T.Reset(change source); } export func Main(): i32 { var cell = Cell { Value: 42 }; let borrowed = Borrow(cell); Apply[Cell](change cell); return borrowed.Value; }" ] do
            let nativeRoot = Helpers.tempSourcePackage nativeSource

            let nativeArtifact =
                Service.build (Path.Combine(nativeRoot, "buk.toml")) (Path.Combine(nativeRoot, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run nativeArtifact.ExecutablePath)

            match liveSource |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
            | Error problem when problem.StartsWith("MIR061") -> ()
            | Error problem -> failwith $"wrong resolved-event firewall: {problem}"
            | Ok _ -> failwith $"resolved reset event did not invalidate a live dependency: {liveSource}"

        "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Observe(TestView value, Cell owner): i32 [pure, noalloc, no_panic, no_trap, retained_until(value, release(owner))] { return value.Value; } export func Main(): i32 { let observed = Observe(TestView { Value: 42 }, Cell { Value: 0 }); return observed; }"
        |> assertConflict

        let exclusiveInvalidated =
            "module Main; view struct TestView { i32 Value; } struct Cell { i32 Value; } func Borrow(change Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source), invalidated_by(result, next_change(source))] { return TestView { Value: source.Value }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Value; }"

        match exclusiveInvalidated |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"exclusive invalidation rejected: {problem}"

        let projectedExclusiveInvalidated =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Item; i32 Other; } struct Cell { i32 Value; } func Borrow(change Cell source): Pair [pure, noalloc, no_panic, no_trap, borrows(result, source), invalidated_by(result.Item, next_change(source))] { return Pair { Item: TestView { Value: source.Value }, Other: 0 }; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Item.Value; }"

        match
            projectedExclusiveInvalidated
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"projected exclusive invalidation rejected: {problem}"

        let inverseProjectedInvalidated =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Item; i32 Other; } struct Cell { i32 Value; } func Borrow(change Cell source): Pair [pure, noalloc, no_panic, no_trap, borrows(result.Item, source), invalidated_by(result, next_change(source))] { return Pair { Item: TestView { Value: source.Value }, Other: 0 }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let borrowed = Borrow(change cell); return borrowed.Item.Value + borrowed.Other; }"

        match
            inverseProjectedInvalidated
            |> lower
            |> Pipeline.tryAdmitSemanticGenericUnchecked id
        with
        | Ok _ -> ()
        | Error problem -> failwith $"inverse projected invalidation rejected: {problem}"

        inverseProjectedInvalidated.Replace(
            "return borrowed.Item.Value + borrowed.Other;",
            "let item = borrowed.Item.Value; Edit(change cell); return item + borrowed.Other;"
        )
        |> assertConflict

        let disjointChange =
            "module Main; view struct TestView { i32 Value; } view struct Holder { TestView Item; } struct Cell { i32 Value; } func Borrow(Cell source): TestView [pure, noalloc, no_panic, no_trap, borrows(result, source)] { return TestView { Value: source.Value }; } func Observe(Holder holder, change Cell other): i32 [pure, noalloc, no_panic, no_trap] { other.Value = 42; return holder.Item.Value; } export func Main(): i32 { let cell = Cell { Value: 0 }; var other = Cell { Value: 0 }; let borrowed = Borrow(cell); let observed = Observe(Holder { Item: borrowed }, change other); return observed + borrowed.Value + other.Value; }"

        match disjointChange |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"disjoint Change rejected: {problem}"

        let projected =
            "module Main; view struct TestView { i32 Value; } view struct Pair { TestView Borrowed; i32 Other; } struct Cell { i32 Value; } func Borrow(Cell source): Pair [pure, noalloc, no_panic, no_trap, borrows(result.Borrowed, source)] { return Pair { Borrowed: TestView { Value: source.Value }, Other: 0 }; } func Edit(change Cell source) [pure, noalloc, no_panic, no_trap] { source.Value = 42; } export func Main(): i32 { var cell = Cell { Value: 0 }; let pair = Borrow(cell); let other = pair.Other; Edit(change cell); return other + cell.Value; }"

        match projected |> lower |> Pipeline.tryAdmitSemanticGenericUnchecked id with
        | Ok _ -> ()
        | Error problem -> failwith $"scalar projected backing rejected: {problem}"

        projected.Replace(
            "let other = pair.Other; Edit(change cell); return other + cell.Value;",
            "Edit(change cell); return pair.Borrowed.Value + cell.Value;"
        )
        |> assertConflict

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``associated independent relation crosses native compilation``() =
        let root =
            Helpers.tempSourcePackage
                "module Main; interface Iterator { relation ItemRelation = .Independent; func Next(change self): i32; } export func Main(): i32 { return 42; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``relation syntax recovery preserves following declarations``() =
        let missingSemicolon =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.Contains(missingSemicolon.Diagnostics, fun diagnostic -> diagnostic.Id = "SYN086")
        Assert.Single(missingSemicolon.Interfaces.Head.Methods) |> ignore
        Assert.Single(missingSemicolon.Functions) |> ignore

        let unmatched =
            Helpers.parse
                "module Main; interface Iterator { relation ItemRelation = .Independent( func Next(change self): i32; } export func Main(): i32 { return 42; }"

        Assert.NotEmpty unmatched.Diagnostics
        Assert.Single(unmatched.Functions) |> ignore

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``reservation conflicts with active exclusive and completion is authenticated``() =
        let root = place 1 []
        let exclusive = loan 1
        let change = loan 2

        let conflict =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = exclusive
                    Origin = origin 1
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ exclusive, point 1 ]
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = None
                    CompletedAt = None } ]
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(
            conflict.Errors,
            fun error ->
                match error with
                | ConflictingLoans(_, left, right) -> left = exclusive && right = change
                | _ -> false
        )

        let badCompletion =
            input
                [ 0; 1; 2 ]
                [ 0, 1 ]
                []
                []
                []
                [ { Loan = change
                    Place = root
                    ReservedAt = point 0
                    ActivatedAt = Some(point 1)
                    CompletedAt = Some(point 2) } ]
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(CompletionWithoutActivation change, badCompletion.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``dead uses and every backing source fail closed deterministically``() =
        let root = place 1 []
        let borrowed = loan 1

        let dead =
            input
                [ 0; 1; 2 ]
                [ 0, 1; 1, 2 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 2 ]
                [ borrowed, point 1 ]
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(DeadLoanUse(borrowed, point 2), dead.Errors)

        let first = BackingId.create 1
        let second = BackingId.create 2
        let region = RegionId.create 1
        let generation = GenerationId.create 1

        let solveMultiBacking placeBackings =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = first
                    Region = RegionId.create 2
                    Generation = generation }
                  { Backing = second
                    Region = region
                    Generation = generation } ]
                placeBackings
                [ { Region = region
                    Generation = generation
                    Point = point 1 } ]
            |> Relations.solve

        let multiBacking = solveMultiBacking [ root, first; root, second ]
        let reversedBacking = solveMultiBacking [ root, second; root, first ]
        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, second), multiBacking.Errors)
        Assert.Equal(multiBacking, reversedBacking)

        let duplicateFacts =
            [ { Backing = first
                Region = region
                Generation = generation }
              { Backing = first
                Region = RegionId.create 2
                Generation = generation } ]

        let solveDuplicate facts =
            input [ 0 ] [] [] [] [] [] [] facts [] [] |> Relations.solve

        let forward = solveDuplicate duplicateFacts
        let reverse = solveDuplicate (List.rev duplicateFacts)
        Assert.Contains(DuplicateBacking first, forward.Errors)
        Assert.Equal(forward, reverse)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``arena reset and rewind invalidate descendant generation backing``() =
        let root = place 1 []
        let borrowed = loan 1
        let parent = RegionId.create 1
        let child = RegionId.create 2
        let generation = GenerationId.create 1
        let childGeneration = GenerationId.create 2
        let backing = BackingId.create 1
        let parentBacking = BackingId.create 2
        let mark = MarkId.create 1

        let baseInput =
            input
                [ 0; 1 ]
                [ 0, 1 ]
                [ { Loan = borrowed
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 } ]
                [ borrowed, point 1 ]
                []
                []
                []
                [ { Backing = parentBacking
                    Region = parent
                    Generation = generation }
                  { Backing = backing
                    Region = child
                    Generation = childGeneration } ]
                [ root, backing ]
                []

        let reset =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                Invalidations =
                    [ { Region = parent
                        Generation = generation
                        Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, backing), reset.Errors)

        let rewind =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ parentBacking, mark ]
                Rewinds = [ { Mark = mark; Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidatedLiveBacking(point 1, borrowed, backing), rewind.Errors)

        let cycle =
            { baseInput with
                RegionChildren = [ child, parent; parent, child ] }
            |> Relations.solve

        Assert.Contains(CyclicRegion parent, cycle.Errors)
        Assert.Contains(CyclicRegion child, cycle.Errors)

        let forgedGeneration = GenerationId.create 99

        let stale =
            { baseInput with
                RegionChildren = [ child, parent ]
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ parentBacking, mark ]
                Invalidations =
                    [ { Region = parent
                        Generation = generation
                        Point = point 0 }
                      { Region = parent
                        Generation = forgedGeneration
                        Point = point 0 } ]
                Rewinds = [ { Mark = mark; Point = point 1 } ] }
            |> Relations.solve

        Assert.Contains(InvalidGeneration(parent, forgedGeneration), stale.Errors)
        Assert.Contains(InvalidMark mark, stale.Errors)

        let unrelated = RegionId.create 3
        let unrelatedBacking = BackingId.create 3

        let malformed =
            { baseInput with
                Backings =
                    { Backing = unrelatedBacking
                      Region = unrelated
                      Generation = generation }
                    :: baseInput.Backings
                Marks =
                    [ { Mark = mark
                        Region = parent
                        Generation = generation } ]
                BackingsAfterMarks = [ unrelatedBacking, mark ] }
            |> Relations.solve

        Assert.Contains(InvalidMark mark, malformed.Errors)

    [<Fact; Trait("Category", "BorrowCore")>]
    member _.``malformed relation identities fail closed``() =
        let root = place 1 []
        let duplicate = loan 1

        let solved =
            input
                [ 0; 1 ]
                []
                [ { Loan = duplicate
                    Origin = origin 1
                    Place = root
                    Kind = SharedLoan
                    Point = point 0 }
                  { Loan = duplicate
                    Origin = origin 2
                    Place = root
                    Kind = ExclusiveLoan
                    Point = point 0 } ]
                [ loan 9, point 1 ]
                []
                []
                []
                []
                []
                []
            |> Relations.solve

        Assert.Contains(DuplicateLoan duplicate, solved.Errors)
        Assert.Contains(UnknownLoan(loan 9), solved.Errors)

    [<Theory;
      InlineData("field", true);
      InlineData("receiver", true);
      InlineData("failure", true);
      InlineData("scalar", false);
      Trait("Category", "BorrowCore");
      Trait("Category", "Native")>]
    member _.``Writer bytes cannot survive the call in receiver storage``(shape: string, retain: bool) =
        let body =
            match shape with
            | "field" -> "self.Saved = bytes; return bytes.Count();"
            | "receiver" -> "self = Sink { Saved: bytes, Count: bytes.Count() }; return bytes.Count();"
            | "failure" -> "self.Saved = bytes; fail TestFault;"
            | _ -> "self.Count = bytes.Count(); return bytes.Count();"

        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let io =
            File
                .ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "IO.buk"))
                .Replace("module Std.IO;", "module Main;")

        let source =
            io
            + $"""
const TestLength: usize = 2;
const TestInitialCount: usize = 0;
const TestOriginalByte: u8 = 7;
const TestNewByte: u8 = 9;
const TestFault: i32 = 23;
const TestPassed: i32 = 42;
const TestFailed: i32 = 0;
view struct Sink {{ Span[u8] Saved; usize Count; }}
conform Sink to Writer {{
    type Error = i32;
    func Write(change self, Span[u8] bytes): usize fails i32 {{ {body} }}
}}
func Run(): i32 fails WriteAllError[i32] {{
    var kept: [u8; TestLength] = [TestOriginalByte; TestLength];
    var bytes: [u8; TestLength] = [TestOriginalByte; TestLength];
    var sink = Sink {{ Saved: kept.AsSpan(), Count: TestInitialCount }};
    WriteAll(change sink, bytes.AsSpan());
    bytes = [TestNewByte; TestLength];
    if sink.Saved.Count() == TestLength and sink.Count == TestLength {{ return TestPassed; }}
    return TestFailed;
}}
export func Main(): i32 {{ return Run() catch {{ _ => TestFailed, }}; }}
"""

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let result =
            hir |> Pipeline.lower builtins |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if retain then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "Writer retained its call-only source backing"
        else
            result |> Helpers.get
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(true); InlineData(false); Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span suffix retains backing until its last use``(conflict: bool) =
        let operation =
            if conflict then
                "bytes = [Replacement; Capacity]; let count = suffix.Count();"
            else
                "let count = suffix.Count(); bytes = [Replacement; Capacity];"

        let source =
            $"""module Main;
const Capacity: usize = 3;
const Start: usize = 1;
const Expected: usize = 2;
const Initial: u8 = 7;
const Replacement: u8 = 9;
const Passed: i32 = 42;
const Failed: i32 = 0;
export func Main(): i32 {{
    var bytes: [u8; Capacity] = [Initial; Capacity];
    let suffix = bytes.AsSpan().Suffix(Start);
    {operation}
    if count == Expected {{ return Passed; }}
    return Failed;
}}
"""

        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            source
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower
            |> Hir.verify builtins
            |> Helpers.get

        let result =
            hir |> Pipeline.lower builtins |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if conflict then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "suffix lost its backing loan before its last use"
        else
            result |> Helpers.get
            let root = Helpers.tempSourcePackage source

            let artifact =
                Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
                |> Helpers.get

            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "BorrowCore"); Trait("Category", "Native")>]
    member _.``Span suffix snapshots receiver before an argument replaces its descriptor``() =
        let source =
            """module Main;
const OriginalLength: usize = 3;
const EmptyLength: usize = 0;
const Start: usize = 1;
const ExpectedLength: usize = 2;
const Original: u8 = 7;
const Passed: i32 = 42;
const Failed: i32 = 0;
func Shorten(change Span[u8] receiver): usize {
    receiver = receiver.Prefix(EmptyLength);
    return Start;
}
export func Main(): i32 {
    let original: [u8; OriginalLength] = [Original; OriginalLength];
    var receiver = original.AsSpan();
    let suffix = receiver.Suffix(Shorten(change receiver));
    if suffix.Count() == ExpectedLength and receiver.Count() == EmptyLength { return Passed; }
    return Failed;
}
"""


        let root = Helpers.tempSourcePackage source

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData("index"); InlineData("result"); Trait("Category", "HIR")>]
    member _.``S03 suffix HIR rejects forged index and result identities``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let hir =
            "module Main; const Passed: i32 = 42; func Tail(Span[i32] bytes, usize start): Span[i32] { return bytes.Suffix(start); } export func Main(): i32 { return Passed; }"
            |> Helpers.parse
            |> Binding.bindModule context
            |> Result.bind (EntryPoint.validateExecutable builtins)
            |> Helpers.get
            |> Hir.lower

        Hir.verify builtins hir |> Helpers.get |> ignore
        let mutable changed = 0

        let rewrite (value: HirExpression) =
            match value.Kind with
            | HirBinary(left, HirSpanSuffix, right) ->
                changed <- changed + 1

                if mutation = "index" then
                    { value with
                        Kind =
                            HirBinary(
                                left,
                                HirSpanSuffix,
                                { right with
                                    Kind = HirBooleanConstant false
                                    Type = builtins.Bool }
                            ) }
                else
                    { value with Type = builtins.I32 }
            | _ -> value

        let statement =
            function
            | HirReturn(local, value, origin) -> HirReturn(local, rewrite value, origin)
            | value -> value

        let forged =
            { hir with
                Bodies =
                    hir.Bodies
                    |> List.map (fun body ->
                        { body with
                            Statements = List.map statement body.Statements }) }

        Assert.Equal(1, changed)
        Assert.True(Hir.verify builtins forged |> Result.isError)

    [<Theory; InlineData("index"); InlineData("result"); InlineData("unchecked"); Trait("Category", "MIR")>]
    member _.``S03 suffix MIR rejects forged checked identities and unchecked evaluation``(mutation: string) =
        let context = Helpers.semanticContext ()
        let builtins = Helpers.builtins context

        let ready =
            Helpers.codegenReadySource
                "module Main; const Passed: i32 = 42; func Tail(Span[i32] bytes, usize start): Span[i32] { return bytes.Suffix(start); } export func Main(): i32 { return Passed; }"

        let mutable changed = 0

        let rewrite =
            function
            | MirCheckedBinary(left, MirSpanSuffix, right, resultType, success, panic) ->
                changed <- changed + 1

                match mutation with
                | "index" ->
                    MirCheckedBinary(
                        left,
                        MirSpanSuffix,
                        { right with
                            Kind = MirBooleanConstant false
                            Type = builtins.Bool },
                        resultType,
                        success,
                        panic
                    )
                | "result" -> MirCheckedBinary(left, MirSpanSuffix, right, builtins.I32, success, panic)
                | _ ->
                    MirReturn
                        { Kind = MirBinary(left, MirSpanSuffix, right)
                          Type = resultType }
            | terminator -> terminator

        let block (value: MirBlock) =
            { value with
                Terminator = Option.map rewrite value.Terminator }

        let rewriteFunction (body: MirFunction) =
            { body with
                Blocks = List.map block body.Blocks }

        let result =
            Pipeline.tryAdmitCodegenReadyUnchecked
                (fun program ->
                    { program with
                        Functions = List.map rewriteFunction program.Functions })
                ready

        Assert.Equal(1, changed)
        Assert.True(Result.isError result)

    [<Theory;
      InlineData("Prefix", "self", false);
      InlineData("Suffix", "self", false);
      InlineData("Prefix", "self-alias", false);
      InlineData("Suffix", "self-alias", false);
      InlineData("Prefix", "foreign", true);
      InlineData("Suffix", "foreign", true);
      InlineData("Prefix", "local-empty", true);
      InlineData("Suffix", "local-empty", true);
      InlineData("Prefix", "foreign-snapshot", true);
      InlineData("Suffix", "foreign-snapshot", true);
      InlineData("Prefix", "mixed-branch", true);
      InlineData("Suffix", "mixed-branch", true);
      Trait("Category", "BorrowCore")>]
    member _.``Span partitions preserve incoming descriptor origin at Change writeback``
        (operation: string, shape: string, escapes: bool)
        =
        let body =
            match shape with
            | "self" -> $"receiver = receiver.{operation}(Partition);"
            | "self-alias" -> $"let own = receiver.{operation}(Partition); receiver = own;"
            | "foreign" -> $"receiver = foreign.{operation}(Partition);"
            | "local-empty" ->
                let boundary =
                    if operation = "Prefix" then
                        "EmptyLength"
                    else
                        "OriginalLength"

                $"let local: [u8; OriginalLength] = [LocalByte; OriginalLength]; receiver = local.AsSpan().{operation}({boundary});"
            | "foreign-snapshot" ->
                $"let original = receiver; var selected = foreign; let snapshot = selected.{operation}(Partition); selected = original; receiver = original; receiver = snapshot;"
            | "mixed-branch" ->
                $"var selected = receiver.{operation}(Partition); if chooseForeign {{ selected = foreign.{operation}(Partition); }} receiver = selected;"
            | _ -> invalidArg (nameof shape) shape

        let source =
            $"""module Main;
const OriginalLength: usize = 2;
const EmptyLength: usize = 0;
const Partition: usize = 1;
const ExpectedLength: usize = 1;
const OriginalByte: u8 = 7;
const ForeignByte: u8 = 255;
const LocalByte: u8 = 19;
const Passed: i32 = 42;
const Failed: i32 = 0;
func Narrow(change Span[u8] receiver, Span[u8] foreign, bool chooseForeign): usize {{
    {body}
    return receiver.Count();
}}
export func Main(): i32 {{
    let original: [u8; OriginalLength] = [OriginalByte; OriginalLength];
    let other: [u8; OriginalLength] = [ForeignByte; OriginalLength];
    var receiver = original.AsSpan();
    let count = Narrow(change receiver, other.AsSpan(), true);
    if count == ExpectedLength and receiver.Count() == ExpectedLength {{ return Passed; }}
    return Failed;
}}
"""

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let result =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        if escapes then
            match result with
            | Error problem -> Assert.Contains("MIR061", problem)
            | Ok _ -> failwith "partition writeback erased foreign or local backing origin"
        else
            result |> Helpers.get

    [<Theory; InlineData("direct"); InlineData("Prefix"); InlineData("Suffix"); Trait("Category", "BorrowCore")>]
    member _.``Writer failure payload cannot retain call only offered bytes``(shape: string) =
        let repository = Helpers.repositoryRoot AppContext.BaseDirectory

        let io =
            File
                .ReadAllText(Path.Combine(repository, "lib", "Std.IO", "src", "IO.buk"))
                .Replace("module Std.IO;", "module Main;")

        let saved =
            if shape = "direct" then
                "bytes"
            else
                $"bytes.{shape}(FailurePartition)"

        let source =
            io
            + $"""
const PayloadLength: usize = 2;
const PayloadByte: u8 = 255;
const FailurePartition: usize = 1;
const InitialCalls: usize = 0;
const CallStride: usize = 1;
const Passed: i32 = 42;
const Failed: i32 = 0;
view struct Fault {{ Span[u8] Saved; }}
struct Sink {{ usize Calls; }}
conform Sink to Writer {{
    type Error = Fault;
    func Write(change self, Span[u8] bytes): usize fails Fault {{
        self.Calls = self.Calls + CallStride;
        fail Fault {{ Saved: {saved} }};
    }}
}}
func Observe(Fault fault): i32 {{
    if fault.Saved.Count() == FailurePartition {{ return Passed; }}
    return Failed;
}}
func Recover(WriteAllError[Fault] error): i32 {{
    return match error {{ .Writer(fault) => Observe(fault), .NoProgress => Failed, }};
}}
func Run(change Sink sink, Span[u8] bytes): i32 fails WriteAllError[Fault] {{
    WriteAll(change sink, bytes);
    return Failed;
}}
export func Main(): i32 {{
    let bytes: [u8; PayloadLength] = [PayloadByte; PayloadLength];
    var sink = Sink {{ Calls: InitialCalls }};
    return Run(change sink, bytes.AsSpan()) catch {{ error => Recover(error), }};
}}
"""

        let bound = Helpers.bind source |> Helpers.get
        let builtins = Helpers.builtins bound.Module.Context

        let result =
            Hir.lower bound
            |> Hir.verify builtins
            |> Helpers.get
            |> Pipeline.lower builtins
            |> Pipeline.tryAdmitSemanticGenericUnchecked id

        match result with
        | Error problem -> Assert.Contains("MIR061", problem)
        | Ok _ -> failwith "Writer error envelope retained call-only offered backing"
