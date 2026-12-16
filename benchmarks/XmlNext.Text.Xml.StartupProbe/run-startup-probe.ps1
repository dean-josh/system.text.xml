# Cold-start measurements for XmlNext.Text.Xml vs System.Xml. Run from any folder:
#   powershell -ExecutionPolicy Bypass -File benchmarks\XmlNext.Text.Xml.StartupProbe\run-startup-probe.ps1
# Results go to benchmarks\XmlNext.Text.Xml.StartupProbe\results:
#   timings.csv          mode,scenario,runtimeMs,contractMs,firstMs,secondMs (one line per process)
#   jitted-<scenario>.txt every method the JIT compiled in the JIT-only build (DOTNET_JitDisasmSummary)
#   assemblies-<scenario>.txt the assemblies loaded, and the stack that caused each load after Main started
#   -Framework net11.0   the same on .NET 11 (results\net11.0); the default net10.0 writes to results as before
param([int]$Runs = 20, [string]$Framework = 'net10.0')

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = if ($Framework -eq 'net10.0') { Join-Path $root 'results' } else { Join-Path $root "results\$Framework" }
$project = Join-Path $root 'XmlNext.Text.Xml.StartupProbe.csproj'
New-Item -ItemType Directory -Force $out | Out-Null

# Two builds of the same app: everything JIT-compiled, and the app's assemblies (including XmlNext.Text.Xml.dll)
# precompiled with ReadyToRun, as the framework's own System.Xml.dll already is.
dotnet publish $project -c Release -f $Framework -r win-x64 --self-contained false -p:PublishReadyToRun=false -o (Join-Path $out 'jit')
if ($LASTEXITCODE -ne 0) { throw 'publish (jit) failed' }
dotnet publish $project -c Release -f $Framework -r win-x64 --self-contained false -p:PublishReadyToRun=true -o (Join-Path $out 'r2r')
if ($LASTEXITCODE -ne 0) { throw 'publish (r2r) failed' }

$scenarios = 'systemxml', 'reflection', 'generated'
$lines = @('mode,scenario,runtimeMs,contractMs,firstMs,secondMs')
foreach ($mode in 'jit', 'r2r') {
    $exe = Join-Path $out "$mode\XmlNext.Text.Xml.StartupProbe.exe"
    foreach ($scenario in $scenarios) {
        & $exe $scenario | Out-Null # warm the file cache; not recorded
        for ($i = 0; $i -lt $Runs; $i++) {
            $lines += "$mode,$scenario," + (& $exe $scenario)
        }
    }
}
$lines | Set-Content -Encoding utf8 (Join-Path $out 'timings.csv')

# Which methods are JIT-compiled in each scenario (JIT-only build).
foreach ($scenario in $scenarios) {
    $env:DOTNET_JitStdOutFile = Join-Path $out "jitted-$scenario.txt"
    Remove-Item $env:DOTNET_JitStdOutFile -ErrorAction SilentlyContinue # the JIT appends to an existing file
    $env:DOTNET_JitDisasmSummary = '1'
    & (Join-Path $out 'jit\XmlNext.Text.Xml.StartupProbe.exe') $scenario | Out-Null
}
Remove-Item Env:DOTNET_JitStdOutFile, Env:DOTNET_JitDisasmSummary

# Which assemblies each scenario loads, and the code that caused each load (JIT-only build).
foreach ($scenario in $scenarios) {
    Start-Process -FilePath (Join-Path $out 'jit\XmlNext.Text.Xml.StartupProbe.exe') -ArgumentList $scenario, '--assemblies' -NoNewWindow -Wait `
        -RedirectStandardError (Join-Path $out "assemblies-$scenario.txt") -RedirectStandardOutput (Join-Path $out "assemblies-$scenario.out")
    Remove-Item (Join-Path $out "assemblies-$scenario.out")
}

Write-Host "Done: $out"
