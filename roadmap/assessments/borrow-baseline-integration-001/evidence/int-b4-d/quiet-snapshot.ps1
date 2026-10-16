# INT-B4 D: records the quiet-window premise (methodology "Time, memory and identities"):
# process population, CPU noise over a 10 s sample, free commit and physical memory.
param([Parameter(Mandatory)] [string] $Label, [Parameter(Mandatory)] [string] $Output)
$ErrorActionPreference = 'Stop'
$os = Get-CimInstance Win32_OperatingSystem
$cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
$samples = @(1..10 | ForEach-Object { (Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 1).CounterSamples[0].CookedValue })
$t0 = @{}; Get-Process | ForEach-Object { try { $t0[$_.Id] = $_.TotalProcessorTime.TotalMilliseconds } catch {} }
Start-Sleep -Seconds 5
$busy = Get-Process | ForEach-Object {
  try { $d = $_.TotalProcessorTime.TotalMilliseconds - $t0[$_.Id] } catch { $d = $null }
  if ($d -gt 250) { [ordered]@{ name = $_.ProcessName; id = $_.Id; cpuMsIn5s = [math]::Round($d) } } } | Where-Object { $_ }
$heavyNames = 'dotnet','bukc-host','bukc','testhost','clang','lld-link','link','MSBuild','VBCSCompiler','fsc','cargo','rustc'
$heavy = Get-Process | Where-Object { $heavyNames -contains $_.ProcessName } | ForEach-Object { [ordered]@{ name = $_.ProcessName; id = $_.Id; workingSetMiB = [math]::Round($_.WorkingSet64 / 1MB) } }
[ordered]@{
  label = $Label; at = (Get-Date -Format o); machine = $env:COMPUTERNAME
  os = $os.Caption + ' ' + $os.Version; cpu = $cpu.Name; logicalProcessors = $cpu.NumberOfLogicalProcessors
  physicalMiB = [math]::Round($os.TotalVisibleMemorySize / 1KB); freePhysicalMiB = [math]::Round($os.FreePhysicalMemory / 1KB)
  freeCommitMiB = [math]::Round($os.FreeVirtualMemory / 1KB)
  cpuPercentSamples = $samples | ForEach-Object { [math]::Round($_, 1) }
  cpuPercentMean = [math]::Round((($samples | Measure-Object -Average).Average), 1)
  processCount = @(Get-Process).Count
  busyProcesses = @($busy); heavyProcesses = @($heavy)
  dotnetSdk = (dotnet --version)
  processorCountCap = $env:DOTNET_PROCESSOR_COUNT
} | ConvertTo-Json -Depth 5 | Set-Content $Output
Get-Content $Output | Select-Object -First 30
