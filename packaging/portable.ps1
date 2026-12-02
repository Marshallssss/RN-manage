# Requires PowerShell 7. Build into a fresh staging directory so local business files cannot enter the ZIP.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$artifacts=Join-Path $root artifacts
$stage=Join-Path $artifacts ("package-"+[guid]::NewGuid().ToString('N'))
$app=Join-Path $stage ReleaseNoteManager
& "$PSScriptRoot/build.ps1" -OutputDirectory $app
Copy-Item -LiteralPath "$root/README.md" -Destination $app
$licenses=New-Item -ItemType Directory -Path "$app/licenses"
foreach($lib in 'react','react-dom','scheduler'){
    Copy-Item -LiteralPath "$root/web/node_modules/$lib/LICENSE" -Destination "$licenses/$lib-LICENSE.txt"
}
$assets=Get-Content "$root/src/Host/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
foreach($entry in $assets.libraries.GetEnumerator()){
    if(!$entry.Value.path){continue}
    foreach($cache in $assets.packageFolders.Keys){
        $source=Join-Path $cache $entry.Value.path
        if(!(Test-Path -LiteralPath $source)){continue}
        $prefix=$entry.Key.Replace('/','-')
        Get-ChildItem -File -LiteralPath $source | Where-Object Name -match 'license|notice|\.nuspec$' | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination "$licenses/$prefix-$($_.Name)"
        }
        break
    }
}
$runtimeRoot=Split-Path (Get-Command dotnet).Source
foreach($name in 'LICENSE.txt','ThirdPartyNotices.txt'){Copy-Item -LiteralPath "$runtimeRoot/$name" -Destination "$licenses/dotnet-$name"}
Copy-Item -LiteralPath "$root/src/Host/packages.lock.json","$root/web/package-lock.json" -Destination $licenses
$manifest=@(Get-ChildItem -File -Recurse -LiteralPath $app | ForEach-Object {
    [ordered]@{path=[IO.Path]::GetRelativePath($app,$_.FullName);bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}
})
$manifest | ConvertTo-Json | Set-Content -Encoding utf8NoBOM "$app/manifest.json"
$zip=Join-Path $stage 'ReleaseNoteManager-win-x64.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($app,$zip,[IO.Compression.CompressionLevel]::Optimal,$true)
$unpacked=Join-Path $stage verify
[IO.Compression.ZipFile]::ExtractToDirectory($zip,$unpacked)
$verified=Join-Path $unpacked ReleaseNoteManager
foreach($record in (Get-Content "$verified/manifest.json" -Raw | ConvertFrom-Json)){
    if((Get-FileHash -LiteralPath (Join-Path $verified $record.path)).Hash -ne $record.sha256){throw "Hash mismatch: $($record.path)"}
}
Push-Location $root
$oldExe=$env:RN_TEST_EXE
try {
    $env:RN_TEST_EXE=Join-Path $verified ReleaseNoteManager.exe
    node tests/smoke.mjs
    if($LASTEXITCODE){throw 'Portable package failed smoke tests'}
}finally{$env:RN_TEST_EXE=$oldExe;Pop-Location}
$final=Join-Path $artifacts 'ReleaseNoteManager-win-x64.zip'
[IO.File]::Move($zip,$final,$true)
(Get-FileHash -LiteralPath $final).Hash | Set-Content -Encoding ascii "$final.sha256"
# Both temporary copies were created by this invocation under the dedicated artifacts root.
if((Resolve-Path $stage).Path -eq (Join-Path (Resolve-Path $artifacts).Path (Split-Path -Leaf $stage)) -and (Split-Path -Leaf $stage) -match '^package-[0-9a-f]{32}$'){Remove-Item -LiteralPath $stage -Recurse -Force}
Get-Item -LiteralPath $final | Select-Object FullName,Length
