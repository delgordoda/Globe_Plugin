param([string]$MaceDir)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $buildArgs = @('build', 'MaceGlobe.slnx', '-c', 'Release')
    if ($MaceDir) { $buildArgs += "-p:MaceDir=$MaceDir" }
    dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) { throw 'Release build failed. No files were staged or installed.' }

    $output = Join-Path $PSScriptRoot 'native\MaceGlobe\bin\Release\net10.0-windows'
    $stage = Join-Path $PSScriptRoot 'compiled'
    $plugins = 'C:\Users\Public\Documents\MACE\Plugins'
    $assembly = 'MaceGlobePlugIn.dll'
    $runtime = 'Microsoft.Web.WebView2.Core.dll'
    $assets = foreach ($folder in 'www', 'notices') {
        Get-ChildItem -LiteralPath (Join-Path $output $folder) -File -Recurse |
            ForEach-Object { $_.FullName.Substring($output.Length + 1) }
    }
    # Use the same manifest for both copies. Leave unrelated and obsolete files alone.
    $manifest = [ordered]@{}
    foreach ($file in (@($runtime) + $assets)) { $manifest["MaceGlobe\$file"] = $file }
    $manifest[$assembly] = $assembly

    function Copy-GlobeFile([string]$Source, [string]$Destination) {
        $hash = (Get-FileHash -LiteralPath $Source).Hash
        if ((Test-Path -LiteralPath $Destination) -and
            (Get-FileHash -LiteralPath $Destination).Hash -eq $hash) { return }
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Destination)) | Out-Null
        Copy-Item -LiteralPath $Source -Destination $Destination -Force
        if ((Get-FileHash -LiteralPath $Destination).Hash -ne $hash) {
            throw "Copy verification failed for $Destination"
        }
    }

    foreach ($path in $manifest.Keys) {
        Copy-GlobeFile (Join-Path $output $manifest[$path]) (Join-Path $stage $path)
    }
    Write-Host "Staged and verified $($manifest.Count) files in $stage"

    if (Get-Process | Where-Object { $_.ProcessName -eq 'MACE' }) {
        Write-Warning 'MACE is running. Installation skipped. Close MACE and rerun this script to install.'
        return
    }
    foreach ($path in $manifest.Keys) {
        Copy-GlobeFile (Join-Path $stage $path) (Join-Path $plugins $path)
    }
    Write-Host "Installed and verified $($manifest.Count) files in $plugins"
}
finally {
    Pop-Location
}
