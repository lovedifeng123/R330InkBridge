param(
    [string]$Output = "R330InkBridge.exe"
)

$ErrorActionPreference = "Stop"

$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $csc)) {
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw "csc.exe (.NET Framework 4.x) was not found."
}

$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot "src") -Filter "*.cs" | Select-Object -ExpandProperty FullName
if (-not $sources) {
    throw "No source files found in src\."
}

$outputPath = if ([IO.Path]::IsPathRooted($Output)) { $Output } else { Join-Path $PSScriptRoot $Output }

& $csc /nologo /target:exe /platform:x64 /optimize+ "/out:$outputPath" `
    /reference:System.dll /reference:System.Drawing.dll /reference:System.ServiceProcess.dll `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE."
}

$hash = (Get-FileHash -LiteralPath $outputPath -Algorithm SHA256).Hash
Write-Host "Built: $outputPath"
Write-Host "SHA256: $hash"
