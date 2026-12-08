#!/usr/bin/env pwsh
<#
.SYNOPSIS
  F-64 (B-25, ADR 0012 section 6, deployment.md 7.4): the "dashboard as a report". Renders the collector's OTLP JSON
  files (observability/data/*.jsonl) into Markdown: Service RED per route, dependencies, business counts, slowest
  traces and error spans. Needs no account and no UI; F-63 attaches it next to the k6 summary.

.EXAMPLE
  pwsh scripts/telemetry-report.ps1                                    # whole files, to stdout
  pwsh scripts/telemetry-report.ps1 -Out telemetry-report.md
  pwsh scripts/telemetry-report.ps1 -Since 2026-12-08T10:00:00Z -Until 2026-12-08T10:05:00Z   # a k6 run window
#>
[CmdletBinding()]
param(
    [string] $Data = (Join-Path (Split-Path -Parent $PSScriptRoot) 'observability/data'),
    [datetimeoffset] $Since = [datetimeoffset]::MinValue,
    [datetimeoffset] $Until = [datetimeoffset]::MaxValue,
    [string] $Out,
    [int] $Top = 10
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$epoch = [datetimeoffset]::FromUnixTimeSeconds(0)
function ConvertFrom-Nanos([string] $nanos) { $epoch.AddTicks([long]([decimal]$nanos / 100)) }
$sinceNs = if ($Since -eq [datetimeoffset]::MinValue) { [decimal]0 } else { [decimal]($Since - $epoch).Ticks * 100 }
$untilNs = if ($Until -eq [datetimeoffset]::MaxValue) { [decimal]::MaxValue } else { [decimal]($Until - $epoch).Ticks * 100 }

function Get-Attr($attributes, [string] $key) {
    if (-not $attributes) { return $null }
    foreach ($a in $attributes) {
        if ($a.key -eq $key) {
            $v = $a.value
            foreach ($p in 'stringValue', 'intValue', 'doubleValue', 'boolValue') {
                if ($v.PSObject.Properties[$p]) { return $v.$p }
            }
        }
    }
    $null
}

function Read-Lines([string] $file) {
    $path = Join-Path $Data $file
    if (-not (Test-Path $path)) { Write-Warning "$path not found"; return @() }
    # Rotated backups (traces-<time>.jsonl) belong to the same signal.
    $pattern = [IO.Path]::GetFileNameWithoutExtension($file) + '*.jsonl'
    Get-ChildItem -Path $Data -Filter $pattern | Sort-Object LastWriteTime | ForEach-Object {
        foreach ($line in [IO.File]::ReadLines($_.FullName)) { if ($line) { $line | ConvertFrom-Json -Depth 64 } }
    }
}

function Get-Percentile([double[]] $sorted, [double] $p) {
    if ($sorted.Count -eq 0) { return 0 }
    $sorted[[math]::Min($sorted.Count - 1, [math]::Max(0, [math]::Ceiling($p * $sorted.Count) - 1))]
}

# --- Spans ---
$spans = [System.Collections.Generic.List[object]]::new()
foreach ($batch in (Read-Lines 'traces.jsonl')) {
    foreach ($rs in $batch.resourceSpans) {
        $svc = Get-Attr $rs.resource.attributes 'service.name'
        foreach ($ss in $rs.scopeSpans) {
            foreach ($s in $ss.spans) {
                $start = [decimal]$s.startTimeUnixNano
                if ($start -lt $sinceNs -or $start -gt $untilNs) { continue }
                $spans.Add([pscustomobject]@{
                        Service = $svc
                        Name    = $s.name
                        Kind    = [int]$s.kind
                        TraceId = $s.traceId
                        Start   = $start
                        Ms      = [double](([decimal]$s.endTimeUnixNano - $start) / 1e6)
                        Status  = Get-Attr $s.attributes 'http.response.status_code'
                        Method  = Get-Attr $s.attributes 'http.request.method'
                        Route   = Get-Attr $s.attributes 'http.route'
                        Error   = ($s.PSObject.Properties['status'] -and $s.status.PSObject.Properties['code'] -and [int]$s.status.code -eq 2)
                    })
            }
        }
    }
}
$server = @($spans | Where-Object { $_.Kind -eq 2 -and $_.Method })

# --- Metrics: the last cumulative value per series ---
$lastSum = @{}
$lastGauge = @{}
foreach ($batch in (Read-Lines 'metrics.jsonl')) {
    foreach ($rm in $batch.resourceMetrics) {
        $svc = Get-Attr $rm.resource.attributes 'service.name'
        foreach ($sm in $rm.scopeMetrics) {
            foreach ($m in $sm.metrics) {
                $kind = if ($m.PSObject.Properties['sum']) { 'sum' } elseif ($m.PSObject.Properties['gauge']) { 'gauge' } else { continue }
                foreach ($dp in $m.$kind.dataPoints) {
                    $labels = if ($dp.PSObject.Properties['attributes'] -and $dp.attributes) { ($dp.attributes | ForEach-Object { "$($_.key)=$(Get-Attr @($_) $_.key)" }) -join ',' } else { '' }
                    # Prometheus staleness markers carry only flags, no value: skip them.
                    if ($dp.PSObject.Properties['asInt']) { $value = [double]$dp.asInt }
                    elseif ($dp.PSObject.Properties['asDouble']) { $value = [double]$dp.asDouble }
                    else { continue }
                    $key = "$svc|$($m.name)|$labels"
                    if ($kind -eq 'sum') { $lastSum[$key] = $value } else { $lastGauge[$key] = $value }
                }
            }
        }
    }
}
function Get-MetricTotal([hashtable] $table, [string] $name, [string] $label = '') {
    $sum = 0.0
    foreach ($k in $table.Keys) {
        $parts = $k.Split('|', 3)
        if ($parts[1] -eq $name -and ($label -eq '' -or $parts[2] -like "*$label*")) { $sum += $table[$k] }
    }
    $sum
}

# --- Report ---
$sb = [System.Text.StringBuilder]::new()
function Add([string] $line = '') { [void]$sb.AppendLine($line) }
$window = if ($spans.Count) {
    '{0:u} .. {1:u}' -f (ConvertFrom-Nanos ($spans | Measure-Object Start -Minimum).Minimum), (ConvertFrom-Nanos ($spans | Measure-Object Start -Maximum).Maximum)
}
else { 'no spans' }
Add '# Telemetry report'
Add ''
Add "Source: ``$Data`` - window: $window - $($spans.Count) spans, $($server.Count) server requests. Generated by ``scripts/telemetry-report.ps1`` (F-64)."
Add ''
Add '## Service RED (server spans per route)'
Add ''
Add '| Service | Route | Requests | 4xx | 409 | 429 | 5xx | p50 ms | p95 ms | p99 ms |'
Add '|---------|-------|---------:|----:|----:|----:|----:|-------:|-------:|-------:|'
$groups = $server | Group-Object { "$($_.Service)|$($_.Method) $(if ($_.Route) { $_.Route } else { $_.Name })" } | Sort-Object Name
foreach ($g in $groups) {
    $svc, $route = $g.Name.Split('|', 2)
    $codes = @($g.Group | ForEach-Object { [int]("0$($_.Status)") })
    $ms = [double[]]@($g.Group.Ms | Sort-Object)
    $c4 = @($codes | Where-Object { $_ -ge 400 -and $_ -lt 500 -and $_ -ne 409 -and $_ -ne 429 }).Count
    Add ('| {0} | `{1}` | {2} | {3} | {4} | {5} | {6} | {7:N1} | {8:N1} | {9:N1} |' -f $svc, $route, $g.Count, $c4,
        @($codes | Where-Object { $_ -eq 409 }).Count, @($codes | Where-Object { $_ -eq 429 }).Count,
        @($codes | Where-Object { $_ -ge 500 }).Count, (Get-Percentile $ms 0.5), (Get-Percentile $ms 0.95), (Get-Percentile $ms 0.99))
}
Add ''
Add '## Dependencies'
Add ''
$hit = Get-MetricTotal $lastSum 'cache_requests_total' 'result=hit'
$miss = Get-MetricTotal $lastSum 'cache_requests_total' 'result=miss'
$bypass = Get-MetricTotal $lastSum 'cache_requests_total' 'result=bypass'
$ratio = if (($hit + $miss + $bypass) -gt 0) { '{0:P1}' -f ($hit / ($hit + $miss + $bypass)) } else { 'n/a' }
Add '| Indicator | Value |'
Add '|-----------|------:|'
Add "| Availability cache hit ratio (hit / miss / bypass) | $ratio ($hit / $miss / $bypass) |"
Add "| Cache errors | $(Get-MetricTotal $lastSum 'cache_errors_total') |"
Add "| Pricing fallbacks (static `$100/night) | $(Get-MetricTotal $lastSum 'pricing_fallback_total') |"
Add "| RabbitMQ messages ready (last scrape) | $(Get-MetricTotal $lastGauge 'rabbitmq_detailed_queue_messages_ready') |"
Add "| RabbitMQ dead-lettered messages (last scrape) | $(Get-MetricTotal $lastGauge 'rabbitmq_detailed_queue_messages_ready' 'queue=*.dead-letter') |"
Add "| Database operations failed | $(Get-MetricTotal $lastSum 'db.client.operation.failed') |"
Add ''
Add '## Business'
Add ''
$created = @($server | Where-Object { $_.Method -eq 'POST' -and $_.Route -like '*bookings' -and $_.Status -eq '201' -and $_.Service -eq 'booking-api' }).Count
$cancelled = @($server | Where-Object { $_.Method -eq 'DELETE' -and $_.Route -like '*bookings/*' -and $_.Status -eq '204' -and $_.Service -eq 'booking-api' }).Count
$conflicts = @($server | Where-Object { $_.Route -like '*bookings*' -and $_.Status -eq '409' -and $_.Service -eq 'booking-api' }).Count
$mails = @($spans | Where-Object { $_.Service -eq 'notification-worker' -and $_.Name -eq 'message.handle' -and -not $_.Error }).Count
Add '| Indicator | Count |'
Add '|-----------|------:|'
Add "| Bookings created (201) | $created |"
Add "| Bookings cancelled (204) | $cancelled |"
Add "| Booking conflicts (409) | $conflicts |"
Add "| Booking events handled by notification-worker | $mails |"
Add ''
Add "## Slowest traces (top $Top)"
Add ''
Add '| Trace id | Root | Services | Duration ms |'
Add '|----------|------|----------|------------:|'
$spans | Group-Object TraceId | ForEach-Object {
    $first = ($_.Group | Sort-Object Start | Select-Object -First 1)
    $end = ($_.Group | ForEach-Object { $_.Start + [decimal]($_.Ms * 1e6) } | Measure-Object -Maximum).Maximum
    [pscustomobject]@{ Id = $_.Name; Root = "$($first.Service): $($first.Name)"; Services = (($_.Group.Service | Sort-Object -Unique) -join ', '); Ms = [double](($end - $first.Start) / 1e6) }
} | Sort-Object Ms -Descending | Select-Object -First $Top | ForEach-Object {
    Add ('| `{0}` | {1} | {2} | {3:N1} |' -f $_.Id, $_.Root, $_.Services, $_.Ms)
}
Add ''
Add '## Error spans'
Add ''
$errors = @($spans | Where-Object { $_.Error })
if ($errors.Count -eq 0) { Add 'None.' }
else {
    Add '| Service | Span | Count |'
    Add '|---------|------|------:|'
    $errors | Group-Object { "$($_.Service)|$($_.Name)" } | Sort-Object Count -Descending | ForEach-Object {
        $svc, $name = $_.Name.Split('|', 2)
        Add "| $svc | $name | $($_.Count) |"
    }
}
Add ''
Add 'Recipes for single traces and correlation ids: [docs/quality/observability.md](../docs/quality/observability.md).'

if ($Out) { Set-Content -Path $Out -Value $sb.ToString() -Encoding utf8; Write-Host "Wrote $Out" }
else { $sb.ToString() }
