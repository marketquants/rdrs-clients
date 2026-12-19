<#
.SYNOPSIS
  One-time setup of the RDRS Clients server: IIS, the .NET 10 Hosting Bundle, the database login,
  the IIS site and app pool, server-only settings, and the GitHub Actions runner used for CI/CD.

.DESCRIPTION
  Safe to run more than once: every step checks what is already there and skips it.
  Run it in an Administrator PowerShell on the Windows Server (Windows PowerShell 5.1 is fine):

    Set-ExecutionPolicy -Scope Process Bypass -Force
    .\setup-server.ps1 -RunnerToken <token from GitHub>

  Common options:
    -Port 8080 / -HostName clients.example.com   where the site listens (default: port 80, any host name)
    -Database RDRSClientsList                     the existing database on this server
    -BakFile D:\RDRSClientsList.bak               restore the database from a backup if it does not exist yet
    -SkipRunner                                   set up IIS and the site only

  The script never restarts IIS, so other sites on a shared server keep running.

  The runner registration token comes from GitHub > repo > Settings > Actions > Runners > New self-hosted runner
  (the long value after --token). It is valid for one hour. Without it the script asks for it.
#>
[CmdletBinding()]
param(
    [string] $SiteName = "rdrs-clients",
    [string] $SitePath = "C:\inetpub\rdrs-clients",
    [string] $BackupPath = "C:\inetpub\rdrs-clients-backups",
    [int] $Port = 80,
    [string] $HostName = "",
    [string] $SqlServer = "localhost",
    [string] $Database = "RDRSClientsList",
    [string] $BakFile = "",
    [string] $RepoUrl = "https://github.com/marketquants/rdrs-clients",
    [string] $RunnerToken = "",
    [string] $RunnerPath = "C:\actions-runner",
    [string] $RunnerLabel = "rdrs-iis",
    [switch] $SkipRunner
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # makes Invoke-WebRequest downloads much faster on Windows PowerShell
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Step($text) { Write-Host ""; Write-Host "==> $text" -ForegroundColor Cyan }
function Ok($text) { Write-Host "    $text" -ForegroundColor Green }
function Info($text) { Write-Host "    $text" }

# ---------------------------------------------------------------- 0. checks
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script in an Administrator PowerShell (right-click PowerShell > Run as administrator)."
}
$poolIdentity = "IIS APPPOOL\$SiteName"
$runnerAccount = "NT AUTHORITY\NETWORK SERVICE"

# ---------------------------------------------------------------- 1. IIS
Step "IIS with WebSocket Protocol"
if (Get-Command Install-WindowsFeature -ErrorAction SilentlyContinue) {
    $r = Install-WindowsFeature -Name Web-Server, Web-WebSockets, Web-Mgmt-Console, Web-Http-Logging, Web-Stat-Compression, Web-Dyn-Compression
    if ($r.RestartNeeded -eq "Yes") { Write-Warning "Windows asks for a restart to finish installing IIS. Restart, then run this script again." }
} else {
    Enable-WindowsOptionalFeature -Online -NoRestart -All -FeatureName IIS-WebServerRole, IIS-WebSockets, IIS-ManagementConsole | Out-Null
}
Ok "IIS is installed."

# ---------------------------------------------------------------- 2. .NET 10 Hosting Bundle
Step ".NET 10 Hosting Bundle (ASP.NET Core Module + runtime)"
$haveRuntime = $false
$dotnet = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
if (Test-Path $dotnet) { $haveRuntime = [bool](& $dotnet --list-runtimes | Select-String "Microsoft.AspNetCore.App 10\.") }
$haveModule = Test-Path "HKLM:\SOFTWARE\Microsoft\IIS Extensions\IIS AspNetCore Module V2"
if ($haveRuntime -and $haveModule) {
    Ok "Already installed."
} else {
    $url = $null; $hash = $null
    try {
        # Official release metadata: gives the current 10.0 patch and the installer's SHA-512.
        $meta = Invoke-RestMethod "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json"
        $file = $meta.releases[0].'aspnetcore-runtime'.files | Where-Object { $_.name -eq "dotnet-hosting-win.exe" } | Select-Object -First 1
        if ($file) { $url = $file.url; $hash = $file.hash; Info "Latest: ASP.NET Core $($meta.releases[0].'aspnetcore-runtime'.version)" }
    } catch { Info "Could not read the release list ($($_.Exception.Message)); using the permanent download link." }
    if (-not $url) { $url = "https://aka.ms/dotnet/10.0/dotnet-hosting-win.exe" }
    $installer = Join-Path $env:TEMP "dotnet-hosting-win.exe"
    Info "Downloading $url"
    Invoke-WebRequest $url -OutFile $installer -UseBasicParsing
    if ($hash) {
        $actual = (Get-FileHash $installer -Algorithm SHA512).Hash
        if ($actual -ne $hash.ToUpperInvariant()) { throw "Downloaded Hosting Bundle failed its SHA-512 check." }
        Ok "Checksum verified."
    }
    $p = Start-Process $installer -ArgumentList "/install", "/quiet", "/norestart" -Wait -PassThru
    if ($p.ExitCode -notin 0, 3010) { throw "Hosting Bundle installer failed with exit code $($p.ExitCode)." }
    Ok "Installed."
    Write-Warning "IIS was NOT restarted (other sites may share this server). If the new site shows a 500.19 or 500.30 error, run 'iisreset' at a quiet time."
}

