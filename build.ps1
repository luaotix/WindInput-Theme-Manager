[CmdletBinding()]
param(
    [string]$SdkRoot,
    [switch]$Preview,
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $channel = if ($Preview) { 'Preview' } else { 'Stable' }
    $buildArgs = @('build', 'src\Desktop\Wtm.Desktop.csproj', '-m:1', '-c', 'Release', "-p:WtmChannel=$channel")
    $wdm = if ($env:WdmRoot) { $env:WdmRoot } else { '..\dictionary-manager' }
    if (!(Test-Path -LiteralPath (Join-Path $wdm 'src\Workspace\Wdm.Workspace.csproj') -PathType Leaf)) {
        throw 'Missing WDM workspace. See docs/guide.md for the matching WDM source and directory layout.'
    }
    # Pass an absolute path to both restore and compilation, including the WDM project graph.
    if (!$SdkRoot) { $SdkRoot = Join-Path $PSScriptRoot 'sdk' }
    $buildArgs += "-p:WtmWebView2Root=$((Get-Item -LiteralPath $SdkRoot).FullName)"
    if ($NoRestore) { $buildArgs += '--no-restore' }
    & dotnet @buildArgs
    if ($LASTEXITCODE) { throw 'Desktop compilation failed' }
} finally {
    Pop-Location
}
