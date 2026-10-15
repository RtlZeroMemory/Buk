# OWNER-INDEX-001: contiguous owners index and slice as their span

| Field | Value |
| --- | --- |
| Lane | G |
| Minimum review tier | C (place semantics, loans through a forwarding member, projection) |
| Depends on | E0 (BORROW-QUALIFY-001) and E0b (STD-REWRITE-OWNERS-001) of the [Std rewrite plan](../stdlib-rewrite-plan.md), plan §4; DECL-VIEWS-001 (Kernel view declarations); STD-CORE-001 M4 (`SpanSource` and `MutableSpanSource`, SR32); RELATION-SOURCE-001 (the `borrows` facts of `AsSpan`/`AsMutableSpan`). Borrow outcomes: write-token retention at calls (BORROW-CORE-001), FN2 for `Replace(index, take value)` (BORROW-PRECISION-001), DisjointLoans for disjoint indexed writes (FN7). It takes from BORROW-QUALIFY-001's assessment whether owner indexing is qualified; if it is not, this slice builds it under its own Tier-C gate (plan §4). |
| Unblocks | STD-MEMORY-001 M4 (OwnedArray, then List in M5 and SmallList in M6); STD-TEXT-001 M1 (ByteBuilder and OwnedBytes index) |
| Decisions | SR36; SR32; `language/arrays.md` (span element places) |
| Profile | advanced-concurrency once ASYNC-PROTOCOL-001 M1 has landed (SR3) |
| Status | proposed (readiness slice of the [Std rewrite plan](../stdlib-rewrite-plan.md)) |

## Goal

```buk
var scores = try List[u32].WithCapacity(Count, in: arena);
…
scores[0] = 10;                      // write: scores is a var, MutableSpanSource
scores[i] += bonus;                  // one read, one write
let best = scores[0];                // Copy read
let window = scores[1..4];           // Span[u32] borrowed from scores
Normalize((change scores)[2..]);     // MutableSpan through the owner
```

## Why now

- Std containers are Buk code after STD-MEMORY-001, so indexing cannot stay a
  compiler-known List feature. Without this slice,
  `scores.AsMutableSpan()[i] += bonus` is the spelling, which is ceremony
  without information.
- The plan already makes every contiguous owner a span source (SR32). Indexing
  the owner is indexing that span. The semantics, checks and loans exist.

## Design (SR36)

1. **Reads.** `x[i]` and `x[a..b]` on an expression whose type conforms to
   `SpanSource[T]` lower to `x.AsSpan()[i]` and `x.AsSpan()[a..b]`.
   - The read is a place.
   - A Copy element read as a value copies (`arrays.md`). A non-Copy element is
     a place for member reads and Look passing.
2. **Writes.** In a write position, `x[i]` on a type that conforms to both
   `SpanSource[T]` and `MutableSpanSource[T]` lowers to `x.AsMutableSpan()[i]`.
   A type that conforms only to `MutableSpanSource` does not index. Deque is
   such a type: its `AsMutableSpan` rotates the ring. Write positions are
   an assignment or compound-assignment destination and a `change` argument.
   - The receiver needs Change authority: a `var` local, a Change parameter or
     a Change field path.
   - `(change x)[a..b]` gives a `MutableSpan[T]`.
3. **Selection.** The lowering applies only when the receiver type is not itself
   indexable (a fixed array or a view), and only through `SpanSource[T]`.
   Indexing a type that conforms to `SpanSource` at two element types is
   rejected as ambiguous, naming both. The conformances themselves stay legal.
4. **Loans.** The temporary span carries `AsSpan`'s or `AsMutableSpan`'s
   relation facts. So `let first: View[Item] = list[0];` of a non-Copy element
   borrows `list`, and `list.Add(…)` while it is live is SEM202.
5. **No Index protocol.** Maps, sets and user types do not index. A lookup that
   can miss returns `Option` through `Get`, and an insertion is a named call.

## Scope

1. Binder: the index and slice lowering through `SpanSource` and
   `MutableSpanSource` (Design 1–3), keyed on the Kernel interface identities.
2. Diagnostics:
   - a write to an owner without Change authority, naming `var` or `change`;
   - a write through `SpanSource` only, naming `MutableSpanSource`;
   - the ambiguity case.
3. Evidence: native runs for List, OwnedArray, SmallList, ByteBuilder and
   OwnedBytes once those types exist. Until STD-MEMORY-001, the slice uses test
   owners in the corpus that conform to the interfaces.
4. Documents: `language/arrays.md` (owners index as their span),
   `std/collections.md`.

## Out of scope

- A user-definable Index protocol, and map or set indexing (SR36).
- Deque, which is not contiguous. It keeps `Get(index)`.
- The `GetChecked` → `Get` rename of the views and fixed arrays. DECL-VIEWS-001
  and STD-CORE-001 M5 own it.

## Acceptance

1. Read, write, compound assignment and slicing on a test owner that conforms
   to both interfaces produce the same IR as the span forms after inlining
   (STR), with no extra call.
2. An out-of-range index Panics with the span's bounds reason. A reversed slice
   range Panics.
3. A live element view or slice of an owner blocks a mutation of the owner
   (SEM202), and the owner is usable after its last use.
4. A write to a `let` owner is rejected with the Change-authority diagnostic. A
   `SpanSource`-only owner rejects writes.
5. A source-free consumer indexes an owner type imported from another package.
6. Indexing a type with two `SpanSource` conformances is rejected as ambiguous.
   A `MutableSpanSource`-only type (a test Deque) does not index.

## Tests

| ID | Type | Covers | Lanes |
| --- | --- | --- | --- |
| T1 | COR run | acceptance 1, 2 | both |
| T2 | COR fail | acceptance 3, 4, 6 | both |
| T3 | STR | acceptance 1 | both |
| T4 | SF | acceptance 5 | both |

## Std use

List, OwnedArray, SmallList, ByteBuilder and OwnedBytes index and slice from the
milestone that declares them. Paved examples use `list[i]` instead of
`AsMutableSpan()[i]`.

## Adoption list

None.

## Documents and ledgers to update

`language/arrays.md`, `std/collections.md`, `status/language-capabilities.json`
(evidence).

## Flagship use

None directly. bsum's row table indexes through it once the Buk List lands.
