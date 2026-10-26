#!/bin/sh
cd C:/Users/k3nig/AppData/Local/Temp/claude/F--Buk/e45a9db7-89dd-4077-b359-85778daadc6e/scratchpad/census
L=C:/Users/k3nig/.rustup/toolchains/stable-x86_64-pc-windows-msvc/lib/rustlib/src/rust/library
R=C:/Users/k3nig/.cargo/registry/src/index.crates.io-1949cf8c6b5b557f
python -I rust_census.py core $L/core/src > r_core.json &
python -I rust_census.py alloc $L/alloc/src > r_alloc.json &
python -I rust_census.py std $L/std/src > r_std.json &
python -I rust_census.py syn $R/syn-3.0.3/src > r_syn.json &
python -I rust_census.py clap $R/clap_builder-4.6.6/src $R/clap_lex-1.1.0/src $R/clap-4.6.6/src > r_clap.json &
python -I rust_census.py ripgrep src/ripgrep > r_ripgrep.json &
python -I rust_census.py axum src/axum > r_axum.json &
python -I rust_census.py typst src/typst > r_typst.json &
python -I rust_census.py bevy src/bevy > r_bevy.json &
wait
python -I table.py
