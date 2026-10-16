// What this file is:
// DiagnosticExplanations, the curated catalogue behind `bukc explain <code>` (DIAG-003 item 2).
// What it does:
// Holds, for the most frequent diagnostic codes of the test corpus, a short explanation, a
// program that reports the code and the repaired program, and renders one entry as text.
// Why and how:
// The catalogue is data: each entry's example and fix are compiled by
// DiagnosticExplanationTests (the example reports exactly its code, the fix builds), so the
// advice is executed rather than asserted. A code is recognised by its shape (three capital
// letters and three digits), which no `explain` subject (lowercase words) can take.
namespace Buk.Compiler

open System

module internal DiagnosticExplanations =
    type Entry =
        {
            Code: string
            Title: string
            Explanation: string list
            /// A program that reports this code (one file, `src/main.buk`).
            Example: string
            /// The same program repaired; it builds.
            Fix: string
            /// Std packages the example and the fix depend on (test fixtures read it).
            Dependencies: string list
            /// A second member file both programs share: its path under the package root, then its text.
            Member: (string * string) option
        }

    let private entry code title explanation example fix =
        { Code = code
          Title = title
          Explanation = explanation
          Example = example
          Fix = fix
          Dependencies = []
          Member = None }

    let private needs dependencies (value: Entry) = { value with Dependencies = dependencies }

    let private beside path text (value: Entry) = { value with Member = Some(path, text) }

    /// The covered codes, in descending corpus frequency (the top 30 of `tests/corpus` when the
    /// catalogue was written, SEM202 and SEM349 among them).
    let entries =
        [ entry
              "SEM202"
              "a place is changed, moved or ended while a borrow of it is still live"
              [ "A view, span or other borrowed value keeps the place it borrows from under a loan until its last use."
                "Writing, moving or ending that place while the loan is live would leave the borrowed value pointing at changed or freed storage."
                "The diagnostic is located at the conflicting operation; its notes name the borrow and the later use that keeps it live." ]
              "module Main;\nexport func Main(): i32\n{\n    var values = [1, 2, 3];\n    let view = values.AsSpan();\n    values[0] = 42;\n    return view[0];\n}\n"
              "module Main;\nexport func Main(): i32\n{\n    var values = [1, 2, 3];\n    let view = values.AsSpan();\n    let first = view[0];\n    values[0] = 42;\n    return values[0] + first - 1;\n}\n"
          entry
              "SEM351"
              "a borrowed value escapes past what it borrows from"
              [ "A borrowed value may not be returned, stored or failed with beyond the lifetime of the place it borrows from, unless a stated or inferred relation lets the caller keep that place alive."
                "Return or store an owned value instead, or borrow from an input the caller owns." ]
              "module Main;\nfunc Escape(): Span[u8]\n{\n    let values: [u8; 4] = [0; 4];\n    let action: scoped func(): Span[u8] = [values] || values.AsSpan();\n    return action();\n}\nexport func Main(): i32 { return i32.Truncate(Escape().Count()); }\n"
              "module Main;\nfunc Count(): usize\n{\n    let values: [u8; 4] = [0; 4];\n    return values.AsSpan().Count();\n}\nexport func Main(): i32 { return i32.Truncate(Count()) + 38; }\n"
          entry
              "SEM207"
              "ownership is moved out of a place that does not own it"
              [ "Only an owner can give its value away: a Look input, a borrowed value or a field borrowed by a pattern has no ownership to transfer."
                "Take the input (`take` parameter) when the function must keep or move it." ]
              "module Main;\nstruct Holder { V: OwnedArray[i32]; }\nfunc Set(change holder: Holder, incoming: OwnedArray[i32]) { holder.V = take incoming; }\nexport func Main(): i32 { return 42; }\n"
              "module Main;\nstruct Holder { V: OwnedArray[i32]; }\nfunc Set(change holder: Holder, take incoming: OwnedArray[i32]) { holder.V = take incoming; }\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM125"
              "the arguments of one call use the same place with conflicting authority"
              [ "Within one call, an argument that changes, moves or exclusively borrows a place excludes every other argument that uses an overlapping place."
                "Pass disjoint places, or end the conflicting borrow in an earlier statement." ]
              "module Main;\nfunc Set(change left: i32, change right: i32) { left = right; }\nexport func Main(): i32 { var values = [0, 42]; Set(change values[0], change values[0]); return values[0]; }\n"
              "module Main;\nfunc Set(change left: i32, change right: i32) { left = right; }\nexport func Main(): i32 { var values = [0, 42]; Set(change values[0], change values[1]); return values[0]; }\n"
          entry
              "SEM117"
              "a name is used after it was retired, or is unknown"
              [ "A binding passed with `take` (or otherwise moved) is retired: later code cannot read it."
                "The same code reports a name that is not declared in scope."
                "Read what you need before the move, or move a copy." ]
              "module Main;\nfunc Bad(slot: MutView[u8]): u8 { let value: u8 = 42; slot.Set(take value); return value; }\nexport func Main(): i32 { return 42; }\n"
              "module Main;\nfunc Good(slot: MutView[u8]): u8 { let value: u8 = 42; let kept = value; slot.Set(take value); return kept; }\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM006"
              "a literal is not a value of its type"
              [ "An integer literal outside its type's range, or a float literal that rounds to infinity at its type, is rejected at the literal."
                "Use a value the type can hold, or a wider type." ]
              "module Main;\nexport func Main(): i32\n{\n    let value: i16 = 32768;\n    return 42;\n}\n"
              "module Main;\nexport func Main(): i32\n{\n    let value: i32 = 32768;\n    return value - 32726;\n}\n"
          entry
              "SEM095"
              "a type argument does not satisfy a bound"
              [ "A generic function or type states requirements (`requires T: Interface`); the type a call chooses must meet each of them."
                "Add the missing conformance, or call with a type that has it." ]
              "module Main;\ninterface Measured\n{\n    func Measure(value: Self): i32;\n}\nstruct Parcel\n{\n    Size: i32;\n}\nfunc Total[T](first: T, second: T): i32 requires T: Measured\n{\n    return T.Measure(first) + T.Measure(second);\n}\nexport func Main(): i32 { return Total(Parcel { Size: 20 }, Parcel { Size: 22 }); }\n"
              "module Main;\ninterface Measured\n{\n    func Measure(value: Self): i32;\n}\nstruct Parcel\n{\n    Size: i32;\n}\nconform Parcel to Measured\n{\n    func Measure(value: Parcel): i32 { return value.Size; }\n}\nfunc Total[T](first: T, second: T): i32 requires T: Measured\n{\n    return T.Measure(first) + T.Measure(second);\n}\nexport func Main(): i32 { return Total(Parcel { Size: 20 }, Parcel { Size: 22 }); }\n"
          entry
              "SEM329"
              "storage allocated in a scratch region outlives the region"
              [ "A `scratch` block's allocator lives until the block ends; nothing allocated in it may leave the block, and an owner outside it may not still hold such storage when the block exits."
                "Allocate what must outlive the block in the caller's storage." ]
              "module Main;\nconst ScratchBytes: usize = 64;\nfunc Make(): Box[u32]\n{\n    scratch ScratchBytes as temp\n    {\n        let boxed = Box[u32].Create(2, in: temp) catch { _ => panic, };\n        return boxed;\n    }\n}\nexport func Main(): i32 { let kept = Make(); return 42; }\n"
              "module Main;\nfunc Make(in storage: Allocator): Box[u32]\n{\n    let boxed = Box[u32].Create(2, in: storage) catch { _ => panic, };\n    return boxed;\n}\nexport func Main(in storage: Allocator): i32 { let kept = Make(); return 42; }\n"
          entry
              "SEM174"
              "a Take owner has no verified disposition on a failure path"
              [ "A fallible function that takes an owner must return, transfer, discharge or commit it on every path, failure paths included."
                "A failure that leaves the owner behind would lose it; for a value that is only copied, state `requires T: Copy`." ]
              "module Main;\nunion Bad { Value }\nfunc Keep[T](take x: T, ok: bool): T fails Bad\n{\n    if not ok { fail .Value; }\n    return x;\n}\nexport func Main(): i32\n{\n    return Keep(42, true) catch { _ => 0, };\n}\n"
              "module Main;\nunion Bad { Value }\nfunc Keep[T](take x: T, ok: bool): T fails Bad requires T: Copy\n{\n    if not ok { fail .Value; }\n    return x;\n}\nexport func Main(): i32\n{\n    return Keep(42, true) catch { _ => 0, };\n}\n"
          entry
              "SEM170"
              "a MustDrop value is not disposed of exactly once"
              [ "A `@must_drop` value has a cleanup that must run: bind it with `use` (or transfer it) so its cleanup has one owner on every path."
                "Destructuring or matching a MustDrop temporary would bypass its exact cleanup." ]
              "module Main;\n@must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } }\nfunc Plain(): Cell { return Cell { Value: 42 }; }\nexport func Main(): i32 { return match Plain() { Cell { Value: v } => v, }; }\n"
              "module Main;\n@must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } }\nfunc Plain(): Cell { return Cell { Value: 42 }; }\nexport func Main(): i32 { use cell = Plain(); return cell.Value; }\n"
          entry
              "SEM166"
              "a MustDrop temporary is observed before it is bound"
              [ "A call that returns a `@must_drop` value must have its result bound with `use` (or transferred) before any part of it is read."
                "Bind the result, then read it." ]
              "module Main;\n@must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } }\nfunc Plain(): Cell { return Cell { Value: 42 }; }\nexport func Main(): i32 { return Plain().Value; }\n"
              "module Main;\n@must_drop struct Cell { Value: i32; @cleanup func Close(take self) { return; } }\nfunc Plain(): Cell { return Cell { Value: 42 }; }\nexport func Main(): i32 { use cell = Plain(); return cell.Value; }\n"
          entry
              "SEM150"
              "recursive storage carries a cleanup obligation"
              [ "A type that owns storage of itself (a tree, a list of nodes) is reclaimed recursively, so every part of it must be obligation-free."
                "Keep claims and MustDrop values out of the recursive type." ]
              "module Main;\nstruct Node { Label: Shared[i32]; Kids: List[Node]; }\nexport func Main(): i32 { return 42; }\n"
              "module Main;\nstruct Node { Label: i32; Kids: List[Node]; }\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM124"
              "a value is taken out of a place that cannot give it up"
              [ "An element of a span or an indexed element cannot be taken out of its owner: the owner would be left with a hole."
                "Read a Copy part of it, or take the whole owner." ]
              "module Main;\n@move_only struct Cell { Value: i32; }\nfunc Consume(take cell: Cell) { return; }\nfunc Bad(values: Span[Cell]) { Consume(take values[0]); }\nexport func Main(): i32 { return 42; }\n"
              "module Main;\n@move_only struct Cell { Value: i32; }\nfunc Read(values: Span[Cell]): i32 { return values[0].Value; }\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM019"
              "an argument has the wrong type"
              [ "Each argument must have its parameter's type; with inferred type arguments, the first argument that fixes a type parameter anchors it."
                "Pass a value of the expected type." ]
              "module Main;\nfunc Pick[T](values: [T; 3], seed: T): T requires T: Copy { return seed; }\nexport func Main(): i32\n{\n    let data: [i64; 2] = [1, 2];\n    let selected = Pick(data, 40);\n    return 42;\n}\n"
              "module Main;\nfunc Pick[T](values: [T; 3], seed: T): T requires T: Copy { return seed; }\nexport func Main(): i32\n{\n    let data: [i64; 3] = [1, 2, 3];\n    let selected = Pick(data, 40);\n    return 42;\n}\n"
          entry
              "SEM356"
              "a conformance member does not refine its interface method's contract"
              [ "An implementation may borrow, back, retain and access no more than its interface method states."
                "Return from the stated source, or state the wider relation on the interface method." ]
              "module Main;\ninterface Tailed { func Tail(self, other: Buffer): Span[u8] [relation result = .SharedFrom(self)]; }\nstruct Buffer { Bytes: [u8; 8]; }\nconform Buffer to Tailed\n{\n    func Tail(self, other: Buffer): Span[u8] { return other.Bytes.AsSpan(); }\n}\nexport func Main(): i32 { return 42; }\n"
              "module Main;\ninterface Tailed { func Tail(self, other: Buffer): Span[u8] [relation result = .SharedFrom(self)]; }\nstruct Buffer { Bytes: [u8; 8]; }\nconform Buffer to Tailed\n{\n    func Tail(self, other: Buffer): Span[u8] { return self.Bytes.AsSpan(); }\n}\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM418"
              "a closure environment carries a cleanup obligation the callable type cannot hold"
              [ "An unmarked callable's environment must be obligation-free, because it is reclaimed as plain storage wherever its holder dies."
                "A closure that takes a MustDrop value needs a `must_drop` callable type." ]
              "module Main;\n@must_drop struct Resource { Marker: i32; @cleanup func Close(take self) { return; } }\nfunc Release(take r: Resource): i32 { let marker = r.Marker; r.Close(); return marker; }\nfunc Keep(func take work(): i32): i32 { return 0; }\nexport func Main(): i32\n{\n    use r = Resource { Marker: 42 };\n    return Keep([take r] || Release(take r));\n}\n"
              "module Main;\n@must_drop struct Resource { Marker: i32; @cleanup func Close(take self) { return; } }\nfunc Release(take r: Resource): i32 { let marker = r.Marker; r.Close(); return marker; }\nfunc Keep(must_drop func take work(): i32): i32 { return work(); }\nexport func Main(): i32\n{\n    use r = Resource { Marker: 42 };\n    return Keep([take r] || Release(take r));\n}\n"
          entry
              "SEM168"
              "a cleanup or defer action may fail, allocate, panic or trap"
              [ "Cleanup runs on every exit, failure and Panic paths included, so a `defer` block or `@cleanup` body must be infallible, noalloc, no_panic and no_trap."
                "Do the fallible work before the scope ends." ]
              "module Main;\nexport func Main(): i32 { defer { panic; } return 42; }\n"
              "module Main;\nexport func Main(): i32 { var count = 41; defer { count = count + 1; } return 42; }\n"
          (entry
                "SEM363"
                "a declaration is not visible here"
                [ "Declarations are module-private unless `internal` (package-wide) or `export`; an `internal` declaration of another module must still be imported."
                  "Import it, or widen its visibility." ]
                "module Main;\nexport func Main(): i32\n{\n    return Visible();\n}\n"
                "module Main;\nimport Parts.Helper.{Visible};\nexport func Main(): i32\n{\n    return Visible();\n}\n"
           |> beside
               "src/helper.buk"
               "module Parts.Helper;\nfunc Hidden(): i32\n{\n    return 20;\n}\ninternal func Visible(): i32\n{\n    return 22;\n}\n")
          entry
              "SEM123"
              "a loop body retires a binding the next iteration still needs"
              [ "A loop body runs again: moving an outer binding inside it would leave the next iteration without it."
                "Move it after the loop, restore it before the iteration ends, or move a copy." ]
              "module Main;\nstruct Crate[T] { B: i32; V: T; }\nfunc Repeat[T](take value: T): i32\n{\n    var count = 0;\n    while count < 2 { let crate = Crate { B: count, V: value }; count += 1; }\n    return count;\n}\nexport func Main(): i32 { return Repeat(true) + 40; }\n"
              "module Main;\nstruct Crate[T] { B: i32; V: T; }\nfunc Repeat[T](take value: T): i32\n{\n    var count = 0;\n    while count < 2 { count += 1; }\n    let crate = Crate { B: count, V: value };\n    return crate.B;\n}\nexport func Main(): i32 { return Repeat(true) + 40; }\n"
          entry
              "SEM062"
              "a match arm or pattern alternative can never be reached"
              [ "Every value an arm would match is already matched by an earlier arm."
                "Remove the arm, or reorder the arms so that the more specific one comes first." ]
              "module Main;\nexport func Main(): i32 { return match true { true => 42, false | true => 0, }; }\n"
              "module Main;\nexport func Main(): i32 { return match true { true => 42, false => 0, }; }\n"
          entry
              "SEM203"
              "an assignment would discard an old value whose cleanup is not proven"
              [ "Overwriting a place drops its old value; when that value may carry a cleanup obligation (an unbounded generic, a MustDrop payload), the drop cannot be proven."
                "Return the old value with a replacing method, or prove the place empty first." ]
              "module Main;\nfunc Write[T](span: MutableSpan[T], take value: T)\n{\n    span[0] = value;\n}\nexport func Main(): i32 { return 42; }\n"
              "module Main;\nfunc Write[T](span: MutableSpan[T], take value: T) requires T: Copy\n{\n    span[0] = value;\n}\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM201"
              "a relation or access summary names something it cannot describe"
              [ "A borrowed result can only come from a source that lends (not a Copy scalar passed by value or a `take` parameter), and a body may access only what its stated `[access ...]` summary permits."
                "Name a source that can back the result, or widen the summary." ]
              "module Main;\ninterface Tailed\n{\n    func Tail(self, value: i32): Span[u8] [relation result = .SharedFrom(value)];\n}\nexport func Main(): i32 { return 42; }\n"
              "module Main;\ninterface Tailed\n{\n    func Tail(self, value: i32): Span[u8] [relation result = .SharedFrom(self)];\n}\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM118"
              "a `take` marker or with-update does not match the value"
              [ "`take` marks a move of an owner; a Copy value is copied and takes no marker. A with-update cannot replace a field whose old value needs an explicit disposition."
                "Drop the marker for a Copy value, or destructure the owner with a match." ]
              "module Main;\nexport func Main(): i32\n{\n    var a: i32 = 1;\n    var b: i32 = 42;\n    a = take b;\n    return a;\n}\n"
              "module Main;\nexport func Main(): i32\n{\n    var a: i32 = 1;\n    var b: i32 = 42;\n    a = b;\n    return a;\n}\n"
          entry
              "SEM354"
              "a borrowed result outlives the temporary it borrows from"
              [ "A computed value that is not stored in a local (a call result used as a receiver) lives only until its statement ends; a view of it cannot be used afterwards."
                "Bind the value to a local first, then borrow from that local." ]
              "module Main;\nstruct Buffer { Bytes: [u8; 4]; func Tail(self): Span[u8] { return self.Bytes.AsSpan(); } }\nfunc Make(): Buffer { return Buffer { Bytes: [7; 4] }; }\nexport func Main(): i32 { let tail = Make().Tail(); return i32.Truncate(tail.Count()) + 38; }\n"
              "module Main;\nstruct Buffer { Bytes: [u8; 4]; func Tail(self): Span[u8] { return self.Bytes.AsSpan(); } }\nfunc Make(): Buffer { return Buffer { Bytes: [7; 4] }; }\nexport func Main(): i32 { let buffer = Make(); let tail = buffer.Tail(); return i32.Truncate(tail.Count()) + 38; }\n"
          entry
              "SYN203"
              "a pattern or interpolation is malformed"
              [ "A `let` binding pattern is a name or a tuple of names; literals and other patterns belong in `match` or `is`."
                "The same code reports an interpolation hole without its closing `}`." ]
              "module Main;\nexport func Main(): i32\n{\n    let 5 = 5;\n    return 42;\n}\n"
              "module Main;\nexport func Main(): i32\n{\n    let five = 5;\n    return five + 37;\n}\n"
          (entry
                "SEM349"
                "a value stays live across an `await` that it cannot cross"
                [ "Across a suspension the function's frame may resume later or on another thread: a value whose type must not be held while suspended (a lock guard), a borrow without a backing that stays valid, or a context-bound value cannot stay live there."
                  "Release the value before the await, or acquire it after." ]
                "module Main;\nimport Std.Runtime.{Operation};\nimport Std.Sync.{MutexGuard};\nstruct Cell\n{\n    Value: i32;\n}\nfunc Cross(take guard: MutexGuard[Cell], take operation: Operation[i32]): i32\n{\n    let marker = await operation.Await();\n    guard.Release();\n    return 42 + marker;\n}\nexport func Main(): i32\n{\n    return 42;\n}\n"
                "module Main;\nimport Std.Runtime.{Operation};\nimport Std.Sync.{MutexGuard};\nstruct Cell\n{\n    Value: i32;\n}\nfunc Cross(take guard: MutexGuard[Cell], take operation: Operation[i32]): i32\n{\n    guard.Release();\n    let marker = await operation.Await();\n    return 42 + marker;\n}\nexport func Main(): i32\n{\n    return 42;\n}\n"
           |> needs [ "Std.Kernel"; "Std.Runtime"; "Std.Sync" ])
          entry
              "SEM309"
              "a closure or callable does not meet its expected type's effect or domain ceiling"
              [ "A callable type can promise effects (`no_panic`, `noalloc`); a closure whose body may panic, allocate or let a generative domain escape cannot be given that type."
                "Make the body meet the ceiling, or accept a callable type without it." ]
              "module Main;\nfunc Run(f: scoped no_panic func(x: i32): i32): i32 { return f(41); }\nexport func Main(): i32\n{\n    return Run(|x: i32| { return x + 1; });\n}\n"
              "module Main;\nfunc Run(f: scoped func(x: i32): i32): i32 { return f(41); }\nexport func Main(): i32\n{\n    return Run(|x: i32| { return x + 1; });\n}\n"
          entry
              "SEM149"
              "an owner would be duplicated or dropped without a proven cleanup"
              [ "Binding an owner from another local makes a second owner of its storage; overwriting a value whose cleanup is unproven drops it silently."
                "Keep using the original, pass it on with `take`, or move the old value out first." ]
              "module Main;\nfunc Replace[T](change current: T, take next: T)\n{\n    current = next;\n}\nexport func Main(): i32 { return 42; }\n"
              "module Main;\nfunc Replace[T](change current: T, take next: T) requires T: Copy\n{\n    current = next;\n}\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM120"
              "a move of an owner needs an explicit `take`"
              [ "Passing an owner to a Take parameter, or transferring storage, is visible at the call site: write `take`."
                "Without the marker the call would silently consume the argument." ]
              "module Main;\nfunc Bad[T](slot: MutView[T], take value: T): T { return slot.Replace(value); }\nexport func Main(): i32 { return 42; }\n"
              "module Main;\nfunc Good[T](slot: MutView[T], take value: T): T { return slot.Replace(take value); }\nexport func Main(): i32 { return 42; }\n"
          entry
              "SEM209"
              "a string or character literal has a malformed escape"
              [ "Escapes are `\\n`, `\\t`, `\\\\`, quotes, and `\\u{...}` with hexadecimal digits and a closing brace."
                "Complete or remove the escape." ]
              "module Main;\nexport func Main(): i32 { let text = \"[\\u{41]\"; return 42; }\n"
              "module Main;\nexport func Main(): i32 { let text = \"[\\u{41}]\"; return 42; }\n" ]

    let private byCode =
        entries |> List.map (fun value -> value.Code, value) |> Map.ofList

    /// A diagnostic code's shape: three capital letters, then three digits (`SEM202`).
    let isCode (argument: string) =
        argument.Length = 6
        && Seq.forall Char.IsAsciiLetterUpper (argument.Substring(0, 3))
        && Seq.forall Char.IsAsciiDigit (argument.Substring 3)

    let tryFind code = Map.tryFind code byCode

    let private indent (text: string) =
        text.TrimEnd('\n').Split('\n')
        |> Array.map (fun line -> if line = "" then "" else "    " + line)
        |> String.concat "\n"

    /// The text `bukc explain <code>` prints.
    let render (value: Entry) =
        String.concat
            "\n"
            [ $"{value.Code}: {value.Title}"
              ""
              yield! value.Explanation
              ""
              match value.Member with
              | Some(path, text) ->
                  $"Both programs import a second module, {path}:"
                  ""
                  indent text
                  ""
              | None -> ()
              "Example (reports this code):"
              ""
              indent value.Example
              ""
              "Fix:"
              ""
              indent value.Fix
              "" ]

    /// The reply for a code without an entry.
    let missing code =
        let covered = entries |> List.map _.Code |> List.sort |> String.concat ", "
        $"no curated explanation for '{code}'; covered codes: {covered}"
