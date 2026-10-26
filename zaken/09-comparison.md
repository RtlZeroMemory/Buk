# 09 — Comparisons: what changes, what stays, and why

## 1. Keep / strip / defer vs Buk (the contract of this proposal)

**Keep (semantics; presentation may change):**
Look/Change/Take with visible `change`/`take` · lifetime-free
two-layer borrowing (rich in body, finite at boundary) · `.bki`
projection concept → `.zki` · `fails` edge ≠ `Result` ≠ `Option` ≠
panic ≠ cancel · mandatory `try` · colorless inferred execution with
explicit `await` · `MustDrop` obligations vs storage reclaim ·
exhaustive `match` · `[]` generics · name-first `x: T` · one Iterator
· file = module, declared name authoritative · truth ledgers with
three separated states · tiered review + receipts (lighter) · corpus
testing discipline.

**Strip (delete the second spelling or the mechanism):**
HKT `F[_]` and partial constructors · specialization · generative
domains · `view struct` (use `struct` + `view[T]` projection) · five
surface fallible-Take dispositions (kept as internal analysis; surface
shows only returned/transferred/kept) · `in:`/`into:`/`in storage:`
→ owners capture allocators + one `in arena { }` statement · trailing
fact lists in normal code (facts live in `.zki`, queryable; spelled
only at `unsafe`/FFI) · twelve boundary atoms → seven · per-edit
authority re-grants · `$` in three roles → one splice · compiler-known
derives → std meta functions · inferred **public** contracts →
spelled (private inference stays).

**Defer (designed, era-tagged, not claimed):**
quote transforms/quoted closures `[E3]` · build actions beyond
hermetic declared inputs, treaty SmartFFI `[E4]` · generators/`yield`
`[E3]` · open sums · SIMD `[E3]` · multi-thread runtime breadth
`[E3]` · source-free binary distribution beyond signed `.zki` `[E4]`
(Buk's parked DIST-001, equally parked until its trust story is
earned) · `i128`/`u128` `[E2]`.

## 2. The same program in five languages

Task: read a config file (may fail), fall back to an owned default,
cache the result (mutating a caller-owned cache), report typed
failure. Cleanup included. (Condensed; runnable-shaped, std-ish APIs.)

**Zaken** — ownership, failure and cleanup all spelled at the site:

```zaken
pub fn load(path: text.View, change cache: Cache, take fallback: Config)
    -> Config fails LoadError {
    let raw = try fs.read_text(path) catch _ => return fallback
    defer raw.free()
    let cfg = try Config.parse(raw.view)
    cache.put_copy(path, cfg)   // copies key+value into cache storage; cfg stays ours to return
    return cfg
}
// caller:  let c = try load("app.toml", change cache, take Config.defaults())
```

**Buk** (from the owners; same skeleton, more ceremony around it):

```buk
export func Load(path: Text, change cache: Cache, take fallback: Config): Config fails LoadError {
    let raw: Text = try Fs.ReadText(path) catch { |_| return fallback }
    use raw
    let cfg: Config = try Config.Parse(raw)
    cache.Put(path, cfg)
    return cfg
}
```

Buk's body is *fine* — this is the point of [01-diagnosis.md](01-diagnosis.md).
Buk's cost is everything around ordinary code: fact lists, contract
inference, allocation destinations, grants, and the missing
`Parse`/`HashMap` underneath it.

**Rust** — invisible propagation target, invisible conversion,
invisible drop:

```rust
pub fn load(path: &Path, cache: &mut Cache, fallback: Config)
    -> Result<Config, LoadError> {
    let raw = match fs::read_to_string(path) { Ok(s) => s, Err(_) => return Ok(fallback) };
    let cfg = Config::parse(&raw)?;          // From impl lives elsewhere
    cache.put(path, cfg.clone());
    Ok(cfg)                                  // raw dropped here, silently
}
```

And when the borrow checker pushes back (get-or-insert, disjoint
fields), Rust's full lifetime vocabulary arrives. Zaken's answer is
the fixtured Polonius-class analysis + three spelled escapes
([03-language.md](03-language.md) §5).

**Go** — explicit and untyped; data race and fallibility invisible in
the types:

```go
func Load(path string, cache *Cache, fallback Config) (Config, error) {
    raw, err := os.ReadFile(path)
    if err != nil { return fallback, nil }
    cfg, err := ParseConfig(raw)
    if err != nil { return Config{}, fmt.Errorf("load %s: %w", path, err) }
    cache.Put(path, cfg)   // caller must know cache is goroutine-safe; types don't say
    return cfg, nil
}
```

**Zig** — honest costs, tag-only errors, allocator threading:

```zig
pub fn load(alloc: std.mem.Allocator, path: []const u8,
            cache: *Cache, fallback: Config) !Config {
    const raw = std.fs.cwd().readFileAlloc(alloc, path, 1 << 20)
        catch return fallback;
    defer alloc.free(raw);
    const cfg = try parseConfig(alloc, raw);   // which file failed? the error tag can't say
    try cache.put(path, cfg);
    return cfg;
}
```

