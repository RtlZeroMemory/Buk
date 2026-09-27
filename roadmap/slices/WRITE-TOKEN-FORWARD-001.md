# WRITE-TOKEN-FORWARD-001: a write token forwarded through generics and closures keeps its write

| Field | Value |
| --- | --- |
| Lane | M (borrow story) |
| Minimum review tier | C (borrow and ownership) |
| Depends on | [CALL-ACCESS-002](CALL-ACCESS-002.md) (slice M6), [ARGUMENT-CLOSURE-LOAN-001](ARGUMENT-CLOSURE-LOAN-001.md) (slice M3) |
| Decisions | P1, OD2b, BA2, BA3, BA5 |
| Profile | stdlib-core |
| Status | landed as BORROW-STORY-001 slice M8 (BA5: this file is the spec) |

## Goal

M6 made a callee's write through a write token it holds by Look (`MutableSpan`,
`MutView`) a Change of the token, but only where the token's type is visible.
Two forms still wrote under a live shared view and ran (P1, M6 review (a) F2 and
(c) F2): a token forwarded through a generic `T` or an associated type, and a
closure that captures a token and forwards it by Look. OD2b's other half, that
a token reached through a Look container cannot regain write authority "through
forwarding, aliases, generics, callables or `.bki`", also failed for generic
code.

## Items

1. **Generic forwarding.** A generic body is summarized once, before
   substitution. The summary walk (`FunctionSummaries.inferAccessSummary`) reads
   a type parameter or an associated type (`T.Item`; the binder's
   `undeterminedType`) like a write token: a Look pass of such a value is a
   Change of the passed place. Each instance's summary is specialized by one rule
   beside the authority table (`AccessSummary.instantiate`, `Buk.Base`), applied
   where MIR materializes the instance (`MirMaterialization`): a Change of a Look
   parameter whose substituted type is not a write token is a read. The admissions
   of a template's summary (MIR061 `MirContracts.validAccessSummary`, BKI201
   `ProjectionIndexVerify` and `ProjectionGenericVerify`) admit a Change on a Look
   parameter of undetermined type; every instance meets `AccessSummary.admits`
   exactly. Rejected alternative: the caller treating a generic's Look token
   argument as written whatever the summary says, which would reject read-only
   callees and put the access in two owners.
2. **Closures.** A directly held write token captured by Look lends exclusive
   referent authority to the closure (OD2b, callables.md), as a Look pass to a
   callee does. One rule (`MirBorrow.captureAuthority`) makes that capture
   exclusive for every capture-loan consumer (`captureDependencies`: carried
   loans, call-entry conflicts, stored closures; the structured-child
   reservation), and building the closure writes the token, so a live view
   derived from it conflicts there (SEM202) and a view created while the closure
   is live conflicts with the closure's loan. Choice: the rule does not read the
   closure body, so a read-only closure that captures a token under a live shared
   view is SEM202, like a callable call without a summary under M6.
3. **The shared downgrade in generic code.** A generic body can reach a token
   through a Look container (`G[T](b: Holder[T], g) { g(b.V); }`), which the
   binder cannot see before substitution. MIR checks every instance: a write
   through a token lent by Look (a callee's Change, a Look pass without a
   summary, a Look capture) whose place lies under a Look parameter that is not
   itself a token is the user rule `SharedTokenWrite`, SEM202 in the generic body
   ("shared access cannot lend a mutable view or span"). A local that holds a
   value read from under such a parameter (`let t = b.V; g(t)`, captured or
   forwarded) is the same downgrade (OD2b "aliases"; `MirBorrow.sharedRoots`,
   flow-insensitive, so fail-closed). A container held by Change or Take keeps
   its token's authority, and so does a local copy of its token; a closure that
   only reads `h.M` captures `h` by Look, so it reaches the token through a
   shared capture (SEM202, as the binder rules for a captured local container),
   and capturing the token itself (`let m = h.M; Invoke(|| W(m))`) writes.
4. **One write-token test per layer.** The binder (`SemanticBorrowTypes.writeToken`,
   used by `FunctionSummaries` and `BodyBinding`) and MIR
   (`MirParameterPassing.writeTokenDefinition`, used by `MirContracts`) each read
   one definition. `readArguments` receiving its passing from the call's owner
   stays on the backlog.
5. **An owned array held in a field (main regression from M7).** Since M7 an
   owned array carries the loans its initializer's elements hold, but HIR
   relation inference read any collection creation as independent, so a struct
   holding such an array (`Holder { Values: OwnedArray[StringView].Create(n,
   |i| Text(bytes)) }`) was inferred `Owned` and MIR061 rejected the valid
   program as an escape (FfiTests "owned arrays of intrinsic string views retain
   their backing", wrapped). One helper (`HirRelations.ownedArrayInitializer`)
   now gives both the facts walk and the independence test the initializer, so
   the struct borrows `result.Values` from the parameter. The escape check is
   unchanged.

## Acceptance

| Case (tests/corpus/.../memory-safety/write-token-forward-*) | Expected |
| --- | --- |
| fail/-generic-callable, -generic-explicit, -generic-nested, -generic-closure-literal, -associated-type | SEM202 at the call (exit 7 before) |
| fail/-closure-invoke, -closure-block, -closure-nested, -closure-generic, -closure-generic-callee | SEM202 at the call (exit 7 before) |
| fail/-closure-local, -closure-created-before-view | SEM202 at the conflict, and the pinned duplicate at the closure call (exit 7 before) |
| fail/-generic-container-downgrade, -container-element, -container-nested, -container-closure, -container-summarized | SEM202 in the generic body (exit 7 before) |
| fail/-generic-container-let-alias, -let-alias-closure, -let-alias-forwarder | SEM202 in the generic body (exit 7 before) |
| fail/-closure-change-container | SEM202 at the closure (exit 7 before) |
| run/-generic-after-last-use, -associated-after-last-use, -closure-after-last-use, -generic-non-token-shared-view, -generic-shared-token-shared-view, -associated-non-token, -generic-container-non-token | exit 42 |
| run/-generic-write-visible, -closure-write-visible, -generic-container-change, -generic-container-owned, -generic-container-change-let-alias, -closure-change-container-token | exit 7 |
| run/carried-loan-owned-array-field-parameter-backing, -owned-array-local-field-parameter-backing | exit 42 (SEM351 before) |
| fail/carried-loan-owned-array-field-local-escape | SEM351 at the return |

The programs of `tests/borrow-matrix/m8/` state the same verdicts, with the
source-free copies (`sf-`: the forwarder, the associated-type forwarder, the
closure's caller and the container downgrade in a library) and two boundaries
that admit either verdict (a read-only forwarded callable, a read-only closure).
No case produces `internal compiler error` or `infrastructure:` text.
