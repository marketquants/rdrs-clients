<#
  Deploys a published build to the IIS site folder with no manual steps.

  1. Copies the current site to a timestamped backup folder (keeps the last 5).
  2. Drops app_offline.htm so IIS stops the app cleanly and releases file locks.
  3. Mirrors the new files into the site folder. Server-only files are kept:
     appsettings.Production.json (connection string, SMTP password) and logs\.
  4. Removes app_offline.htm; IIS starts the app on the next request.
  5. Calls the health URL. If it fails, restores the backup and exits with an error.
#>
param(
    [Parameter(Mandatory = $true)] [string] $Source,
    [Parameter(Mandatory = $true)] [string] $SitePath,
    [string] $HealthUrl = "",
    [string] $BackupRoot = "",
    [int] $KeepBackups = 5
)

$ErrorActionPreference = "Stop"
if (-not $BackupRoot) { $BackupRoot = Join-Path (Split-Path $SitePath -Parent) "rdrs-clients-backups" }
$offline = Join-Path $SitePath "app_offline.htm"
$keep = @("appsettings.Production.json", "app_offline.htm")

function Mirror($from, $to) {
    # /MIR mirrors the folder; /XF and /XD keep server-only files. Robocopy exit codes below 8 mean success.
    robocopy $from $to /MIR /R:3 /W:2 /NFL /NDL /NP /XF $keep /XD logs | Out-Host
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE" }
    $global:LASTEXITCODE = 0
}

function Test-Health {
    if (-not $HealthUrl) { return $true }
    for ($i = 1; $i -le 10; $i++) {
        try {
            $r = Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 15
            if ($r.StatusCode -eq 200) { return $true }
        } catch { Write-Host "Health check attempt $i failed: $($_.Exception.Message)" }
        Start-Sleep -Seconds 3
    }
    return $false
}

New-Item -ItemType Directory -Force -Path $SitePath, $BackupRoot | Out-Null
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$backup = Join-Path $BackupRoot $stamp

Write-Host "Backing up $SitePath to $backup"
robocopy $SitePath $backup /E /R:1 /W:1 /NFL /NDL /NP /XF app_offline.htm /XD logs | Out-Host
if ($LASTEXITCODE -ge 8) { throw "Backup failed with exit code $LASTEXITCODE" }

Write-Host "Taking the app offline"
"<html><body style='font-family:sans-serif'><h2>RDRS Clients is being updated.</h2><p>Please try again in a minute.</p></body></html>" |
    Set-Content -Path $offline -Encoding UTF8
Start-Sleep -Seconds 5

try {
    Write-Host "Copying new files"
    Mirror $Source $SitePath
} finally {
    Remove-Item $offline -Force -ErrorAction SilentlyContinue
}

if (Test-Health) {
    Write-Host "Deployed successfully."
} else {
    Write-Warning "Health check failed. Restoring the previous version from $backup"
    "<html><body>Restoring</body></html>" | Set-Content -Path $offline -Encoding UTF8
    Start-Sleep -Seconds 5
    try { Mirror $backup $SitePath } finally { Remove-Item $offline -Force -ErrorAction SilentlyContinue }
    throw "Deployment failed its health check and was rolled back."
}

Get-ChildItem $BackupRoot -Directory | Sort-Object Name -Descending | Select-Object -Skip $KeepBackups |
    ForEach-Object { Remove-Item $_.FullName -Recurse -Force }
