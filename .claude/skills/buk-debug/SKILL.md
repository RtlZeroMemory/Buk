---
name: buk-debug
description: Triage a Buk compiler failure or wrong-code bug - reproduce with a minimal package, read phase dumps (HIR/MIR/LLVM), use explain/facts, locate the owning compiler phase and write the regression. Use when a Buk program fails to compile unexpectedly, miscompiles, crashes the compiler, or a verifier/infrastructure error appears.
---

# Debugging the Buk compiler

## 1. Reproduce minimally

- Write the smallest failing program as a corpus file (see `buk-corpus`) or a
  scratch package under `.buk/product-workers/<slice>/scratch/`. Keep scratch
  packages at the same directory depth as `tests/fixtures/native-spine/*`, or
  write relative `path =` dependencies.
- **Std-dependent programs need an authority grant** on the CLI:
  `bukc authority grant buk.toml Buk.Std.Kernel [more packages…]`. Without it,
  errors appear *inside Std*. The compiler now reports the missing grant
  directly.
- The compiler binary is `src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe`,
  built by `pwsh ./tools/buk.ps1 build`; run it directly to debug (the user
  command `bukc` is the client in the published image, which may use a compile
  host). `bukc build` may rewrite the package's
  `buk.lock`; don't run it inside tracked fixtures without restoring the lock.

## 2. Classify the failure

| Symptom | Phase owner |
| --- | --- |
| `SYNxxx` | Parser: `src/Buk.SourceSyntax/Syntax.fs` |
| `SEMxxx` | Binder/typechecker: `src/Buk.Semantics/Binding/*` (BodyBinding.fs holds expression binding) |
| `HIRxxx` / `infrastructure: HIR…` | HIR lowering/verification: `src/Buk.Semantics/Hir/*` |
| `MIRxxx` / `infrastructure: MIR…` | MIR pipeline, borrow solver inside the verifier: `src/Buk.Mir/*` (`MirFlowVerification.fs`, `MirBorrow.fs`, `Relations.fs`) |
| `BKIxxx` / projection | `src/Buk.Semantics/Projection/*`, `Imports/*` |
| Link errors | `src/Buk.Codegen/LinkPlan.fs`, `src/Buk.Compiler/NativeBuild.fs` |
| Wrong runtime behavior | MIR lowering (`MirLowering.fs`) or LLVM (`src/Buk.Backend.Llvm/*`) |

## 3. Look at the phase facts

```powershell
bukc emit hir buk.toml
bukc emit mir buk.toml
bukc emit llvm buk.toml
bukc explain ownership|failure|storage|borrow|execution --json buk.toml
bukc facts check|allocation|borrow|iterator|ownership|failure buk.toml
```

- Compare the dump of the failing program with a minimally different passing
  program.
- The first phase where the facts diverge from the spec is the owner.
- If the same symptom appears again after a fix, stop and map the facts across
  phases before editing again.

## 4. Fix and pin

- Fix the owning mechanism, never the symptom site: no special cases keyed on
  names or spellings.
- Add the corpus case (or a focused F# test for internal APIs) that fails before
  the fix.
- Search sibling paths that share the owner (`Grep` for the same helper) and add
  one negative neighbor case.
