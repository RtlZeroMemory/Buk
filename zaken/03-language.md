# 03 — The Zaken language (Era 1 core, with era tags)

Era tags: `[E1]` Era 1 (first usable), `[E2]`, `[E3]`, `[E4]`. An
untagged rule is E1. Syntax shown is normative for the proposal; where
Buk differs, the Buk form follows in a comment or in
[09-comparison.md](09-comparison.md).

## 1. Files, modules, packages

- One file = one module. The declared module name is authoritative;
  the path is not (Buk keeps this; it kills path/name drift).
- `import std.collections` — per-module, named, no wildcard imports.
  Import what you use; an unused import is an error with a fix.
- Visibility: private by default, `pub` (world), `pub(package)`.
  Buk's `internal`/`export` pair compresses to these three.
- A package is a directory with `zaken.toml`; dependencies resolve to
  a `zaken.lock`; compiled interfaces ship as `.zki`
  ([08-compiler.md](08-compiler.md)).
- Program entry: `fn main(rt: Runtime) -> i32` or `… fails E`. The
  root `Runtime` is how the process injects allocator, IO, args and
  clock — no ambient globals, no parameter virality: libraries receive
  what they need as ordinary values.

## 2. Declarations and the basic shape

Name-first everywhere, as in Buk: `name: Type`. Reading left to right
you always meet the name before its type.

```zaken
pub fn area(s: Shape) -> f64 {
    match s {
        .Circle(r)    => 3.14159 * r * r,
        .Rect(w, h)   => w * h,
    }
}

let scale: f64 = 2.0        // immutable binding
var count = 0               // mutable binding; type inferred locally
const MAX_ITEMS = 1024      // compile-time constant (§7)
```

- `let` immutable, `var` mutable. No shadowing *within* one scope
  level (diagnostic + rename fix); shadowing in a nested block is
  allowed and warned by lint, not by default.
- `fn`, not `func`: two letters, familiar from Rust/Zig/Go-adjacent
  reading, frees the eye for the name. Function types are written
  `fn(A, B) -> C`.
- Semicolons are not used; blocks are `{ }`; `zaken fmt` is the one
  canonical layout (no style options — agents and reviewers never
  discuss formatting again).
- `if`, `match`, blocks and `scope` are expressions. `match` is
  exhaustive; the diagnostic lists missing cases with a skeleton fix.

## 3. Types

Nominal, static, no null, no inheritance, no implicit numeric
conversion (literal adaptation to the expected type only).

```zaken
type Point struct { x: f64, y: f64 }
type Shape enum { Circle(r: f64), Rect(w: f64, h: f64) }
type Meters distinct f64                  // newtype: same bits, new meaning
type Handle = u32                         // alias: same type, second name
```

- Scalars: `bool`, `i8…i64`, `u8…u64`, `isize`/`usize`, `f32`/`f64`,
  `rune` (Unicode scalar), `byte` = `u8`. `i128`/`u128` are `[E2]`
  (Buk parked them with no consumer; same reasoning).
- Checked integer arithmetic panics on overflow in checked builds;
  wrapping/saturating are spelled methods (`wrapping_add`). Release
  profile follows the package's declared overflow policy — never
  silently changed by optimization level.
- Strings: `text.View` (borrowed UTF-8 view) and `text.String` (owned).
  String literals are `text.View` with static backing. There is no
  third string type. Bytes are `view[byte]` / `List[byte]`.
- Collections are library types: `[T; N]` fixed array (value),
  `view[T]` / `mutview[T]` (§5), `List[T]`, `HashMap[K,V]`, … in std.
  The compiler knows layout, not policy.
- `Option[T]` and `Result[T, E]` are ordinary enums in the prelude —
  data, used when failure is a *value* (stored, collected, returned
  from a non-`fails` context). They are not the error mechanism
  ([04-errors.md](04-errors.md)).
- `Copy` is a structural predicate (small, obligation-free, no
  cleanup), derived by the compiler and queryable in meta — never a
  user-written impl that could lie.

## 4. Ownership: Look / Change / Take, readable edition

The semantics are Buk's. The presentation drops every second spelling:

| Mode | Declaration | Call site | Meaning |
| --- | --- | --- | --- |
| Look | `s: Shape` | `area(s)` | shared loan; callee reads |
| Change | `change cache: Cache` | `put(change cache, …)` | exclusive loan; callee may mutate, ownership stays |
| Take | `take owned: String` | `free(take owned)` | ownership moves; caller may not use again |

- Look is the default and is *never written*. `change`/`take` are
  written at the declaration **and** at the call site (Buk's rule,
  kept: authority must be visible where exercised, P2). No `&`,
  `&mut`, `*`, lifetime names, ever.
- Assignment of a non-`Copy` value moves it; use after move is a
  located error proposing `clone()` or restructure, in that order of
  honesty (clone is a cost; the fix ranking says so).
- Cleanup splits exactly as in Buk: **storage reclaim** (compiler,
  automatic, about backing memory) vs **obligations** (`must_drop`
  types: files, locks, transactions — a linear duty discharged by an
  explicit consuming call or by `defer`). Forgetting an obligation is
  a compile error, on every path including panic and suspension.
