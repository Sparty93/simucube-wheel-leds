# Run with Windows PowerShell or pwsh. Never starts or stops a simulator, Tuner or SimHub.
$ErrorActionPreference = 'Stop'
$compiler = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
$out = Join-Path $env:TEMP ('TunerGuard-' + [guid]::NewGuid().ToString('N') + '.exe')
try {
	& $compiler /nologo /platform:x86 "/out:$out" "$PSScriptRoot\..\src\TunerGuard.cs" "$PSScriptRoot\TestTunerGuard.cs"
	if ($LASTEXITCODE) { throw 'Cannot build Tuner guard test' }
	& $out
	if ($LASTEXITCODE) { throw 'Tuner guard test failed' }
} finally {
	if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out }
}
