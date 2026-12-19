param([Parameter(Mandatory=$true)][string]$Bin)
$ErrorActionPreference='Stop'
$gui=(Get-Content src\App.cs,src\Pages.cs,src\DeepPage.cs,src\SafetyPage.cs -Raw -Encoding UTF8) -join [Environment]::NewLine
[xml]$view=Get-Content src\Shell.xaml -Raw -Encoding UTF8
$names=$view.SelectNodes('//*[@Name]') | ForEach-Object { $_.GetAttribute('Name') }
foreach($m in [regex]::Matches($gui,'Get<\w+>\("(\w+)"\)')){
    if(@($names | Where-Object {$_ -eq $m.Groups[1].Value}).Count -ne 1){throw "View mismatch $m"}
}
$all=(Get-ChildItem src,setup -Filter *.cs | ForEach-Object {Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8}) -join [Environment]::NewLine
if($all -match '(?i)https?://|System\.Net|Process\.GetProcesses|\.Kill\(|SetDisplayConfig|ChangeDisplaySettings|PowerSetActiveOverlay|SetProcessInformation|SetBrightness|schtasks|DispatcherTimer|RegistryKey|cmd\.exe|powershell\.exe'){throw "Unexpected system feature $($Matches[0])"}
if(($all | Select-String -Pattern 'powercfg\.exe' -AllMatches).Matches.Count -ne 1 -or !$all.Contains('"/qh "')){throw "Unexpected query surface"}
if($all -match 'Registry\.LocalMachine|DeleteSubKeyTree|Directory\.Delete|Environment\.Exit\('){throw 'Unexpected installer scope'}
$installer=Get-Content setup\Setup.cs -Raw -Encoding UTF8
if(!$installer.Contains('Registry.CurrentUser') -or !$installer.Contains('tx.Capture(s)') -or !$installer.Contains('Edition.CheckClosed()')){throw 'Installer guards missing'}
$testBytes=[IO.File]::ReadAllBytes((Join-Path $Bin 'OfflineTests.exe'))
if([Text.Encoding]::ASCII.GetString($testBytes) -match 'WindowsProbe|powrprof\.dll|PresentationFramework|PowerStore|System\.Management|SetThreadAffinityMask|Pulse'){throw 'Test binary references real hardware or GUI'}
foreach($app in 'MatePower.Community.exe','MatePower.Setup.exe'){
    $bytes=[IO.File]::ReadAllBytes((Join-Path $Bin $app))
    $pe=[BitConverter]::ToInt32($bytes,60)
    if([BitConverter]::ToUInt16($bytes,$pe+4) -ne 0x8664 -or [BitConverter]::ToUInt16($bytes,$pe+92) -ne 2){throw 'Unexpected PE target'}
    foreach($text in @([Text.Encoding]::ASCII.GetString($bytes),[Text.Encoding]::Unicode.GetString($bytes),[Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1))){
        if($text -match '(?i)[a-z]:\\users\\|\\AppData\\Local\\|\.pdb\b'){throw "Private metadata in $app"}
    }
}
Write-Host 'PASS view names, system API surface, offline isolation, PE and path checks'
