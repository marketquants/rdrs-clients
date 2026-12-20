# Deployment

Every push to `main` builds, tests and deploys the app to the client's IIS server through GitHub Actions
(`.github/workflows/ci-cd.yml`). Nobody needs to Remote Desktop in to update the app.

```
push to main ──► GitHub runner (build + tests + publish) ──► self-hosted runner on the Windows Server
                                                              ├─ backup current site
                                                              ├─ app_offline.htm (IIS stops the app)
                                                              ├─ copy new files (keeps appsettings.Production.json, logs\)
                                                              ├─ remove app_offline.htm
                                                              └─ GET /health ─ fail ─► restore backup
```

The runner on the server only makes **outbound** HTTPS calls to GitHub, so no firewall port has to be opened.

## One-time server setup

**Quick way:** copy `deploy/setup-server.ps1` to the server and run it in an Administrator PowerShell:

```
Set-ExecutionPolicy -Scope Process Bypass -Force
.\setup-server.ps1 -RunnerToken <token>      # add -Port 8080 / -HostName ... / -Database ... / -BakFile ... as needed
```

It does steps 1 to 5 below (IIS + WebSockets, Hosting Bundle with checksum check, database login for the app pool,
app pool + site + folder permissions, `appsettings.Production.json`) and installs the runner, and is safe to re-run.
Then set the three GitHub variables it prints (step 6) and deploy (step 7).

**By hand (about 30 minutes, by Remote Desktop):**

### 1. IIS and .NET

1. Server Manager > Add Roles and Features > Web Server (IIS) > Application Development:
   tick **WebSocket Protocol** (Blazor Server needs it).
2. Install the **ASP.NET Core 10 Hosting Bundle** from https://dotnet.microsoft.com/download/dotnet/10.0
   (Windows > Hosting Bundle). Then run `iisreset`.

### 2. Database

Restore the latest `.bak` on the server's SQL Server (or keep using the existing database). The app uses the
existing tables as they are; no migration is needed. On first start it fills in any missing Bill Summary Numbers.

### 3. IIS site

1. Create the folder, for example `C:\inetpub\rdrs-clients`.
2. IIS Manager > Application Pools > Add: name `rdrs-clients`, **.NET CLR version: No Managed Code**.
3. IIS Manager > Sites > Add Website: name `rdrs-clients`, physical path `C:\inetpub\rdrs-clients`,
   application pool `rdrs-clients`, and the host name / port you want.
4. If the connection string uses Windows authentication (`Trusted_Connection=True`), give the app pool
   identity `IIS APPPOOL\rdrs-clients` a login on SQL Server with `db_datareader` and `db_datawriter`
   on the database. Otherwise use a SQL login in the connection string.

### 4. Server-only settings (never in git)

Copy `deploy/appsettings.Production.example.json` to `C:\inetpub\rdrs-clients\appsettings.Production.json`
and fill in the connection string and SMTP details. Deployments never overwrite this file.
Set `Smtp:RedirectAllTo` to your own address while testing so no client gets a test email.

### 5. GitHub self-hosted runner

1. GitHub > repo > Settings > Actions > Runners > **New self-hosted runner** > Windows x64.
   Follow the download and `config.cmd` commands shown there, run in an **Administrator** PowerShell in `C:\actions-runner`.
2. When `config.cmd` asks for labels, enter `rdrs-iis`.
3. Answer **Y** to "run as service". Use an account that can write to `C:\inetpub\rdrs-clients`
   (the default `NT AUTHORITY\NETWORK SERVICE` needs Modify permission on that folder and on the backup folder).

### 6. GitHub settings

1. Settings > Environments > New environment `production`. Optionally add yourself as a required reviewer
   if you want to approve each deployment.
2. Optional: Settings > Secrets and variables > Actions > **Variables**. Without them the workflow uses the defaults below
   (site on port 8090, as on the current server):

| Variable | Default |
| --- | --- |
| `DEPLOY_SITE_PATH` | `C:\inetpub\rdrs-clients` |
| `DEPLOY_HEALTH_URL` | `http://localhost:8090/health` (whatever URL the site answers on, on the server itself) |
| `DEPLOY_BACKUP_PATH` | `C:\inetpub\rdrs-clients-backups` |

### 7. First deployment and passwords

Run the workflow once (Actions > CI/CD > Run workflow). Then set the passwords for the 5 existing users
from an Administrator prompt in the site folder:

```
dotnet RdrsClients.Web.dll --set-password Admin "a-strong-password"
dotnet RdrsClients.Web.dll --set-password Reception "..."
```

Old passwords from the XAF app still work (same hash format), but `codertuhin`, `Test` and `User` have no
password stored and cannot log in until one is set. If nobody can sign in as an administrator, create a new one:

```
dotnet RdrsClients.Web.dll --create-admin <name> "a-strong-password"
```

After that, administrators manage everyone from **Users** in the app: add users, set or reset passwords,
make someone an administrator or a normal user, and lock or unlock accounts. Every user can change their own
password by clicking their name in the top bar.

## Day to day

- **Deploy:** merge to `main`. Watch it under Actions.
- **Redeploy or roll back:** Actions > CI/CD > Run workflow on the commit you want, or copy a folder from
  `DEPLOY_BACKUP_PATH` back into the site folder.
- **Logs:** Windows Event Viewer > Application (source `IIS AspNetCore Module V2`). To get file logs, set
  `stdoutLogEnabled="true"` in the site's `web.config` and create a `logs` folder.
