param([Parameter(Mandatory)][string] $Destination)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$to = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $to) { throw "请选择一个新目录，目标已存在 $to" }
$text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'design.html'))
$sources = 'design.css','typography.js','palettes.json'
foreach ($name in $sources) {
    $text = $text.Replace("/*$name*/", [IO.File]::ReadAllText((Join-Path $project "desktop/$name")))
}
[void][IO.Directory]::CreateDirectory($to)
foreach ($name in $sources) { Copy-Item -LiteralPath (Join-Path $project "desktop/$name") -Destination $to }
foreach ($name in 'docs/界面设计基线.md','LICENSE','LICENSES/GPL-3.0.txt') {
    Copy-Item -LiteralPath (Join-Path $project $name) -Destination $to
}
$sample = Join-Path $to '样张.html'
[IO.File]::WriteAllText($sample,$text,[Text.UTF8Encoding]::new($false))
Write-Output $sample
