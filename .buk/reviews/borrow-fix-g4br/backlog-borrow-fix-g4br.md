# BORROW-FIX-G4BR non-blocking review findings

- (b) `ownedRoot` in `takenFieldSubject` repeats `BodyState.transferAuthority` / `PlaceBinding.borrowedRoot`/`lookParameterRoot`; build it from the PlaceBinding root predicates (review-b.md F2).
- (b) Comment says the moving match spelling is "`match take` of an owned local" (SEM118); say "field transfer, then a match" (review-b.md F3).
- (b) MirLowering.fs HirIs value form passes the whole `is` origin; capture the subject's origin before shadowing (review-b.md F3).
- (b) A field take out of a sealed holder from another module is accepted here and by the call-argument path, while the storage path checks SEM190/SEM176; decide whether that belongs in `wholeOwnerFieldRoot` (review-b.md lenses).
- (c) Missing consumer-context cases: `or`, `not (...)`, match-arm guard (SEM126), expression form `let b = h.F is ...` (SEM048), holder use in `else`, two takes joined by `and`, Copy sibling read after the take (review-c.md F2).
- (c)(a) Newly accepted but uncased shapes: `@cleanup` receiver field take, field of a tuple local `p.0`, `take self` receiver, mixed tuple `(take t, u)`, `.Both(take a, b)`, struct pattern `In { A: take x, K: k }`; array-local element stays SEM207 (review-c.md F3, review-a.md).
- (c) c3 and h1 expectations `SEM207|SEM170` are loose (unconsumed Take parameter adds SEM170); single-ID c3: add `guard.Close();` before `return n` (review-c.md F4).
- `match` over a field with a take arm stays SEM207: MIR lowering of a field-transfer match subject gives MIR026/MIR013 (writer).
- G4B2: a `match` arm that takes out of a field stays SEM207 (MIR cannot lower a field-transfer match subject yet); lift it there (finisher).
- G4B2: `let s = h.UnionField;` is MIR056 on base (`g4br/x1`, marked known-failure) (finisher).
- G4B2, wrong code, pre-existing on 5fd8945d: a Change parameter's token stored into a Take tuple and moved out by `x is (take t, k)` gives two live exclusive tokens (exit 9); TokenReach's carrier closure does not follow the pattern move (`g4br/y1`, marked; review-a.md probe `rev-a/src*/y01-base-tuple-param-is-take.buk`).
- G4BR narrowing (finisher): an `is`-take over a field whose type carries a view or write token, is generic, or leaves a drop-needing residue on the unmatched edge stays SEM207; lifting it needs TokenReach to follow the moved token and MIR to drop the unmatched residue (G4B2).
- Pre-existing, outside this slice: `let s = h.UnionField;` is MIR056 (g4br/x1 marked); `Probe(take SH { S: .Left(Mk(39)) }, true)` is MIR046; a plain-binding Take pass is MIR032 (review-a.md).
