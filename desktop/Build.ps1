$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The .NET Framework C# compiler is required.' }

$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Version.txt') -Raw).Trim()
if ($version -cnotmatch '^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$') {
    throw 'Version.txt must contain a version in major.minor.patch format.'
}

$assemblyInfo = [IO.Path]::GetTempFileName()
$output = Join-Path $PSScriptRoot 'FIXIT.exe'
try {
    @"
[assembly: System.Reflection.AssemblyTitle("FIXIT")]
[assembly: System.Reflection.AssemblyProduct("FIXIT Desktop")]
[assembly: System.Reflection.AssemblyVersion("$version.0")]
[assembly: System.Reflection.AssemblyFileVersion("$version.0")]
"@ | Set-Content -LiteralPath $assemblyInfo -Encoding UTF8
    & $compiler /nologo /target:winexe /codepage:65001 /optimize+ /out:$output /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll $assemblyInfo (Join-Path $PSScriptRoot 'App.cs') (Join-Path $PSScriptRoot 'Scanner.cs')
    if ($LASTEXITCODE -ne 0) { throw "FIXIT build failed ($LASTEXITCODE)." }
}
finally {
    Remove-Item -LiteralPath $assemblyInfo
}