# ---------------------------------------------------------------- 3. Database
function Invoke-Sql([string] $sql, [string] $db = "master") {
    $cn = New-Object System.Data.SqlClient.SqlConnection "Server=$SqlServer;Database=$db;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15"
    $cn.Open()
    try {
        $cmd = $cn.CreateCommand(); $cmd.CommandText = $sql; $cmd.CommandTimeout = 0
        $t = New-Object System.Data.DataTable
        $t.Load($cmd.ExecuteReader())
        return , $t
    } finally { $cn.Close() }
}

Step "Database $Database on $SqlServer"
$exists = (Invoke-Sql "SELECT COUNT(*) AS n FROM sys.databases WHERE name = N'$Database'").Rows[0].n -gt 0
if (-not $exists) {
    if (-not $BakFile) { throw "Database '$Database' was not found on $SqlServer. Pass -Database <name> if it has another name, or -BakFile <path> to restore it." }
    Info "Restoring $BakFile"
    $files = Invoke-Sql "RESTORE FILELISTONLY FROM DISK = N'$BakFile'"
    $dataDir = (Invoke-Sql "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(400)) AS d").Rows[0].d
    $logDir = (Invoke-Sql "SELECT CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(400)) AS d").Rows[0].d
    $moves = foreach ($f in $files.Rows) {
        $dir = if ($f.Type -eq "L") { $logDir } else { $dataDir }
        $ext = if ($f.Type -eq "L") { "_log.ldf" } else { ".mdf" }
        "MOVE N'$($f.LogicalName)' TO N'$(Join-Path $dir ($Database + $ext))'"
    }
    Invoke-Sql "RESTORE DATABASE [$Database] FROM DISK = N'$BakFile' WITH $($moves -join ', '), RECOVERY" | Out-Null
    Ok "Restored."
} else {
    Ok "Found. The app uses the existing tables as they are."
}


# ---------------------------------------------------------------- 4. Folders, app pool, site
Step "IIS site '$SiteName' at $SitePath"
Import-Module WebAdministration
New-Item -ItemType Directory -Force -Path $SitePath, $BackupPath, (Join-Path $SitePath "logs") | Out-Null

if (-not (Test-Path "IIS:\AppPools\$SiteName")) { New-WebAppPool -Name $SiteName | Out-Null; Info "Created app pool." }
# The app pool's Windows identity only exists once the pool does, so database access is granted here.
Info "Giving the IIS app pool ($poolIdentity) read/write access"
Invoke-Sql @"
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$poolIdentity')
    CREATE LOGIN [$poolIdentity] FROM WINDOWS WITH DEFAULT_DATABASE = [$Database];
"@ | Out-Null
Invoke-Sql @"
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$poolIdentity')
    CREATE USER [$poolIdentity] FOR LOGIN [$poolIdentity];
ALTER ROLE db_datareader ADD MEMBER [$poolIdentity];
ALTER ROLE db_datawriter ADD MEMBER [$poolIdentity];
"@ $Database | Out-Null
Ok "Database access granted."
Set-ItemProperty "IIS:\AppPools\$SiteName" -Name managedRuntimeVersion -Value ""           # No Managed Code
Set-ItemProperty "IIS:\AppPools\$SiteName" -Name startMode -Value "AlwaysRunning"
Set-ItemProperty "IIS:\AppPools\$SiteName" -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
Set-ItemProperty "IIS:\AppPools\$SiteName" -Name processModel.loadUserProfile -Value $true  # keeps login cookies valid across restarts

$bindingInfo = "*:${Port}:$HostName"
if (-not (Test-Path "IIS:\Sites\$SiteName")) {
    $clash = Get-WebBinding -Protocol http | Where-Object { $_.bindingInformation -eq $bindingInfo }
    if ($clash) {
        $owner = ($clash.ItemXPath -replace ".*name='([^']+)'.*", '$1')
        throw "Port $Port (host '$HostName') is already used by the IIS site '$owner'. Run again with another -Port, or a -HostName, or stop that site first."
    }
    if ($Port -ne 80 -and (Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue | Where-Object { $_.OwningProcess -ne 4 })) {
        throw "Port $Port is already used by another program. Run again with another -Port."
    }
    New-Website -Name $SiteName -PhysicalPath $SitePath -ApplicationPool $SiteName -Port $Port -HostHeader $HostName | Out-Null
    Info "Created site."
} else {
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $SitePath
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationPool -Value $SiteName
    Info "Site already exists; kept its bindings."
}
Set-WebConfigurationProperty -PSPath "IIS:\Sites\$SiteName" -Filter "system.webServer/webSocket" -Name enabled -Value $true -ErrorAction SilentlyContinue

