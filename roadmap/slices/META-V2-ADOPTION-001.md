# META-V2-ADOPTION-001: canonical Meta architecture and delivery

| Field | Value |
| --- | --- |
| Lane | L1 / C documentation integration |
| Era / milestone | Era 1 preparation / M0 |
| Minimum review tier | C |
| Depends on | owner ratification of the final Meta design |
| Decisions | MV2 |
| Profile | docs |
| Status | accepted design; completion requires this slice's docs receipt and landing |

## Scope

Adopt the final ordinary-function `const` / `$` / `quote` design in language, grammar,
derive, compiler, source-free, build/FFI, Std serialization and roadmap owners.
Replace conflicting live instructions. Preserve the implemented scalar boundary and
existing ownership/cleanup/authority contracts. Record final product decisions and
bounded prerequisite/acceptance specs, with M1–M3 in Era 2, M4 in Era 3 and M5 in Era
4. Do not publish proposal/review conversation history.

## Acceptance and validation

- One coherent semantic contract across the [delivery index](../meta-architecture-freeze.md)
  and its linked owners; complete era/prerequisite and replacement ownership.
- Current lanes continue; no parser/compiler/Std implementation or capability
  promotion is claimed. Historical evidence remains historical.
- Three distinct final tier-C reviewers cover semantic correctness/source
  ergonomics, compiler/projection/trust architecture, and roadmap/consumer/test
  adequacy. Every reviewer applies the required standards and review lenses.
- `pwsh ./tools/buk.ps1 validate -Profile docs -ReviewReport <report>` checks
  truth, links and diff; `land -Rebase -Receipt <receipt>` publishes the reviewed
  candidate. Report actual main publication separately from accepted design.
