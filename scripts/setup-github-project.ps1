#Requires -Version 7
<#
.SYNOPSIS
  Creates (or updates) the GitHub Project used to manage the roadmap and adds
  every repository issue to it with Team / Priority / Phase / Feature ID fields.
.DESCRIPTION
  Idempotent: re-running reuses the project, fields and items.
  Needs the GitHub CLI signed in with the `project` scope:
    gh auth refresh -s project
#>
param(
  [string]$Owner = 'anton-asnitsky',
  [string]$Repo  = 'anton-asnitsky/priority-hospitality-assessment',
  [string]$Title = 'Priority Hospitality - Hotel Booking Platform',
  # Source of Original Estimate (hours) per [F-xx]: local file if present, else this URL.
  [string]$PlanUrl = 'https://raw.githubusercontent.com/anton-asnitsky/priority-hospitality-assessment/main/docs/product/features-plan.md',
  # Original Estimate is written only when the field is first created, so it stays "original".
  # Pass -ForceEstimates to (re)write it for every item.
  [switch]$ForceEstimates
)
$ErrorActionPreference = 'Stop'
function Invoke-Gh { $out = & gh @args; if ($LASTEXITCODE) { throw "gh $($args -join ' ') failed" }; $out }

# 1. Project
$proj = (Invoke-Gh project list --owner $Owner --format json --limit 100 | ConvertFrom-Json).projects |
        Where-Object title -eq $Title | Select-Object -First 1
if (-not $proj) {
  $proj = Invoke-Gh project create --owner $Owner --title $Title --format json | ConvertFrom-Json
  Write-Host "Created project #$($proj.number)"
} else { Write-Host "Using project #$($proj.number)" }
$num = $proj.number
Invoke-Gh project edit $num --owner $Owner --readme "Roadmap and task board for the Priority Hospitality assessment. Plan: docs/product/roadmap.md - tracker: ROADMAP.md - process: docs/aidlc/README.md (AWS AI-DLC). Every item is an [F-xx] issue; milestones M0-M7." --description "AI-DLC delivery board: features F-xx across milestones M0-M7" | Out-Null
try { Invoke-Gh project link $num --owner $Owner --repo $Repo | Out-Null } catch { Write-Host "(already linked)" }

# 2. Custom fields
$wanted = [ordered]@{
  'Team'     = 'Product,Architecture,Development,DevOps,DBA,Security'
  'Priority' = 'Must,Should,Could'
  'Phase'    = 'Inception,Construction,Operation'
}
$fields = (Invoke-Gh project field-list $num --owner $Owner --format json --limit 50 | ConvertFrom-Json).fields
foreach ($name in $wanted.Keys) {
  if (-not ($fields | Where-Object name -eq $name)) {
    Invoke-Gh project field-create $num --owner $Owner --name $name --data-type SINGLE_SELECT --single-select-options $wanted[$name] | Out-Null
  }
}
if (-not ($fields | Where-Object name -eq 'Feature ID')) {
  Invoke-Gh project field-create $num --owner $Owner --name 'Feature ID' --data-type TEXT | Out-Null
}
# Time management: planned vs actual
$writeEstimates = [bool]$ForceEstimates
foreach ($tf in @(@('Original Estimate (h)','NUMBER'), @('Started At','DATE'), @('Ended At','DATE'), @('Actual (h)','NUMBER'))) {
  if (-not ($fields | Where-Object name -eq $tf[0])) {
    Invoke-Gh project field-create $num --owner $Owner --name $tf[0] --data-type $tf[1] | Out-Null
    if ($tf[0] -eq 'Original Estimate (h)') { $writeEstimates = $true }
  }
}
# Estimates from the features plan table: | F-xx | name | Ex | MoSCoW | S (0.5) | ...
$planPath = Join-Path $PSScriptRoot '..' 'docs' 'product' 'features-plan.md'
$plan = if (Test-Path $planPath) { Get-Content $planPath -Raw } else { (Invoke-WebRequest $PlanUrl).Content }
$estimates = @{}
foreach ($m in [regex]::Matches($plan, '(?m)^\| (F-\d+) \|[^|]+\|[^|]+\|[^|]+\| \w+ \(([\d.]+)\) \|')) {
  $estimates[$m.Groups[1].Value] = $m.Groups[2].Value
}
Write-Host "Estimates found for $($estimates.Count) features (write: $writeEstimates)"
$fields = (Invoke-Gh project field-list $num --owner $Owner --format json --limit 50 | ConvertFrom-Json).fields
$projectId = (Invoke-Gh project view $num --owner $Owner --format json | ConvertFrom-Json).id
function SetSelect($itemId, $fieldName, $optionName) {
  $f = $fields | Where-Object name -eq $fieldName
  $o = $f.options | Where-Object name -eq $optionName
  if ($f -and $o) { Invoke-Gh project item-edit --id $itemId --project-id $projectId --field-id $f.id --single-select-option-id $o.id | Out-Null }
}
$teamMap  = @{ 'team:product'='Product'; 'team:dev'='Development'; 'team:devops'='DevOps'; 'team:dba'='DBA'; 'team:security'='Security'; 'team:architecture'='Architecture' }
$phaseMap = @{ 'aidlc:construction'='Construction'; 'aidlc:operation'='Operation'; 'aidlc:inception'='Inception' }

# 3. Items
$issues = Invoke-Gh issue list --repo $Repo --state all --limit 500 --json 'number,title,url,labels,state' | ConvertFrom-Json
foreach ($i in $issues | Sort-Object number) {
  $item = Invoke-Gh project item-add $num --owner $Owner --url $i.url --format json | ConvertFrom-Json
  $labels = $i.labels.name
  foreach ($l in $labels) {
    if ($teamMap[$l])  { SetSelect $item.id 'Team' $teamMap[$l] }
    if ($phaseMap[$l]) { SetSelect $item.id 'Phase' $phaseMap[$l] }
    if ($l -like 'priority:*') { SetSelect $item.id 'Priority' ((Get-Culture).TextInfo.ToTitleCase($l.Substring(9))) }
  }
  if ($i.title -match '^\[(F-\d+)\]') {
    $fid = ($fields | Where-Object name -eq 'Feature ID').id
    $featureId = $Matches[1]
    Invoke-Gh project item-edit --id $item.id --project-id $projectId --field-id $fid --text $featureId | Out-Null
    if ($writeEstimates -and $estimates[$featureId]) {
      $eid = ($fields | Where-Object name -eq 'Original Estimate (h)').id
      Invoke-Gh project item-edit --id $item.id --project-id $projectId --field-id $eid --number $estimates[$featureId] | Out-Null
    }
  }
  $status = if ($i.state -eq 'CLOSED') { 'Done' } else { 'Todo' }
  SetSelect $item.id 'Status' $status
  Write-Host "  #$($i.number) $($i.title)"
}
$url = (Invoke-Gh project view $num --owner $Owner --format json | ConvertFrom-Json).url
Write-Host "`nProject ready: $url"
Write-Host "Views to add in the UI (GitHub has no API for views): Board (group by Status), Roadmap (by Milestone, dates Started At -> Ended At), Table (group by Team, sum Original Estimate / Actual)."
