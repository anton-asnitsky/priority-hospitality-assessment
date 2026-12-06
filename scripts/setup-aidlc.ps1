#Requires -Version 7
<#
.SYNOPSIS
  Configures this repository for AWS AI-DLC on Claude Code.
.DESCRIPTION
  Requires the AI-DLC CLI (`aidlc`). Install it first:
    irm https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.ps1 | iex
#>
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)

if (-not (Get-Command aidlc -ErrorAction SilentlyContinue)) {
  Write-Error "aidlc not found. Install: irm https://github.com/awslabs/aidlc-workflows/releases/latest/download/install.ps1 | iex"
}
aidlc version
aidlc config --harness claude
aidlc doctor
Write-Host "`nDone. Open Claude Code here and run:  /aidlc mvp Build the platform described in docs/product/vision.md"
