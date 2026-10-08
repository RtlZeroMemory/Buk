# RECURSIVE-TRAVERSAL-001: iterative traversal of recursive structures

| Field | Value |
| --- | --- |
| Lane | C |
| Minimum review tier | C (borrow solver, pattern binding, derived conformances) |
| Depends on | [RECURSIVE-STORAGE-001](RECURSIVE-STORAGE-001.md) |
| Unblocks | stack-safe user algorithms over lists and trees (search, append, cursor walks); constant-stack derived `Eq`/`Hash`/`Ord` on list spines |
| Decisions | RS5 (the deferred derive half); the accepted borrowing and view-pattern design is unchanged |
| Verdict | **NEW.** The surface is accepted design in [borrowing](../../language/borrowing.md) and [control patterns](../../language/control-patterns.md), but it is not implemented; nothing here repairs an implemented mechanism. |
| Profile | stdlib-core |
| Status | proposed by the RECURSIVE-STORAGE-001 design (8 October 2026); not yet specified for implementation |

## Goal

Make loops over recursive structures expressible, as the accepted design already
describes:
- [borrowing](../../language/borrowing.md) admits "loop-carried reborrows" and
  discriminant-sensitive payload places;
- [control patterns](../../language/control-patterns.md) defines view patterns.

Then let derived comparison follow a list spine in constant stack.

```buk
func Last(list: Node): i32
{
    var cursor: View[Node] = ...;              // a view of `list`
    while cursor.Next is .Some(next) { cursor = next.Get(); }
    return cursor.Value;
}
```

## Why

After RECURSIVE-STORAGE-001, user code can traverse a recursive structure only
by recursion, so its native stack grows with depth. Derived `Eq`, `Hash` and
`Ord` are claimed safe to N = 1,000 levels. Reclaim already runs in constant
stack on list-shaped data, and user traversal and derived comparison should be
able to as well.

## Scope sketch (to be refined into acceptance)

The probes R6 and R8 in the appendix of
[RECURSIVE-STORAGE-001](RECURSIVE-STORAGE-001.md#appendix-a-probe-findings-8-october-2026-integration-head-21136a26)
give the current failures.
1. A pattern binding of a borrowed place is a loan of that payload place, and
   a view derived from it carries the scrutinee's relation. It may outlive the
   arm while that loan lives. Today it borrows the binding and cannot escape the
   arm (SEM202).
2. View patterns: matching a non-Copy field through a `View` or `MutView` binds
   a `View` or `MutView` of the payload. Today this is SEM206.
3. Loop-carried shared cursor views over recursive structures, and exclusive
   cursors that reborrow through `MutView` across iterations.
4. A `MutView[T]` argument for a `change T` parameter, since `MutView` "grants
   Change". Today it is SEM019.
5. The derive generator emits the self-recursive tail member of `Eq`, `Hash` and
   `Ord` as a loop over the spine, using only items 1–3. This gives
   constant-stack derived comparison of list spines. Derived code stays
   ordinary checked code with no privileged route.
6. A `for` loop over an explicit `IntoIter()` call on an obligation-free
   collection, such as `for item in outer.IntoIter() { … }` with
   `outer: List[u8]`, is SEM164 "use requires a MustDrop initializer". The
   form `for item in take outer` works. Decide whether the explicit form is
   admitted, and make the diagnostic or the admission consistent.

Every item reuses the existing owners: BodyBinding pattern binding, place facts
and relation inference. No new source syntax.
