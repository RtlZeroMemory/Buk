# 10 — Migration, eras, risks, and the decision asked

## 1. Eras (each era ends with a frozen gate; red freezes features, P8)

| Era | Contents | Exit gate (all must pass) |
| --- | --- | --- |
| **E0 Prototype** (2–4 wks) | Zig-vs-Rust bake-off slice: parse/resolve/check skeleton, MIR skeleton, borrow fixture set, comptime interpreter core, incremental re-expansion bound | bake-off scorecard published; impl language chosen; 50k-module check trajectory credible |
| **E1 Usable** | language core §03, errors §04, comptime eval (no quote transforms), scopes/channels single-thread, std day-one set §07, `fmt`/`test`/`expand`/`explain`/LSP-min, `.zki` v1 | perf gates §08; bsum-class + JSON CLI written by an agent from docs+JSON only; borrow fixtures green under memory oracle |
| **E2 Meta** | reflection `std.meta`, derives-as-library, computed types, `build.zaken` actions (hermetic), registry discovery, fuzz lanes, Cranelift dev backend, `Handle[T]`, `i128` | parity portfolio §05 green vs handwritten oracles; std benches within 1.25× controls or named defects |
| **E3 Scale** | work-stealing runtime + platform IO, net/TLS, quote transforms, generators, self-host *trial* of the checker with differential tests | concurrent server benchmark vs Go/Rust controls published; self-host go/no-go by measurement |
| **E4 Distribution** | signed `.zki` publishing, treaty SmartFFI, package registry story | hostile-`.zki` qualification with dated record (Buk assessment discipline) |

Nothing is scheduled in calendar time beyond E0: Buk's plans that
named dates for unqualified foundations are the anti-pattern. Eras
are *ordered claims*, each falsifiable.

## 2. What happens to Buk in each outcome

- **Adopt Zaken:** Buk freezes as the reference implementation and
  evidence base (its borrow solver design, corpus and assessments are
  inputs, cited). No Buk breakage: Zaken lives in `zaken/` (or its own
  repo when E1 starts — an owner choice at that point, priced then).
- **Amend:** this folder is the amendment surface. Principles (02)
  and the keep/strip/defer tables (09) are written to be edited line
  by line in review.
- **Reject:** Buk keeps the diagnosis anyway. §01's top items
  (formatter, HashMap, parsing, granularity of authority grants,
  gate-freeze process rule) are worth fixing inside Buk even if
  Zaken never exists. Rejection of Zaken is not rejection of the
  evidence.

## 3. `buk2zaken` (mechanical where honest)

For Level-0/Normal Buk ([AI.md](../AI.md) levels), migration is
largely respelling: `func`→`fn`, `export`→`pub`, `use x`→
`defer x.<cleanup>()` or retained `use` sugar decision, allocator
destinations fold into owner construction, `@derive`→ meta derive
calls. `change`/`take`/`fails`/`try`/`[]`/name-first all survive, so
ordinary bodies move with cosmetic diffs.

What does *not* convert silently — by design (P3): inferred public
contracts (the tool *proposes* spelled contracts; a human or agent
accepts them), contracts using retired boundary atoms, HKT,
specialization, trailing fact lists. Each produces a located
diagnostic with the manual fix. A converter that quietly weakens a
contract would violate the whole point.

## 4. Risks and mitigations (from the adversarial round)

| Risk | Why it bites | Mitigation in this design |
| --- | --- | --- |
| Meta × incremental × `.zki` multiplier | Buk's planning cost exploded exactly here | E0 bound must be demonstrated; expansions content-hashed; `.zki` ships final shapes; one evaluator |
| Async × obligations at suspension | `must_drop` across `await` is Buk's live edge (GENERIC panic-edge, suspension facts) | suspension loan/obligation rules are E1 fixtures, not discovered later; single-thread E1 runtime shrinks the state space |
| Polonius-class ambition vs schedule | Rust still hasn't shipped Polonius | claim is a *named fixture list*, not "Polonius"; escapes are spelled (take/accessor/Handle) |
| Spelled contracts feel verbose | Buk users chose inference for a reason | private inference + `fmt`-inserted contracts on `pub` promotion; verbosity lives at boundaries where it earns |
| Interpreter speed | Jai-class comptime on big derives | budgets as diagnostics; bytecode JIT as implementation escape; E2 bench gate |
| "Simple" creep | every stakeholder adds one feature | keyword budget + P4 agent-need test + anti-goals table are reviewable artifacts, not taste |
| Zig (host language) churn | young std/toolchain | E0 bake-off with Rust fallback; semantics defined host-independently |
| Self-host temptation | dogfooding before std is ready | E3 *trial* with measured go/no-go; Zig compiler remains until beaten differentially |

## 5. Open questions (owner / later eras — not silently decided)

1. `use` cleanup sugar: keep Buk's `use` statement, or only
   `defer x.cleanup()`? (Leaning: only `defer`; one spelling, P1 —
   flagged because it changes thousands of Buk lines' feel.)
2. Sum-type sugar: does `.Circle(r)` leading-dot syntax survive
   contact with the formatter, or is `Shape.Circle(r)` everywhere?
3. Effect rows beyond `fails` (async/alloc as visible rows): rejected
   for E1–E2; worth a research spike in E3 with borrow interaction
   fixtures, or permanently closed?
4. Package hosting/registry: git-only vs registry in E4; needs the
   signed-`.zki` trust design first.
5. Windows-first vs Linux-first runtime backend in E3 (Buk's evidence
   is Windows-heavy; Zaken E1 must CI both or claim neither).
6. Whether `mutview[T]` should instead be spelled `change view[T]`
   for perfect P1 consistency with parameters.

### Unresolved research items (carried verbatim, per P9)

- `roadmap/slices/BKI-INFERENCE-001.md` does not exist as a file; the
  frozen ID lives in the roadmap and a 2026-09-23 reconciliation note.
  Zaken's "no inferred public contracts" should be cross-checked
  against why BKI-INFERENCE was frozen before E1 freezes P3.
- `language/borrowing.md` beyond ~line 619 and
  `compiler/borrow-solver.md` beyond ~line 500 were not opened;
  cited algebra/liveness/projection sections were.
- "No LSP in Buk" is listing-evidenced (no slice, no server project),
  not proven by full-tree search.
- Mojo, Elm's error-design page, Zig's primary error-set text,
  Haskell/Unison effect specifics, Swift SE-0304, and D/Terra
  primaries were covered via secondary sources or snippets; Jai has
  no official spec to open (community primer/wiki/blogs fetched).
  Any E1 document that normatively depends on these must re-source
  them primarily first.

## 6. The decision asked (proposed decision-log entry ZAKEN-001)

> **ZAKEN-001 (proposed).** Adopt this folder as the accepted *design*
> for a clean-break successor language, starting with the E0
> prototype; Buk continues unchanged until E1's exit gate, at which
> point a second owner decision chooses Zaken-primary, Buk-primary,
> or dual maintenance with eyes open. Recommended default: **adopt
> for E0 only** — the bake-off is cheap, timeboxed, and produces the
> evidence (host language, borrow fixture cost, comptime
> incrementality bound) that this document honestly lacks today.
> Because this fixes long-term public semantics, it does not
> auto-ratify; it waits for explicit owner ratification, per
> [AGENTS.md](../AGENTS.md).

Amending any line of [02-principles.md](02-principles.md) or
[09-comparison.md](09-comparison.md) amends the proposal; those two
files are the small surface where "what Zaken is" can actually be
negotiated in one sitting. Start there in review.