- `defer expr` runs on every scope exit; `onfail expr` only on the
  failure edge ([04-errors.md](04-errors.md)).

```zaken
fn process(rt: Runtime, take input: text.String) -> Report fails IoError {
    defer input.free()                    // input is ours: we own its end
    var seen = HashMap[u64, u64].new(rt.alloc)
    defer seen.free()
    for line in text.lines(input.view) {  // line views live for the iteration only
        seen.bump(text.hash(line.trim())) // stored keys are hashes: views are never stored (§5)
    }
    return Report.from_counts(seen)       // seen read here, freed by defer
}
```

## 5. Borrowing without lifetimes

Two layers, inherited from Buk's proven design
([language/borrowing.md](../language/borrowing.md)), restated small:

**Inside a body** — rich and invisible. A Polonius-family,
edge-sensitive loan analysis (origins, last-use loan ends, two-phase
`change`, disjoint field loans). The E1 claim list is *named and
fixtured*, not universal: conditional reborrow, get-or-insert on
maps, two-phase mutation (`v.push(v.len())`-shaped cases), disjoint
struct fields, split views. Anything outside the fixture list is
rejected — with a witness and three ranked escapes:

1. `take`/`clone` (own it; honest cost),
2. restructure (accessor pattern: lend a projection, not the owner),
3. `[E2]` generational `Handle[T]`: a checked index+generation value;
   stale access is a typed failure, and the solver elides the check
   when it proves the owner live. This is the pressure valve other
   no-lifetime designs (Vale, Hylo, Austral) also converge on.

**At boundaries** — finite and spelled. A function result is owned,
or is `view[T]`/`mutview[T]` **of a named parameter**, written in the
signature (P3):

```zaken
pub fn first(xs: view[Item]) -> view[Item] of xs   // the 'of' clause is the whole "lifetime story"
```

That `of xs` clause plus seven boundary facts (Buk projects twelve
atoms; Zaken keeps `Owned`, `SharedOf`, `ExclusiveOf`,
`InvalidatedBy(change)`, `Retained`, `Disjoint`, `NoSuspend`) is the
entire cross-function borrow language. There is no outlives syntax,
no proof language, no inference of an ambiguous exclusive source:
ambiguous = rejected, with the fixing annotation offered as a
machine-applicable hint (Buk's EL1 rule, kept verbatim).

**Loans are second-class.** A view cannot be stored in a heap struct
or cross a task boundary; it lives in locals, parameters and results.
(Sharing a *synchronization owner's handle* — `Mutex`, `Channel` — by
Look across a `spawn` is the one exception: what crosses is the
handle, never a loan of plain data; [06-concurrency.md](06-concurrency.md) §3.)
This one restriction removes most of what lifetimes exist to express,
which is why Zaken needs none. The diagnostic for violating it offers
the three escapes above.

## 6. Generics and interfaces

Generics **are** compile-time parameters (§7); there is no separate
constraint solver language to learn:

```zaken
pub fn sort[T](change xs: List[T], less: fn(T, T) -> bool) {
    comptime require(T is Copy or T is Movable,
                     "sort needs movable elements")   // ordinary code; typed failure
    // …
}
```

- `T` is a `type` value. `require` is comptime code ending in a typed,
  located `fail`. Error messages name the requirement, the offending
  type, and the fix — because the requirement *is* readable code.
- Interfaces are small and nominal:

```zaken
interface Display { fn fmt(self, change w: Writer) fails IoError }
impl Display for Point { fn fmt(self, change w: Writer) fails IoError {
    try w.write("({}, {})", self.x, self.y)
} }
```

- Exactly one `impl` per (type, interface) pair, declared with the
  type or the interface (no orphans). Coherence is therefore trivial
  and never a puzzle.
- Dispatch is spelled: a generic parameter `[T: Display]` is static
  (monomorphized); `any Display` is a vtable value. The cost is
  visible at the declaration site (P2). No specialization, no HKT —
  meta (§7) covers the composition cases honestly.
- Generic bodies are checked once, generically; instantiation checks
  only what `require` and layout demand. No C++-style late explosions.

## 7. Compile-time execution (summary; full design in §05)

Any pure function may run at compile time by being *called from a
compile-time context* — no marker on the callee, no second language:

```zaken
const CRC_TABLE: [u32; 256] = build_crc_table()   // Jai #run, Zaken spelling
```

`comptime if/for`, type reflection (`std.meta`), typed code
construction (`quote`, `[E3]` transforms), and `build.zaken` complete
the picture in [05-metaprogramming.md](05-metaprogramming.md).

## 8. What Era 1 deliberately does not have

Generators/`yield` (iterators are structs with `next`; one Iterator
protocol as in Buk), open/extensible enums, SIMD intrinsics, inline
asm, custom operators, exceptions, reflection at *runtime* (meta is
compile-time only), and a GC fallback mode. Each refusal names its era
or its anti-goal entry in [02-principles.md](02-principles.md).