# Folder permissions: the app reads the site folder and writes logs; the runner deploys and backs up.
function Grant($path, $who, $rights) {
    $acl = Get-Acl $path
    $rule = New-Object Security.AccessControl.FileSystemAccessRule($who, $rights, "ContainerInherit,ObjectInherit", "None", "Allow")
    $acl.AddAccessRule($rule); Set-Acl $path $acl
}
Grant $SitePath $poolIdentity "ReadAndExecute"
Grant (Join-Path $SitePath "logs") $poolIdentity "Modify"
Grant $SitePath $runnerAccount "Modify"
Grant $BackupPath $runnerAccount "Modify"
if ($Port -ne 80 -and -not (Get-NetFirewallRule -DisplayName "RDRS Clients (TCP $Port)" -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName "RDRS Clients (TCP $Port)" -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow | Out-Null
    Info "Opened port $Port in Windows Firewall."
}
Ok "App pool, site and permissions are set."

# ---------------------------------------------------------------- 5. Server-only settings
Step "Server-only settings (appsettings.Production.json)"
$settings = Join-Path $SitePath "appsettings.Production.json"
if (Test-Path $settings) {
    Ok "Already exists; left as it is."
} else {
    @"
{
  "ConnectionStrings": {
    "Rdrs": "Server=$($SqlServer -replace '\\','\\');Database=$Database;Trusted_Connection=True;TrustServerCertificate=True"
  },
  "Smtp": {
    "Host": "",
    "Port": 587,
    "Security": "StartTls",
    "UserName": "",
    "Password": "",
    "FromAddress": "",
    "FromName": "RDRS Guesthouse",
    "ContactEmail": "",
    "RedirectAllTo": ""
  }
}
"@ | Set-Content -Path $settings -Encoding UTF8
    Ok "Created. Fill in the Smtp section later to turn on emails; deployments never overwrite this file."
}

# ---------------------------------------------------------------- 6. GitHub Actions runner
if ($SkipRunner) {
    Step "GitHub runner: skipped (-SkipRunner)"
} elseif (Get-Service -Name "actions.runner.*" -ErrorAction SilentlyContinue) {
    Step "GitHub runner"
    Ok "Already installed as a service."
} else {
    Step "GitHub runner (label '$RunnerLabel', runs as a Windows service, outbound HTTPS only)"
    if (-not $RunnerToken) { $RunnerToken = Read-Host "Paste the runner registration token from GitHub" }
    New-Item -ItemType Directory -Force -Path $RunnerPath | Out-Null
    $release = Invoke-RestMethod "https://api.github.com/repos/actions/runner/releases/latest"
    $version = $release.tag_name.TrimStart("v")
    $zip = Join-Path $env:TEMP "actions-runner-win-x64-$version.zip"
    Info "Downloading runner $version"
    Invoke-WebRequest "https://github.com/actions/runner/releases/download/v$version/actions-runner-win-x64-$version.zip" -OutFile $zip -UseBasicParsing
    Expand-Archive $zip -DestinationPath $RunnerPath -Force
    Push-Location $RunnerPath
    try {
        & .\config.cmd --unattended --url $RepoUrl --token $RunnerToken --name $env:COMPUTERNAME --labels $RunnerLabel `
            --work _work --runasservice --windowslogonaccount $runnerAccount --replace
        if ($LASTEXITCODE -ne 0) { throw "Runner configuration failed (exit code $LASTEXITCODE). The token may have expired; get a new one and run again." }
    } finally { Pop-Location }
    Grant $RunnerPath $runnerAccount "Modify"
    Ok "Runner installed and started."
}

# ---------------------------------------------------------------- 7. Summary
$hostForUrl = if ($HostName) { $HostName } else { "localhost" }
$portPart = if ($Port -eq 80) { "" } else { ":$Port" }
$healthUrl = "http://$hostForUrl$portPart/health"
Step "Done"
Write-Host @"
    Site folder     : $SitePath
    Backups         : $BackupPath
    Health URL      : $healthUrl
    Settings file   : $settings

    GitHub repository variables (Settings > Secrets and variables > Actions > Variables):
      DEPLOY_SITE_PATH   = $SitePath
      DEPLOY_HEALTH_URL  = $healthUrl
      DEPLOY_BACKUP_PATH = $BackupPath

    Next: run the CI/CD workflow once (or merge to main) to deploy the app, then set passwords from this folder:
      cd $SitePath
      dotnet RdrsClients.Web.dll --set-password Admin "a-strong-password"
"@
