<#
.SYNOPSIS
    Creates the GitHub Release for a release tag, with the plugin and controller zips attached and the changes listed.

.DESCRIPTION
    Runs in the workflow's "publish" job after the tag step. Does nothing when the tag is missing, points at another
    commit (that version was released earlier) or already has a release, so re-running the workflow is safe.

    The release stays a draft until both zips are uploaded, and the draft is deleted if anything fails.

      GITHUB_TOKEN   needs contents: write
    plus the standard GITHUB_* variables.

    By now the plugin and controller are already published, so a failure here is reported as a warning.
#>
param(
    [Parameter(Mandatory)] [string] $Tag,
    [string] $PreviousTag,
    [Parameter(Mandatory)] [string] $PluginZip,
    [Parameter(Mandatory)] [string] $ControllerZip,
    [string] $PluginVersion,
    [string] $ControllerVersion,
    [int] $MaxCommits = 100
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # the progress bar makes uploads very slow in Windows PowerShell 5.1
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { } # git writes UTF-8

$repoUrl = "$($env:GITHUB_SERVER_URL)/$($env:GITHUB_REPOSITORY)"
$api = "$($env:GITHUB_API_URL)/repos/$($env:GITHUB_REPOSITORY)"
$sha = $env:GITHUB_SHA
$headers = @{ Authorization = "Bearer $($env:GITHUB_TOKEN)"; Accept = 'application/vnd.github+json' }

# git writes notices to stderr; with ErrorActionPreference Stop, Windows PowerShell 5.1 turns that into an error.
function Invoke-Git {
    $ErrorActionPreference = 'Continue'
    & git @args 2>$null
}

function Send-Json([string] $Method, [string] $Uri, $Body) {
    $bytes = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json))
    Invoke-RestMethod -Method $Method -Uri $Uri -Headers $headers -ContentType 'application/json; charset=utf-8' -Body $bytes -UseBasicParsing
}

function Get-ReleaseNotes {
    # GitHub usernames by commit. The git author name is often a real name, so it is never posted.
    $logins = @{}
    if ($PreviousTag) {
        try {
            $compare = Invoke-RestMethod -Uri "$api/compare/$PreviousTag...$sha" -Headers $headers -UseBasicParsing
            foreach ($c in $compare.commits) { if ($c.author -and $c.author.login) { $logins[$c.sha] = $c.author.login } }
        } catch { Write-Host "Could not look up commit authors: $($_.Exception.Message)" }
    }

    $sep = [string][char]0x1f
    $range = if ($PreviousTag) { "$PreviousTag..$sha" } else { $sha }
    $commits = @(Invoke-Git log --no-merges "--format=%H$sep%s" $range | Where-Object { $_ })

    $lines = @(
        "- Plugin ``$PluginVersion``: ``$(Split-Path $PluginZip -Leaf)``"
        "- Controller ``$ControllerVersion``: ``$(Split-Path $ControllerZip -Leaf)``"
        ''
        '## What changed'
        ''
    )
    if (-not $commits) { $lines += '_No commits since the previous release._' }
    foreach ($line in ($commits | Select-Object -First $MaxCommits)) {
        $id, $subject = $line -split $sep, 2
        # Show the subject literally; the zero-width space stops "@name" from notifying someone.
        $subject = ($subject -replace '([\\*_`~|<>\[\]])', '\$1') -replace '@', "@$([char]0x200B)"
        $by = if ($logins[$id]) { " by [$($logins[$id])]($($env:GITHUB_SERVER_URL)/$($logins[$id]))" } else { '' }
        $lines += "- $subject ([``$($id.Substring(0, 7))``]($repoUrl/commit/$id))$by"
    }
    if ($commits.Count -gt $MaxCommits) { $lines += "- ...and $($commits.Count - $MaxCommits) more" }
    if ($PreviousTag) { $lines += '', "**All changes:** [$PreviousTag...$Tag]($repoUrl/compare/$PreviousTag...$Tag)" }
    $lines -join "`n"
}

$release = $null
try {
    $tagSha = Invoke-Git rev-parse --verify --quiet "refs/tags/$Tag^{commit}"
    if ($tagSha -ne $sha) {
        Write-Host "Tag $Tag is missing or belongs to another commit, no GitHub release created."
        exit 0
    }

    try {
        $existing = Invoke-RestMethod -Uri "$api/releases/tags/$Tag" -Headers $headers -UseBasicParsing
        Write-Host "Release already exists: $($existing.html_url)"
        exit 0
    } catch {
        if (-not $_.Exception.Response -or [int]$_.Exception.Response.StatusCode -ne 404) { throw }
    }

    $notes = Get-ReleaseNotes
    $release = Send-Json Post "$api/releases" @{
        tag_name         = $Tag
        target_commitish = $sha
        name             = "Plugin $PluginVersion, Controller $ControllerVersion"
        body             = $notes
        draft            = $true
    }

    $uploadUrl = $release.upload_url -replace '\{.*$', ''
    foreach ($zip in $PluginZip, $ControllerZip) {
        $name = Split-Path $zip -Leaf
        Write-Host "Attaching $name"
        Invoke-RestMethod -Method Post -Uri "${uploadUrl}?name=$([Uri]::EscapeDataString($name))" -Headers $headers `
            -ContentType 'application/zip' -InFile (Resolve-Path $zip).Path -TimeoutSec 600 -UseBasicParsing | Out-Null
    }

    $published = Send-Json Patch "$api/releases/$($release.id)" @{ draft = $false }
    Write-Host "Created $($published.html_url)"
    if ($env:GITHUB_STEP_SUMMARY) {
        "- GitHub release: [$Tag]($($published.html_url))" | Out-File $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8
    }
} catch {
    Write-Host "::warning::GitHub release for $Tag was not created: $($_.Exception.Message)"
    if ($release) {
        try { Invoke-RestMethod -Method Delete -Uri "$api/releases/$($release.id)" -Headers $headers -UseBasicParsing | Out-Null }
        catch { Write-Host "::warning::Could not delete the draft release: $($_.Exception.Message)" }
    }
}
exit 0
