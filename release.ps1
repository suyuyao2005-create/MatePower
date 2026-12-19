param([string]$OutDir='bin\candidate')
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    if($PSVersionTable.PSEdition -ne 'Core'){throw 'Use PowerShell 7 for packaging.'}
    $out=(New-Item -ItemType Directory -Force -Path $OutDir).FullName
    $scratch=Join-Path $out ('build-'+[guid]::NewGuid().ToString('N').Substring(0,8))
    & .\build.ps1 -Test -OutDir $scratch
    $main=Join-Path $scratch 'MatePower.Community.exe'
    $setup=Join-Path $scratch 'MatePower.Setup.exe'
    $version=[Reflection.AssemblyName]::GetAssemblyName($main).Version.ToString(3)
    if($version -ne [Reflection.AssemblyName]::GetAssemblyName($setup).Version.ToString(3)){throw 'Version mismatch'}
    $stream=[IO.File]::OpenRead($setup)
    try{
        $pe=[System.Reflection.PortableExecutable.PEReader]::new($stream)
        $metadata=[System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $found=0
        foreach($id in $metadata.ManifestResources){
            $res=$metadata.GetManifestResource($id)
            if($metadata.GetString($res.Name) -ne 'Product'){continue}
            $found++
            $reader=$pe.GetSectionData($pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress).GetReader()
            $reader.Offset=[int]$res.Offset
            $bytes=$reader.ReadBytes($reader.ReadInt32())
            $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
            if($digest -ne (Get-FileHash -LiteralPath $main).Hash){throw 'Installer payload mismatch'}
        }
        if($found -ne 1){throw 'Missing installer payload'}
    } finally { $stream.Dispose() }

    $tag="MatePower-Community-$version"
    $share=New-Item -ItemType Directory -Path (Join-Path $scratch 'share')
    $full=New-Item -ItemType Directory -Path (Join-Path $scratch 'portable')
    Copy-Item -LiteralPath $setup -Destination (Join-Path $share.FullName "$tag-Setup-x64.exe")
    Copy-Item -LiteralPath 'docs\TRYOUT.txt','COPYRIGHT.md' -Destination $share.FullName
    Copy-Item -LiteralPath $main,$setup,'docs\TRYOUT.txt','COPYRIGHT.md','docs\CALIBRATION.md','docs\EPP.md','SECURITY.md','CHANGELOG.md' -Destination $full.FullName
    foreach($set in @($share,$full)){
        $suffix=if($set.Name -eq 'share'){'Trial-x64'}else{'windows-x64'}
        $target=Join-Path $out "$tag-$suffix.zip"
        $list=Get-ChildItem -LiteralPath $set.FullName -File
        $list|ForEach-Object {"$((Get-FileHash $_.FullName).Hash)  $($_.Name)"}|Set-Content (Join-Path $set.FullName 'SHA256SUMS.txt') -Encoding ascii
        $files=Get-ChildItem -LiteralPath $set.FullName -File
        Compress-Archive -LiteralPath $files.FullName -DestinationPath $target -CompressionLevel Optimal -Force
        $zip=[IO.Compression.ZipFile]::OpenRead($target)
        try{
            if($zip.Entries.Count -ne $files.Count){throw 'Missing archive entries'}
            foreach($file in $files){
                $entry=$zip.GetEntry($file.Name).Open()
                try{
                    if((Get-FileHash -InputStream $entry).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash){throw 'Archive mismatch'}
                }finally{$entry.Dispose()}
            }
        }finally{$zip.Dispose()}
    }
    Copy-Item -LiteralPath $setup -Destination (Join-Path $out "$tag-Setup-x64.exe")
    Copy-Item -LiteralPath $main -Destination (Join-Path $out "$tag-Portable-x64.exe")
    Get-ChildItem -LiteralPath $out -File | Where-Object {$_.Name -like "$tag-*" -and $_.Extension -in '.exe','.zip'} |
        Sort-Object Name | ForEach-Object {"$((Get-FileHash $_.FullName).Hash)  $($_.Name)"} |
        Set-Content (Join-Path $out "$tag-SHA256SUMS.txt") -Encoding ascii
    Write-Host "Packaged $version and verified both archives"
} finally {Pop-Location}
