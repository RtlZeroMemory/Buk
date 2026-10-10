// What this file is:
// Native-domain executable Buk tests. `CheckedArithmeticNativeTests` is one xUnit collection in that domain.
// What it does:
// Builds, links and runs host programs plus published consumers.
// Why and how:
// Separate collections keep native work parallel without sharing artifact directories. Class-level Slice traits select product filters without replacing Category traits.
namespace Buk.Tests

open System.IO
open System.Text
open Buk.Base
open Buk.Compiler
open Buk.Mir
open Buk.Semantics
open Xunit

[<Trait("Slice", "native")>]
type CheckedArithmeticNativeTests() =
    let build source =
        let root = Helpers.tempSourcePackage source

        Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        |> Helpers.get

    // A build that also captures both LLVM texts from its one emission.
    let buildInspected source =
        let root = Helpers.tempSourcePackage source

        Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
        |> Helpers.get

    [<Fact; Trait("Category", "Native")>]
    member _.``concrete associated values retain distinct native selections``() =
        let artifact =
            build
                "module Main; interface Policy { const Value: i32; } struct Left {} struct Right {} conform Left to Policy { const Value: i32 = 20; } conform Right to Policy { const Value: i32 = 22; } export func Main(): i32 { return Left.Value + Right.Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData(false); InlineData(true)>]
    member _.``generic own capacity determines open fields and concrete extents``(named: bool) =
        let openExtent = if named then "Holder[T].Capacity" else "3"
        let concreteExtent = if named then "Holder[i32].Capacity" else "3"

        let artifact =
            build
                $"module Main; struct Holder[T] {{ const Capacity: usize = 3; Values: [T; {openExtent}]; }} export func Main(): i32 {{ let holder = Holder[i32] {{ Values: [14, 14, 14] }}; let values: [i32; {concreteExtent}] = holder.Values; return values[0] + values[1] + values[2]; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``named type extents execute through fields returns and generic arguments``() =
        let artifact =
            build
                "module Main; const Capacity: usize = 2 + 1; struct Holder { const Capacity: usize = 3; Values: [i32; Holder.Capacity]; } func Make(): [i32; Capacity] { return [14, 14, 14]; } func Accept[T](value: T): T requires T: Copy { return value; } func Sum(values: [i32; Capacity]): i32 { return values[0] + values[1] + values[2]; } export func Main(): i32 { let holder = Holder { Values: Make() }; let values = Accept[[i32; Capacity]](holder.Values); return Sum(values); }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic inherent constants retain one declaration value across applications``() =
        let source =
            "module Main; struct Owner[T] { const Value: i32 = Seed + 1; } const Seed = 20; export func Main(): i32 { return Owner[i32].Value + Owner[bool].Value; }"

        let program = Helpers.bind source |> Helpers.get

        let constant =
            Assert.Single(program.Module.Constants |> List.filter (fun value -> value.OwnerTypeId.IsSome))

        let template =
            program.Module.TypeTemplates
            |> List.find (fun value -> value.Definition.Name = "Owner")

        Assert.Equal(Some template.Definition.TypeId, constant.OwnerTypeId)
        Assert.Equal(BoundInt32Constant 21, constant.Value.Kind)
        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("struct Owner[T] { const Value = 42; }")>]
    [<InlineData("view struct Owner[T] { const Value = 42; }")>]
    [<InlineData("enum Owner[T] { First, const Value = 42; }")>]
    [<InlineData("union Owner[T] { First, const Value = 42; }")>]
    [<InlineData("opaque Owner[T]: i32 { const Value = 42; }")>]
    [<InlineData("struct Owner[T] { const Value = Other[T].Value + 1; } struct Other[T] { const Value = 41; }")>]
    member _.``generic inherent constants share nominal owner families and dependencies``(declarations: string) =
        let artifact =
            build $"module Main; {declarations} export func Main(): i32 {{ return Owner[bool].Value; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native"); Trait("Category", "Callable")>]
    member _.``generic inherent constants normalize aliases in symbolic bodies and empty captures``() =
        let source =
            "module Main; struct Owner[A,B] { const Value = Other[A].Value + 1; } struct Other[T] { const Value = 41; } type Alias[X] = Owner[bool,X]; type Concrete = Alias[i32]; func Read[T](marker: T): i32 { marker; const Value = Alias[T].Value; let work: scoped func(): i32 = [] || Value; return work(); } export func Main(): i32 { if Concrete.Value != 42 { return 1; } if Owner[B: i32,A: bool].Value != 42 { return 2; } return Read(true); }"

        let program = Helpers.bind source |> Helpers.get
        Assert.DoesNotContain(program.Module.ClosureAuthorityFacts, fun fact -> fact.Role = ClosureCapture)
        Assert.Equal(2, program.Module.Constants.Length)
        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic inherent constants preserve lexical type names in sibling declarations``() =
        let artifact =
            build
                "module Main; type T = i32; type Alias[T] = T; func Identity[T](value: T): T requires T: Copy { return value; } export func Main(): i32 { let value: Alias[bool] = true; if Identity(value) { return 42; } return 1; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic inherent constants retain constructor parameter kinds``() =
        let artifact =
            build
                "module Main; struct Container[T] { Item: T; } struct Family[F[_]] { const Value = 42; } export func Main(): i32 { return Family[Container[_]].Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData(false, false); InlineData(true, false); InlineData(false, true); InlineData(true, true)>]
    member _.``generic inherent constants preserve constrained static call siblings``
        (shadowed: bool, genericMethod: bool)
        =
        let moduleType = if shadowed then "struct T {}" else ""
        let parameters = if genericMethod then "[M]" else ""
        let arguments = if genericMethod then "[bool]" else ""

        let artifact =
            build
                $"module Main; {moduleType} interface Readable {{ func Read{parameters}(): i32; }} struct Answer {{}} conform Answer to Readable {{ func Read{parameters}(): i32 {{ return 42; }} }} func Get[T](): i32 requires T: Readable {{ return T.Read{arguments}(); }} export func Main(): i32 {{ return Get[Answer](); }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("false and Read[T](42)", "")>]
    [<InlineData("false and Read[T](true)", "SEM019")>]
    [<InlineData("false and Read[Missing](42)", "SEM010")>]
    member _.``generic inherent constants type skipped generic calls before evaluation``
        (expression: string, expected: string)
        =
        let source =
            $"module Main; func Read[T](value: i32): bool {{ return true; }} struct Owner[T] {{ const Value: bool = {expression}; }} export func Main(): i32 {{ if Owner[bool].Value {{ return 1; }} return 42; }}"

        match Helpers.bind source with
        | Ok program when expected = "" ->
            let constant = Assert.Single program.Module.Constants
            Assert.Equal(BoundBooleanConstant false, constant.Value.Kind)
            let artifact = build source
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | Error diagnostics when expected <> "" ->
            Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = expected)
        | other -> failwithf "generic constant skipped ordinary call typing: %A" other

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("let Owner = Holder { Value: 42 }; return Owner.Value;")>]
    [<InlineData("let Owner = [Holder { Value: 42 }]; return Owner[0].Value;")>]
    [<InlineData("const Owner = 42; return Owner;")>]
    member _.``generic inherent constants preserve runtime and local constant name precedence``(body: string) =
        let artifact =
            build
                $"module Main; struct Owner[T] {{ const Value = 17; }} struct Holder {{ Value: i32; }} export func Main(): i32 {{ {body} }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``constant repeat counts evaluate the element once including zero``() =
        let artifact =
            build
                "module Main; const Capacity: usize = 3; func Next(change count: i32): i32 { count = count + 1; return count; } export func Main(): i32 { var count = 0; const Empty: usize = Capacity - 3; let empty: [i32; 0] = [Next(change count); Empty]; if count != 1 { return 1; } let values: [i32; 3] = [Next(change count); Capacity]; if count != 2 { return 2; } if empty.Count() != 0 { return 3; } if values.Count() != 3 { return 4; } if values[0] != 2 { return 5; } if values[2] != 2 { return 6; } return 42; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Callable"); Trait("Category", "Native")>]
    member _.``constant repeat counts preserve closure scope and runtime parameter precedence``(shadowed: bool) =
        let contract, parameters, arguments =
            if shadowed then "usize", "Capacity", "3" else "", "", ""

        let source =
            $"module Main; export func Main(): i32 {{ const Capacity: usize = 3; let work: scoped func({contract}): i32 = [] |{parameters}| {{ let values = [42; Capacity]; return 42; }}; return work({arguments}); }}"

        match Helpers.bind source with
        | Error diagnostics when shadowed -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM322")
        | Ok program when not shadowed ->
            Assert.DoesNotContain(program.Module.ClosureAuthorityFacts, fun fact -> fact.Role = ClosureCapture)
            let artifact = build source
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)
        | other -> failwithf "repeat count changed closure name precedence: %A" other

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``inherent constants resolve their semantic owner through aliases``() =
        let artifact =
            build
                "module Main; const Seed = 21; struct Answer { const Value = Seed * 2; } struct Other { const Value = 17; } type Alias = Answer; export func Main(): i32 { if Other.Value != 17 { return 1; } return Alias.Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("struct Owner { const Value: i32 = 42; }")>]
    [<InlineData("view struct Owner { const Value: i32 = 42; }")>]
    [<InlineData("enum Owner { First, const Value: i32 = 42; }")>]
    [<InlineData("union Owner { First, const Value: i32 = 42; }")>]
    [<InlineData("opaque Owner: i32 { const Value: i32 = 42; }")>]
    [<InlineData("struct Owner { const Value = Other.Value + 1; } struct Other { const Value = 41; }")>]
    [<InlineData("const Value = Owner.Value; struct Owner { const Value = 42; }")>]
    member _.``inherent constants share nominal owner admission``(declaration: string) =
        let artifact =
            build $"module Main; {declaration} export func Main(): i32 {{ return Owner.Value; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``inherent constants retain runtime name precedence``() =
        let artifact =
            build
                "module Main; struct Owner { const Value = 17; } struct Holder { Value: i32; } export func Main(): i32 { let Owner = Holder { Value: 42 }; return Owner.Value; }"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``indexed receiver calls preserve runtime name precedence``(sameNamedType: bool) =
        let declaration =
            if sameNamedType then
                "struct Owner[T] { Value: T; }"
            else
                ""

        let artifact =
            build
                $"module Main; {declaration} struct Holder {{ Value: i32; func Read(self): i32 {{ return self.Value; }} }} export func Main(): i32 {{ let Owner = [Holder {{ Value: 42 }}; 1]; return Owner[0].Read(); }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``generic receiver calls preserve runtime name precedence``(explicitArguments: bool) =
        let call =
            if explicitArguments then
                "Owner.Read[i32](42)"
            else
                "Owner.Read(42)"

        let source =
            $"module Main; struct Owner {{ func Read[T](value: T): T requires T: Copy {{ return value; }} }} struct Holder {{ Value: i32; func Read[T](self, value: T): T requires T: Copy {{ return value; }} }} export func Main(): i32 {{ let Owner = Holder {{ Value: 1 }}; return {call}; }}"

        if explicitArguments then
            match Helpers.bind source with
            | Error diagnostics -> Assert.Contains(diagnostics, fun diagnostic -> diagnostic.Id = "SEM031")
            | Ok _ -> failwith "unsupported explicit value-call syntax selected a shadowed static member"
        else
            let artifact = build source
            Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    [<InlineData("const Answer = Answer + 41; return Answer;")>]
    [<InlineData("{ const Value = 1; } const Value = 42; return Value;")>]
    [<InlineData("if true { const Value = 1; } else { const Value = 2; } const Value = 42; return Value;")>]
    [<InlineData("var again = false; while again { const Value = 1; again = false; } const Value = 42; return Value;")>]
    [<InlineData("const Value = 42; let work: scoped func(): i32 = [] || Value; return work();")>]
    [<InlineData("let work: scoped func(): i32 = [] || { const Value = 41; return Value; }; let prior = work(); const Value = 42; return Value + prior - 41;")>]
    [<InlineData("const Value = 11; let work: scoped func(i32): i32 = [] |Value| Value; return work(42);")>]
    [<InlineData("const Value = 42; let work: scoped func(i32): i32 = [] |Value| Value; let result = work(1); return Value + result - 1;")>]
    [<InlineData("{ const Answer = 19; } return Answer * 42;")>]
    member _.``local constants respect blocks and closure scopes``(body: string) =
        let artifact =
            build $"module Main; const Answer = 1; export func Main(): i32 {{ {body} }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    // CALLABLE-ENV-DROP-001 retired SEM321's next-statement rule: a resource-owning closure
    // local is a `must_drop` callable bound by `use`, which an erased constant between the
    // binding and its exits must not disturb (the registration runs the environment cleanup
    // on the exits that do not invoke the action).
    [<Theory; Trait("Category", "Callable"); Trait("Category", "Cleanup"); Trait("Category", "Native")>]
    [<InlineData("return action();")>]
    [<InlineData("42; return action();")>]
    [<InlineData("return Answer;")>]
    member _.``erased constants preserve closure use registration``(suffix: string) =
        let source =
            $"module Main; type Work = scoped must_drop func take(): i32; @must_drop struct Resource {{ Value: i32; @cleanup func Close(take self) {{ return; }} }} func Consume(take resource: Resource): i32 {{ let value = resource.Value; resource.Close(); return value; }} export func Main(): i32 {{ use resource = Resource {{ Value: 42 }}; use action: Work = [take resource] || Consume(take resource); const Answer = 42; {suffix} }}"

        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore"); Trait("Category", "Native")>]
    member _.``local constant short circuit emits no runtime reads or calls``() =
        let source =
            "module Main; func Bump(change value: i32): bool { value = value + 1; return false; } export func Main(): i32 { let runtime = false; var value = 42; const No = false and runtime; const Yes = true or Bump(change value); if No or not Yes { return 0; } return value; }"

        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "SemanticCore")>]
    member _.``canonical mutable merge stays aligned after erased constants``() =
        let source =
            "module Main; export func Main(): i32 { const First = 1; First; const Answer = 42; var value = 0; if true { value = Answer; } else { value = 9; } return value; }"

        let root = Helpers.tempSourcePackage source

        let report =
            Service.semanticReport "check" (Path.Combine(root, "buk.toml")) |> Helpers.get

        let fix =
            Assert.Single(report.Fixes |> List.filter (fun value -> value.Id = "CAN005"))

        Assert.Equal("let value = match true { true => Answer, false => 9, };", fix.Replacement)

        let result =
            Service.applySemanticFix (Encoding.UTF8.GetBytes source) fix |> Helpers.get

        let rewritten = Encoding.UTF8.GetString result
        Assert.Contains("const Answer = 42; let value", rewritten)
        let artifact = build rewritten
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("i32")>]
    [<InlineData("i64")>]
    member _.``signed negation preserves operand width and values``(width: string) =
        let minimum =
            if width = "i64" then
                "9223372036854775808"
            else
                "2147483648"

        let maximum =
            if width = "i64" then
                "9223372036854775807"
            else
                "2147483647"

        let artifact =
            build
                $"module Main; func Negate(value: {width}): {width} {{ return -value; }} func Literal(): {width} {{ return -42; }} func Minimum(): {width} {{ return -{minimum}; }} export func Main(): i32 {{ let value: {width} = 42; if Negate(value) != Literal() {{ return 1; }} if Negate(Literal()) != value {{ return 2; }} let zero: {width} = 0; if Negate(zero) != zero {{ return 3; }} let maximum: {width} = {maximum}; if Minimum() + maximum != -1 {{ return 4; }} return 42; }}"

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("i32")>]
    [<InlineData("i64")>]
    member _.``signed negation observes Copy views``(width: string) =
        let root =
            Helpers.tempKernelSourcePackage
                $"module Main; func Negate(value: View[{width}]): {width} {{ return -value; }} func Run(in storage: Allocator): i32 fails AllocError {{ var value = try Box[{width}].Create(-42); if Negate(value.Get()) == 42 {{ return 42; }} return 1; }} export func Main(in storage: Allocator): i32 {{ return Run() catch {{ _ => 0, }}; }}"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let values = [Mark(change x), x + 1]; if values[0] != 42 { return 1; } if values[1] != 43 { return 2; }")>]
    [<InlineData("let values = [x, Mark(change x)]; if values[0] != 41 { return 1; } if values[1] != 42 { return 2; }")>]
    [<InlineData("let values = (Mark(change x), x + 1); if values.0 != 42 { return 1; } if values.1 != 43 { return 2; }")>]
    [<InlineData("let values = (x, Mark(change x)); if values.0 != 41 { return 1; } if values.1 != 42 { return 2; }")>]
    [<InlineData("let values = [Set(change x), x + 1]; if values[0] != 42 { return 1; } if values[1] != 43 { return 2; }")>]
    [<InlineData("let values = (Token { Value: Set(change x) }, x + 1); if values.0.Value != 42 { return 1; } if values.1 != 43 { return 2; }")>]
    [<InlineData("let values = (Token { Value: x }, Mark(change x)); if values.0.Value != 41 { return 1; } if values.1 != 42 { return 2; }")>]
    [<InlineData("if First(41, 42) != 41 { return 1; }")>]
    [<InlineData("if Borrow(Token { Value: 41 }) != 2 { return 1; }")>]
    [<InlineData("if FieldFirst(41, 42) != 41 { return 1; }")>]
    [<InlineData("let values = Pair { First: Mark(change x), Second: x + 1 }; if values.First != 42 { return 1; } if values.Second != 43 { return 2; }")>]
    [<InlineData("let values = Pair { First: x, Second: Mark(change x) }; if values.First != 41 { return 1; } if values.Second != 42 { return 2; }")>]
    [<InlineData("if Check(Mark(change x), x + 1, 42, 43) != 42 { return 3; }")>]
    [<InlineData("if Check(x, Mark(change x), 41, 42) != 42 { return 3; }")>]
    [<InlineData("if TakeFirst(x, Mark(change x)) != 42 { return 3; }")>]
    [<InlineData("if x + Mark(change x) != 83 { return 3; }")>]
    [<InlineData("if Mark(change x) - Mark(change x) - 1 != -2 { return 3; } if x != 43 { return 4; }")>]
    [<InlineData("if Generic(1) != 42 { return 3; } if Generic(true) != 42 { return 4; }")>]
    [<InlineData("let first = Mark(change x); let second = x + 1; if Check(first, second, 42, 43) != 42 { return 3; }")>]
    [<InlineData("let first = x; let second = Mark(change x); if Check(first, second, 41, 42) != 42 { return 3; }")>]
    member _.``expression operands preserve source order and snapshots``(body: string) =
        let artifact =
            build
                $"""module Main;
struct Pair {{ First: i32; Second: i32; }}
@move_only struct Token {{ Value: i32; }}
struct Holder[T] {{ Value: T; }}
func ReplaceField[T](change current: Holder[T], next: T): i32 requires T: Copy {{ current = Holder[T] {{ Value: next }}; return 1 + 1; }}
func FieldFirst[T](initial: T, next: T): T requires T: Copy
{{
    var current = Holder[T] {{ Value: initial }};
    return Select(current.Value, ReplaceField(change current, next));
}}
func Replace[T](change current: T, next: T): i32 requires T: Copy {{ current = next; return 1 + 1; }}
func Select[T](first: T, ignored: i32): T requires T: Copy {{ return first; }}
func Observe[T](first: T, second: i32): i32 {{ return second; }}
func Borrow[T](value: T): i32 {{ return Observe(value, 1 + 1); }}
func First[T](initial: T, next: T): T requires T: Copy
{{
    var current = initial;
    return Select(current, Replace(change current, next));
}}
func Mark(change x: i32): i32 {{ x = x + 1; return x; }}
func Set(change x: i32): i32 [noalloc, no_panic, no_trap] {{ x = 42; return x; }}
func TakeFirst(take first: i32, second: i32): i32
{{
    if first != 41 {{ return 1; }}
    if second != 42 {{ return 2; }}
    return 42;
}}
func Generic[T](unused: T): i32
{{
    var x = 41;
    let values = [x, Mark(change x)];
    if values[0] != 41 {{ return 1; }}
    if values[1] != 42 {{ return 2; }}
    return 42;
}}
func Check(first: i32, second: i32, expectedFirst: i32, expectedSecond: i32): i32
{{
    if first != expectedFirst {{ return 1; }}
    if second != expectedSecond {{ return 2; }}
    return 42;
}}
export func Main(): i32 {{ var x = 41; {body} return 42; }}
"""

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Theory; Trait("Category", "Native")>]
    [<InlineData(0)>]
    [<InlineData(1)>]
    member _.``Copy collection operands snapshot before later mutation``(collection: int) =
        let sources =
            [ "module Main; func Select(first: [i32; 1], ignored: i32): i32 { return first[0]; } func Mutate(change values: [i32; 1]): i32 { values = [42]; return 0 + 0; } export func Main(): i32 { var values = [41]; let first = Select(values, Mutate(change values)); if first != 41 { return 1; } if values[0] != 42 { return 2; } return 42; }"
              "module Main;  func Select(first: SmallList[i32, 1], ignored: i32): usize { return first.Count(); } func Mutate(change values: SmallList[i32, 1]): i32 { values.Add(42) catch { _ => {}, }; return 0 + 0; } export func Main(): i32 { var values = SmallList[i32, 1].Create(); let first = Select(values, Mutate(change values)); if first != 0 { return 1; } if values.Count() != 1 { return 2; } return 42; }" ]

        let root = Helpers.tempKernelSourcePackage sources[collection]

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``Copy intrinsic receivers precede their later operands``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; union Option[T] { None, Some(T) } func Index(change text: StringView): usize { text = \"B\"; return 0 + 0; } func Read(): Option[u8] { var text = \"A\"; return text.GetByteChecked(Index(change text)); } func CheckByte(byte: u8): i32 { if byte == 65 { return 42; } return 1; } export func Main(): i32 { return match Read() { .None => 0, .Some(byte) => CheckByte(byte), }; }"

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``List Add evaluates its payload before reservation``() =
        let root =
            Helpers.tempKernelSourcePackage
                "module Main; func Probe(values: List[i32]): i32 [noalloc, no_panic, no_trap] { if values.Capacity() == 0 { return 42; } return 1; } func Ignore(failure: Rejected[i32,AllocError]) { return; } func Run(in storage: Allocator): i32 fails AllocError { var values = try List[i32].Create(0); values.Add(Probe(values)) catch { failure => Ignore(failure), }; return match values.GetChecked(0) { .None => 0, .Some(value) => value, }; } export func Main(in storage: Allocator): i32 { return Run() catch { _ => 0, }; }"

        let artifact =
            Service.buildInspected (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

    [<Fact; Trait("Category", "Native")>]
    member _.``ordinary integer operators are checked across admitted widths``() =
        let source =
            "module Main; func Ops(left: i32, right: i32): i32 { let added = left + right; let restored = added - right; let multiplied = restored * 2; let divided = multiplied / 2; let remainder = divided % 5; if remainder != 2 { return 0; } return divided; } func I64(left: i64, right: i64): i64 { return left + right; } func U8(left: u8, right: u8): u8 { return left + right; } func U16(left: u16, right: u16): u16 { return left + right; } func U32(left: u32, right: u32): u32 { return left + right; } func USize(left: usize, right: usize): usize { return left + right; } export func Main(): i32 { if I64(20, 22) != 42 { return 0; } if U8(20, 22) != 42 { return 0; } if U16(20, 22) != 42 { return 0; } if U32(20, 22) != 42 { return 0; } if USize(20, 22) != 42 { return 0; } return Ops(42, 2); }"

        let artifact = buildInspected source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)

        for intrinsic in
            [ "llvm.sadd.with.overflow.i32"
              "llvm.sadd.with.overflow.i64"
              "llvm.uadd.with.overflow.i8"
              "llvm.uadd.with.overflow.i16"
              "llvm.uadd.with.overflow.i32"
              "llvm.uadd.with.overflow.i64"
              "llvm.ssub.with.overflow.i32"
              "llvm.smul.with.overflow.i32" ] do
            Assert.Contains(intrinsic, (artifact.LlvmText.Value |> Helpers.get))

        Assert.Contains("sdiv i32", (artifact.LlvmText.Value |> Helpers.get))
        Assert.Contains("srem i32", (artifact.LlvmText.Value |> Helpers.get))

    [<Theory; Trait("Category", "Native")>]
    [<InlineData("let value: i32 = 2147483647; let ignored = value + 1;")>]
    [<InlineData("let value: u8 = 255; let ignored = value + 1;")>]
    [<InlineData("let value: u16 = 0; let ignored = value - 1;")>]
    [<InlineData("let value: i64 = 3037000500; let ignored = value * value;")>]
    [<InlineData("let value: i32 = 1; let zero: i32 = 0; let ignored = value / zero;")>]
    [<InlineData("let value: u32 = 1; let zero: u32 = 0; let ignored = value / zero;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = minimum / -1;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = -minimum;")>]
    [<InlineData("let value: i32 = 1; let zero: i32 = 0; let ignored = value % zero;")>]
    [<InlineData("let minimum: i32 = -2147483647 - 1; let ignored = minimum % -1;")>]
    [<InlineData("let byte: u8 = 0; let ignored = [250 + 10, byte];")>]
    [<InlineData("let byte: u8 = 0; let ignored = [(250 + 10) - 10, byte];")>]
    member _.``exceptional arithmetic exits through controlled Panic``(operation: string) =
        let artifact =
            build $"module Main; export func Main(): i32 {{ {operation} return 0; }}"

        Assert.Equal(101, Helpers.run artifact.ExecutablePath)

    // The admitted integer set with its native range on the 64-bit targets, and the width
    // interval From treats as exact on every target (isize/usize: 32 to 64 bits).
    static member private Integers =
        [ "i8", 8, true
          "i16", 16, true
          "i32", 32, true
          "i64", 64, true
          "isize", 64, true
          "u8", 8, false
          "u16", 16, false
          "u32", 32, false
          "u64", 64, false
          "usize", 64, false ]

    static member SourceTypes =
        CheckedArithmeticNativeTests.Integers
        |> List.map (fun (name, _, _) -> [| box name |])

    // Every ordered pair from one source type, table driven: From pairs must return the
    // same value at the source bounds; TryFrom pairs must succeed exactly inside the target
    // range and fail with OutOfRange one step outside it, at both target bounds.
    [<Theory; Trait("Category", "Native"); Trait("Category", "NumericConversion")>]
    [<MemberData(nameof CheckedArithmeticNativeTests.SourceTypes)>]
    member _.``integer conversion matrix behaves at every boundary natively``(source: string) =
        let integers = CheckedArithmeticNativeTests.Integers

        let range (_, bits: int, signed) =
            if signed then
                -(bigint.Pow(2I, bits - 1)), bigint.Pow(2I, bits - 1) - 1I
            else
                0I, bigint.Pow(2I, bits) - 1I

        let portableBits (name, bits: int, _) =
            if name = "isize" || name = "usize" then
                32, 64
            else
                bits, bits

        let exact (sourceType: string * int * bool) (targetType: string * int * bool) =
            let _, _, sourceSigned = sourceType
            let _, _, targetSigned = targetType
            let sourceBits = snd (portableBits sourceType)
            let targetBits = fst (portableBits targetType)

            if sourceSigned then
                targetSigned && targetBits >= sourceBits
            else
                targetBits > sourceBits || (not targetSigned && targetBits >= sourceBits)

        let sourceType = integers |> List.find (fun (name, _, _) -> name = source)
        let sourceMinimum, sourceMaximum = range sourceType
        let checks = StringBuilder()
        let mutable index = 0

        for targetType in integers |> List.filter (fun candidate -> candidate <> sourceType) do
            let target, _, _ = targetType
            let targetMinimum, targetMaximum = range targetType

            let values =
                [ sourceMinimum
                  sourceMaximum
                  0I
                  targetMinimum - 1I
                  targetMinimum
                  targetMaximum
                  targetMaximum + 1I
                  // The first out-of-range value whose truncation is non-negative, so
                  // only the round-trip check can reject it.
                  (targetMaximum + 1I) * 2I ]
                |> List.filter (fun value -> value >= sourceMinimum && value <= sourceMaximum)
                |> List.distinct

            for value in values do
                index <- index + 1
                checks.AppendLine($"    let v{index}: {source} = {value};") |> ignore

                if exact sourceType targetType then
                    checks.AppendLine($"    if {target}.From(v{index}) != {value} {{ return {index}; }}")
                    |> ignore
                elif value >= targetMinimum && value <= targetMaximum then
                    let fallback = if value = 0I then 1I else 0I

                    checks.AppendLine(
                        $"    if ({target}.TryFrom(v{index}) catch {{ _ => {fallback}, }}) != {value} {{ return {index}; }}"
                    )
                    |> ignore
                else
                    checks.AppendLine(
                        $"    if not ((attempt {target}.TryFrom(v{index})) is .Err(.OutOfRange)) {{ return {index}; }}"
                    )
                    |> ignore

        Assert.InRange(index, 1, 250)

        let program =
            $"module Main;\nimport Std.Kernel.{{From, NumericConversionError, TryFrom}};\nexport func Main(): i32\n{{\n{checks}    return 0;\n}}\n"

        let root = Helpers.tempKernelSourcePackage program

        let artifact =
            Service.build (Path.Combine(root, "buk.toml")) (Path.Combine(root, "out"))
            |> Helpers.get

        Assert.Equal(0, Helpers.run artifact.ExecutablePath)

    [<Theory; InlineData(false); InlineData(true); Trait("Category", "Native"); Trait("Category", "SemanticCore")>]
    member _.``generic interface defaults select associated values under their declared constraint``(generic: bool) =
        let owner, selection =
            if generic then
                "struct Owner[T] {} conform[T] Owner[T] to Policy[T] requires T: Sized;", "Owner[Subject].Value"
            else
                "struct Owner {} conform Owner to Policy[Subject];", "Owner.Value"

        let source =
            $"module Main; interface Sized {{ const Capacity: usize; }} interface Policy[T] requires T: Sized {{ const Value: usize = T.Capacity; }} struct Subject {{}} conform Subject to Sized {{ const Capacity: usize = 42; }} {owner} export func Main(): i32 {{ if {selection} == 42 {{ return 42; }} return 0; }}"

        Helpers.bind source |> Helpers.get |> ignore
        let artifact = build source
        Assert.Equal(42, Helpers.run artifact.ExecutablePath)
