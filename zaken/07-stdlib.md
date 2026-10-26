# 07 — The standard library: where Zaken's power lives

A small language with a small library is a toy. Zaken's bet is the
inverse of Buk's sequencing: **the language stays minimal because the
library is large, finished and boring.** Buk's bsum — a 200-line class
of program — needed number parsing, a hash map, text lines and proper
file errors, and got none ([01-diagnosis.md](01-diagnosis.md)). Hence:

> **The day-one rule.** Anything a 200-line command-line program
> reasonably needs ships in Era 1 std, tested, or Era 1 is not done.
> No language feature may jump this queue (P10, *no depth before
> breadth*).

## 1. Package map

Flat `std.*` naming, one obvious home per concept. Packages are Zaken
source (never compiler-known spellings beyond a tiny kernel treaty).

| Package | Contents (Era 1 unless tagged) |
| --- | --- |
| `std.kernel` | prelude: `Option`, `Result`, `Iterator`, scalar methods, `Copy`/`Eq`-family interfaces |
| `std.alloc` | `Allocator` interface, `Heap`, `Arena`, `Pool`, `Scratch`, leak-checked test allocator |
| `std.collections` | `List`, `HashMap`/`HashSet` (Swiss-table class), `Deque`, `BTreeMap` `[E2]`, `BitSet` |
| `std.text` | `String`, UTF-8 validation, `lines`/`split`/`trim`/`join`, case, `Builder` |
| `std.fmt` | `Display`/`Debug`, interpolation, width/precision, comptime-checked format strings |
| `std.parse` | integers/floats (correctly rounded both ways), `Scanner`, CSV `[E2]` |
| `std.io` | `Reader`/`Writer`, buffering, `stdin/stdout/stderr` as values |
| `std.fs` | files, directories, `Path` (display + lossless + components), portable `FsErrorKind` + native payload |
| `std.process` | spawn/pipes/exit codes, env, args as an iterator |
| `std.json` | streaming reader/writer; meta-derived (de)serialization `[E2]` |
| `std.time` | monotonic + wall clocks, `Duration`, civil calendar, ISO-8601 |
| `std.random` | seeded PRNGs, `std.crypto`-grade randomness source `[E2]` |
| `std.sync` | `Mutex`, `RwLock`, `Once`, atomics with spelled orderings |
| `std.async` | `scope` support, `Channel`, timers, `select` |
| `std.meta` | reflection, `Code`, `TypeBuilder`, derives (`std.derive`) |
| `std.test` | `@test` discovery, assertions with diffs, leak checks, fuzz corpus runner `[E2]` |
| `std.net` | TCP/UDP, DNS `[E2]`; HTTP client+server, TLS `[E3]` on system/crypto backends |
| `std.unicode` | tables, graphemes, normalization `[E2]` (E1: scalar properties subset) |
| `std.regex`, `std.compress`, `std.crypto`, `std.simd` | `[E3+]` — named, owned, not promised early |

## 2. Design rules for every package

1. **Written in Zaken, generic shell over non-generic core** where
   that cuts code size (Buk SB15, kept). The compiler owns machine
   concepts and proofs; std owns data and policy.
2. **Allocators are values**, captured by owners at construction
   (Buk's rule): `List.new(rt.alloc)`. No global allocator, and no
   allocator parameter on every method — the owner remembers.
   Ephemeral work uses one spelling: `in arena` as a *statement*
   (`in scratch { … }`), replacing Buk's three allocator syntaxes.
3. **Errors are enums with codes** ([04-errors.md](04-errors.md)):
   portable kind + native payload, always. No error strings as API.
4. **Every public function carries its cost facts** (allocates? may
   suspend? may block?) in `.zki`, spelled at `pub` (P3). Agents read
   them through the facts API; humans see them in docs generated from
   the same source.
5. **One iterator protocol.** `for x in seq` over `Iterator[Item]`
   (fallible iterators propagate with `try for`). Adapters are lazy
   structs; terminals (`collect`, `sum`, `any`, …) are functions.
   No streaming second system.
6. **Capability honesty per target.** A package that is partial on a
   platform says so in its manifest; using a missing facility is a
   compile error listing targets where it exists — never a runtime
   stub. (Buk: "Linux native execution is not claimed" is the honest
   pattern; Zaken mechanizes it.)
7. **Examples are tests.** Every public API example in docs compiles
   and runs in CI (`std.test` doc-tests). Agents copy working code,
   not prose-shaped code.

## 3. What std must prove, per era

- **E1 exit:** bsum-class programs (walk files, hash, count, report)
  plus a JSON-filter CLI and a tiny HTTP-polling client (E1 net =
  blocking sockets allowed) written *without workarounds*, by an agent
  using only `zaken explain` and docs. That exercise, recorded, is
  the std acceptance test — the exercise Buk's PAIN-POINTS ran in
  reverse.
- **E2:** meta-derived serialization everywhere; fuzz harnesses on
  parsers; `HashMap`/`text` benchmarks within 1.25× of Rust `std`
  controls on the published suite, or the gap is a named defect.
- **E3:** async net with platform backends; TLS via platform stacks.

## 4. Authority without ceremony

Buk's RawFfi authority grants are sound and unusable in the inner
loop (per-edit re-grants). Zaken splits the concern:

- `unsafe` blocks are *local*: raw pointers and FFI live inside
  `unsafe { }` with a required one-line justification comment that
  tooling indexes (`zaken audit --unsafe` lists every site).
- Package-level capabilities (FFI, syscalls) are declared once in
  `zaken.toml` and shown by `zaken graph`; consuming a package does
  not require per-user cryptographic grants. Distribution trust
  (signed `.zki`) is a publishing act `[E4]`, never an edit-loop tax.
- The std FFI treaty surface is one package (`std.sys`), audited as a
  whole. Contracts on externs (`may-block`, invalidates-what) are
  spelled there, once.

## 5. Versioning and stability

Semver at the package level, enforced by `api-diff` over `.zki`:
removing/renaming a declaration, widening a `fails` set, renumbering
an error code or changing a borrow outcome is *breaking* and refuses
to publish under a minor bump. Deprecation is a comptime-visible
annotation with a `since` and a replacement; `fmt` can apply the
mechanical migrations std ships with each major release.
