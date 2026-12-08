#!/usr/bin/env pwsh
<#
.SYNOPSIS
  F-47 (ADR 0020): deployment option B - the Grand Hotel stack on a local kind cluster, provisioned by
  Terragrunt + OpenTofu. Compose (option A) stays the default; run one option at a time (both use ports 3000/8080).

.EXAMPLE
  pwsh scripts/k8s.ps1 tools              # check kind, kubectl, tofu, terragrunt and docker; print install hints
  pwsh scripts/k8s.ps1 up                 # core: http://localhost:3000 (guest1 / guest1-demo)
  pwsh scripts/k8s.ps1 up -Profile full   # full: http://localhost:8080 (gateway, pricing, notification, cache, messaging)
  pwsh scripts/k8s.ps1 status             # pods, services and the URLs
  pwsh scripts/k8s.ps1 forward db         # 127.0.0.1:5432 (also: api 5080, rabbitmq 15672, mailpit 8025)
  pwsh scripts/k8s.ps1 down               # delete the kind cluster and its (encrypted) state
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0, Mandatory)]
    [ValidateSet('up', 'down', 'status', 'forward', 'tools')]
    [string] $Command,

    [Parameter(Position = 1)]
    [ValidateSet('db', 'api', 'swagger', 'rabbitmq', 'mailpit')]
    [string] $Target,

    [ValidateSet('core', 'full')]
    [string] $Profile = 'core'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = Split-Path -Parent $PSScriptRoot
$k8sDir = Join-Path $repo 'deploy/k8s'
$liveDir = Join-Path $k8sDir 'live/local'
$localDir = Join-Path $k8sDir '.local'
$stateKey = Join-Path $localDir 'state.key'
$kubeconfig = Join-Path $localDir 'kubeconfig'
$cluster = 'hotel'

function Get-PinnedVersions {
    # versions.hcl is the single place the versions are pinned.
    $text = Get-Content -Raw (Join-Path $k8sDir 'versions.hcl')
    $pins = @{}
    foreach ($tool in 'kind', 'kubectl', 'tofu', 'terragrunt') {
        if ($text -match "(?m)^\s*$tool\s*=\s*`"([^`"]+)`"") { $pins[$tool] = $Matches[1] }
    }
    $pins
}

function Get-ToolVersion([string] $tool) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { return $null }
    $out = switch ($tool) {
        'kind' { & kind version 2>$null }
        'kubectl' { & kubectl version --client 2>$null }
        'tofu' { & tofu version 2>$null }
        'terragrunt' { & terragrunt --version 2>$null }
        'docker' { & docker version --format '{{.Server.Version}}' 2>$null }
    }
    $match = [regex]::Match(($out -join ' '), '\d+\.\d+\.\d+')
    if ($match.Success) { $match.Value } else { 'unknown' }
}

function Test-Tools([switch] $Quiet) {
    $pins = Get-PinnedVersions
    $hints = @{
        kind       = "winget install Kubernetes.kind | brew install kind | https://github.com/kubernetes-sigs/kind/releases/tag/v$($pins.kind)"
        kubectl    = "winget install Kubernetes.kubectl | brew install kubectl | https://dl.k8s.io/release/v$($pins.kubectl)/bin/"
        tofu       = "winget install OpenTofu.Tofu | brew install opentofu | https://github.com/opentofu/opentofu/releases/tag/v$($pins.tofu)"
        terragrunt = "winget install Gruntwork.Terragrunt | brew install terragrunt | https://github.com/gruntwork-io/terragrunt/releases/tag/v$($pins.terragrunt)"
        docker     = 'Docker Desktop (Windows/macOS, WSL2 backend, 4 GB core / 8 GB full) or Docker Engine (Linux)'
    }
    $ok = $true
    foreach ($tool in 'docker', 'kind', 'kubectl', 'tofu', 'terragrunt') {
        $found = Get-ToolVersion $tool
        $pinned = if ($pins.ContainsKey($tool)) { $pins[$tool] } else { 'any' }
        if (-not $found) {
            $ok = $false
            Write-Host ("  {0,-11} MISSING   pinned {1,-8} install: {2}" -f $tool, $pinned, $hints[$tool]) -ForegroundColor Red
            continue
        }
        # Same minor version as the pin: patch releases are fine.
        $sameMinor = $pinned -eq 'any' -or (($found -split '\.')[0..1] -join '.') -eq (($pinned -split '\.')[0..1] -join '.')
        $color = if ($sameMinor) { 'Green' } else { 'Yellow' }
        $note = if ($sameMinor) { '' } else { "  (tested with $pinned; install: $($hints[$tool]))" }
        if (-not $Quiet -or -not $sameMinor) {
            Write-Host ("  {0,-11} {1,-9} pinned {2}{3}" -f $tool, $found, $pinned, $note) -ForegroundColor $color
        }
    }
    if (-not $ok) { throw 'Install the missing tools first (pwsh scripts/k8s.ps1 tools).' }
}

function Test-ClusterExists {
    $clusters = & kind get clusters 2>$null
    return [bool]($clusters | Where-Object { $_ -eq $cluster })
}

function Assert-PortFree([int] $port) {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $port)
    try { $listener.Start() }
    catch { throw "Port $port is in use (is the compose stack running? 'docker compose --profile ""*"" down'). Run one option at a time." }
    finally { $listener.Stop() }
}

