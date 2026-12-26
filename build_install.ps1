# Builds the "Simucube Wheel LEDs" SimHub plugin with Windows' own C# compiler (.NET Framework 4) and
# copies it into SimHub. SimHub must be closed: it locks loaded plugin files.
#   -BuildOnly   compile only (the plugin and the demo), don't install
#   -Demo        build, then run a ~50 s demo on the attached wheel with fake game data (SimHub closed)
#   -SimHub      SimHub's folder, if it isn't the default
param([switch]$BuildOnly, [switch]$Demo, [string]$SimHub = 'C:\Program Files (x86)\SimHub')
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'   # 32-bit, like SimHub
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc (.NET Framework 4 is part of Windows 10/11)." }
foreach ($f in 'SimHub.Plugins.dll', 'GameReaderCommon.dll', 'scap_wrapper.dll') {
	if (-not (Test-Path (Join-Path $SimHub $f))) { throw "$f not found in $SimHub. Is SimHub installed there? Use -SimHub <folder>." }
}
$src = Join-Path $PSScriptRoot 'src'
$out = Join-Path $env:TEMP 'simucube-wheel-leds'
New-Item -ItemType Directory -Force $out | Out-Null
$common = 'SavuRenderer.cs', 'ScapDevice.cs', 'AsusAura.cs' | ForEach-Object { Join-Path $src $_ }

& $csc /nologo /optimize+ /target:library "/reference:$SimHub\SimHub.Plugins.dll" "/reference:$SimHub\GameReaderCommon.dll" `
	"/out:$out\SavuLeds.Plugin.dll" @common (Join-Path $src 'TunerGuard.cs') (Join-Path $src 'SavuLedsPlugin.cs') (Join-Path $src 'CarData.cs') (Join-Path $src 'RevPattern.cs')
if ($LASTEXITCODE) { throw 'Plugin build failed.' }
& $csc /nologo /optimize+ /platform:x86 "/out:$out\SavuDemo.exe" @common (Join-Path $src 'SavuDemo.cs')
if ($LASTEXITCODE) { throw 'Demo build failed.' }
"Built: $out\SavuLeds.Plugin.dll"

if (!$BuildOnly -or $Demo) {
	$simulators = @('iRacingSim64DX11','iRacingSim64DX11_dev','AssettoCorsaEVO','acr','AMS2','AMS2AVX','Le Mans Ultimate','LeMansUltimate','rFactor2','acs','acs_x86','AC2-Win64-Shipping','FlightSimulator','FlightSimulator2024')
	if (Get-Process -ErrorAction Stop | Where-Object { $_.ProcessName -in $simulators }) { throw 'Exit the simulator first.' }
}
if ($Demo) {
	if (Get-Process SimHubWPF -ErrorAction SilentlyContinue) { throw 'Close SimHub first (tray icon > Exit): it holds the wheel LEDs.' }
	Push-Location $SimHub   # the demo loads SimHub's scap_wrapper.dll from here
	try { & "$out\SavuDemo.exe" } finally { Pop-Location }
	return
}
if ($BuildOnly) { return }
if (Get-Process SimHubWPF -ErrorAction SilentlyContinue) { throw 'Close SimHub first (tray icon > Exit), then run this again.' }
try { Copy-Item "$out\SavuLeds.Plugin.dll" (Join-Path $SimHub 'SavuLeds.Plugin.dll') -Force }
catch { throw "Couldn't copy into $SimHub ($($_.Exception.Message)). Run PowerShell as administrator and try again." }
"Installed to $SimHub. Start SimHub and enable 'Simucube Wheel LEDs' when it asks."
