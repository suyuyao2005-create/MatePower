param([Parameter(Mandatory=$true)][string]$Bin)
$ErrorActionPreference='Stop'
$gui=(Get-Content src\App.cs,src\Pages.cs,src\DeepPage.cs,src\SafetyPage.cs,src\DisplayPage.cs,src\ProfilePage.cs,src\ActivityPage.cs -Raw -Encoding UTF8) -join [Environment]::NewLine
[xml]$view=Get-Content src\Shell.xaml -Raw -Encoding UTF8
$names=$view.SelectNodes('//*[@Name]') | ForEach-Object { $_.GetAttribute('Name') }
foreach($m in [regex]::Matches($gui,'Get<\w+>\("(\w+)"\)')){
    if(@($names | Where-Object {$_ -eq $m.Groups[1].Value}).Count -ne 1){throw "View mismatch $m"}
}
$all=(Get-ChildItem src,setup -Filter *.cs | ForEach-Object {Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8}) -join [Environment]::NewLine
$other=Get-ChildItem src,setup -Filter *.cs | Where-Object Name -ne 'AppProbe.cs' | ForEach-Object {Get-Content $_.FullName -Raw -Encoding UTF8}
if($other -match 'Process\.GetProcesses'){throw 'Process enumeration outside manual sampling'}
$nonPanel=Get-ChildItem src,setup -Filter *.cs | Where-Object Name -ne 'InternalPanel.cs' | ForEach-Object {Get-Content $_.FullName -Raw -Encoding UTF8}
$panel=Get-Content src/InternalPanel.cs -Raw -Encoding UTF8
if($panel -match 'EDO1420|2880|1920|HUAWEI|MateBook'){throw 'Hard-coded panel allowlist'}
if(!$panel.Contains('if(!Accept(next,timing))') -or !$panel.Contains('Stable(ac);') -or !$panel.Contains('DynamicPair')){throw 'Missing display checks'}
if($nonPanel -match 'SetDisplayConfig|ChangeDisplaySettings'){throw 'Display writes outside panel backend'}
$nonTask=Get-ChildItem src,setup -Filter *.cs | Where-Object Name -ne 'DisplayTask.cs' | ForEach-Object {Get-Content $_.FullName -Raw -Encoding UTF8}
if($nonTask -match 'Schedule\.Service|RegisterTask\('){throw 'Task registration outside display module'}
$task=Get-Content src/DisplayTask.cs -Raw -Encoding UTF8
if(!$task.Contains('LeastPrivilege') -or !$task.Contains('InteractiveToken') -or $task -match 'TimeTrigger|Repetition|CalendarTrigger|HighestAvailable'){throw 'Task policy mismatch'}
$all=$all.Replace('http://schemas.microsoft.com/windows/2004/02/mit/task','')
if($all -match '(?i)https?://|System\.Net|\.Kill\(|PowerSetActiveOverlay|SetProcessInformation|SetBrightness|schtasks|DispatcherTimer|RegistryKey|cmd\.exe|powershell\.exe'){throw "Unexpected system feature $($Matches[0])"}
if(($all | Select-String -Pattern 'powercfg\.exe' -AllMatches).Matches.Count -ne 1 -or !$all.Contains('"/qh "')){throw "Unexpected query surface"}
if($all -match 'Registry\.LocalMachine|DeleteSubKeyTree|Directory\.Delete|Environment\.Exit\('){throw 'Unexpected installer scope'}
$installer=Get-Content setup\Setup.cs -Raw -Encoding UTF8
if(!$installer.Contains('Registry.CurrentUser') -or !$installer.Contains('tx.Capture(s)') -or !$installer.Contains('Edition.CheckClosed()')){throw 'Installer guards missing'}
$testBytes=[IO.File]::ReadAllBytes((Join-Path $Bin 'OfflineTests.exe'))
if([Text.Encoding]::ASCII.GetString($testBytes) -match 'WindowsProbe|powrprof\.dll|PresentationFramework|PowerStore|System\.Management|SetThreadAffinityMask|InternalPanel|DisplayTask|D3DKMT|Pulse'){throw 'Test binary references real hardware or GUI'}
foreach($app in 'MatePower.Community.exe','MatePower.Setup.exe'){
    $bytes=[IO.File]::ReadAllBytes((Join-Path $Bin $app))
    $pe=[BitConverter]::ToInt32($bytes,60)
    if([BitConverter]::ToUInt16($bytes,$pe+4) -ne 0x8664 -or [BitConverter]::ToUInt16($bytes,$pe+92) -ne 2){throw 'Unexpected PE target'}
    foreach($text in @([Text.Encoding]::ASCII.GetString($bytes),[Text.Encoding]::Unicode.GetString($bytes),[Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1))){
        if($text -match '(?i)[a-z]:\\users\\|\\AppData\\Local\\|\.pdb\b'){throw "Private metadata in $app"}
    }
}
Write-Host 'PASS view names, system API surface, offline isolation, PE and path checks'