function New-StateKey {
    # The passphrase of the OpenTofu state and plan encryption (threat model T-58). Never committed (.gitignore).
    New-Item -ItemType Directory -Force -Path (Join-Path $localDir 'state') | Out-Null
    if (Test-Path $stateKey) { return }
    $bytes = [byte[]]::new(32)
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
    Set-Content -NoNewline -Path $stateKey -Value ([Convert]::ToBase64String($bytes))
    if ($IsWindows) {
        # Only the current user may read it (no inherited ACL from the repository folder).
        & icacls $stateKey /inheritance:r /grant:r "$($env:USERNAME):F" | Out-Null
    }
    else { & chmod 600 $stateKey }
    Write-Host "Generated $stateKey (keep it: it decrypts the local state)."
}

function Invoke-Native([string] $exe, [string[]] $arguments) {
    & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed with exit code $LASTEXITCODE" }
}

function Invoke-Up {
    Test-Tools -Quiet
    if (-not (Test-ClusterExists)) {
        Assert-PortFree 3000
        Assert-PortFree 8080
    }
    New-StateKey

    $registry = "ghcr.io/$(if ($env:GHCR_OWNER) { $env:GHCR_OWNER } else { 'local' })"
    $tag = if ($env:TAG) { $env:TAG } else { 'dev' }
    $services = if ($Profile -eq 'full') { 'booking-api', 'frontend', 'gateway', 'notification-worker', 'pricing-api' } else { 'booking-api', 'frontend' }

    if ($env:HOTEL_SKIP_BUILD -ne 'true') {
        Write-Host "Building the images with docker compose ($Profile)..."
        Push-Location $repo
        try { Invoke-Native docker (@('compose', '--profile', 'full', 'build') + $services) }
        finally { Pop-Location }
    }

    # Image IDs make a rebuilt :dev image reload into the node and roll the pods.
    $ids = [ordered]@{}
    foreach ($service in $services) {
        $id = & docker image inspect --format '{{.Id}}' "${registry}/${service}:${tag}"
        if ($LASTEXITCODE -ne 0) { throw "Image ${registry}/${service}:${tag} is missing; run without HOTEL_SKIP_BUILD." }
        $ids[$service] = "$id".Trim()
    }

    $env:HOTEL_PROFILE = $Profile
    # OpenTofu is the default (D-22); state encryption needs it.
    if (-not $env:TG_TF_PATH) { $env:TG_TF_PATH = 'tofu' }
    $env:HOTEL_IMAGE_IDS = ($ids | ConvertTo-Json -Compress)
    Write-Host "Applying cluster -> platform -> data -> apps ($Profile)..."
    Push-Location $liveDir
    try { Invoke-Native terragrunt @('run', '--all', '--non-interactive', '--', 'apply', '-auto-approve') }
    finally { Pop-Location }

    Show-Urls
}

function Show-Urls {
    Write-Host ''
    Write-Host 'Grand Hotel on local Kubernetes (option B):' -ForegroundColor Green
    Write-Host '  http://localhost:3000   SPA (sign in as guest1 / guest1-demo)'
    if ((& kubectl --kubeconfig $kubeconfig -n hotel get deploy gateway --ignore-not-found -o name 2>$null)) {
        Write-Host '  http://localhost:8080   gateway (full profile)'
    }
    Write-Host '  pwsh scripts/k8s.ps1 forward db|api|rabbitmq|mailpit   loopback-only access while it runs'
    Write-Host "  kubectl --kubeconfig $kubeconfig get pods -A"
}

function Invoke-Down {
    if (Test-ClusterExists) { Invoke-Native kind @('delete', 'cluster', '--name', $cluster) }
    # The state describes a cluster that no longer exists; the key stays for the next `up`.
    foreach ($path in (Join-Path $localDir 'state'), $kubeconfig) {
        if (Test-Path $path) { Remove-Item -Recurse -Force $path }
    }
    Get-ChildItem -Path $liveDir -Recurse -Directory -Filter '.terragrunt-cache' -ErrorAction SilentlyContinue |
        Remove-Item -Recurse -Force
    Write-Host 'Cluster and state removed.'
}

function Invoke-Status {
    if (-not (Test-ClusterExists)) { Write-Host 'No kind cluster "hotel". Run: pwsh scripts/k8s.ps1 up'; return }
    Invoke-Native kubectl @('--kubeconfig', $kubeconfig, 'get', 'pods,svc', '-n', 'hotel-data', '-o', 'wide')
    Invoke-Native kubectl @('--kubeconfig', $kubeconfig, 'get', 'pods,svc', '-n', 'hotel', '-o', 'wide')
    Show-Urls
}

function Invoke-Forward {
    # kubectl port-forward on 127.0.0.1 only: the same loopback ports as compose, only while this runs.
    $map = @{
        db       = @('hotel-data', 'svc/db', '5432:5432')
        api      = @('hotel', 'svc/booking-api', '5080:8080')
        swagger  = @('hotel', 'svc/booking-api', '5080:8080')
        rabbitmq = @('hotel-data', 'svc/rabbitmq', '15672:15672')
        mailpit  = @('hotel-data', 'svc/mailpit', '8025:8025')
    }
    if (-not $Target) { throw 'forward needs a target: db, api, swagger, rabbitmq or mailpit.' }
    $ns, $svc, $ports = $map[$Target]
    Write-Host "Forwarding 127.0.0.1:$($ports.Split(':')[0]) -> $svc ($ns). Ctrl+C to stop."
    Invoke-Native kubectl @('--kubeconfig', $kubeconfig, 'port-forward', '--address', '127.0.0.1', '-n', $ns, $svc, $ports)
}

switch ($Command) {
    'tools' { Test-Tools }
    'up' { Invoke-Up }
    'down' { Invoke-Down }
    'status' { Invoke-Status }
    'forward' { Invoke-Forward }
}
