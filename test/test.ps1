# Baut und startet den Engine-Test. Optional: Name eines Wiedergabegeräts, das nicht zu hören ist.
param([string]$Device = 'Steam Streaming Speakers')
$root = Split-Path $PSScriptRoot
$out = Join-Path $env:TEMP 'LautstaerkenmixerTest.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /define:TEST /unsafe /optimize /codepage:65001 /platform:x64 /target:exe "/out:$out" `
    "$root\src\CoreAudio.cs" "$root\src\Booster.cs" "$root\src\Focus.cs" "$root\src\AudioEngine.cs" "$PSScriptRoot\EngineTest.cs"
if ($LASTEXITCODE) { exit 1 }
& $out $Device
exit $LASTEXITCODE
