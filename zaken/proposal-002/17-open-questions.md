# 17. Unresolved questions

Each question has:
- the current default;
- what would change it;
- the evidence, prototype or experiment that settles it;
- the phase in which it must be settled.

Questions Q1 to Q6 can invalidate a core decision. The rest refine one.

## 17.1 Questions that can change a core decision

| # | Question | Default | Settled by | Phase |
| --- | --- | --- | --- | --- |
| Q1 | **Is the view model sound?** Modes, non-escaping views, one dependency set, signature-only defaults, view structs, view lambdas and scopes. | Believed sound. It is a restriction of Rust's model, with Oxide-style body rules (research/04 §4). **Not proven.** | The Phase 1 gate: semantics table, prototype checker, generated lattice, dynamic oracle. Then a mechanized Zaken-0 proof before 1.0. | 1 (gate), 6 (proof) |
| Q2 | **How often do real programs need a borrow inside an owned struct?** If often, "views live only in views" rejects too much. | Rarely. Buk's whole Std states four boundary fact lists. Rust practice uses indices and handles for long-lived graphs. | Census: count view-typed fields in owned structs in Buk's `lib/` and `dogfood/` and in three Rust codebases (a CLI, a server, a compiler). Count how many need a `view struct`, a handle or an owned copy. If more than 10% of structs would need restructuring, revisit the restriction: M-A′ in research/04 §3.3 is the fallback. | 0 |
| Q3 | **Directory modules or file modules?** | Directories | Port bsum and one Std package both ways. Measure import lines, interface counts, incremental work after edits, and ZAB family 3. The owner decides. | 0 |
| Q4 | **Is a stackful runtime viable on Windows and Linux at the target scale?** | Yes | The runtime prototype ([07](07-concurrency.md) §7.11), with written abandonment criteria: more than 16 KiB committed per idle task, more than 1 µs per switch, or unreliable Windows guard pages. | 1 |
| Q5 | **Rust or Go for the compiler?** | Rust | The Phase 0 spike: the same 5K-line prototype in both, with criteria in [11](11-compiler.md) §11.1 | 0 |
| Q6 | **Can agents write good Zaken without training data?** | Yes, if AF-L1 (compact reference) and AF-C (structured diagnostics) hold | ZAB families 1–3 against the Go and Rust controls ([13](13-agent-tooling.md) §13.6) | 4 |

## 17.2 Questions that refine a decision

| # | Question | Default | Settled by | Phase |
| --- | --- | --- | --- | --- |
| Q7 | Should a panic be containable at task level, Erlang-style, for servers? | No. A panic aborts the process. | Prototype task abandonment with task-owned arenas and poisoned locks. Measure the compiler and runtime cost. Collect server use cases. | 4 |
| Q8 | Should an opt-in dynamic error type (`DynError`) exist for prototypes and scripts? | No | ZAB family 1, with and without it: does it raise pass@1 without hurting family 2? | 4 |
| Q9 | Does trap-always overflow cost too much on hot loops? Is an `unchecked { }` block needed? | Trap always; no block | Benchmark Std hot paths and flagship inner loops. Add the block only if the cost exceeds 3% after LLVM optimization. | 3 |
| Q10 | Is the per-package orphan rule too strict? | Strict | Count newtypes written for conformance in the first 20K lines of flagship and Std code | 4 |
| Q11 | How exactly are `const if` arms checked when they name declarations that exist only on other targets? | Check each arm against the interface of the targets it can select | A prototype on Std's platform modules for Windows and Linux | 2 |
| Q12 | Variadic generics for formatting: a tuple bound, a splice, or parameter packs? | `Args: Tuple` with a compiler-provided per-element bound | Implement the tuple bound; measure error-message quality and compile time | 4 |
| Q13 | Does metaprogramming need restricted staging (reflection inside generic bodies)? | No | A census of about 20 Std and flagship cases. Add a restricted form (`T: Reflect` desugared to a generated visitor) only if more than 2 need it. | 4 |
| Q14 | Are generators (`yield` iterators) worth adding? With stackful tasks they could be coroutines, or a state-machine transform. | Not in 1.0 | ZAB family 1 tasks that are naturally generators; how hard iterator structs are to write by hand | 5 |
| Q15 | Is layout-shape sharing of generic code in debug builds worth it? | Ship only if it saves ≥ 20% of codegen time | A prototype on the benchmark suite | 3 |
| Q16 | Should the default `Map` hasher be randomized per process to resist hash flooding? | No: foldhash, deterministic, with SipHash documented for untrusted keys | Security review; performance cost; reproducibility of tests | 5 |
| Q17 | Is the `Iterator` / `Cursor` split right, or does lending iteration need more than a small adapter set? | Two protocols | Port Std's text and I/O iteration and count missing adapters | 3 |
| Q18 | Is one `local` property enough, or does some real type need Rust's `Send`-but-not-`Sync` distinction? | One property | Port Std's synchronization types and the runtime; record each case where `@shareable` was needed | 3 |
| Q19 | Is the runtime abort for arena-backed containers escaping a scratch scope acceptable, or does it need a static rule? | Acceptable (P2) | Count occurrences in flagship code and tests. If they are frequent, design a static check limited to scratch arenas. | 4 |
| Q20 | Brace style: K&R (forced by newline-terminated statements) or Allman with semicolons? It was raised in a review comment on the October 2026 Buk design review. | K&R, no semicolons | An owner decision. The trade is one line in six of vertical space against semicolons on every line. | 0 |
| Q21 | Visibility by keyword (`export`) or by capitalization (Go)? | `export`; PascalCase for types and functions | An owner decision. Capitalization conflicts with C#-style naming. | 0 |
| Q22 | When should the compiler self-host? | After 1.0, and only when ZAB family 7 reaches parity on a Zaken-written compiler slice | ZAB | 6 |
| Q23 | Does `$"…"` interpolation allocate? | No. It produces a lazy formatting value; `String.From(…)` allocates explicitly. | Ergonomics review of flagship code | 3 |
| Q24 | Are integer types right, with `int` as the default signed 64-bit type for lengths and indices? | Yes | Std and FFI porting experience; `usize` appears only at FFI boundaries | 2 |
| Q25 | Should debug edits patch binaries in place on PE/COFF and ELF? | No: relink only for 1.0 | A PE/COFF patching prototype with a written abandonment criterion | 5 |
| Q26 | How many exported Buk Std functions need `from(…)` or other annotations under declared boundaries? This is the decisive build-speed experiment. | Few: Buk's whole Std states four boundary fact lists today | Phase 0 spike 3 ([16-roadmap](16-roadmap.md)): count the exported functions in Buk's Std that would need annotations | 0 |
| Q27 | Is `take (x) => …` the right spelling for owned lambdas, or is a distinct keyword clearer for agents? | `take (x) => …` | ZAB family 1 | 4 |

## 17.3 What this proposal does not know

- **No Zaken performance number has been measured.** Every target in
  [12-performance](12-performance.md) is a target, justified by other systems'
  measurements.
- **The size estimates** for the interpreter, Std and the phases are estimates.
- **Several external facts come from search summaries**, not opened pages. They
  are marked in the research reports. The most consequential:
  - Zig's Windows backend default after mid-2025;
  - the status of WebAssembly stack switching;
  - Swift's lifetime-dependency formalization.
- **Jai claims are secondhand.** Jai is a closed beta.
- **The comparison with the other Zaken proposal** (PR #87) is limited to its
  committed text at the time of writing ([14-comparison](14-comparison.md) §14.5).
