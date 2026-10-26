# 04 — Errors as first-class citizens

Buk already separates the failure *edge* from failure *data*
([language/failure.md](../language/failure.md)). Zaken keeps that
separation and gives errors the full first-class treatment Buk gave
to ownership: types, values, codes, witnesses, serialization —
designed for a future in which the first reader of most failures is
an agent.

## 1. The four channels, never confused

| Channel | Spelling | Meaning | Example |
| --- | --- | --- | --- |
| Failure edge | `-> T fails E` | expected inability, typed | file missing |
| Absence | `Option[T]` | no value, no cause | key not present |
| Failure data | `Result[T, E]` | failure as a storable value | collecting per-item results |
| Defect | `panic` / trap | bug; aborts the operation, runs cleanup | index out of bounds, violated invariant |

Cancellation is a fifth, separate signal (drain, not failure;
[06-concurrency.md](06-concurrency.md)). The compiler never silently
converts between channels: each conversion is written
(`.as_result()`, `or_fail(…)`, …) by a human or by an applied fix.

## 2. Error types are enums with payloads

```zaken
pub type LoadError enum {
    NotFound(path: text.String),
    Permission(path: text.String, os_code: i32),
    InvalidUtf8(offset: usize),
    Parse(line: u32, column: u32, message: text.String),
}
```

- Full payloads, always. A bare tag-only error set (Zig's main loss)
  cannot answer "which file? which line?" without side channels.
- A function declares its edge: `fails LoadError`, or a set
  `fails LoadError | IoError`. Set union is computed privately;
  **public sets are spelled** (P3) and `api-diff` flags any widening
  as breaking.
- Conversion is explicit and one step: `map_fail` at the boundary, or
  a declared `from` conversion the *error type's owner* writes — no
  transitive auto-conversion chains (Buk's "one direct From" rule,
  kept; chains hide where meaning changed).

## 3. Propagation is visible and allocation-free

```zaken
let raw  = try fs.read_all(path)                 // may fail: marked
let text = try text.from_utf8(raw.view)
           catch InvalidUtf8(off) => replacement(off)   // handled inline
let cfg  = try Config.parse(text) map_fail |e| LoadError.from_parse(e)
```

- `try` prefixes every propagating call (Buk SEM416 rule). An
  unmarked falling-through failure does not exist; a reviewer — human
  or agent — lists a function's failure sites by grepping one word.
- Inline handling has exactly one form: `catch Pattern => body`,
  where the body is an expression or a `{ }` block. There is no
  closure spelling of `catch` (P1 applies to Zaken itself).
- Propagation never allocates. The edge is a tagged return path, not
  a heap object; context is added only by an explicit, bounded
  `map_fail`/wrap at the site that knows the context.
- `attempt { … }` demotes an edge to `Result` data when failure must
  be stored or aggregated; `for x in try iter` propagates out of
  iteration (`try for`).

## 4. Cleanup on the failure path is part of the design

```zaken
var tx = try db.begin()
onfail tx.rollback()        // any failure edge out of this scope
defer tx.close()            // every exit, success or failure
try tx.exec(stmt1)
try tx.exec(stmt2)
tx.commit()                 // discharges the must_drop obligation
```

`defer` (all exits) and `onfail` (failure exits only, Zig's `errdefer`
generalized) compose with `must_drop` obligations: leaving scope with
an undischarged obligation is a compile error naming the obligation,
the paths that leak it, and the `defer`/`onfail` fix.

## 5. Codes, explanations, and the runtime record

Every library error variant receives, automatically and stably:

- a **stable numeric code** (`load.not_found = 1201`) recorded in the
  package's `.zki`; renumbering is a breaking change `api-diff`
  catches;
- `Display`, `Debug`, JSON serialization and a code table. Codes are
  E1 (recorded in `.zki` from the declaration); the derivations are
  `[E2]`, written as std meta code once `std.meta` lands
  ([05-metaprogramming.md](05-metaprogramming.md)) — E1 std error types
  hand-write theirs. Never compiler magic, readable and overridable;
- `zaken explain load.not_found`: cause, usual fix, and the payload
  schema. Explanations live with the error type; agents call the same
  text humans read.

At runtime, an unhandled edge reaching `main` prints (and `--json`
emits) a structured record: code, payload, origin site, and — when
the build profile enables it — a *return trace*: the chain of `try`
sites it passed through, with conversions marked. Traces cost
nothing when off, and never allocate on the success path.

## 6. What this buys agents (and on-call humans)

- **Triage without scraping:** failures arrive as typed JSON. An agent
  groups by code, reads payload fields, calls `explain`, and proposes
  the fix the library author anticipated.
- **No error-string APIs:** std never returns `(0, "some message")`.
  `Display` text is for humans; the value is the API.
- **Exhaustive handling is checkable:** `match` over an error enum must
  cover it; adding a variant breaks downstream matches *loudly*, with
  the new case skeleton as a fix. Adding error variants is therefore
  a reviewed API act, not a silent behavior change.
- **Testing failure is ordinary:** error values compare with `==`
  (derived `Eq`), construct in tests without IO, and round-trip
  through JSON in fuzzers.

## 7. What Zaken refuses here

- **Exceptions / hidden edges:** invisible control flow (P2), and
  borrow-checking across implicit unwinds (Buk's MustDrop-on-panic-edge
  work shows the cost even for the *declared* channels).
- **Resumable handlers as the error mechanism:** algebraic effects are
  the elegant generalization, and a research risk with borrow ×
  resumption. `fails` is a deliberately non-resumable, typed
  one-shot effect. If effect rows ever arrive, they arrive as an era
  with fixtures, not as a retro-fit.
- **`anyhow`-style erasure in public APIs:** erasing to a universal
  error type is allowed inside `main`/scripts; a `pub fn` that fails
  with an erased type fails review (P3) and `api-diff` cannot see its
  contract — that is the point of refusing it.
- **Sentinel returns** (`-1`, `null`, `errno`): there is no null, and
  std wraps OS codes at the FFI boundary into payloads (Buk's bsum hit
  "FileError: native code only"; Zaken maps OS errors to a portable
  `FsErrorKind` *plus* the native code as payload).

## 8. Sample: Buk vs Zaken vs Rust vs Go for the same function

Full side-by-side listings are in [09-comparison.md](09-comparison.md)
and the [presentation](presentation.html). The shape difference in one
line each — read a file, parse it, propagate both failures, clean up:

- Zaken: `let raw = try fs.read_text(path)` then
  `let cfg = try Config.parse(raw.view)` — two marked propagation
  sites, `defer raw.free()` owns cleanup, the signature's
  `fails LoadError` owns the contract.
- Rust: two `?`, one `map_err` or `From` impl elsewhere, `Drop` owns
  cleanup — powerful, but the conversion and the drop are invisible
  at the site.
- Go: two `if err != nil { return …, fmt.Errorf("…: %w", err) }` —
  explicit, untyped, stringly; cleanup by `defer` (Zaken keeps Go's
  best idea here).
- Buk: same skeleton as Zaken (`try`, `fails`) — Buk's cost is not
  here; it is in the five fallible-Take dispositions and set-inference
  breadth around it, which Zaken keeps internal and spells publicly.
