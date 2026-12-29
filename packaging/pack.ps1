[CmdletBinding()]
param(
    [ValidateSet('Stable', 'Preview')]
    [string]$Channel = 'Stable',
    [ValidatePattern('^[0-9][A-Za-z0-9._-]*$')]
    [string]$Version,
    [string]$OutDir = '',
    [string]$SdkRoot,
    [switch]$NoRestore,
    [switch]$CheckOnly,
    [switch]$StrictLicenses
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$here = $PSScriptRoot
$root = Split-Path -Parent $here
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $root 'dist' }
$exeName = if ($Channel -eq 'Preview') { '清风输入法主题管理器 Preview.exe' } else { '清风输入法主题管理器.exe' }

# The originals are versioned alongside NOTICE.md. Keep -StrictLicenses for existing callers.
$licenses = [ordered]@{
    'Microsoft-9-THIRD-PARTY-NOTICES.TXT' = '40686C6447A7D5B5D3693068E4571B5F483D7ED335AEEE773EF662440DE4C5D5'
    'Microsoft-MIT.txt' = 'D7A68596AB69B06F51CA278A6545148E4269A9381C26D597C13DF5D88E08CF5B'
    'Microsoft-THIRD-PARTY-NOTICES.TXT' = '6D15E10A101C6BFFF2AB4429ED061BF76C456FC4B23AD6B03E0D0F8377148A21'
    'SQLitePCLRaw-LICENSE.txt' = 'CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30'
    'Tomlyn-LICENSE.txt' = '48466291C29A20294CBC70944DED1C6C623640BEF82C563026E6E86F620DDDDB'
    'markdown-it-LICENSE.txt' = '792C48C5A849A15FDF9E37E8BCF9E6D1DD13B32B46C642A748A0A46A9919D473'
    'markdown-it-NOTICE.txt' = '80785603BCE434A34DD7BF179391C1D9F7B7048CB33E07C1D049A41B04C67723'
    'WebView2-LICENSE.txt' = '0AF8F1B807512AAE39C2AC1AA4D0CAE65CABECB6FD554B8439A5162A0D6ECA55'
    'WebView2-NOTICE.txt' = '106423785C5B7EBA0A8E61D1837F2132E9C828E20AD530F565D981C1DF60DD90'
}

# Replace individual files on the same volume. Restore the ZIP if the checksum is locked.
function Publish-WtmPackage([string]$Staged, [string]$Target) {
    $backup = "$Staged.previous"
    $hadZip = [IO.File]::Exists($Target)
    if ($hadZip) { [IO.File]::Replace($Staged, $Target, $backup) }
    else { [IO.File]::Move($Staged, $Target) }
    try {
        if ([IO.File]::Exists("$Target.sha256")) {
            [IO.File]::Replace("$Staged.sha256", "$Target.sha256", "$backup.sha256")
        } else {
            [IO.File]::Move("$Staged.sha256", "$Target.sha256")
        }
    } catch {
        if ($hadZip) { [IO.File]::Replace($backup, $Target, $Staged) }
        else { [IO.File]::Delete($Target) }
        throw
    }
    [IO.File]::Delete($backup)
    [IO.File]::Delete("$backup.sha256")
}

