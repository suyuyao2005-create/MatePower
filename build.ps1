param([switch]$Test,[string]$OutDir="bin")
$ErrorActionPreference="Stop"
$process=Get-Process -Id $PID
$previous=$process.PriorityClass
Push-Location -LiteralPath $PSScriptRoot
try {
    $process.PriorityClass="BelowNormal"
    $fr="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
    $csc=Join-Path $fr "csc.exe"
    $out=(New-Item -ItemType Directory -Path $OutDir -Force).FullName
    $flags='/warnaserror+','/nologo','/optimize+','/codepage:65001','/utf8output','/platform:x64'
    $common='src\Model.cs','src\Advisor.cs','src\Transaction.cs','src\Calibration.cs','src\Example.cs','src\Formats.cs'
    $windows='/r:System.Management.dll','/r:System.Xaml.dll',"/r:$fr\WPF\WindowsBase.dll","/r:$fr\WPF\PresentationCore.dll","/r:$fr\WPF\PresentationFramework.dll",'/resource:src\Shell.xaml,Shell.xaml','src\WindowsProbe.cs','src\PowerStore.cs','src\App.cs','src\Pages.cs','src\SingleWindow.cs'
    $common+='src\DeepPolicy.cs','src\DeepTrial.cs','src\RecoveryBook.cs','src\Edition.cs','src\Bundle.cs'
    $common+='src\Compatibility.cs','src\DisplayPlan.cs','src\DynamicPair.cs','src\ManualPolicy.cs'
    $display='/r:Microsoft.CSharp.dll','src\InternalPanel.cs','src\PanelModes.cs','src\DisplayTask.cs'
    $windows+='src\DisplayPage.cs','src\ProfilePage.cs','src\AppProbe.cs','src\ActivityPage.cs'
    $windows+='src\Pulse.cs','src\DeepPage.cs','src\SafetyPage.cs'
    $icon='/win32icon:assets\MatePower.ico'
    & $csc @flags $icon /target:winexe "/out:$out\MatePower.Community.exe" @common @windows @display
    if($LASTEXITCODE){throw 'Community build failed'}
    & $csc @flags $icon /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll "/resource:$out\MatePower.Community.exe,Product" "/out:$out\MatePower.Setup.exe" @common @display src\WindowsProbe.cs src\PowerStore.cs setup\Setup.cs
    if($LASTEXITCODE){throw 'Setup build failed'}
    if($Test){
        & $csc @flags /target:exe "/out:$out\OfflineTests.exe" @common tests\OfflineTests.cs tests\DeepChecks.cs tests\SafetyChecks.cs tests\DisplayChecks.cs
        if($LASTEXITCODE){throw 'Test build failed'}
        & "$out\OfflineTests.exe"
        if($LASTEXITCODE){throw 'Offline tests failed'}
        & "$PSScriptRoot\tests\Static.ps1" -Bin $out
    }
    Get-FileHash -LiteralPath "$out\MatePower.Community.exe","$out\MatePower.Setup.exe"
} finally {
    $process.PriorityClass=$previous
    Pop-Location
}
