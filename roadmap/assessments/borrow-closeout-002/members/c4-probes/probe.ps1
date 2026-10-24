# C4 scratch: build each probe (file or every .buk in a dir) natively, run it; with -Oracle also in a poison-quarantine-v1 build.
param([Parameter(Mandatory)][string[]] $Probes, [switch] $Oracle, [string] $Tag = 'n', [string] $Bukc = '')
$wt = 'F:/Buk-worktrees/borrow-closeout-002-c4-001'
Set-Location $wt
$bukc = if ($Bukc) { $Bukc } else { "$wt/src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe" }
$files = foreach ($p in ($Probes -split ",")) { if (Test-Path $p -PathType Container) { Get-ChildItem $p -Filter *.buk | ForEach-Object FullName } else { (Resolve-Path $p).Path } }
foreach ($f in $files) {
  foreach ($mode in @('n') + $(if ($Oracle) { @('o') } else { @() })) {
    $name = [IO.Path]::GetFileNameWithoutExtension($f)
    $dir = "$wt/.buk/c4/pkg/$Tag/$name-$mode"
    New-Item -ItemType Directory -Force "$dir/src" | Out-Null
    Copy-Item $f "$dir/src/main.buk" -Force
@"
[package]
name = "probe"
kind = "executable"
root = "src"
entry = "src/main.buk"

[dependencies]
kernel = { path = "../../../../../lib/Std.Kernel", version = "0.1.0" }
memory = { path = "../../../../../lib/Std.Memory", version = "0.1.0" }
"@ | Set-Content "$dir/buk.toml"
    $env:BUK_CACHE_DIR = "$wt/.buk/c4/cache-$Tag-$mode"; $env:BUK_CACHE_KEY_DIR = "$wt/.buk/c4/cachekey-$Tag-$mode"
    if ($mode -eq 'o') { $env:BUK_RUNTIME_ORACLE = 'poison-quarantine-v1' } else { Remove-Item Env:BUK_RUNTIME_ORACLE -ErrorAction SilentlyContinue }
    & $bukc authority grant "$dir/buk.toml" Buk.Std.Kernel Buk.Std.Memory *> $null
    $log = & $bukc build "$dir/buk.toml" --out "$dir/out" 2>&1
    $code = $LASTEXITCODE
    $log | Set-Content "$dir/build.log"
    if ($code -ne 0) {
      $codes = ($log | Select-String -Pattern '\b[A-Z]{3}\d{3}\b' -AllMatches | ForEach-Object { $_.Matches.Value } | Select-Object -Unique) -join ','
      $first = ($log | Select-String -Pattern '\.buk:\d+:\d+: [A-Z]{3}\d{3}' | Select-Object -First 1)
      $loc = if ($first) { ($first.Line -replace '^.*main\.buk:', '') } else { '' }
      $note = ($log | Select-String -Pattern 'note: .*main\.buk:(\d+:\d+): (.*)$' | Select-Object -First 1)
      $nloc = if ($note) { '| note ' + $note.Matches[0].Groups[1].Value + ' ' + $note.Matches[0].Groups[2].Value } else { '' }
      "$name [$mode] REJECT $codes :: $loc $nloc"
      continue
    }
    $exe = Get-ChildItem "$dir/out" -Filter *.exe -Recurse | Select-Object -First 1
    & $exe.FullName *> $null
    "$name [$mode] ACCEPT run=$LASTEXITCODE"
  }
}
