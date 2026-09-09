# S01 constant and index acceptance inventory

Maintainer reference for the bounded CORE-CONST-001 and CORE-INDEX-001 surface.
The implementation has focused Windows evidence below. Terminal review and S3
are required before publication; their receipt owns terminal validation status.

| Position | Required type | Admission |
| --- | --- | --- |
| Module and lexical local constants | i32, i64, u8, u16, u32, usize, bool | Typed scalar expressions; isolated declaration or sequential lexical scope |
| Inherent constants | Same scalar types | One declaration recipe; exact generic-owner substitution |
| Associated constants and defaults | Same scalar types | Exact interface head and member; declared defaults checked before overrides |
| Const generic arguments | usize | Ordinary expression parser; exact ConstKind and normalized identity |
| Fixed-array type extents and repeats | usize | Known or dependent extent; substitution before executable layout |
| SmallList capacity | usize | Same extent owner; inline/no-spill semantics unchanged |
| C packing operand | usize | Same constant evaluator, followed by existing positive power-of-two/layout bounds |

Ordinary enum cases are tag-only and have no numeric initializer slot. Flags
declarations remain refused (`SEM067`). C bindgen consumes Clang integral enum
values and emits transparent i32 wrappers/accessors; that is not an additional
Buk enum evaluator. Numeric patterns retain their existing literal-only i32
tokens/ranges; named or computed pattern constants are outside this slice and
are not used by implemented Std. Packing is the admitted numeric attribute
operand. Defaults here mean associated scalar defaults, not general typed
metadata payload or ordinary function execution.

A constrained `T.Value` read requires the owning declaration's exact prerequisite
proof. That proof remains necessary when a value occurs only in a signature.
HIR, MIR and package admission check their own typed metadata; successful source
binding alone does not authorize a raw or rehashed artifact. Const identities are
not runtime types. Generic substitution retains original context-owned identities
and rejects unresolved values before executable admission.

The evaluator checks every arithmetic intermediate at its declared width. Failed
and cyclic dependencies, missing or ambiguous selection, invalid defaults and
exhausted work cannot produce a successful partial artifact. Boolean operations
preserve short-circuit execution. General ordinary-function CTFE, new scalar widths,
delayed integer defaulting, typed metadata/derive execution and flags semantics are
separate accepted work, not part of this bounded admission.

Ordinary checked indices evaluate receiver then index once, before payload/store
work. Local, field, nested and applicable temporary receivers share the same place
route. Index values are exactly usize; static out-of-bounds values reject and
dynamic failure follows controlled bounds Panic. Change stores preserve backing
and loan lifetimes; they do not silently Take or destroy a resource element.

Evidence must state Windows versus Linux and same-process versus fresh-process
source deletion explicitly. Full implemented-Std numeric migration remains S08;
this slice does not promote report mode to strict compliance.

The HIR state investigation confirmed that the shared argument checker restarted
from availability before the SmallList index. Typed HIR admitted reuse of an owner
consumed by that index (`93837e289ee94532996e48f1a3150734`); the source neighbor
already rejected with SEM117. Passing the resulting availability into the shared
checker repairs Set and preserves all callers, including ListAdd/ListAddReserved
and ClosedThunk. The three focused cases passed in
`8995b63ccdbe40359949cf0fde95582b`.

Focused index/returned-view/Weave checks passed 54 cases in
`54ccd236b5bc4861aee43e18113be5f2`. Review then identified field suffixes after
indexed mutable views and HIR indexed-argument overlap tracking. Their authentic
neighbors and typed mutation passed in `941877e16aa3470c8252f6019625f83e`;
that whole run had one separate generic-default failure, subsequently repaired.

The 12 import/default/lexical checks passed in
`2dde849ee29a4b4cb99ca75ff786f256`. Dependent associated defaults with concrete
and generic conformances, source-deleted overrides, and import concreteness
passed six cases in `a0a77139009949f1acf1f9e32e545c9b`. Nine final focused const
review checks passed in `52598d6d62e2403096bbb19de12e025c`, including unrelated
MIR parameter substitution and removal of the caller's prerequisite. These
identities record focused execution, not terminal S3 or publication.

The broader const/index/packing/Weave regression executed 698 cases:
696 passed and two import cases failed in `1f0795e4b3304da3b8948fc01e9e4732`.
Those failures led to exact generic interface-member parameter lookup and
imported associated-type slot handling. The repair also retains metadata for
short-circuited const calls without demanding unused executable instances.
All eight matching checks passed in `6a380cd332c44e9ca228a5d73b34a898`, including
the parameter/prerequisite admission mutations. Failures remain recorded rather
than being counted as passing terminal evidence.

The settled const/index/packing/Weave and MIR regression passed all 889 tests,
with zero skips, in `74f070b7a2184041bde043166b1a9168`. Its Release build had
zero warnings and errors. The matching terminal profile additionally owns the
full suite, architecture, HIR/MIR/LLVM verifier lanes, native run, numeric report,
truth and publication receipt.

The first terminal S3 attempt (`78a5d24dfbc246f78a75e7d5219f7a60`) failed:
2,084 passed, 134 failed, zero skipped. It exposed nested view-field wrapping,
late synthesized conformance completion, missing imported callable reconstruction,
and four absent exact identity admissions. The shared-owner repairs passed all
267 focused checks in `93b034601518485fba8b36a5ec91cfd2`, including nested shared
view rejection, default-noop completion and source-free Runtime callable use.
The adjacent const, indexed-field, split-borrow and post-resume bounds cleanup
checks passed all 284 cases in `372a11355103496e9e612645247540f4`, with zero skips.
The failed attempt is not a successful terminal receipt.

The second terminal attempt (`db5e6a80ce09472897173fa8ffc75d1e`) passed 2,165
tests and failed 53, with zero skips. All failures were native Thread carrier
residue: the shared reference observer treated intrinsic signature identities as
executable body demands. The observer now distinguishes those edges only when
retaining Thread carrier bodies, preserving full signature verification and real
call/cleanup dependencies. All 362 RuntimeScope/MIR and adjacent const-reference
checks passed in `1e9e02a58ce84d8f906a54b11f2e6c70`, with zero skips. Neither
failed terminal attempt constitutes a passing receipt.
