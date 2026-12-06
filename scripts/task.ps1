#Requires -Version 7
<#
.SYNOPSIS
  Start or end a roadmap task on the GitHub Project board (AI-DLC steward rule).
.DESCRIPTION
  start F-13  -> assigns the issue to you, Status = "In Progress", Started At = today,
                 and posts an exact start timestamp as an issue comment.
  end   F-13  -> Status = "Done", Ended At = today, Actual (h) = hours since the
                 recorded start, posts the end timestamp; -Close also closes the issue
                 (normally the merged PR closes it with "Closes #n").
  status F-13 -> prints the board fields for the task.
  Needs gh signed in with the `project` scope (gh auth refresh -s project).
.EXAMPLE
  ./scripts/task.ps1 start F-13
  ./scripts/task.ps1 end F-13 -Close
#>
param(
  [Parameter(Mandatory, Position = 0)][ValidateSet('start', 'end', 'status')][string]$Action,
  [Parameter(Mandatory, Position = 1)][ValidatePattern('^F-\d+$')][string]$Feature,
  [switch]$Close,
  [string]$Owner = 'anton-asnitsky',
  [string]$Repo = 'anton-asnitsky/priority-hospitality-assessment',
  [int]$Project = 3
)
$ErrorActionPreference = 'Stop'
# gh output is decoded with the console code page; on Windows that is often not UTF-8,
# which mangles the ⏱️ emoji in issue comments. Force UTF-8 for native command output.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
function Invoke-Gh { $out = & gh @args; if ($LASTEXITCODE) { throw "gh $($args -join ' ') failed" }; $out }

# Issue for the feature
$issue = (Invoke-Gh issue list --repo $Repo --state all --search "[$Feature] in:title" --json 'number,title,state,url' --limit 20 |
  ConvertFrom-Json) | Where-Object { $_.title.StartsWith("[$Feature]") }  # not -like: [..] is a wildcard class | Select-Object -First 1
if (-not $issue) { throw "No issue titled [$Feature] in $Repo" }

# Project, fields, item
$projectId = (Invoke-Gh project view $Project --owner $Owner --format json | ConvertFrom-Json).id
$fields = (Invoke-Gh project field-list $Project --owner $Owner --format json --limit 50 | ConvertFrom-Json).fields
function FieldId($name) { $f = $fields | Where-Object name -eq $name; if (-not $f) { throw "Field '$name' missing - run scripts/setup-github-project.ps1" }; $f.id }
function OptionId($field, $option) { (($fields | Where-Object name -eq $field).options | Where-Object name -eq $option).id }
$item = Invoke-Gh project item-add $Project --owner $Owner --url $issue.url --format json | ConvertFrom-Json  # idempotent: returns existing item
function Edit([string[]]$extra) { Invoke-Gh project item-edit --id $item.id --project-id $projectId @extra | Out-Null }

$now = Get-Date
$stamp = $now.ToString('yyyy-MM-ddTHH:mm:sszzz')
$today = $now.ToString('yyyy-MM-dd')

switch ($Action) {
  'start' {
    Invoke-Gh issue edit $issue.number --repo $Repo --add-assignee '@me' | Out-Null
    Edit @('--field-id', (FieldId 'Status'), '--single-select-option-id', (OptionId 'Status' 'In Progress'))
    Edit @('--field-id', (FieldId 'Started At'), '--date', $today)
    Invoke-Gh issue comment $issue.number --repo $Repo --body "⏱️ **Started:** $stamp (task start - Status: In Progress)" | Out-Null
    Write-Host "[$Feature] #$($issue.number) started at $stamp"
  }
  'end' {
    # Tolerant of a missing or mis-decoded emoji before **Started:**
    $startPattern = '^[^\r\n*]*\*\*Started:\*\*\s+(\S+)'
    $comments = (Invoke-Gh issue view $issue.number --repo $Repo --json comments | ConvertFrom-Json).comments
    $startComment = $comments | Where-Object { $_.body -match $startPattern } | Select-Object -First 1
    Edit @('--field-id', (FieldId 'Status'), '--single-select-option-id', (OptionId 'Status' 'Done'))
    Edit @('--field-id', (FieldId 'Ended At'), '--date', $today)
    $actualText = ''
    if ($startComment -and $startComment.body -match $startPattern) {
      $started = [datetimeoffset]::Parse($Matches[1])
      $hours = [math]::Max(0.25, [math]::Round(($now - $started).TotalHours * 4) / 4)
      Edit @('--field-id', (FieldId 'Actual (h)'), '--number', "$hours")
      $actualText = " - actual $hours h"
    } else {
      Write-Warning "No start timestamp found on #$($issue.number); set 'Actual (h)' manually."
      Edit @('--field-id', (FieldId 'Started At'), '--date', $today)
    }
    Invoke-Gh issue comment $issue.number --repo $Repo --body "⏱️ **Ended:** $stamp (task end - Status: Done$actualText)" | Out-Null
    if ($Close -and $issue.state -ne 'CLOSED') { Invoke-Gh issue close $issue.number --repo $Repo --reason completed | Out-Null }
    Write-Host "[$Feature] #$($issue.number) ended at $stamp$actualText"
  }
  'status' {
    $all = (Invoke-Gh project item-list $Project --owner $Owner --format json --limit 500 | ConvertFrom-Json).items
    $all | Where-Object { $_.content.number -eq $issue.number } | Format-List
  }
}
