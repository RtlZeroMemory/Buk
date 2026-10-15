# VIEW-PLACES-001: views behave as places for operators and patterns

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (place semantics, borrow facts, binder and MIR lowering) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; DECL-VIEWS-001 (the referent-first rule resolves over its declaration-keyed member table; bundle (a) lands before bundle (b)); MEMORY-SAFETY-003 (landed: view writes, `MutView.Get`/`Set`/`Replace`, the span compound-assignment rule); entry gate E1. Borrow outcomes: write-token retention at calls (BORROW-CORE-001), FN2 `prior_backed_by` for Replace (BORROW-PRECISION-001), DisjointLoans for disjoint destructured leaves (FN7; BORROW-BASELINE-001 and BORROW-CORE-001). It takes from BORROW-QUALIFY-001's assessment whether views as places is qualified; if it is not, this slice builds it under its own Tier-C gate (plan §4). |
| Unblocks | STD-CORE-001 M5 (iteration with destructuring); STD-SYSTEM-001 M3 (guard tokens); STD-COLLECTIONS-001 M1 (the paved `GetOrInsert` form); every later paved example that mutates through a token or calls a member through a view |
| Decisions | SR35; OD2b; BA10; MR3 and MR4 (member lookup); `language/arrays.md` (compound assignment evaluates its destination once); `language/generics-interfaces.md` (no textual repeated-place desugaring) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3) |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

Code that holds a write token mutates through it like a place, while the token
keeps every loan and invalidation it has today:

```buk
let count = try counts.GetOrInsert(word, 0);   // MutView[u32]: counts is exclusively lent
count += 1;                                     // one read, one write

for (name, score) in rows.Mut()                 // rows: List[(StringView, u32)]; leaves are tokens
{
    score += Bonus(name);                       // Bonus takes a StringView: the Copy read applies
}

for (word, count) in rows.Iter()                // through a View: leaves read like fields
{                                               // word: StringView, count: u32
    try output.PrintLine($"{word:<16} {count:>6}");
}

let members = try groups.GetOrInsert(team, List[Member].Create(in: arena));
try members.Add(member);                        // List's Add through the token (referent first)
```

## Why now

- `count.Set(count.Get() + 1)` is the ugliest line in the paved collection code,
  and it carries no decision. The token, its exclusivity and its lifetime are
  already explicit at the `let`.
- `for (word, count) in rows.Iter().Copied()` copies whole items only so that a
  pattern can see their fields. Field reads through views already work
  (`BodyBinding.fs`, `run/memory-safety/g4b-v6-view-match-read.buk`), and so do
  implicit Copy reads (`run/fixed-array-sum.buk`). Destructuring through a view
  has a binder route but no evidence.
- MEMORY-SAFETY-003 landed the write half: `MutView.Get`, `Set` and `Replace`,
  and `span[i] op= v` with its evaluate-once rule. This slice extends that rule
  to the token itself and to field paths, and adds evidence for patterns.

## Design (SR35)

1. **Compound assignment through a write token.** In `t op= e`, the destination
   `t` may have type `MutView[T]`, provided it is a directly held token: a local,
   a parameter, a loop item or a pattern binding, and not a shared downgrade
   (OD2b).
   - The destination is evaluated once, then `e`.
   - The referent is read; `T` must be Copy, or the error names the payload type.
   - The operator applies under the scalar rules (checked arithmetic,
     `generics-interfaces.md` once nominal arithmetic lands).
   - The result is written under `MutView.Set`'s obligation rule. A Copy
     payload is obligation-free.
   - A token has no operators, so `op=` on a token has no other meaning.
2. **Plain assignment is unchanged.** `t = value` with `t: MutView[T]` is a token
   assignment (`borrowing.md`). A payload value on the right is a type error
   that suggests `t.Set(value)`. Whole-referent stores stay `Set(value)` and
   `Replace(value)`.
3. **Field and element paths.** `v.Field op= e`, `v.A.B op= e` (through a
   `MutView`) and `span[i].Field op= e` follow the same rules. Each destination
   evaluates once, left to right, before the read.
