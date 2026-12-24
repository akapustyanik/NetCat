$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$helper = Join-Path $projectRoot 'tests\NetCat.RealAppAcceptance\bin\Release\net8.0-windows'
$guestHelper = 'C:\NetCat-Audit\20261105-real-app\helper'

$cred = Import-Clixml -LiteralPath "$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"
$session = New-PSSession -VMName VM11 -Credential $cred
try {
    Write-Host "Cleaning remote helper directory..."
    Invoke-Command -Session $session -ScriptBlock {
        param($path)
        Get-ChildItem -LiteralPath $path -File | Remove-Item -Force
    } -ArgumentList $guestHelper

    Write-Host "Copying fresh helper files..."
    Get-ChildItem -LiteralPath $helper -File | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $guestHelper -ToSession $session -Force
    }

    $vmDll = Invoke-Command -Session $session -ScriptBlock {
        Get-Item -LiteralPath 'C:\NetCat-Audit\20261105-real-app\helper\NetCat.RealAppAcceptance.dll' | Select-Object Name, Length, LastWriteTime
    }
    Write-Host "Verified remote helper on VM11:"
    $vmDll | Format-Table
} finally {
    Remove-PSSession $session
}
