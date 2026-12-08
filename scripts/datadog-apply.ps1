#!/usr/bin/env pwsh
<#
.SYNOPSIS
  F-64 (ADR 0012 section 5, deployment.md 7.5): applies the versioned Datadog dashboard and monitors in
  deploy/observability/datadog/ to a Datadog account. Idempotent by title/name: existing ones are updated, new ones
  created, nothing is deleted. Datadog stays optional: without keys this script only validates the files.

.DESCRIPTION
  Needs DD_API_KEY and DD_APP_KEY in the environment (never in a committed file) and DD_SITE (default datadoghq.com).
  The data itself reaches Datadog only through the collector's Datadog overlay (compose.datadog.yaml or -Datadog).

.EXAMPLE
  pwsh scripts/datadog-apply.ps1 -Validate        # parse and check the files (CI, no account needed)
  $env:DD_API_KEY='...'; $env:DD_APP_KEY='...'; $env:DD_SITE='datadoghq.eu'; pwsh scripts/datadog-apply.ps1
#>
[CmdletBinding()]
param([switch] $Validate)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$dir = Join-Path (Split-Path -Parent $PSScriptRoot) 'deploy/observability/datadog'
$dashboardFile = Join-Path $dir 'dashboard.json'
$monitorFiles = @(Get-ChildItem -Path (Join-Path $dir 'monitors') -Filter '*.json' | Sort-Object Name)

# --- Validate: every file parses and carries what the API needs ---
$dashboard = Get-Content -Raw $dashboardFile | ConvertFrom-Json -Depth 64
foreach ($field in 'title', 'layout_type', 'widgets') {
    if (-not $dashboard.PSObject.Properties[$field]) { throw "dashboard.json has no '$field'." }
}
$monitors = foreach ($file in $monitorFiles) {
    $m = Get-Content -Raw $file.FullName | ConvertFrom-Json -Depth 32
    foreach ($field in 'name', 'type', 'query', 'message') {
        if (-not $m.PSObject.Properties[$field]) { throw "$($file.Name) has no '$field'." }
    }
    if ($m.tags -notcontains 'managed-by:datadog-apply') { throw "$($file.Name) lacks the tag managed-by:datadog-apply." }
    $m
}
Write-Host "ok  dashboard '$($dashboard.title)' and $($monitors.Count) monitors are valid"
if ($Validate) { return }

if (-not $env:DD_API_KEY -or -not $env:DD_APP_KEY) { throw 'DD_API_KEY and DD_APP_KEY are required (shell environment only).' }
$site = if ($env:DD_SITE) { $env:DD_SITE } else { 'datadoghq.com' }
if ($site -notmatch '^[a-z0-9.-]+$') { throw "DD_SITE '$site' is not a host name." }
$api = "https://api.$site"
$headers = @{ 'DD-API-KEY' = $env:DD_API_KEY; 'DD-APPLICATION-KEY' = $env:DD_APP_KEY }

function Invoke-Datadog([string] $method, [string] $path, $body) {
    $params = @{ Method = $method; Uri = "$api$path"; Headers = $headers; ContentType = 'application/json' }
    if ($null -ne $body) { $params.Body = ($body | ConvertTo-Json -Depth 64 -Compress) }
    Invoke-RestMethod @params
}

# Dashboard: matched by title.
$existing = (Invoke-Datadog GET '/api/v1/dashboard' $null).dashboards | Where-Object { $_.title -eq $dashboard.title } | Select-Object -First 1
if ($existing) {
    Invoke-Datadog PUT "/api/v1/dashboard/$($existing.id)" $dashboard | Out-Null
    Write-Host "updated dashboard $($existing.id): $($dashboard.title)"
}
else {
    $created = Invoke-Datadog POST '/api/v1/dashboard' $dashboard
    Write-Host "created dashboard $($created.id): $($dashboard.title)"
}

# Monitors: matched by name among those this script manages.
$managed = @(Invoke-Datadog GET '/api/v1/monitor?monitor_tags=managed-by:datadog-apply' $null)
foreach ($m in $monitors) {
    $match = $managed | Where-Object { $_.name -eq $m.name } | Select-Object -First 1
    if ($match) {
        Invoke-Datadog PUT "/api/v1/monitor/$($match.id)" $m | Out-Null
        Write-Host "updated monitor $($match.id): $($m.name)"
    }
    else {
        $created = Invoke-Datadog POST '/api/v1/monitor' $m
        Write-Host "created monitor $($created.id): $($m.name)"
    }
}
