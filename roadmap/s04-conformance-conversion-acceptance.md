# S04 conformance and consuming conversion acceptance

S04 implements bounded CORE-CONFORMANCE-001 and CORE-NUMERIC-001 part A on the S03 base `b806b41b13741f85d9d8b6b4d09064491b713129`. The matching `semantic-generics-interfaces` terminal receipt governs publication. CORE-NUMERIC-001 as a whole remains incomplete: S05 owns delayed integer defaults and the finite numeric/native conversion matrix.

## Implemented behavior

Nominal fulfillment selects an explicit witness first, otherwise an accessible target-owned inherent member, otherwise an interface default only when the candidate set is empty. Signature/mode/receiver mismatches diagnose instead of falling back. Ordinary effect, execution and relation verification checks the selected callable. Source rejects duplicate same-owner method names; the two-compatible-candidate ambiguity check is a bounded selector test, not evidence of source overloading.

Default bodies use the existing ordinary generic function application path, with the exact Self/interface/associated/method parameter prefix. Internal names cannot reserve legal source names or become callable through imported private templates. Projection stores the producer-selected target and explicit/inherent/default kind. HIR and MIR opaque authority reject altered mappings; default identity remains sealed after template erasure. API diff distinguishes changed selection from same-target body edits.

Kernel, both Platform target sources and the Rift/Weave application error wrappers use consuming `From`. Implicit failure conversion selects one nominal safe Direct, infallible, pure, noalloc, no_panic, no_trap member; it uses an ordinary Take call. Explicit calls retain their ordinary Panic/Trap behavior. Catch and attempt see the original failure, and same-domain propagation bypasses conversion. HIR independently checks the selected member; source-free archive verification rejects forged eligibility and same-signature counterfeit edges. Private selected conversions and their declaration owners remain in generic projection closure.

## Executable evidence

Tests are in [NativeTests](../tests/Buk.Tests/NativeTests.fs), [SemanticTests](../tests/Buk.Tests/SemanticTests.fs) and [ProjectionTests](../tests/Buk.Tests/ProjectionTests.fs). The ignored review attestation maps ledger claims to exact executed test names, and the terminal receipt binds reports and counts.

| Invariant | Runnable test | Independent result |
| --- | --- | --- |
| Producer selection | `S04 nominal selection preserves distinct default inherent and explicit results` | 11/22/33 through opaque, generic and erased routes |
| Associated and method arguments | `S04 defaults substitute associated slots and method parameters` | Associated i32 plus distinct i32/bool method applications, native 42 |
| Name hygiene | `S04 default template identities do not reserve source function names` | Legal names and concatenation-equivalent interface/method names coexist, native 42 |
| Imported defaults | `S04 exported unused defaults and producer mapping execute after source deletion` | Original inherent selection plus fresh default instantiation, native 42; hidden template name rejected |
| Incompatible candidate | `S04 nonempty incompatible candidates cannot select a default` | Authority/result/failure mismatches reject |
| Settled callable ceiling | `S04 incompatible settled callable contracts cannot fall back to defaults` | Panic SEM191, Selectable-vs-Direct SEM233 and lending-vs-independent HIR022 reject despite an available default |
| Selected identity authority | `S04 interface default identity must name its executable template`, `S04 default identity is sealed after template erasure` and target/kind mutation cases | Independent HIR/MIR admission rejects altered identity |
| Owned diagnostic | `consuming From preserves allocated diagnostic backing` | String diagnostic survives conversion, native 42; explicit Take source reuse rejects SEM117 |
| Copy retirement | `From Take preserves Copy reuse unless explicitly taken` | Implicit Copy pass preserves binding; explicit Take reuse rejects SEM117 |
| Resource payload | `From preserves resource callback payloads and rejects scoped escape` | Plain callable plus resource transfers and disposes once; native counter/code oracle 42; empty catch rejects SEM175 |
| Implicit eligibility | `implicit From excludes abnormal exits while explicit calls retain them` | Implicit Panic/Trap candidates reject SEM137; explicit Panic exits 101 and Trap remains fatal |
| Failure ordering | `native failure barriers precede one conversion and identity bypasses From` | Native catch/attempt original error and ambient conversion, native 42 |
| Private conversion closure | `private selected From survives fresh source deleted generic instantiation` | Producer i32 and fresh consumer bool instantiation, native 42; private type stays inaccessible |
| Archive authentication | `generic From rejects altered selected eligibility and counterfeit edge` | Rehashed capsule with abnormal eligibility or counterfeit selected edge rejects |
| Consumed backing | `From result cannot borrow storage from its consumed source` | Both a Span-bearing view and owned fixed-array source reject with HIR022 BoundaryAuthorityMismatch |

## Qualification and remaining limits

Native evidence is Windows x64. Source deletion and fresh generic instantiation occur in the same test/compiler process; this does not establish fresh-process distribution or Linux native execution. Both Platform source routes are migrated; target qualification remains separately reported by the numeric-policy lane.

The source-free conversion fixture carries a Copy payload. Owned String and resource behavior have separate source-present native evidence. The resource fixture's scoped captured-callable variants reject SEM299; they do not demonstrate successful escaping captured-resource callbacks. S06 owns the broader direct-callable composition work.

Consumed backing rejection occurs at the verifier boundary as an InfrastructureFailure, before any caller write or escape. It is not a polished source borrow diagnostic or proof of caller-side stale-borrow analysis. Existing `live backing rejects arena generation invalidation` and `arena reset and rewind invalidate descendant generation backing` tests establish relation-model behavior only. There is no claimed executed From-to-arena integration: MIR does not yet supply generation facts to that solver input. S07 retains storage/Scratch obligations.

General associated completion, broader conditional/generic interface shapes and method prerequisites remain restricted. This slice adds no structural conformance, conversion chain, float execution, integer defaulting, or new numeric widths. Whole-Std numeric migration remains S08 in report mode; runtime obligations remain incomplete. The eight production assemblies and existing semantic owners are preserved.