Zaken borrows Go's `defer` and Zig's "comptime is the macro system"
and "no hidden control flow", fixes Zig's payload-free errors and
allocator virality (owners capture storage), and adds what neither
has: a borrow checker.

**C** (for the baseline everyone is escaping): manual ownership
comments, `errno`/out-params, one missed `free` per refactor. Not
reproduced at length; the presentation has it, with the bug class
each Zaken mechanism deletes named in the margin.

## 3. Feature ledger: does an agent need it?

| Feature | Buk | Rust | Go | Zig | **Zaken** | Agent-need verdict (P4) |
| --- | --- | --- | --- | --- | --- | --- |
| Lifetimes in source | no | yes | n/a (GC) | no (manual) | **no** | fails: agents generate/elide them wrongly; boundary `of` clause suffices |
| Borrow checker | yes | yes | no | no | **yes, Polonius-class fixtures** | needed; witnesses make it agent-repairable |
| Typed failure edge | yes | via `Result`+`?` | no (`error` values) | tags only | **yes, payloads + codes** | needed: triage requires structure |
| Macros | none (meta designed) | decl+proc | none | none | **none; meta is code** | macros fail discovery/fix legs |
| Compile-time execution | Meta V2 (designed) | const-eval subset | `go:generate` | `comptime` (strong) | **Jai-parity portfolio** | needed *because* it removes macros/derives/templates |
| Function color (async) | no (inferred) | yes | no (runtime) | frame-based past | **no; facts + `await`** | color virality fails refactor leg |
| GC | no | no | yes | no | **no** | determinism (P7); ownership covers it |
| HKT / specialization | yes | partial/unstable | no | no | **no** | solver puzzles fail P4; meta covers cases |
| Exceptions | no | no (panic aside) | no | no | **no** | invisible edges (P2) |
| Generics | yes + HKT | yes (traits) | yes (small) | comptime types | **comptime params, `require` code** | needed; constraint-as-code passes all legs |
| Reflection (compile time) | designed | proc-macro only | runtime only | `@typeInfo` | **`std.meta`, stable** | needed for derives-as-library |
| Build in the language | TOML + harness | `build.rs` (Rust, unsandboxed) | no | `build.zig` | **`build.zaken`, declared DAG** | needed; cacheable + explainable form |
| Interface files | `.bki` (rich) | rlibs (opaque-ish) | export data | source | **`.zki`, 7 facts, diffable** | needed for API diff + fast separate compilation |
| Canonical formatter | queued | yes | yes | yes | **yes, E1** | non-negotiable for agent diffs |
| Structured diagnostics | emerging (explain) | JSON (good) | weak | weak | **JSON-first + witnesses + fixes** | the headline agent feature |

## 4. Complexity budgets, side by side (approximate, as designed)

| | Keywords | Ways to fail a call | Ways to mutate a param | Macro/meta systems | IRs in compiler | Error payloads |
| --- | --- | --- | --- | --- | --- | --- |
| Buk | ~60+ (surface incl. facts) | 1 edge + sets + 5 Take dispositions | 1 (`Change`) + fact presentations | Meta V2 (multi-owner) | HIR + 5-phase MIR | yes |
| Rust | ~50 | `Result`/`Option`/panic | `&mut`, interior mutability zoo | decl + proc + const | HIR/THIR/MIR | yes (as data) |
| Go | 25 | `error` returns, panic | pointers | none (+generate) | SSA | strings/`%w` |
| Zig | ~45 | error unions (tags) | pointers | `comptime` | AIR/ZIR | no |
| **Zaken** | **≤ 40 target** | **1 edge + sets** | **1 (`change`)** | **1 (comptime code)** | **1 MIR** | **yes + codes** |

## 5. Sources for external claims

- Rust/Polonius: Rust project's Polonius work and NLL documentation;
  get-or-insert/two-phase cases are the canonical fixtures.
- Jai: community primer and wiki, practitioner long-form (notably
  ForrestTheWoods) — fetched, second-hand, no official manual exists.
- Zig: language reference comparisons and Andrew Kelley / Loris Cro
  (Kristoff) writings; primary error-set text fetch was truncated —
  marked unresolved in [10-migration-roadmap.md](10-migration-roadmap.md).
- Structured concurrency: Trio nursery model, Kotlin coroutines,
  Swift structured concurrency (SE-0304 line) — via summaries.
- Effects: Koka and OCaml 5 effect literature for the refusal case.
- Hylo (mutable value semantics), Vale (generational references),
  Austral (linear types): design-space evidence for second-class
  loans + `Handle[T]`.
- Diagnostics: Elm's compiler-errors-for-humans programme (search
  snippets; page fetch was empty — unresolved), rust-analyzer's
  one-parser architecture.
