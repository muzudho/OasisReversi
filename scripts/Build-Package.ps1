param(
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$engineProject = Join-Path (Split-Path $root) 'KifuwarabeReversiEbonite/KifuwarabeReversiEbonite.csproj'
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw 'Specify a new output directory.' }
dotnet publish (Join-Path $root 'OasisReversi.csproj') -c Release -o $output
if ($LASTEXITCODE -ne 0) { throw 'OasisReversi publish failed.' }
dotnet publish $engineProject -c Release -o (Join-Path $output 'engines/Ebonite')
if ($LASTEXITCODE -ne 0) { throw 'Ebonite publish failed.' }
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $output 'LICENSE')
Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination (Join-Path $output 'THIRD-PARTY-NOTICES.md')
