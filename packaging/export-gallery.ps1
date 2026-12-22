[CmdletBinding()]
param(
    [ValidateRange(1,99)][decimal]$Top = 67.15,
    [ValidateRange(1,99)][decimal]$Bottom = 32.85,
    [ValidateRange(0,12)][decimal]$LineWidth = 3,
    [string]$Theme = 'fillyitm·游戏·水上回廊',
    [string]$Current = 'fillyitm·野外图鉴·海湾晴日',
    [string]$Samples,
    [switch]$Open
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
if (!$Samples) { $Samples = [IO.Path]::GetFullPath("$project\..\..\dist") }
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" }
if (!(Test-Path -LiteralPath $cache)) { throw '请先按开发手册还原 WTM 构建依赖。' }
if (!(Test-Path -LiteralPath $Samples -PathType Container)) { throw '请用 -Samples 指定正式 .wtheme 包所在目录。' }
$names = @(Get-ChildItem -LiteralPath $Samples -File -Filter '*.wtheme' |
    ForEach-Object { $_.BaseName -replace '-v\d+(\.\d+)*$','' } | Sort-Object -Unique)
if (!$names.Count) { throw "样本目录中没有 .wtheme 包。$Samples" }

# 只复制编译所需的源文件。与正在使用的 Preview、测试和发行包完全分开。
$id = [guid]::NewGuid().ToString('N')
$temp = Join-Path $project "checks\gallery-$id"
$process = $null
$null = New-Item -ItemType Directory -Path $temp
try {
    foreach ($folder in 'src','src\Core','src\Sqlite','src\Desktop','desktop','tests','packaging') {
        $dest = New-Item -ItemType Directory -Path (Join-Path $temp $folder)
        Get-ChildItem -LiteralPath (Join-Path $project $folder) -File |
            Where-Object { $_.Extension -in '.cs','.csproj','.css','.js','.html','.ico','.png','.json' -or $_.Name -eq 'agent-guide.md' } |
            Copy-Item -Destination $dest.FullName
    }
    foreach ($library in 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll') {
        Copy-Item -LiteralPath (Join-Path $project $library) -Destination $temp
    }
    $csproj = Join-Path $temp 'src\Desktop\Wtm.Desktop.csproj'
    & dotnet build $csproj -c Release -p:WtmChannel=UiTest -p:WtmGallery=true -p:UseSharedCompilation=false -p:NuGetAudit=false --source $cache --nologo -v:q
    if ($LASTEXITCODE) { throw '截图程序编译失败。' }
    $bin = Join-Path $temp 'src\Desktop\bin\Release\net48'
    $exe = Join-Path $bin 'ManagerUITest.exe'
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "无法识别正式版本号 $version" }
    $list = Join-Path $temp 'samples.txt'
    [IO.File]::WriteAllLines($list,[string[]]$names)
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.WindowStyle = 'Hidden'
    $start.WorkingDirectory = $bin
    $vars = $start.EnvironmentVariables
    foreach ($key in @($vars.Keys)) {
        if ($key -like 'WTM_TEST_*') { $vars.Remove($key) }
    }
    $vars['TEMP'] = $vars['TMP'] = $temp
    $vars['WEBVIEW2_USER_DATA_FOLDER'] = Join-Path $temp 'browser'
    $vars['WTM_GALLERY_SAMPLES'] = $list
    $vars['WTM_GALLERY_DETAIL'] = $Theme
    $vars['WTM_GALLERY_CURRENT'] = $Current
    $vars['WTM_GALLERY_TOP'] = [string]$Top
    $vars['WTM_GALLERY_BOTTOM'] = [string]$Bottom
    $vars['WTM_GALLERY_LINE'] = [string]$LineWidth
    Write-Host "正在截取 WTM $version 的完整主题库窗口……"
    $process = [Diagnostics.Process]::Start($start)
    if (!$process.WaitForExit(90000)) {
        $process.Kill()
        $process.WaitForExit()
        throw '截图超时，请确认清风已启动。'
    }
    $results = Join-Path $bin 'checks'
    if ($process.ExitCode -eq 2) { throw '另一个 WTM 窗口测试正在运行。' }
    $status = [IO.File]::ReadAllText((Join-Path $results 'ui-result.txt'))
    if ($process.ExitCode -or $status -ne 'PASS') { throw "请确认清风正在运行、样本主题已安装。$status" }

    Add-Type -AssemblyName System.Drawing
    $files = 'light.png','dark.png','gallery.png'
    foreach ($file in $files) {
        $image = [Drawing.Bitmap]::new((Join-Path $results $file))
        try {
            if ($image.Width -ne 2800 -or $image.Height -ne 1766) { throw "截图尺寸异常 $file" }
            $left = $image.GetPixel(1,1).GetBrightness()
            $right = $image.GetPixel(2798,1).GetBrightness()
            if (($left -gt 0.6) -ne ($file -ne 'dark.png') -or ($right -gt 0.6) -ne ($file -eq 'light.png')) {
                throw "标题栏配色异常 $file"
            }
        } finally { $image.Dispose() }
    }
    $out = Join-Path $project ("previews\WTM-{0}-{1}" -f $version,(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    $null = New-Item -ItemType Directory -Path $out
    foreach ($file in $files) { Copy-Item -LiteralPath (Join-Path $results $file) -Destination $out }
    $target = Join-Path $out 'gallery.png'
    Write-Output $target
    if ($Open) { Invoke-Item -LiteralPath $target }
} finally {
    # 只清理本轮新建的隔离目录，给 WebView2 退出和释放文件留出时间。
    $safe = (!$process -or $process.HasExited) -and
        ((Resolve-Path -LiteralPath $temp).Path -eq (Join-Path $project "checks\gallery-$id")) -and
        !((Get-Item -LiteralPath $temp).Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        !(Get-ChildItem -LiteralPath $temp -Recurse -Force -Attributes ReparsePoint -ErrorAction SilentlyContinue)
    if ($process) { $process.Dispose() }
    if ($safe) {
        for ($attempt = 0; $attempt -lt 10; $attempt++) {
            try { Remove-Item -LiteralPath $temp -Recurse -Force; break }
            catch { Start-Sleep -Milliseconds 400 }
        }
    }
    if (Test-Path -LiteralPath $temp) { Write-Warning "临时目录仍在使用，已保留 $temp" }
}
