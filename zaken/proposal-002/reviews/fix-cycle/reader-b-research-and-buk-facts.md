# Fix cycle: full read of research/03, 05 and 08, and Buk fact checks

Reader: Opus 5.5, medium effort, read-only (`buk-reviewer`). Buk HEAD `3cf422e1c`.

This reproduces the report as delivered. Dispositions are in the fix report's matrix (NEW-RS*-n rows).

**Headline.** Most numbers hold. The real problems are three:
- the "36× the compiler" framing;
- several research recommendations that were reversed without acknowledgement;
- two heap and allocation figures that are attributed to F#, where Buk's own gate attributes them to Buk code.

## Report 03: Buk Std, modules and tooling

- **NEW-RS03-1 [major, Buk count].** `find lib -name '*.buk'` returns 56 because 17 packages contain a `.buk` cache
  directory, so the total is 39 real files plus 17 directories. Report 03 line 38 leaves this unexplained, and
  research/02 line 18 guesses "other file types". 03's own command (no `-type f`) does not reproduce its 39.
- **NEW-RS03-2 [minor].** 03 measures 259,473 compiler lines with `find src -name '*.fs'`: 310 files, including
  generated `obj` files. The proposal's tracked figure, 259,305, is correct, but 03 §0 disagrees with the chapters.
- **NEW-RS03-3 [minor].** Diagnostic codes:
  - 03 says about 850 and leaves out ABI 22, SVC 16, LLVM 7 and CGN 5.
  - 01 says 892 in 16 families.
  - `[A-Z]{2,4}[0-9]{3}` gives 906 tokens in 24 prefixes; the top 16 families sum to 897.
  - SEM = 345 holds.
  - The count depends on which prefixes are included.
- **NEW-RS03-4 [minor, internal contradiction].** §3 calls grants "a Windows-only crypto dependency", but its own
  facts (FfiBindgen.fs:84-101) show other hosts use HMAC-SHA256.
- **NEW-RS03-5 [external, recalled].**
  - "As Cargo/Go treat `unsafe`/cgo" as manifest facts is loose. Cargo has no permission for a dependency's
    `unsafe`, and `[lints] unsafe_code` covers your own crate only. Go enables cgo through `CGO_ENABLED` or build
    tags, not `go.mod`.
  - "Most fast-building languages ship typed HIR/AST for generics" is doubtful. Rust ships MIR in rmeta, and Go
    ships its unified IR. The difference from Buk is *re-verification*.
- **NEW-RS03-6 [should have used].** 03 records Buk's charter law "no Try twins" and the linter that rejects them
  (`F:\Buk\std\charter.md:75`). Yet:
  - D-96, 10-stdlib.md:115 and design/12-std.md:552 adopt Try twins;
  - report 05 H9 designed `Allocator { type Failure }` specifically to avoid them;
  - no chapter, and no row of 18, records that the Buk rule was dropped, or why.

## Report 05: errors and async

- **NEW-RS05-1 [major, reversed without acknowledgement].**
  - Chapter 05 §5.2 makes `panic` run *nothing* and cites Midori.
  - Report 05 §1.2 argued that panic runs infallible cleanup and then terminates. It answered the Midori argument
    in advance and cited Austral's lock-file leak.
  - Chapter 05 cites report 05 as its basis but never states that it inverts the report's exit table.
  - The report's `Scope.Isolate()` for servers was dropped (D-Q7) without that note either.
- **NEW-RS05-2 [major, recorded but under-argued].** D-Q4 (stackful tasks) contradicts 05 §2.3. Two of the report's
  arguments get no real answer:
  - **(a) The mandatory runtime.** Chapter 07 §7.7 starts an M:N scheduler for every `Main`. §7.8 lists no cost
    to non-concurrent programs, and no binary-size or startup figure appears.
  - **(b) Foreign calls on a reserved stack.** Chapter 07 calls 256 KiB "large". The Windows default thread stack
    is 1 MiB, and 05's realistic range was 64 KiB–1 MiB. The M1 abandonment criteria (07 §7.11) do not measure FFI
    stack depth.
- **NEW-RS05-3 [minor].** 05 recommends inferred private `fails`, a one-step `From` and `wrap`. Chapter 05 R1/R2/R4
  drops them, with reasons given (P3), but does not mark them as departures.
- **NEW-RS05-4 [external, recalled].**
  - Zig's error-return traces are on in Debug **and** ReleaseSafe, not debug only.
  - `errdefer |err|` exists.
  - Java Loom's `synchronized` pinning was removed by JEP 491 (JDK 24).
  - "cgo ≈160 ns" comes from a 2018 paper, and modern cgo is several times cheaper; 07 §7.8 repeats the number.
  - "Go has no propagation marker" is misleading, since `return err` is the marker.
  - The WebAssembly stack-switching status is probably outdated.
- **NEW-RS05-5 [should have used].** Experiments 4.6 (an `await` vs stackful usability A/B) and 4.7 (deterministic
  scheduler reproducibility) were not carried into 07 §7.11.

## Report 08: implementation language and agentic-first

- **NEW-RS08-1 [major, contradicted by the cited source].** 08 and chapter 11:43 blame "a GC heap that grew 27%".
  - gate.md:217-218 assigns that growth to the "LibraryCompilationMemo physical-product retention REPAIR", which
    is Buk cache retention.
  - gate.md:228 calls the host's 25.49 GB per edit (up from 12.76 GB) "**unattributed**".
  - Both are treated as inherent F# costs.
