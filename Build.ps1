$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$release = Join-Path $root 'release'
New-Item -ItemType Directory -Force -Path $release | Out-Null
$bank = Join-Path $root 'knowledge-bank'
foreach ($relative in @('index.html', 'app.js', 'bank-data.js', 'assets\manifest.json')) {
    $required = Join-Path $bank $relative
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw ('Missing offline knowledge bank asset: ' + $required) }
}
$framework = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$refs = @(
    (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $framework 'System.Runtime.Serialization.dll'),
    (Join-Path $framework 'System.Core.dll')
)
foreach ($ref in $refs) { if (-not (Test-Path -LiteralPath $ref)) { throw ('Missing reference: ' + $ref) } }
$refArgs = @(); foreach ($ref in $refs) { $refArgs += '/r:' + $ref }
$out = Join-Path $release 'YunnanExam.exe'
$sources = @((Join-Path $root 'ProvinceApp.cs'), (Join-Path $root 'ProvinceModels.cs'), (Join-Path $root 'BeginnerPlan.cs'), (Join-Path $root 'Verification.cs'))
$uiResource = '/resource:' + (Join-Path $root 'UI.xaml') + ',UI.xaml'
$guideResource = '/resource:' + (Join-Path $root 'BeginnerGuide.txt') + ',BeginnerGuide.txt'
& $csc /nologo /target:winexe /platform:x64 /codepage:65001 /utf8output /optimize+ ('/out:' + $out) @refArgs $uiResource $guideResource @sources
$compileCode = $LASTEXITCODE
if ($compileCode -ne 0) { Write-Output ('BUILD FAILED exit=' + $compileCode); exit $compileCode }
$report = Join-Path $root 'selftest-results.txt'
$info = New-Object System.Diagnostics.ProcessStartInfo
$info.FileName = $out
$info.Arguments = '--selftest "' + $report + '"'
$info.UseShellExecute = $true
$process = [System.Diagnostics.Process]::Start($info)
$process.WaitForExit()
$testCode = $process.ExitCode
if ($testCode -ne 0) { Write-Output ('SELFTEST FAILED exit=' + $testCode); exit $testCode }
Write-Output ('BUILT AND TESTED ' + $out + ' (' + (Get-Item -LiteralPath $out).Length + ' bytes)')
Write-Output ('SELFTEST PASS ' + $report)
$releaseBank = Join-Path $release 'knowledge-bank'
if (Test-Path -LiteralPath $releaseBank) { Remove-Item -LiteralPath $releaseBank -Recurse -Force }
Copy-Item -LiteralPath $bank -Destination $releaseBank -Recurse -Force
$copiedBank = Join-Path $releaseBank 'bank-data.js'
if ((Get-Item -LiteralPath $copiedBank).Length -lt 100000) { throw 'Copied offline question bank is unexpectedly small.' }
$webItems = @(Get-ChildItem -LiteralPath $releaseBank -Recurse -File)
$webBytes = ($webItems | Measure-Object -Property Length -Sum).Sum
Write-Output ('OFFLINE BANK PASS ' + $webBytes + ' bytes copied to ' + $releaseBank)
$pdb = [System.IO.Path]::ChangeExtension($out, '.pdb')
if (Test-Path -LiteralPath $pdb) { Remove-Item -LiteralPath $pdb -Force }
$transient = Join-Path $release 'selftest.txt'
if (Test-Path -LiteralPath $transient) { Remove-Item -LiteralPath $transient -Force }
exit 0
