# Design Freeze

Buk's foundational language, compiler architecture, package-interface
protocol, ownership/resource model, execution model, and initial implementation
dependency plan are design-frozen for implementation.

The frozen doctrine is: Look/Change/Take and visible call-site `change`/`take`;
inferred local borrowing normalized at public boundaries into a finite relation
algebra; relation polymorphism for generic lending without user lifetime
variables; compiler-owned automatic StorageReclaim distinct from MustDrop and
explicit graceful finalization; complete fallible-Take disposition; typed
failure as control and Result as data; compiler-owned cross-frame Panic cleanup
and fatal no-cleanup Trap; colorless inferred execution with optional published
ceilings and explicit `await`; one Iterator; `func`/`func change`/`func take`;
nominal conformance with exact inherent autobinding; visibly distinct named
static, `opaque I`, and `erased I` boundaries; honest captured storage policy;
and one authenticated logical `.bki` protocol consumed by compiler, LSP, and
API diff.

Preserved for later dependency milestones are HKT, constructor interfaces and
possible type lambdas; general meta, quotes, expand, ProgramView, cross-package
meta and expr providers; Shared/Weak; Smart FFI wrapper automation and complex
retained callbacks; open sums; generative domains; broader channels,
synchronization, native threading and lock-order analysis; SIMD, semantic
vector planning and parallel iteration; TZDB and globalization; specialization;
and LTO/PGO. Deferral removes none of their reserved architecture.

Future design changes require an implementation-discovered correctness defect,
dogfood evidence, measurable usability/performance evidence, or a capability
that cannot compose through these frozen owners. This is the last broad
speculative design pass. Remaining intentionally unresolved language questions:
**none**.
