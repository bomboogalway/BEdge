<#
.SYNOPSIS
    Broadcasts a live push notification to all online installed and running BEdge apps.
    Updates notifications/broadcast.json and pushes to GitHub main so running BEdge instances
    pick it up automatically within ~2 minutes (or immediately on next launch).
.EXAMPLE
    .\tools\Send-Notification.ps1 -Title "BEdge Update" -Message "New version available with rounded glass UI!"
.EXAMPLE
    .\tools\Send-Notification.ps1 -Title "Security Notice" -Message "Please upgrade to v1.6.3." -Severity warning -ActionLabel "Download Now" -ActionUrl "https://github.com/bomboogalway/BEdge/releases/latest" -ExpiresInHours 72
.EXAMPLE
    .\tools\Send-Notification.ps1 -Clear
#>
[CmdletBinding(DefaultParameterSetName = 'Send')]
param(
    [Parameter(Mandatory = $true, ParameterSetName = 'Send')]
    [ValidateNotNullOrEmpty()]
    [string]$Title,

    [Parameter(Mandatory = $true, ParameterSetName = 'Send')]
    [ValidateNotNullOrEmpty()]
    [string]$Message,

    [Parameter(ParameterSetName = 'Send')]
    [ValidateSet('info', 'warning', 'critical')]
    [string]$Severity = 'info',

    [Parameter(ParameterSetName = 'Send')]
    [string]$ActionLabel = '',

    [Parameter(ParameterSetName = 'Send')]
    [string]$ActionUrl = '',

    [Parameter(ParameterSetName = 'Send')]
    [int]$ExpiresInHours = 0,

    [Parameter(ParameterSetName = 'Send')]
    [string]$MinVersion = '',

    [Parameter(ParameterSetName = 'Send')]
    [string]$MaxVersion = '',

    [Parameter(Mandatory = $true, ParameterSetName = 'Clear')]
    [switch]$Clear,

    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    $env:Path = "C:\Program Files\Git\cmd;C:\Program Files\GitHub CLI;" + $env:Path

    $feedPath = Join-Path $root 'notifications\broadcast.json'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $feedPath) | Out-Null

    $nowUtc = (Get-Date).ToUniversalTime()
    $id = $nowUtc.ToString('yyyyMMdd-HHmmss')

    if ($Clear) {
        $payload = [ordered]@{
            id          = "$id-clear"
            title       = ''
            message     = ''
            severity    = 'info'
            actionLabel = ''
            actionUrl   = ''
            minVersion  = ''
            maxVersion  = ''
            publishedAt = $nowUtc.ToString('yyyy-MM-ddTHH:mm:ssZ')
            expiresAt   = ''
            active      = $false
        }
        $commitMsg = 'Clear active broadcast notification'
    }
    else {
        if (-not [string]::IsNullOrWhiteSpace($ActionUrl) -and -not $ActionUrl.StartsWith('https://', [System.StringComparison]::OrdinalIgnoreCase)) {
            throw 'ActionUrl must start with https://'
        }

        $expiresStr = if ($ExpiresInHours -gt 0) {
            $nowUtc.AddHours($ExpiresInHours).ToString('yyyy-MM-ddTHH:mm:ssZ')
        } else { '' }

        $payload = [ordered]@{
            id          = $id
            title       = $Title.Trim()
            message     = $Message.Trim()
            severity    = $Severity.ToLowerInvariant()
            actionLabel = $ActionLabel.Trim()
            actionUrl   = $ActionUrl.Trim()
            minVersion  = $MinVersion.Trim()
            maxVersion  = $MaxVersion.Trim()
            publishedAt = $nowUtc.ToString('yyyy-MM-ddTHH:mm:ssZ')
            expiresAt   = $expiresStr
            active      = $true
        }
        $commitMsg = "Send push notification: $($Title.Trim())"
    }

    $json = ($payload | ConvertTo-Json -Depth 4) + "`n"
    [System.IO.File]::WriteAllText($feedPath, $json, (New-Object System.Text.UTF8Encoding($false)))

    Write-Host "==> Updated notifications\broadcast.json:" -ForegroundColor Cyan
    Write-Host $json

    if ($DryRun) {
        Write-Host "[DryRun] Skipped git commit/push." -ForegroundColor Yellow
        return
    }

    git add notifications/broadcast.json
    git commit -m $commitMsg
    if ($LASTEXITCODE -ne 0) { throw 'git commit failed.' }

    git push origin main
    if ($LASTEXITCODE -ne 0) { throw 'git push origin main failed.' }

    if ($Clear) {
        Write-Host "`nActive broadcast cleared on GitHub." -ForegroundColor Green
    } else {
        Write-Host "`nBroadcast pushed! All online running and installed BEdge apps will receive it automatically from:" -ForegroundColor Green
        Write-Host "  https://raw.githubusercontent.com/bomboogalway/BEdge/main/notifications/broadcast.json" -ForegroundColor Green
    }
}
finally {
    Pop-Location
}
