# Builds HallowFind.exe with the C# compiler that ships with Windows (.NET Framework 4.8) - nothing to install.
#   .\build.ps1          the app
#   .\build.ps1 -Tests   also tests\FindTests.exe (index build / watcher / persistence on a generated temp tree, query parser and
#                        filters, ranking, calculator and units, web queries, settings list, the 1.5 million entry search timing,
#                        pipe / status contents; 1.2: inside-files index and indexer, history / pins, the wrapping preview;
#                        1.4: documents inside files (.docx / .xlsx / .pptx / .pdf), saved and recent searches;
#                        1.5: folder sizes, size: on folders, wildcards inside words (+ timing), recently opened files in ranking;
#                        1.6: catch-up at start by folder times, regex pre-filter (+ timing), .odt / .doc / .xls, rename / terminal /
#                        several results, saved search counts; tests\FindTests.exe --bench-catchup times a 200,000 file made-up tree;
#                        1.7: exact words / left-out words / filters inside files, .ppt, .xls numbers, .rtf, .epub, damaged and
#                        hostile documents, 1.6's index; tests\FindTests.exe --bench-content times inside-files searches -
#                        nothing is launched, no hotkey is registered, only the test folder is indexed)
param([switch]$Tests)
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$src = Join-Path $PSScriptRoot 'src'
$out = Join-Path $PSScriptRoot 'HallowFind.exe'
$refs = "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll", "$wpf\UIAutomationProvider.dll", "$wpf\UIAutomationTypes.dll", "$fw\System.Xaml.dll",
    "$fw\System.Windows.Forms.dll", "$fw\System.Drawing.dll", "$fw\System.Runtime.Serialization.dll", "$fw\System.Core.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll",
    "$fw\System.Web.Extensions.dll", "$fw\System.Security.dll"
$common = @('/nologo', '/optimize+', "/win32icon:$src\hallow.ico", "/resource:$src\Theme.xaml,HallowFind.Theme.xaml", "/resource:$src\hallow.ico,HallowFind.hallow.ico") + ($refs | ForEach-Object { "/reference:$_" })
$files = Get-ChildItem $src -Filter *.cs | ForEach-Object FullName
& "$fw\csc.exe" @($common + @('/target:winexe', "/out:$out", '/main:HallowFind.Program') + $files)
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"Built $out ($([math]::Round((Get-Item $out).Length / 1KB)) KB)"
if ($Tests) {
    $t = Join-Path $PSScriptRoot 'tests\FindTests.exe'
    & "$fw\csc.exe" @($common + @('/target:exe', "/out:$t", '/main:HallowFind.Tests.Run') + $files + (Get-ChildItem (Join-Path $PSScriptRoot 'tests') -Filter *.cs | ForEach-Object FullName))
    if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
    "Built $t"
}
