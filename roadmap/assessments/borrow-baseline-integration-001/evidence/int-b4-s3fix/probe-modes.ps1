# BP-R80 item 1: builds every BP-R22/BP-R28/BP-R37/H internal-failure probe under Production (BUK_VERIFY unset)
# and under BUK_VERIFY=shadow-assert, and records each build's exact output.
$ErrorActionPreference = 'Stop'
$wt = (git rev-parse --show-toplevel).Trim()
$hostExe = "$wt/src/Buk.Compiler/bin/Release/net10.0/win-x64/bukc-host.exe"
$probes = "$wt/roadmap/assessments/borrow-baseline-integration-001/probes"
$root = "$wt/.buk/int-b4/probe-modes"
if (Test-Path $root) { Remove-Item -Recurse -Force $root }
$env:BUK_HOST = '0'; $env:BUK_CACHE_DIR = "$wt/.buk/int-b4/cache"; $env:BUK_CACHE_KEY_DIR = "$wt/.buk/int-b4/cachekey"
$kernel = "../../../../../../lib/Std.Kernel"
$singles = 'bp-r22-holder-from-scratch-mir062','bp-r28-move-replace-slot-mir032','bp-r44-m1-splitatmut-mir061','bp-r49-replace-struct-literal-hir004','h-hir054-two-token-fn'
$pairs = 'bp-r28-consumer-generic-step-abi002','bp-r28-export-cleanup-without-mustdrop-bki201','bp-r37-export-returned-committed-bki201'
$results = @()
foreach ($mode in 'production','shadow-assert') {
  if ($mode -eq 'production') { Remove-Item Env:BUK_VERIFY -ErrorAction SilentlyContinue } else { $env:BUK_VERIFY = 'shadow-assert' }
  foreach ($name in $singles + $pairs) {
    $app = "$root/$mode/$name/App"
    New-Item -ItemType Directory -Force "$app/src" | Out-Null
    $toml = "[package]`nname = `"app`"`nkind = `"executable`"`nroot = `"src`"`nentry = `"src/main.buk`"`n[dependencies]`nkernel = { path = `"$kernel`" }`n"
    if ($pairs -contains $name) {
      Copy-Item "$probes/$name/main.buk" "$app/src/main.buk"
      $lib = "$root/$mode/$name/Lib"; New-Item -ItemType Directory -Force "$lib/src" | Out-Null
      Copy-Item "$probes/$name/lib.buk" "$lib/src/lib.buk"
      Set-Content "$lib/buk.toml" "[package]`nname = `"lib`"`nkind = `"library`"`nroot = `"src`"`nversion = `"0.1.0`"`n[dependencies]`nkernel = { path = `"$kernel`" }`n"
      $toml += "lib = { path = `"../Lib`", version = `"0.1.0`" }`n"
    } else { Copy-Item "$probes/$name.buk" "$app/src/main.buk" }
    Set-Content "$app/buk.toml" $toml
    & $hostExe authority grant "$app/buk.toml" Buk.Std.Kernel *> $null
    $out = & $hostExe build "$app/buk.toml" --out "$app/out" 2>&1 | Out-String
    $results += [ordered]@{ mode = $mode; probe = $name; exit = $LASTEXITCODE; output = $out.Trim() }
    "{0,-14} {1,-48} exit={2} {3}" -f $mode, $name, $LASTEXITCODE, (($out -split "`n")[0]).Substring(0, [Math]::Min(170, (($out -split "`n")[0]).Length))
  }
}
Remove-Item Env:BUK_VERIFY -ErrorAction SilentlyContinue
$results | ConvertTo-Json -Depth 3 | Set-Content "$wt/.buk/int-b4/probe-modes.json"
