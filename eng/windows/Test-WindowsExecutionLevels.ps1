# Copyright (c) 2026 DaKang233.
# SPDX-License-Identifier: MIT

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Directory,
    [string] $Installer
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$tool = Get-Command mt.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
if (!$tool) {
    $kits = Get-ItemPropertyValue -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -Name KitsRoot10
    $tool = Get-ChildItem -Path (Join-Path $kits 'bin\10.*\x64\mt.exe') -File |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (!$tool) { throw 'Install Windows SDK Manifest Tool (mt.exe) to check the packaged execution levels.' }

function Assert-WindowsExecutionLevel([string] $Path, [string] $Expected) {
    $executable = (Resolve-Path -LiteralPath $Path).Path
    $manifest = [IO.Path]::GetTempFileName()
    try {
        & $tool -nologo "-inputresource:$executable;#1" "-out:$manifest"
        if ($LASTEXITCODE -ne 0) { throw "Unable to extract the application manifest from $executable." }
        [xml]$document = Get-Content -LiteralPath $manifest -Raw
        $levels = $document.SelectNodes("//*[local-name()='requestedExecutionLevel']")
        if ($levels.Count -ne 1 -or $levels[0].GetAttribute('level') -cne $Expected -or
            $levels[0].GetAttribute('uiAccess') -notin @('', 'false')) {
            throw "Unexpected execution level for $executable. Expected $Expected with UI access disabled."
        }
        Write-Host "  $([IO.Path]::GetFileName($executable))  $Expected"
    }
    finally { Remove-Item -LiteralPath $manifest -Force }
}

Assert-WindowsExecutionLevel (Join-Path $Directory 'FurinaChronicle.Windows.exe') 'asInvoker'
Assert-WindowsExecutionLevel (Join-Path $Directory 'FurinaChronicle.Importer.exe') 'asInvoker'
Assert-WindowsExecutionLevel (Join-Path $Directory 'EmbeddedYae\FurinaChronicle.Yae.exe') 'requireAdministrator'
if ($Installer) { Assert-WindowsExecutionLevel $Installer 'asInvoker' }
