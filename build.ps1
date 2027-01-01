param([switch]$Test, [switch]$Live, [switch]$HostFrame, [int]$MappingIndex = 0, [switch]$StripBounds, [switch]$PanelProbe, [switch]$HoverHost, [switch]$WirelessTest, [switch]$Package)
$ErrorActionPreference = 'Stop'
if ($Package) {
    if ($Live -or $HostFrame -or $StripBounds -or $PanelProbe -or $HoverHost -or $WirelessTest) {
        throw 'Use -Package separately. It runs the complete offline test suite.'
    }
    $Test = $true
}
Set-Location -LiteralPath $PSScriptRoot
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (!(Test-Path -LiteralPath $compiler)) { throw 'Windows x64 with .NET Framework 4.8 is required.' }
$null = New-Item -ItemType Directory -Force -Path 'dist\CorePair','build'
$flags = @('/nologo','/langversion:5','/optimize+','/platform:x64','/codepage:65001','/warnaserror+',
    '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:Microsoft.CSharp.dll',
    '/r:System.Xaml.dll',"/lib:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF",
    '/r:WindowsBase.dll','/r:PresentationCore.dll','/r:PresentationFramework.dll',
    '/resource:src\Editor.xaml,CorePair.Editor.xaml','/win32manifest:src\app.manifest')
$sources = @(Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object { $_.FullName })
if ($HoverHost) {
    $null=New-Item -ItemType Directory -Force -Path 'build\hover-host'
    & $compiler @flags /define:HOVER_TEST /target:exe /main:CorePair.HoverHost /out:build\hover-host\Probe.exe @sources tests\HoverHost.cs tests\PanelBatteries.cs
    if ($LASTEXITCODE -ne 0) { throw 'Hover integration compilation failed' }
    & .\build\hover-host\Probe.exe
    if ($LASTEXITCODE -ne 0) { throw 'Hover integration failed' }
    return
}
if ($PanelProbe) {
    & $compiler @flags /target:exe /main:CorePair.PanelProbe /out:build\PanelProbe.exe @sources tests\PanelProbe.cs tests\PanelBatteries.cs
    if ($LASTEXITCODE -ne 0) { throw 'Panel check compilation failed' }
    & .\build\PanelProbe.exe
    if ($LASTEXITCODE -ne 0) { throw 'No visible CorePair strips' }
    return
}
if ($StripBounds) {
    & $compiler @flags /target:exe /out:build\StripBounds.exe tests\StripBounds.cs
    if ($LASTEXITCODE -ne 0) { throw 'Strip geometry check compilation failed' }
    & .\build\StripBounds.exe
    if ($LASTEXITCODE -ne 0) { throw 'No visible BatteryHub strips' }
    return
}
if ($HostFrame) {
    & $compiler @flags /target:exe /main:CorePair.HostFrame /out:build\HostFrame.exe @sources tests\HostFrame.cs tests\PanelBatteries.cs
    if ($LASTEXITCODE -ne 0) { throw 'Frame check compilation failed' }
    & .\build\HostFrame.exe $MappingIndex
    if ($LASTEXITCODE -ne 0) { throw 'No frame' }
    return
}
& $compiler @flags /target:winexe /out:dist\CorePair\CorePair.exe @sources
if ($LASTEXITCODE -ne 0) { throw 'CorePair compilation failed' }
Copy-Item -LiteralPath src\addon.json -Destination dist\CorePair\addon.json -Force
Write-Output "Built $PSScriptRoot\dist\CorePair\addon.json"
if ($Test -or $Live -or $WirelessTest) {
    & $compiler @flags /target:exe /main:CorePair.Tests /out:build\Tests.exe @sources tests\Tests.cs tests\Appearance.cs tests\NetworkOrder.cs tests\Visibility.cs tests\Dashboards.cs tests\Selection.cs tests\Hardware.cs tests\Wireless.cs tests\BatteryExchange.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
    $mode = if ($WirelessTest) { 'wireless' } elseif ($Live) { 'live' } else { 'offline' }
    & .\build\Tests.exe $mode
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
}
if ($Package) {
    # Keep the installable pair at the repository URL. A normal build only updates dist.
    Copy-Item -LiteralPath 'dist\CorePair\CorePair.exe','dist\CorePair\addon.json' -Destination $PSScriptRoot -Force
    Get-FileHash -LiteralPath 'CorePair.exe','addon.json' -Algorithm SHA256
}
