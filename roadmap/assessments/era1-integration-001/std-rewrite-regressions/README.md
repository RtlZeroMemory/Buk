# Std-rewrite must-pass regressions (ERA1 FR1/FR2)

Owner direction (9 October 2026): the Std rewrite moves List, SmallList, OwnedArray and
the other containers from the compiler into Std. A defect reachable only through the
compiler-owned container intrinsics and terminators was not fixed in the ERA1 integration;
it is superseded by the Std rewrite, which must make each program below pass with the
stated outcome. Each row also names the applicability probe that showed the defect does
not occur outside those containers. The record's section "FR1 superseded by the Std
rewrite" in [integration-record.md](../integration-record.md) owns the dispositions.

Every program is a single `src/main.buk` of an executable package with the listed `lib/`
dependencies (`Std.Kernel`; also `Std.Memory` where the program imports it). "Today"
is the outcome on the ERA1 integration candidate (FR2, 9 October 2026).

C7 (`Push(change arr[j].L, k)` through a List field) is no longer superseded: FR2 R2-1
fixed it at `MirLowering.materializeFreshTokenProjection` with corpus cells
(`run/borrow-precision/variable-index-change-list-field`,
`fail/borrow-precision/variable-index-change-list-field-live-span`).

| Item | Program | Must-pass outcome | Today | Applicability probes (outside the containers) |
| --- | --- | --- | --- | --- |
| B1-R4 (s5 n9) | [n9-list-token-for-take.buk](n9-list-token-for-take.buk): a MutView token stored with `List.AddReserved` and consumed by `for x in take xs`, written with a span of `a`, which dies first | rejected with SEM202 (the written token outlives `a`) | accepted, exit 1 (wrong code: a dangling span is read) | [probe-r4u1-user-iterator-token.buk](probe-r4u1-user-iterator-token.buk), [probe-r4u2-user-iterator-token-literal.buk](probe-r4u2-user-iterator-token-literal.buk), [probe-r4u3-concrete-iterator-token.buk](probe-r4u3-concrete-iterator-token.buk): a user consuming iterator cannot yield a stored token (rejected: SEM207 at the move out of `change self`, with follow-on SEM203, SEM100, SEM105). The user generic container and fixed-array forms reproduced and were fixed in FR1 (B1-R4 row) |
| C6 | [c6-list-field-span.buk](c6-list-field-span.buk): `Elem(arr, i)` returns `arr[i].L.AsSpan()` with `L: List[i32]` | builds and runs, exit 42 | internal error MIR062 (relation contract not produced) | [probe-c6u-user-array-field-span.buk](probe-c6u-user-array-field-span.buk) (`L: [i32; 2]`) and [probe-c6v-user-span-field.buk](probe-c6v-user-span-field.buk) (a span field): build and run, exit 42 |
| C6 (soundness twin) | [c6-list-field-span-mutated.buk](c6-list-field-span-mutated.buk): the same span kept live while `Push(change arr[0].L, k)` grows the List (s5 i_m) | rejected with SEM202 at 14:21 (the List is changed while `s` borrows from it) | internal error MIR062 | [probe-c6u-user-array-field-span-mutated.buk](probe-c6u-user-array-field-span-mutated.buk): SEM202 at 10:21 |
| C8 | [c8-smalllist-set-call-result.buk](c8-smalllist-set-call-result.buk): `try s.Set(i, Mk(7))` on a `SmallList[List[u8], 4]` with a call-result value (deps Std.Kernel, Std.Memory) | builds and runs, exit 42 | internal error MIR015 (invalid failing invoke target) | [probe-c8u1-user-fallible-call-result.buk](probe-c8u1-user-fallible-call-result.buk) (a user method and function, `Box.Create`) and [probe-c8f-failure-constructors.buk](probe-c8f-failure-constructors.buk) (failure struct, union case and set constructors): build and run, exit 42 |

The general precision variant of C6, `Items(arr[i].L)` with a user struct `L` (a false
SEM351, pre-existing on main), is not container-only: it is BORROW-PRECISION-SURVIVORS-001
Survivor 3 (FR2 R2-11), pinned by corpus cells.
