# Zaken — a simple, agent-first successor proposal for Buk

**Status: proposal, clean break, not accepted, nothing implemented.**
Buk is untouched by this folder. Adopting Zaken is an owner decision
([10-migration-roadmap.md](10-migration-roadmap.md)); until then every Zaken
statement here is *accepted-design-at-best* in Buk's own truth vocabulary
([CONTEXT.md](../CONTEXT.md): designed is not implemented).

## The one-paragraph pitch

Zaken keeps the three Buk ideas that research says are right — visible
**Look / Change / Take** ownership, **borrowing with no user lifetimes**
(rich inside a body, a finite fact list at boundaries, projected into a
`.zki` interface file, Buk's `.bki` successor), and a **typed `fails` edge**
distinct from `Result` data, `Option`, panic and cancellation — and rebuilds
everything around them for simplicity: a small Go/Zig-shaped surface,
errors as first-class typed values with stable codes, **Jai-level
metaprogramming** (ordinary code runs at compile time; no macro language),
colorless structured concurrency, a batteries-included standard library,
and a compiler whose diagnostics, facts API and formatter are designed so
an AI agent can write, check, fix and prove Zaken code without guessing.

## The honest verdict first

The adversarial research round reached a conclusion the rest of this
proposal obeys:

> **"Simple + no lifetimes + Jai meta + first-class errors + Go async +
> big stdlib" fails as a simultaneous v1 claim. It survives as a staged
> north-star with era gates.**

Buk's own history is the evidence: every time breadth was claimed before
its foundation was qualified (borrow, performance gates GT1–GT5, Meta),
the remainder was carried for months. Zaken therefore ships in eras
([10-migration-roadmap.md](10-migration-roadmap.md)). Era 1 is deliberately
small. Nothing in Era 1 marketing may claim Era 3–4 power.

## Reading order

| # | Document | Question it answers |
| --- | --- | --- |
| 1 | [01-diagnosis.md](01-diagnosis.md) | Where is Buk, what is overdone, with numbers? |
| 2 | [02-principles.md](02-principles.md) | What rules keep Zaken small in the agent era? |
| 3 | [03-language.md](03-language.md) | What does Zaken code look like? Types, ownership, borrow. |
| 4 | [04-errors.md](04-errors.md) | Errors as first-class citizens, end to end. |
| 5 | [05-metaprogramming.md](05-metaprogramming.md) | Jai parity, disciplined: `#run`, reflection, build. |
| 6 | [06-concurrency.md](06-concurrency.md) | Async and threads without color or detached tasks. |
| 7 | [07-stdlib.md](07-stdlib.md) | The batteries: package map and the day-one rule. |
| 8 | [08-compiler.md](08-compiler.md) | Compiler architecture, implementation language, `.zki`, agent tooling. |
| 9 | [09-comparison.md](09-comparison.md) | Keep/strip/defer vs Buk; Buk/Rust/Zig/Go/C/Jai tables. |
| 10 | [10-migration-roadmap.md](10-migration-roadmap.md) | Eras, `buk2zaken`, risks, open questions, the decision asked. |

The pitch deck is [presentation.html](presentation.html) (open it in a
browser; it is one file, no network).

## Zaken in one screen

```zaken
import std.fs
import std.text

pub fn load_config(path: text.View, change cache: Cache, take fallback: Config)
    -> Config fails LoadError {
    let raw = try fs.read_text(path) catch e => {
        cache.note_missing(path)
        return fallback                      // fallback was taken: ours to return
    }
    defer raw.free()
    let parsed = try Config.parse(raw.view)  // parse returns an owned Config
    cache.put_copy(path, parsed)             // put_copy copies key+value into cache storage (cost spelled)
    return parsed
}

fn main(rt: Runtime) -> i32 fails LoadError {
    var cache = Cache.new(rt.alloc)
    defer cache.free()
    let cfg = try load_config("app.toml", change cache, take Config.defaults())
    rt.out.write_line(cfg.name)
    return 0
}
```

What to notice: no lifetimes, no `&`/`&mut` sigils, no `async fn`, no
exceptions, no hidden allocator. `change` and `take` are written at the
declaration **and** the call site, so authority is visible where it is
exercised. `try` marks every propagating call. Cleanup is `defer`, on
every exit.

## Non-goals (summary)

No user lifetimes or elision puzzles. No token or procedural macros. No
higher-kinded types, specialization or orphan implementations. No tracing
GC. No resumable effect handlers as the error mechanism. No detached
spawn. No string-to-code generation. No ambient compile-time IO. The full
list, with reasons, is in [02-principles.md](02-principles.md).

## Evidence rule

Claims about Buk cite Buk paths the research opened. Claims about other
languages name their source class (official docs, community wiki, blog).
Jai is closed and unreleased: Jai statements rest on the community primer
and wiki, and are marked as such in [05-metaprogramming.md](05-metaprogramming.md).
Unresolved items are collected in
[10-migration-roadmap.md](10-migration-roadmap.md), not smoothed over.
