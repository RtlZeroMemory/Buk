# fallible-join/a historical probes (CO-R20(a), CO-R74, CO-R76)

Copies of the probes `.buk/product-workers/final-s3-r3/p-*/src/main.buk` the census rows pinned,
recovered from the main checkout archive `.buk/archive/2026-10-09-cleanup/era1-integration-001/buk/product-workers/final-s3-r3/`
(each package depended on Std.Kernel only; the archived bytes are CRLF, these copies LF). Executed on the
integration `854a229e9` (shadow-assert, native and `BUK_RUNTIME_ORACLE=poison-quarantine-v1` builds); evidence
files, not corpus cases:

| Probe | SHA-256 (archived CRLF bytes; this LF copy) | Result today | Disposition |
| --- | --- | --- | --- |
| [p-assign](p-assign.buk) | `f3dc00589a73b7824cd21ce9990b33039de440d23bc643780e7d481d94f17bdd`; `09f7004f3edfe6265518a2b08b909930e032a0276311ada07015dc0c00efb1dd` | SEM144 (Create needs `in: storage`) | language-obsolete (E) |
| [p-let](p-let.buk) | `328968f4d48c406bea08fd769834718872b1deb68f3dc33a1f75d4dd42ab66fe`; `337c9e393f55d7bc16611cf1848ce16f0e43b72d42525527fc3e36957b22cf43` | SEM149 (a local cannot become a second owner) | language-obsolete (E); executing pins gates-join-a-p-let-* |
| [p-letty](p-letty.buk) | `a12156245b39125ac4acd00f2fe4ddb62d938d59fe98fe005d64ba8cba38e0d1`; `d4387342be7082bac265c1ca44e581c867be8ca3c310b4cae11756794f1c2181` | SEM149 | language-obsolete (E) |
| [p-match](p-match.buk) | `b0a7e2a6402397faf2dedb94bc14c2eb6877b6bb2118b5de2887943f310fce07`; `b0a7e2a6402397faf2dedb94bc14c2eb6877b6bb2118b5de2887943f310fce07` | accepted, native 42, oracle 42; failure fact `Committed(Eat)|Reclaimed(application)` | row precision/fallible-join-disposition-set-includes-non-failure-path (CO-R76, owner C6) |
| [p-nested](p-nested.buk) | `f8e6666fe434727d3309d536061ddac8b381d4bb77368ff76570cea15859ee1f`; `bd05186021a5ee3585cf0bb01247f385d0174522ce0d05822f7c45c477e11684` | SEM149 | language-obsolete (E) |
| [p-struct](p-struct.buk) | `f1e668801b4064dbdde1edc8954d2716fbd845af64ebf412fcda010bfbcb4c7c`; `48ea31f2e9911067c8b7bccf558eaad1c547ed5b99b20bf83b51727f8edd8931` | SEM174 at the parameter | executing pin gates-join-a-p-struct-historical + valid neighbour |
| [p-tuple](p-tuple.buk) | `fd69304f2ae67457c0ffe19aca8c7c045b3a19bdfa7a4fcb50fbc1dd8b9512bb`; `b5fc0b7c4fe4fdd9e44d422425ee2e27fafde5e1f8ff4a75a8c32e652b16af9e` | SEM174 at the parameter | executing pin gates-join-a-p-tuple-historical + valid neighbour |
| [p-var](p-var.buk) | `713743c137642e7a0d44102ee3b08e961ad3d4e5b2c309d13a6fc057b0320295`; `2dafd00dfb5589803aa7a4689408fc964f7b33902421457e467d1ff1bf11c5c3` | SEM149 | language-obsolete (E) |