- **NEW-RS08-2 [major, missed in-repo evidence].** 08 marks F#-on-NativeAOT "[unverified]". But
  `F:\Buk\src\Buk.Client\*.fsproj:7` has `<PublishAot>true</PublishAot>`. That proves it for a 995-line F# client,
  not for the compiler.
- **NEW-RS08-3 [major, dropped fallback].**
  - 08 §A.6 requires a time-boxed dual Rust/Go prototype with switch conditions: `cargo check` > 3 s,
    rounds-to-green > 1.5× Go, or `Rc<RefCell>`/`unsafe` needed in the IR.
  - D-Q5's fallback column is "—", contrary to 17's preamble.
  - M0 builds Rust only.
- **NEW-RS08-4 [minor].** Chapter 11:37 says TypeScript 7 gives "8–12×". 08's figures run from 9.3× to 13.5×.
- **NEW-RS08-5 [minor].** AF-L1 drifted: 08 budgets 25K + 15K tokens, while chapter 13:46 says 35K + 15K.
- **NEW-RS08-6 [external, recalled].**
  - OCaml 5.3 restored the MSVC port, so the C5 = 2 "M" score is outdated.
  - The Zig Windows self-hosted backend status dates from June 2025.
  - The U list (Odin and Jai in C++, and so on) stays recalled.
- **NEW-RS08-7 [should have used].** gate.md:134 shows a 50K-line *cold* build through the host at 1.63 s, while a
  one-body host edit takes 10.66 s. The edit cost is incremental invalidation and replay, not raw compile cost.

17.4's claim that recalled facts support no decision broadly holds. D-Q4, D-Q5 and D-Q7 rest on cited or Buk
evidence. The exceptions are outdated cited figures (160 ns, Loom pinning).

## Buk fact checks (newline counts)

1. **Compiler.** `git -C F:/Buk ls-files src | grep -E '\.fsi?$'` gives 248 files (6 of them `.fsi`) and
   **259,305** lines. **Holds.** (`find src -name '*.fs'` gives 310 files and 259,473 lines, because it includes
   untracked and generated files.)
2. **Std.** `git ls-files lib | grep '\.buk$'` gives 39 files and **9,167** lines. **Holds.**
   - Since 9 Oct there are three one-line commits to kernel.buk (`7239ce82f`, `a55cb050c`, `b864212c5`).
     `git diff --shortstat 7239ce82f HEAD -- lib` gives 1 insertion and 1 deletion, so "flat since 9 Oct" **holds**.
   - stdlib-capabilities.json has 27 rows and no size field. Kernel and foundation are validated. `std.memory` is
     implemented ("Arena… does not exist"). `std.async-core` is implementation-active. Parse, hash, json, testing
     and unicode are designed for later implementation.
3. **Assessments.** `find roadmap/assessments -type f` gives **6,029** files and **9,439,276** "lines", which is
   36.4× the compiler. **It holds literally but is misleading.** 133 `.dll` files make up 3,831,594 of those lines,
   with `.exe` 22,012 and `.obj` 19,457, so binaries are about 41%. Text alone is about 5.57M lines (about 21×):
   - 1.30M of it is `.fs` copies;
   - 2.19M is JSON;
   - 55K is Markdown.

   Chapters 11:338, 18:120 and design/14:465 repeat "36×".
4. **01 §1.1 spot-checks.**

   | Check | Claim | Measured | Verdict |
   | --- | --- | --- | --- |
   | Compiler size by date | 222.4K on 9 Oct | 222,387 at `5ee3fecec` | holds |
   | | 172.5K on 24 Sep | 172,626 | about holds |
   | | 97.7K on 1 Sep | 97,738 at `322ce1afb` | holds |
   | Semantics and Mir | 122K lines / 118 files; Mir 76K / 55 files | 122,559 / 113 files; 76,087 / 48 files | lines hold; **file counts do not** |
   | Dogfood | 1,246 lines | 10 files, 1,246 lines | holds |
   | Specification | 10,595 lines / 28 docs | 28 docs, 10,595 lines | holds |
   | Reserved keywords | 58 | 58 match arms | holds |
   | Diagnostic codes | 892 | about 897 | about holds |
   | Corpus | 5,944 | 5,944 | holds |
   | Decision rows | 562 rows, 562 KB | 562 rows, 562,396 bytes | holds |
   | Slice specs | 373 | 373 including README | about holds |
   | Commits, 25 Aug–23 Oct | 2,770 | 2,770 | holds |
   | Commits since 25 Sep | BORROW 602 / PERF 515 / STD 14 | same, non-merge commits only | holds; the table must say "non-merge" |
   | Fact lists | four | exactly those four | holds |

   On the commits since 25 Sep: including merges gives 721 / 564, and research says 2,074 non-merge commits where
   the reader counts 2,056.
5. **Perf anchors** (gate.md).

   | Figure | Source | Verdict |
   | --- | --- | --- |
   | 23.55 s cold | gate.md:133 | holds |
   | 23.551 s and 10.657 s | gate.md:312 | holds |
   | 177.7 ms no-op | lines 123, 189 and 313, not the cited lines | **mis-anchored** |
   | "5.6 s MIR" | gate.md:176 | holds |
   | 22.5–25.5 GB of allocation | lines 135 (CLI, 22.546 GB) and 136 (host, 25.488 GB) | **two rows, not a range**; the host figure is unattributed (line 228) |
   | +27% heap growth | line 139, 27.106% | holds, but it is cycle 10 to the maximum over cycles 11–50, and gate.md:217 attributes it to LibraryCompilationMemo |

**Limitations.** The reader opened no external URLs; all external judgements are recalled. It could not check
SE-0413, the Zig 0.16 notes, or the SWE-bench and AutoCodeBench figures.
