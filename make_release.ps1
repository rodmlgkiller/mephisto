# Builds release\Mephisto-<version>\ and release\Mephisto-<version>.zip to share Mephisto, and checks the zip.
# Only the program, its templates, the guide, the license and the source go in: never settings.json, presets,
# logs, debug or tests (screenshots of the user's account). Run after build.bat:
#   powershell -ExecutionPolicy Bypass -File make_release.ps1
# Keep this file ASCII: Windows PowerShell reads a script without BOM as ANSI and garbles accents.
$ErrorActionPreference = 'Stop'
$d = Split-Path -Parent $MyInvocation.MyCommand.Path
$ver = (Select-String -Path "$d\src\Program.cs" -Pattern 'Version = "([^"]+)"').Matches[0].Groups[1].Value
$rel = "$d\release"
$out = "$rel\Mephisto-$ver"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null

# Notepad-friendly text: CRLF + UTF-8 with BOM
function Copy-Text($from, $to) {
    ((Get-Content $from -Encoding UTF8) -join "`r`n") + "`r`n" | Set-Content $to -Encoding UTF8 -NoNewline
}

Copy-Item "$d\Mephisto.exe" $out
Copy-Item "$d\LICENSE" $out
Copy-Text "$d\LEEME.txt" "$out\LEEME.txt"
Copy-Item "$d\assets" "$out\assets" -Recurse
if (Test-Path "$out\assets\custom") { Remove-Item "$out\assets\custom" -Recurse -Force }   # icons learned on this PC

# GPLv3: the source goes with the binary
New-Item -ItemType Directory -Force "$out\codigo-fuente" | Out-Null
Copy-Item "$d\src" "$out\codigo-fuente\src" -Recurse
Copy-Item "$d\build.bat" "$out\codigo-fuente"
Copy-Text "$d\COMPILAR.txt" "$out\codigo-fuente\COMPILAR.txt"

# zip with "/" in entry names (the .NET Framework helper writes "\", which non-Windows tools misread)
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = "$rel\Mephisto-$ver.zip"
if (Test-Path $zip) { Remove-Item $zip }
$fs = [System.IO.File]::Open($zip, [System.IO.FileMode]::CreateNew)
$za = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create)
$base = (Get-Item $rel).FullName.TrimEnd('\') + '\'
Get-ChildItem $out -Recurse -File | ForEach-Object {
    $name = $_.FullName.Substring($base.Length).Replace('\', '/')
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za, $_.FullName, $name, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
}
$za.Dispose(); $fs.Dispose()

# check it as someone who receives it: extract it and let the packaged exe look for its templates
$t = Join-Path ([System.IO.Path]::GetTempPath()) ('mephisto_check_' + [Guid]::NewGuid().ToString('N'))
[System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $t)
try {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = "$t\Mephisto-$ver\Mephisto.exe"; $psi.Arguments = '--checkassets'; $psi.WorkingDirectory = "$t\Mephisto-$ver"
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true
    $p = [System.Diagnostics.Process]::Start($psi); $o = $p.StandardOutput.ReadToEnd(); $p.WaitForExit()
    $first = ($o -split "`n")[0].Trim()
    if ($p.ExitCode -ne 0) { throw "The packaged program does not find its templates: $o" }
    $private = @(Get-ChildItem $t -Recurse | Where-Object { $_.Name -match '^(settings\.json|presets|logs|debug|tests|CLAUDE\.md)$' })
    if ($private.Count -gt 0) { throw "Private files in the zip: $($private.FullName -join ', ')" }
}
finally { Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue }
"Release: $zip ({0:N1} MB) - checked: $first, nothing private" -f ((Get-Item $zip).Length / 1MB)