Push-Location -LiteralPath $root
try {
    $entries = [ordered]@{}
    # The WebView, Preview watcher and package use the same reviewed asset list.
    $manifest = Get-Content -LiteralPath 'desktop\assets.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    $assets = @('assets.json') + $manifest.modules + $manifest.styles + $manifest.files
    if (($assets | Where-Object { $_ -cnotmatch '\A[a-z][a-z0-9-]*(?:\.min)?\.(?:js|css|json|html|ico|png|webp|avif)\z' }) -or
        ($assets | Group-Object | Where-Object Count -ne 1) -or
        $manifest.modules -cnotcontains 'app.js' -or $manifest.modules -contains 'dictionary-panel.js' -or
        ($manifest.modules | Where-Object { $_ -cnotmatch '\.js\z' }) -or
        ($manifest.styles | Where-Object { $_ -cnotmatch '\.css\z' })) { throw 'Invalid desktop asset list' }
    $desktop = @(Get-ChildItem -LiteralPath 'desktop' -Force)
    if ($desktop | Where-Object { $_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) }) {
        throw 'Unexpected directory or link in desktop/'
    }
    $diff = Compare-Object $assets @($desktop.Name) -CaseSensitive
    if ($diff) { throw "Desktop asset list differs: $($diff.InputObject -join ', ')" }

    if ($Channel -eq 'Stable') {
        $source = [IO.File]::ReadAllText((Join-Path $root 'src\Desktop\App.cs'))
        $release = [regex]::Match($source, '(?m)^\s*public const string Release\s*=\s*"(\d+\.\d+\.\d+)"\s*;').Groups[1].Value
        $core = [xml](Get-Content -LiteralPath 'src\Wtm.Core.csproj' -Raw -Encoding UTF8)
        if (!$release -or $release -ne $core.SelectSingleNode('/Project/PropertyGroup/Version').InnerText -or
            ($Version -and $Version -ne $release)) { throw 'WTM package and source versions differ' }
        $notes = Join-Path $root "docs\releases\$release.md"
        if (![IO.File]::Exists($notes) -or [string]::IsNullOrWhiteSpace([IO.File]::ReadAllText($notes))) {
            throw "Missing or empty release notes: $release"
        }
        $wdm = if ($env:WdmRoot) { $env:WdmRoot } else { '..\dictionary-manager' }
        $wdm = (Get-Item -LiteralPath $wdm).FullName
        $props = [xml](Get-Content -LiteralPath (Join-Path $wdm 'Directory.Build.props') -Raw -Encoding UTF8)
        $workspaceVersion = $props.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
        if ($workspaceVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid WDM source version' }
        $link = "https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v$release/WTM-$release-source.zip"
        $notice = @(Get-Content -LiteralPath 'NOTICE.md' -Encoding UTF8 | Where-Object { $_.StartsWith('本版的[完整源码包]') })
        if ($notice.Count -ne 1 -or !$notice[0].Contains("($link) 包含 WTM $release 和 WDM $workspaceVersion ")) {
            throw 'Current source link or WTM/WDM versions differ in NOTICE.md'
        }
        $guide = [IO.File]::ReadAllText((Join-Path $root 'docs\guide.md'))
        if (!$guide.Contains("[WTM-$release-source.zip]($link)") -or !$guide.Contains("WDM $workspaceVersion 词库组件源码")) {
            throw 'Check the source link and WDM version in docs/guide.md'
        }
    }
    foreach ($name in $licenses.Keys) {
        $path = Join-Path $root "LICENSES\$name"
        if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $licenses[$name]) {
            throw "Missing or changed third-party license: LICENSES/$name"
        }
        $entries["LICENSES/$name"] = $path
    }
    $buildArgs = @('-NoProfile', '-File', (Join-Path $root 'build.ps1'))
    if ($SdkRoot) { $buildArgs += @('-SdkRoot', $SdkRoot) }
    if ($Channel -eq 'Preview') { $buildArgs += '-Preview' }
    if ($NoRestore) { $buildArgs += '-NoRestore' }
    & powershell.exe @buildArgs
    if ($LASTEXITCODE) { throw 'Build failed' }

    $bin = Join-Path $root 'src\Desktop\bin\Release\net48'
    # The desktop executable ships all UI assets through the reviewed manifest.
    # Reject builds with additional embedded resources, including Preview builds.
    $application = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $bin $exeName)))
    if ($application.GetManifestResourceNames().Length -ne 0) {
        throw 'Unexpected embedded resources in the desktop executable. Build from the clean source archive.'
    }
    $productVersion = (Get-Item -LiteralPath (Join-Path $bin $exeName)).VersionInfo.ProductVersion
    $appVersion = $productVersion -replace '-preview$', ''
    if ($appVersion -notmatch '^\d+\.\d+\.\d+$' -or
        ($productVersion -match '-preview$') -ne ($Channel -eq 'Preview')) { throw 'Invalid application version or channel' }
    if (!$Version) { $Version = $appVersion }
    if ($Channel -eq 'Stable') {
        $coreVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $bin 'Wtm.Core.dll')).Version
        if ($Version -ne $appVersion -or $Version -ne $release -or $coreVersion -ne [version]"$release.0") {
            throw 'WTM package, application and core versions differ'
        }
        foreach ($name in 'Wdm.Workspace.dll','Wdm.Core.dll') {
            $path = Join-Path $bin "modules\WDM\$name"
            $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($path))
            $flags = $assembly.GetCustomAttributes([Diagnostics.DebuggableAttribute], $false)
            if ($flags.IsJITOptimizerDisabled -contains $true) { throw "Unoptimized WDM module: $name" }
            $built = Join-Path $wdm "src\Workspace\bin\Stable\net48\$name"
            if ($assembly.GetName().Version -ne [version]"$workspaceVersion.0" -or
                (Get-FileHash -LiteralPath $path).Hash -ne (Get-FileHash -LiteralPath $built).Hash) {
                throw "WDM module differs from build $workspaceVersion : $name"
            }
        }
    }
    $packageName = if ($Channel -eq 'Preview') { "WTM-$Version-preview-windows-x64" } else { "WTM-$Version-windows-x64" }

    # Never ship stale files, test executables or browser data from a shared build directory.
    foreach ($name in @(
        $exeName, "$exeName.config", 'Wtm.Core.dll', 'Tomlyn.dll', 'e_sqlite3.dll',
        'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll',
        'Microsoft.Bcl.AsyncInterfaces.dll', 'System.Buffers.dll', 'System.Collections.Immutable.dll',
        'System.IO.Pipelines.dll', 'System.Memory.dll', 'System.Numerics.Vectors.dll',
        'System.Runtime.CompilerServices.Unsafe.dll', 'System.Text.Encodings.Web.dll',
        'System.Text.Json.dll', 'System.Threading.Tasks.Extensions.dll'
    )) { $entries[$name] = Join-Path $bin $name }
    foreach ($name in $assets) { $entries["desktop/$name"] = Join-Path $root "desktop\$name" }
    foreach ($doc in @('LICENSE', 'LICENSES/GPL-3.0.txt', 'NOTICE.md')) {
        $entries[$doc] = Join-Path $root $doc
    }
    $entries['使用说明.txt'] = Join-Path $here '使用说明.txt'
    $entries['AGENTS.md'] = Join-Path $here 'agent-guide.md'
    foreach ($name in @('Wdm.Workspace.dll','Wdm.Core.dll','LICENSE','GPL-3.0.txt')) {
        $entries["modules/WDM/$name"] = Join-Path $bin "modules\WDM\$name"
    }

    $expected = @{}
    foreach ($key in $entries.Keys) {
        $source = Get-Item -LiteralPath $entries[$key]
        if (!$source.Length) { throw "Empty package input: $key" }
        $expected["$packageName/$key"] = (Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256).Hash
    }
    if ($CheckOnly) {
        Write-Host "Verified $packageName ($($entries.Count) files). No package written."
        return
    }
    $directory = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir))
    $zipPath = Join-Path $directory.FullName "$packageName.zip"
    $staged = "$zipPath.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $zip = [IO.Compression.ZipFile]::Open($staged, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($key in ($entries.Keys | Sort-Object)) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $zip, $entries[$key], "$packageName/$key", [IO.Compression.CompressionLevel]::Optimal
                ) | Out-Null
            }
        } finally { $zip.Dispose() }

        $verify = [IO.Compression.ZipFile]::OpenRead($staged)
        $unpackedBytes = 0L
        try {
            foreach ($entry in $verify.Entries) {
                $unpackedBytes += $entry.Length
                $stream = $entry.Open()
                try { $actual = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
                finally { $stream.Dispose() }
                if ($expected[$entry.FullName] -ne $actual) { throw "Invalid ZIP entry: $($entry.FullName)" }
                $expected.Remove($entry.FullName)
            }
            if ($expected.Count) { throw "Missing ZIP entries: $($expected.Keys -join ', ')" }
        } finally { $verify.Dispose() }

        $zipBytes = (Get-Item -LiteralPath $staged).Length
        $hash = (Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash.ToLowerInvariant()
        Set-Content -LiteralPath "$staged.sha256" -Value "$hash  $packageName.zip" -Encoding Ascii
        Publish-WtmPackage $staged $zipPath
    } finally {
        [IO.File]::Delete($staged)
        [IO.File]::Delete("$staged.sha256")
    }

    Write-Host ("Packed {0} files: {1:N2} MiB zipped ({2} bytes), {3:N2} MiB unpacked" -f $entries.Count, ($zipBytes / 1MB), $zipBytes, ($unpackedBytes / 1MB))
    Write-Host "SHA256: $hash"
    Write-Host "Output: $zipPath"
} finally {
    Pop-Location
}
