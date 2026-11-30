$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}

$output = Join-Path $PSScriptRoot 'Switcher.exe'
$icon = Join-Path $PSScriptRoot 'Switcher.ico'
$sources = @('Switcher.cs', 'Native.cs', 'KeyboardLayout.cs', 'ClipboardSnapshot.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 "/win32icon:$icon" "/out:$output" $sources
if ($LASTEXITCODE -ne 0) { throw 'Switcher build failed.' }
Write-Output $output
