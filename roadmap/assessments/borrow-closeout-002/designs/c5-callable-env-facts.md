# C5 design (coordinator ruling CO-R9): environment facts on callable types

Rows: backlog/FR-05 (SEM359), backlog/FR-06 (SEM357), backlog/IE-40 (+ live-matrix/qualification twins),
the `|| Id(s)` environment-backing precision (rev-exits-bpr256 r1 F2: z10 `let f: func(): Span[i32] = || Id(s);
l.AddReserved(f());`, its let form z10b and field store z11). Verdict NEW (BP-R221).

**Invariant.** A callable value's environment is an input of every invocation with the invocation's mode
(Look for `func`, Change for `func change`, Take for `func take`); every fact a body establishes about it is
stated or inferred exactly like a function's facts about an input of that mode, a fact the callable type does
not state is never read as independence, and the environment's facts resolve, where the closure is created,
onto what its captures hold.

**(a) Callable-value backing at creation (precision; no new atom).** The backing of a callable value is the
union of its captures' backing (the loans and transferred dependencies each captured value carries), plus the
closure object's own storage ONLY when the environment holds a by-value owned capture a view could point into
(a moved or copied owner, array or aggregate with owned storage). EL1's default `SharedBorrow(result, {self})`
then resolves at the caller to that backing: `|| Id(s)` yields a result backed by the caller's array (z10,
z10b, z11 accepted; their write-while-live twins stay SEM202), while a result viewing a by-value captured array
stays backed by the closure object (rejected when it outlives it). This applies equally through a callable of
unknown origin: a helper that invokes its Look parameter `f` and retains the result into `l` infers
`backed_by(l, f)`, and the caller carries `f`'s creation-site backing onto `l`.

**(b) Retention into the environment: `backed_by(self, x)` on `func change` types only.** `x` a Take input or a
non-write-token Look input (BA8/CRS1 receiver rules applied to `self`). Rejected on `func` and `func take`, with
`self` as a source, or a path target (SEM201; BKI223 at import): BA8 forbids Look/Take retention targets, and an
enclosing function cannot name a consumed callable parameter as a target. A known-body (adopted) `func take`
literal still gets the precise effect through creation-site resolution with no atom; an unknown-origin
`func take` that retains stays SEM359 (named limit). **Creation-site carrier:** at creation the closure value's
place is made the carrier of its Change captures' retention: a retention into `self` (at a direct call, or
arriving later through the value's place, e.g. `backed_by(f, it)` in a helper with a Change callable parameter
`f`) lands on each Change capture the body stores into (every Change capture when not inferable), so the
caller's captured place (the list) carries the retained dependencies. This closes FR-05 for
`var f = |take s| l.AddReserved(take s)` and for a type stating `[backed_by(self, s)]`; the existing FR-05 case
(type states no retention) stays SEM359, correctly.

**(c) Transfer out of a consumed environment: `backed_by(result, self)` / `backed_by(failure, self)` on
`func take` types.** The result carries the environment's (a)-backing; `borrows(result, self)` on `func take`
stays rejected (the storage is destroyed). Unstated on a `func take` type: the result path has no source,
SEM357 as today (not independence). Known-body `func take` literals infer it. The existing FR-06 case (a local
typed `scoped func take(): MutableSpan[u8]` with no facts) stays SEM357 under RE3 (a missing reading keeps
spelling identity); the row closes through new valid cases: the stated spelling and an untyped adopted local.

**(d) Failure facts (FR1) on callable types.** `borrows(failure, s)`, `backed_by(failure, s)` over named inputs
and `self` (by invocation mode; a take environment only via (c)), with FAIL-EXIT1 ceiling semantics; unstated =
owned payload (today). IE-40's census case routes through Std.Thread Scope: if accepting it needs only Std
signature changes, that part is carried to the rewrite (BP-R267) and C5 lands the mechanism with a user-level
IE-40 twin.

**Identity, coercion, `.bki`.** The facts are part of the completed reading (RE3, CALLABLE-IDENTITY-EL1-001):
stated and implied spellings are one type and one `.bki` key. Coercion (CALLABLE-WIDEN1 extended): a value's
retention and failure facts within the type's stated ones (SEM359 retention, SEM358 failure); a type stating a
transfer admits a value whose result depends on less. The importer refuses malformed or forged atoms (rules
b-d) with a BKI code. One `.bki` format bump at the integration (CO-INT), shared with C2.

**Twins (must stay rejected).** ie40-scope-fail-span-escape; the CALLABLE-WIDEN1 el1 pins and the readingless
environment twin (SEM357); a closure retaining a scratch-region value into its Change capture (scratch exit);
FR-05 valid forms with a write between call and use (SEM202); FR-06 valid forms with `a[0] = 7` before the use
(SEM202); z10/z10b/z11 with a write of `a` while `l` lives (SEM202); a result viewing a by-value captured array
stored past the closure (SEM351); a retention atom on `func`/`func take` and a forged `.bki` atom per rule;
a Look-captured target reached through a retention (no write authority: rejected at creation).

**Language lines this changes (decision-log row each, in the branch).** `language/borrowing.md` FR1 item ("a
callable type states none ... IE-40"); `language/failure.md` lines 39-40; `language/callables.md` "Borrowed
callable results" ("none for a `take` invocation, which destroys it"; "must be backed by the surviving
environment"; add (a)-(d)). `self` is already the callables owner's name for the environment.

**Order and KILL.** (a) -> (b) -> (c) -> (d), each pushed and mergeable alone. KILL per item: two refuted
attempts at one item stop it with data; (d) is the first to carry at the freeze (Std-routed census case).

## CENV2 rationale (BP-R236, ruling CO-R92)

**Invariant (provenance).** A stored call result keeps the storage its result relation's source path names. A path
that reaches a span or view lends that leaf's referent; any other path lends the named owner's own storage.
`BorrowCalls.lendsFromBorrowLeaf` is the one test. It reads the type at the source path and never a list of
shapes. The store exit uses it here, and FIX-1-2 reuses it for the return exit (#14).

**Why r03 is a limit.** `FirstOf(x: [Span[i32]; 2]): Span[i32] { return x[0]; }` is inferred as
`SharedBorrow(result, {x})`, the same relation as `View2(x)`, which returns a view of `x`'s own storage (r11 and
the `look-owner-storage-view-*` pins crash natively and under the oracle when admitted). `BoundaryPlace.Path`
holds field names only, so no relation can say "an element of `x`". The two callees are indistinguishable at the
caller, so the sound reading is the storage one. Storing `FirstOf(arr)` where `arr` dies first is refused
(`result-element-getter-limit.buk`). Main accepts it, so this is a precision loss, not a soundness change.

**Gate-4 basis.** A fail-closed over-rejection that keeps a demonstrated wrong-code class closed is admitted as a
named limit with a pin and its soundness reproduction (View2/r11). No accepted program becomes wrong.

**Lifting it.** Element paths in relation sources (a relation-4 encoding step, CO-R98) would let inference keep
`x[]` as the source path. `lendsFromBorrowLeaf` would then see the element type `Span[i32]` and admit r03 with no
new rule. That is a NEW mechanism, outside this sprint.
