# Baut Lautstaerkenmixer.exe mit dem Compiler, der in Windows schon enthalten ist.
param([string]$OutDir = $PSScriptRoot)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = "$PSScriptRoot\src"
$exe = "$OutDir\Lautstaerkenmixer.exe"; $old = "$OutDir\Lautstaerkenmixer.alt.exe"
# Läuft der Mixer gerade, lässt sich die Datei nicht überschreiben, aber umbenennen.
if (Test-Path $old) { Remove-Item $old -ErrorAction SilentlyContinue }
if (Test-Path $exe) { try { Remove-Item $exe -ErrorAction Stop } catch { Rename-Item $exe $old -ErrorAction Stop; $running = $true } }
& "$fw\csc.exe" /nologo /unsafe /optimize /codepage:65001 /platform:x64 /target:winexe `
    "/out:$OutDir\Lautstaerkenmixer.exe" "/win32icon:$PSScriptRoot\assets\app.ico" "/win32manifest:$src\app.manifest" `
    "/resource:$src\Window.xaml,Window.xaml" "/resource:$PSScriptRoot\assets\app.ico,app.ico" `
    "/r:$fw\WPF\PresentationFramework.dll" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\WindowsBase.dll" "/r:$fw\System.Xaml.dll" `
    "/r:$fw\System.Windows.Forms.dll" "/r:$fw\System.Drawing.dll" `
    "$src\CoreAudio.cs" "$src\Booster.cs" "$src\Focus.cs" "$src\AudioEngine.cs" "$src\Ui.cs" "$src\Program.cs"
if ($LASTEXITCODE) { exit 1 }
if ($running) { Write-Host "Der Mixer läuft noch in der alten Version: beenden und neu starten." }
Write-Host "Fertig: $OutDir\Lautstaerkenmixer.exe"
