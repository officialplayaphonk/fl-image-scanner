[CmdletBinding()]
param([string]$OutputPath = (Join-Path $PSScriptRoot 'FL Image Scanner.exe'))

$ErrorActionPreference = 'Stop'
$frameworkDirectory = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $frameworkDirectory 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'Build on 64-bit Windows with .NET Framework 4.8 or later.'
}

$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$icon = Join-Path $PSScriptRoot 'AppIcon.ico'
$destination = [IO.Path]::GetFullPath($OutputPath)
$arguments = @(
    '/nologo'
    '/langversion:5'
    '/platform:x64'
    '/target:winexe'
    '/optimize+'
    '/warn:4'
    '/r:System.Windows.Forms.dll'
    '/r:System.Drawing.dll'
    '/r:System.IO.Compression.dll'
    '/r:System.IO.Compression.FileSystem.dll'
    "/win32manifest:$manifest"
    "/win32icon:$icon"
    "/resource:$icon,FLImageScanner.AppIcon.ico"
    "/out:$destination"
) + $sources

& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "The compiler exited with code $LASTEXITCODE." }
Write-Output $destination
