[CmdletBinding()]
param([string]$SdkRoot="$PSScriptRoot/sdk",[switch]$UiTest,[switch]$Preview)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    # 固定微软 WebView2 SDK 1.0.2210.55 的 .NET Framework 和 x64 运行库。
    $files=@{
        'Microsoft.Web.WebView2.Core.dll'='5E172B4F558723B7DBB7F568F301077C84D6571436FBE5A5F45BFA621C020403'
        'Microsoft.Web.WebView2.WinForms.dll'='BEF507A4CE7B6A848993BC504AF7E2273CEC22E77469787CB1D47D3F362164ED'
        'WebView2Loader.dll'='31423E905E29C8A40A483E81DAE1491990805FA066634D218B35BB96692BEF0D'
    }
    foreach ($name in $files.Keys) {
        if (!(Test-Path -LiteralPath $name)) {
            $source=Join-Path $SdkRoot $name
            if (!(Test-Path -LiteralPath $source)) {
                $source=if ($name -eq 'WebView2Loader.dll') { Join-Path $SdkRoot "runtimes\win-x64\native\$name" }
                    else { Join-Path $SdkRoot "lib\net45\$name" }
            }
            if ((Get-FileHash -LiteralPath $source).Hash -ne $files[$name]) {throw "Wrong WebView2 library $source"}
            Copy-Item -LiteralPath $source -Destination $name
        }
        if ((Get-FileHash -LiteralPath $name).Hash -ne $files[$name]) {throw "Unexpected library $name"}
    }
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (!(Test-Path 'desktop\SceneEncoder.exe') -or
        (Get-Item 'desktop\SceneEncoder.cs').LastWriteTime -gt (Get-Item 'desktop\SceneEncoder.exe').LastWriteTime) {
        & $compiler /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /r:System.Drawing.dll /out:desktop\SceneEncoder.exe desktop\SceneEncoder.cs
        if ($LASTEXITCODE) {throw 'Preview encoder compilation failed'}
    }
    $options=@('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',
        '/r:Microsoft.Web.WebView2.Core.dll','/r:Microsoft.Web.WebView2.WinForms.dll',
        '/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
    if (Test-Path -LiteralPath 'desktop\app.ico') {$options+='/win32icon:desktop\app.ico'}
    if ($UiTest) {$options+=@('/define:UITEST','/out:ManagerUITest.exe','tests\UiTest.cs')}
    elseif ($Preview) {$options+=@('/define:WTM_PREVIEW','/out:清风输入法主题管理器 Preview.exe')}
    else {$options+='/out:清风主题管理器.exe'}
    & $compiler @options 'desktop\App.cs'
    if ($LASTEXITCODE) {throw 'Desktop compilation failed'}
} finally { Pop-Location }
