param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if (!$OutputDirectory) {$OutputDirectory=Join-Path $root artifacts/ReleaseNoteManager}
Push-Location (Join-Path $root web)
try {
 npm.cmd ci --no-audit --no-fund
 if($LASTEXITCODE){throw 'npm ci failed'}
 npm.cmd run build
 if($LASTEXITCODE){throw 'Frontend build failed'}
}finally{Pop-Location}
dotnet publish "$root/src/Host" -c Release -r win-x64 --self-contained true -o "$OutputDirectory" -p:RestoreLockedMode=true -p:RestoreSources=https://pkgs.dev.azure.com/dnceng/public/_packaging/dotnet-public/nuget/v3/index.json
if($LASTEXITCODE){throw 'Publish failed'}
