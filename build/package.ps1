<#
.SYNOPSIS
    Produit un paquet autonome de Cinedex pour une plate-forme : exécutable unique + MediaInfo CLI embarqué,
    puis une archive et son empreinte SHA-256.
.EXAMPLE
    ./build/package.ps1 -Rid win-x64
    ./build/package.ps1 -Rid linux-x64
    ./build/package.ps1 -Rid osx-arm64
#>
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string]$Rid,
    [string]$Output = (Join-Path (Split-Path $PSScriptRoot -Parent) 'publish'),
    [string]$Dotnet = 'dotnet',
    # Coffret USB : joint VLC portable (build/fetch-vlc.ps1), que l'export copie sur le disque offert.
    [switch]$WithVlc
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$target = Join-Path $Output $Rid
if (Test-Path $target) {
    # Cinedex en cours d'exécution depuis ce dossier : on s'arrête avant de supprimer quoi que ce soit.
    # (Bobine* : nom de l'application avant son renommage.)
    foreach ($exe in Get-ChildItem -Path $target -File | Where-Object { $_.Name -like 'Cinedex*' -or $_.Name -like 'Bobine*' }) {
        try { [IO.File]::Open($exe.FullName, 'Open', 'ReadWrite', 'None').Dispose() }
        catch { throw "$($exe.FullName) est en cours d'utilisation : fermez Cinedex ou utilisez -Output vers un autre dossier." }
    }
    Remove-Item -Recurse -Force $target
}

& $Dotnet publish (Join-Path $root 'src/Cinedex.App') -c Release -r $Rid --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $target
if ($LASTEXITCODE -ne 0) { throw "Échec de la publication pour $Rid" }
# Symboles de débogage des bibliothèques natives (SkiaSharp, HarfBuzz) : inutiles à l'utilisateur, ~100 Mo.
Get-ChildItem -Path $target -Filter '*.pdb' | Remove-Item -Force

& (Join-Path $PSScriptRoot 'fetch-mediainfo.ps1') -Rid $Rid -Destination $target
if ($WithVlc) { & (Join-Path $PSScriptRoot 'fetch-vlc.ps1') -Rid $Rid -Destination $target }

Copy-Item (Join-Path $root 'README.md') $target
if ($Rid -like 'linux-*') {
    # Intégration au bureau : install.sh pose le lanceur .desktop (StartupWMClass=Cinedex) et les icônes hicolor,
    # sans quoi le dock GNOME affiche une icône générique.
    Copy-Item (Join-Path $PSScriptRoot 'linux/install.sh') $target
    Copy-Item -Recurse (Join-Path $PSScriptRoot 'linux/icons') (Join-Path $target 'icons')
    if (-not $IsWindows) { & chmod +x (Join-Path $target 'install.sh') (Join-Path $target 'Cinedex') }
}
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version
$archive = Join-Path $Output "Cinedex-$version-$Rid.zip"
if (Test-Path $archive) { Remove-Item -Force $archive }
Compress-Archive -Path (Join-Path $target '*') -DestinationPath $archive
$hash = (Get-FileHash -Algorithm SHA256 -Path $archive).Hash.ToLowerInvariant()
Set-Content -Path "$archive.sha256" -Value "$hash  $(Split-Path $archive -Leaf)"
Write-Host "Paquet : $archive"
Write-Host "SHA-256 : $hash"
if ($Rid -like 'linux-*' -and -not $IsWindows) {
    # Archive tar.gz en plus du .zip : elle conserve les droits d'exécution (Cinedex, install.sh, MediaInfo).
    $tarball = Join-Path $Output "Cinedex-$version-$Rid.tar.gz"
    if (Test-Path $tarball) { Remove-Item -Force $tarball }
    & tar -czf $tarball -C $Output --transform "s,^$Rid,cinedex," $Rid
    if ($LASTEXITCODE -ne 0) { throw "Échec de la création de $tarball" }
    $tarHash = (Get-FileHash -Algorithm SHA256 -Path $tarball).Hash.ToLowerInvariant()
    Set-Content -Path "$tarball.sha256" -Value "$tarHash  $(Split-Path $tarball -Leaf)"
    Write-Host "Paquet : $tarball"
}