4. **Destructuring through views.** A tuple or struct pattern matched against a
   view binds each leaf the way a field read through that view does:
   - **Through `View[T]`**, a leaf follows the existing rule for field reads and
     patterns (`control-patterns.md`: "the scrutinee's ordinary Look/Copy
     disposition"). A Copy leaf binds its value, and any other leaf binds a
     `View` of the leaf. A shared loan freezes the referent, so the value cannot
     differ from the view. This adds tuple and struct destructuring with
     evidence, and changes no existing semantics.
   - **Through a directly held `MutView[T]`**, every leaf binds a `MutView` of
     the leaf, Copy or not. The leaves are disjoint exclusive projections, so
     `for (name, score) in rows.Mut() { score += 1; }` writes the element.
     Reading a Copy leaf as a value uses the implicit Copy read. This amends
     `control-patterns.md`, where a MutView scrutinee matched through Look gave
     read-only bindings. Existing corpus cases with a MutView scrutinee are
     migrated and listed in the adoption list. Generic inference on such a leaf
     sees `MutView[T]`.
   - The rule applies in `let`, `for`, `match` and `is` patterns. Case patterns
     through views already work.
   - No binding copies a leaf that could be written, so a write through a
     destructured `Mut()` item never lands on a copy.
5. **Member calls through views** (new member-resolution semantics, recorded in
   SR35).
   - On a `View[T]` or `MutView[T]` receiver, lookup first searches the
     referent `T` under MR3 (inherent, then conformance members). The receiver
     passes with the view's authority: Look for `View`, and Look or Change for a
     directly held `MutView`, including a temporary token such as
     `guard.GetMut().Pop()`.
   - The view's own members (`Get`, `Set`, `Replace`, `AsPtr`) apply only when
     `T` has no member of that name.
   - A token member that a referent member shadows is reached through the
     type-qualified form `MutView.Set(token, value)` (MR4).
   - The rule resolves over DECL-VIEWS-001's declaration-keyed member table,
     which this slice depends on: the view's own members are the table's
     entries for the view declaration, and the referent's are its MR3 members.
     Building it on the deleted binder spelling arms is not an option.
   - This replaces the binder's whitelist of owner members forwarded through
     views (`BodyBinding.fs`, "every other member keeps the view as its
     receiver"). It follows the lesson of Rust's `Rc::strong_count`: a wrapper's
     own operations must not shadow its payload's API.

## Scope

1. Binder: the compound-assignment destination rule (Design 1 and 3) and its
   diagnostics: a View token (SEM122 family), a non-Copy payload, a downgraded
   token, and plain assignment of a payload value to a token. The
   referent-first member lookup through views (Design 5), replacing the
   forwarding whitelist.
2. MIR: lower the referent compound assignment to one read and one write
   through the token. Reuse the span element path and `MirViewReplace`'s
   obligation checks. No new MIR operator.
3. Patterns: projection patterns through `View` and `MutView` (Design 4), with
   field-sensitive child loans (the existing partition and disjointness
   machinery) and the BA10 borrow of the matched place.
4. Corpus and native evidence for every cell of the acceptance list.
5. Documents:
   - `language/borrowing.md`: compound assignment through tokens, and member
     calls through views;
   - `language/arrays.md`: element-field compound assignment;
   - `language/control-patterns.md`: destructuring through views, and the
     MutView amendment;
   - `language/generics-interfaces.md`: the referent-first lookup beside MR3.

## Out of scope

- A deref glyph, a place-binding keyword, `=` that writes through a token, and
  `for change`. SR35 rejects all of them.
- Indexing owners. That is OWNER-INDEX-001.
- Operators on nominal payloads (CORE-ARITHMETIC-CONFORMANCE-001). The rule
  applies to them unchanged when they land.

## Acceptance

1. A corpus function `Slot(change table: [u32; 4], index: usize): MutView[u32]`
   gives `let count = Slot(change table, 2); count += 1;`. It runs natively, and
   MIR shows one read and one write through the token. Every compound operator
   on every integer width works through a token. STD-COLLECTIONS-001 M1 adds the
   `GetOrInsert` cell when HashMap exists.
2. The token is evaluated once when the destination expression has a side effect
   (a counter incremented in a helper that returns the token).
3. While `count` is live, any use of `table` is SEM202. After its last use,
   `table` is usable again.
4. `var count = Slot(change table, 2); count = 5;` is a type error whose note
   suggests `Set`. `var t = Slot(change a, 0); t = Slot(change b, 0);` moves the
   token.
5. `v += 1` with `v: View[u32]` is rejected, and so is compound assignment
   through a shared downgrade. A non-Copy payload is rejected with the
   payload-type diagnostic.
6. `for (word, count) in rows.Iter()` binds `StringView` and `u32` (field-read
   rule), and a non-Copy leaf binds a `View`.
   `for (name, score) in rows.Mut() { score += 1; }` writes the elements, and a
   generic call on `score` infers `MutView[u32]`.
7. `let (left, right) = pair;` through a `MutView[(u32, u32)]` gives two
   disjoint tokens that may be written in either order. Holding `left` and
   writing through the pair is SEM202.
8. `entry.Hits += 1` through `MutView[Stats]` and `span[i].Total += amount` run,
   and each evaluates once.
9. Member calls through views:
   - `list.Add(x)` through a `MutView[List[u32]]` local and through a temporary
     token both mutate the referent;
   - `view.Count()` through a `View[List[u32]]` reads it;
   - a payload with its own `Set` (a test owner `Table.Set(key, value)`)
     resolves `token.Set(k, v)` to the payload's member;
   - `MutView.Set(token, value)` reaches the token's;
   - a member that exists on neither is the usual missing-member diagnostic.
10. Source-free: a consumer of a package whose function returns `MutView[u32]`
    gets the same acceptance from the `.bki` alone.
11. A referent member that takes `change self` called through a `View[T]` is
    rejected with the Look-authority diagnostic (the view's authority applies,
    not the referent's).
12. Source-free: referent-first lookup through a `View` and a `MutView`
    (including a shadowed `Set` and `MutView.Set(token, value)`) resolves the
    same against `.bki`-only dependencies.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR run | acceptance 1, 6–9 | both |
| T2 | COR fail | acceptance 3–5, 7 | both |
| T3 | STR | one read and one write per compound assignment (1, 2, 8) | both |
| T4 | UNIT | binder diagnostics and pattern authority (4–7) | both |
| T5 | SF | acceptance 10 and 12 | both |
| T6 | COR fail | acceptance 11 | both |

Each new F# test file gets its `development/test-affinity.json` rule.

## Std use

- STD-COLLECTIONS-001: `let count = try counts.GetOrInsert(word, 0); count += 1;`.
- STD-SYSTEM-001: `let value = guard.GetMut(); value += 1;`.
- STD-CORE-001 M5: `for (index, line) in text.Lines().Enumerate()` and every
  destructuring loop in the Std examples.

## Adoption list

Paved examples written before this slice use `Set(Get() + 1)` and `Copied()`.
The sprints list them here, and this slice's landing retires them.

## Documents and ledgers to update

`language/borrowing.md`, `language/arrays.md`, `language/control-patterns.md`,
`std/formatting.md` (holes read Copy views, through INTERP-002),
`status/language-capabilities.json` (evidence; no state change without passing
tests).

## Flagship use

bsum's group counting uses `count += 1` through `GetOrInsert`
(STD-COLLECTIONS-001's flagship use).
