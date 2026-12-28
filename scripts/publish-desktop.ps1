param(
    [switch]$SelfContained = $true,
    [switch]$Zip,
    [switch]$RebuildFrontend
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$chartsHost = Join-Path $repoRoot "src/QuantTrading.Desktop/charts-host"
$chartsHostDistIndex = Join-Path $chartsHost "dist/index.html"
$desktopProj = Join-Path $repoRoot "src/QuantTrading.Desktop/QuantTrading.Desktop.csproj"
$runtime = "win-x64"

function Test-NpmAvailable {
    $npm = Get-Command npm -ErrorAction SilentlyContinue
    return $null -ne $npm
}

$distExists = Test-Path $chartsHostDistIndex
$npmAvailable = Test-NpmAvailable

if ($RebuildFrontend -or -not $distExists) {
    if (-not $npmAvailable) {
        throw "charts-host dist/index.html is missing and npm was not found on PATH. Restore dist from git or install Node.js, then run npm ci && npm run build in $chartsHost. Pass -RebuildFrontend only when npm is available."
    }

    Push-Location $chartsHost
    try {
        npm ci
        npm run build
    }
    finally {
        Pop-Location
    }
}
elseif (-not $npmAvailable) {
    Write-Host "Reusing prebuilt charts-host/dist (npm not on PATH; use -RebuildFrontend to rebuild when Node.js is installed)."
}
else {
    Write-Host "Reusing existing charts-host/dist (pass -RebuildFrontend to rebuild with npm)."
}

$publishArgs = @(
    "publish", $desktopProj,
    "-c", "Release",
    "-r", $runtime
)
if ($SelfContained) {
    $publishArgs += "--self-contained"
}
else {
    $publishArgs += "--self-contained", "false"
}

dotnet @publishArgs

$publishDir = Join-Path $repoRoot "src/QuantTrading.Desktop/bin/Release/net8.0-windows/$runtime/publish"
if (-not (Test-Path $publishDir)) {
  $publishDir = Get-ChildItem -Path (Join-Path $repoRoot "src/QuantTrading.Desktop/bin/Release") -Recurse -Directory -Filter publish |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1 -ExpandProperty FullName
}

if (-not $publishDir -or -not (Test-Path $publishDir)) {
    throw "Could not locate publish output directory."
}

function Copy-Tree($source, $dest) {
    if (-not (Test-Path $source)) { return }
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Copy-Item -Path (Join-Path $source "*") -Destination $dest -Recurse -Force
}

Copy-Tree (Join-Path $repoRoot "config") (Join-Path $publishDir "config")
Copy-Tree (Join-Path $repoRoot "strategies") (Join-Path $publishDir "strategies")
New-Item -ItemType Directory -Force -Path (Join-Path $publishDir "docs") | Out-Null
Copy-Item (Join-Path $repoRoot "docs/STRATEGY_AUTHORING_GUIDE.md") (Join-Path $publishDir "docs/STRATEGY_AUTHORING_GUIDE.md") -Force

Write-Host "Published to $publishDir"

if ($Zip) {
    $zipPath = Join-Path $repoRoot "dist/OwlTrader-desktop-$runtime.zip"
    New-Item -ItemType Directory -Force -Path (Split-Path $zipPath) | Out-Null
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath
    Write-Host "Created $zipPath"
}