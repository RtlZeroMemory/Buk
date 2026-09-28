# GPT Astra re-review probes (September 2026)

The key programs of the GPT Astra re-review
([borrow-re-review-2026-09-astra.md](../borrow-re-review-2026-09-astra.md)),
copied from Astra's local evidence directory
(`F:/Buk-worktrees/re-review-astra-scratch/astra-20260928-091301/`, which may
not exist on another machine) by BORROW-RE-REVIEW-001. Each file is in the
borrow-matrix case format; its `expect-verdict` header states the CORRECT
verdict under today's rules, not today's outcome. Findings are merged with the
Claude re-review in
[borrow-re-review-2026-09-consolidated.md](../borrow-re-review-2026-09-consolidated.md).

```powershell
pwsh ./tools/borrow-matrix.ps1 run -Path roadmap/assessments/borrow-re-review-2026-09-astra-probes
```

| File prefix | Finding | Today on `4a212765` (Astra's runs) | Correct |
| --- | --- | --- | --- |
| `a01-inline-change-closure-beside-look-closure`, `a01-p41` | A01 = WC-10 (smaller repro) | accepted, exit 7 | SEM202 |
| `a01-p09-closure-literal-live-view` | A01 with a live span | accepted, exit 7 | SEM202 |
| `a01-p42-bound-capture-control`, `a01-p10-closure-stored-control` | controls (stored writer) | SEM202 | SEM202 |
| `b01-generic-copy-bound-field-overwrite`, `b01-p44-safe-generic-retention`, `b01-p36-generic-element-store` | B01 = IE-04 generalized | MIR057 (bukc exit 5) | accept 42 |
| `b01-p43-field-concrete-control` | control (concrete setter) | accept 42 | accept 42 |
| `c01-unannotated-default-forwards-borrow`, `c01-p47-default-min` | C01 = RR-43 | SEM356 | accept 42 |
| `c01-p48-default-explicit-control`, `c01-p49-slot-control` | controls (stated relation; bodyless slot) | accept 42 | accept 42 |
| `c02-token-twice-source-free/` (`main.buk` + `lib.buk`) | C02 (zero-range SEM125) | SEM125; the zero range shows only in a `.bki`-only build | SEM125 with a located range |
| `c03-p22-carried-argument`, `c03-p23-created-argument` | C03 (SEM125 advice) | SEM125, advice "evaluate in a separate statement" in both | SEM125, advice only where it helps |
| `c04-p51-stringmap-failure-payload` | C04 = FR-03 / DQ-07 | SEM351 at 1:1 | accept 42 |
| `d5-p16-let-token-move` | Astra's decision-5 precision proposal (BA9(6)) | SEM202 | SEM202 today; accept under proposal BA16 |
| `d6-p04-capture-whole-holder` | Astra's decision-6 precision proposal (PP-02) | SEM202 | SEM202 today; accept under proposal BA17 |

**C02 and the source-free harness gap.** The matrix runner builds a
`main.buk` + `lib.buk` directory through an ordinary source-path dependency
(`New-CasePackage` and `Invoke-MatrixCaseSteps` in `tools/borrow-matrix.ps1`),
so it never proves `.bki`-only behaviour. Astra reproduced the zero range with
an F# script that builds the library in-process, hides its source file, and
compiles each consumer with `Service.compilePublishedSourceFree` from only the
`.bki` paths, then links and runs it (same-process publication, because local
projection signing authority is process-scoped). Its core, with the local
paths replaced:

```fsharp
let built = Service.build (root + "/published/app/buk.toml") (root + "/published/out") |> Result.defaultWith (sprintf "%A" >> failwith)
let packages =
    [ key "Buk.Std.Kernel", root + "/published/out/Buk.Std.Kernel.bki", true
      key "Review.Lib", root + "/published/out/Review.Lib.bki", true ]
File.Move(sourcePath, hiddenPath)          // hide lib.buk
match Service.compilePublishedSourceFree target (SourceFileId.create 1) (File.ReadAllBytes consumer) packages with
| Ok compiled -> (* write compiled.Artifact.ObjectBytes, link with lld-link, run *) ()
| Error failure -> printfn "REJECT %A" failure
```

Fix-round group G8 turns this into a real `.bki`-only mode of the matrix
runner (see [BORROW-FIX-ROUND-001](../../slices/BORROW-FIX-ROUND-001.md)).
