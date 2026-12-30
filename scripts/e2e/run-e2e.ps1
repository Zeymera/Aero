#Requires -Version 7
<#
.SYNOPSIS
  Starts a throwaway Aero stack, runs the Playwright browser tests (tests/Aero.E2E.Tests) against it, and removes everything.

.DESCRIPTION
  One command, nothing of yours is touched:
    * PostgreSQL and RabbitMQ run in containers named aero-e2e-<id>-*, on random loopback ports, without volumes.
    * The services (Flight API, Gateway, Flight Web, FIDS Web) run as local processes from a temporary build of the
      current checkout (including uncommitted changes), on random loopback ports.
    * Every password and key is random and made at run time. Your user secrets, .env files and Aspire parameters are
      not read (the child processes get an empty APPDATA, so even the user secrets lookup finds nothing).
    * At the end (also after a failure or Ctrl+C) it stops the processes and removes the containers it started, then
      deletes its temp folder. It never runs docker prune and never touches anything it did not start.

.PARAMETER Filter
  Which tests to run. A plain word is matched against the test method name (*word*), for example -Filter log_in.
  A value that starts with / is an xunit v3 query filter, for example -Filter '/*/*/FidsWebTests/*'.

.PARAMETER KeepStack
  Leave the stack running after the tests (to debug in a browser). The script prints the URLs, the credentials file and
  how to remove it.

.PARAMETER Headed
  Show the browser window.

.PARAMETER Cleanup
  Remove a stack left by -KeepStack (or by a killed run): -Cleanup <id>. The id is printed at the start of every run.

.EXAMPLE
  pwsh scripts/e2e/run-e2e.ps1
  pwsh scripts/e2e/run-e2e.ps1 -Filter log_in -Headed
  pwsh scripts/e2e/run-e2e.ps1 -KeepStack
  pwsh scripts/e2e/run-e2e.ps1 -Cleanup k3x9a2
#>
[CmdletBinding()]
param(
    [string]$Filter,
    [switch]$KeepStack,
    [switch]$Headed,
    [ValidatePattern('^[a-z0-9]{6}$')]
    [string]$Cleanup
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$tempRoot = [System.IO.Path]::GetTempPath()

# ------------------------------------------------------------------------------------------------------------------
# Helpers
# ------------------------------------------------------------------------------------------------------------------
$script:Secrets = [System.Collections.Generic.List[string]]::new()
$script:Pids = [System.Collections.Generic.List[int]]::new()
$script:Stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

function Write-Step([string]$message) {
    Write-Host ("[{0,5:N0}s] {1}" -f $script:Stopwatch.Elapsed.TotalSeconds, $message) -ForegroundColor Cyan
}

function New-Secret([int]$bytes = 24) {
    $value = -join ([System.Security.Cryptography.RandomNumberGenerator]::GetBytes($bytes) | ForEach-Object { $_.ToString('x2') })
    $script:Secrets.Add($value)
    $value
}

# Passwords for the application users: hex plus a suffix that satisfies any password complexity rule.
function New-UserPassword { (New-Secret 12) + 'Aa1!' }

function Hide-Secrets([string]$text) {
    foreach ($secret in $script:Secrets) { $text = $text.Replace($secret, '***') }
    $text
}

function Get-FreePort {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}

# A plain function (no param block): PowerShell would otherwise read -p and -d as its own parameters.
function Invoke-Docker {
    $DockerArgs = $args
    $output = & docker @DockerArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw "docker $($DockerArgs[0]) failed: $(Hide-Secrets ($output -join "`n"))" }
    $output
}

function Stop-ProcessTree([int]$processId) {
    # /T kills the children too (cmd.exe -> dotnet). Only ever called with ids this script recorded.
    & taskkill.exe /PID $processId /T /F 2>&1 | Out-Null
}

function Remove-Stack([string]$id, [string]$workDir) {
    $stateFile = Join-Path $workDir 'state.json'
    if (Test-Path $stateFile) {
        foreach ($processId in (Get-Content $stateFile -Raw | ConvertFrom-Json).pids) { Stop-ProcessTree $processId }
    }
    # Containers are found by the label this script put on them, so only this run's containers are removed.
    $containers = @(& docker ps -aq --filter "label=aero-e2e=$id" 2>$null)
    if ($containers.Count -gt 0) { & docker rm -f -v @containers 2>&1 | Out-Null }
    for ($attempt = 0; $attempt -lt 5 -and (Test-Path $workDir); $attempt++) {
        Remove-Item $workDir -Recurse -Force -ErrorAction SilentlyContinue
        if (Test-Path $workDir) { Start-Sleep -Seconds 1 }
    }
}

# Environment variables of the caller that could change how a service configures itself are not passed on.
$script:BlockedPrefixes = @('ConnectionStrings__', 'Jwt__', 'Tenancy__', 'Gateway__', 'Seed__', 'services__', 'FlightApi__', 'Migrator__',
    'ASPNETCORE_', 'OTEL_', 'DOTNET_ENVIRONMENT', 'Logging__', 'Fids__', 'ClientApps__', 'DataProtection__', 'Dataset__')

function New-ChildStartInfo([string]$fileName, [string]$arguments, [string]$workingDirectory, [hashtable]$environment) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($fileName, $arguments)
    $info.WorkingDirectory = $workingDirectory
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    foreach ($name in @($info.Environment.Keys)) {
        foreach ($prefix in $script:BlockedPrefixes) {
            if ($name.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { $info.Environment.Remove($name); break }
        }
    }
    foreach ($key in $environment.Keys) { $info.Environment[$key] = [string]$environment[$key] }
    $info
}

function Save-State {
    @{ pids = @($script:Pids) } | ConvertTo-Json | Set-Content (Join-Path $script:WorkDir 'state.json')
}

# Runs "dotnet <dll>" with its output in a log file. cmd.exe does the redirect, so the whole tree can be killed by pid.
function Start-App([string]$name, [string]$dll, [hashtable]$environment) {
    $dir = Join-Path $script:WorkDir "publish/$name"
    $log = Join-Path $script:WorkDir "logs/$name.log"
    $info = New-ChildStartInfo 'cmd.exe' "/d /s /c `"dotnet `"$dir/$dll`" > `"$log`" 2>&1`"" $dir $environment
    $process = [System.Diagnostics.Process]::Start($info)
    $script:Pids.Add($process.Id)
    Save-State
    $process
}

# A migration project runs to the end and exits; its output goes to a log file like the services' does.
function Start-Migration([string]$name, [string]$dll, [hashtable]$environment) {
    $process = Start-App $name $dll $environment
    [pscustomobject]@{ Name = $name; Process = $process }
}

function Wait-Migration($migration) {
    $process = $migration.Process
    if (-not $process.WaitForExit(600000)) { Stop-ProcessTree $process.Id; throw "$($migration.Name) did not finish in 10 minutes." }
    # cmd.exe is the process that was started; its exit code is the one of dotnet.
    if ($process.ExitCode -ne 0) {
        $log = Join-Path $script:WorkDir "logs/$($migration.Name).log"
        throw "$($migration.Name) failed (exit code $($process.ExitCode)). Last log lines:`n$(Hide-Secrets ((Get-Content $log -Tail 30) -join "`n"))"
    }
}

function Publish-App([string]$name, [string]$relativeProject) {
    $project = Join-Path $script:SourceCopy $relativeProject
    $out = Join-Path $script:WorkDir "publish/$name"
    $output = & dotnet publish $project -c Release -o $out -p:UseAppHost=false --nologo -v q -nodeReuse:false 2>&1
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish $name failed:`n$($output -join "`n")" }
}

# Waits until a page answers (any HTTP status below 500 counts as "up" unless $mustContain is given).
function Wait-ForPage([string]$name, [string]$url, [System.Diagnostics.Process]$process, [string]$mustContain, [int]$timeoutSeconds = 120) {
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSeconds)
    $client = [System.Net.Http.HttpClient]::new()
    $client.Timeout = [TimeSpan]::FromSeconds(10)
    try {
        while ([DateTime]::UtcNow -lt $deadline) {
            if ($process.HasExited) {
                $log = Join-Path $script:WorkDir "logs/$name.log"
                throw "$name exited with code $($process.ExitCode). Last log lines:`n$(Hide-Secrets ((Get-Content $log -Tail 30 -ErrorAction SilentlyContinue) -join "`n"))"
            }
            try {
                $response = $client.GetAsync($url).GetAwaiter().GetResult()
                $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                if ([int]$response.StatusCode -lt 500 -and (-not $mustContain -or $body.Contains($mustContain))) { return }
            }
            catch { }
            Start-Sleep -Milliseconds 500
        }
        throw "$name did not become ready at $url within $timeoutSeconds seconds."
    }
    finally { $client.Dispose() }
}

# ------------------------------------------------------------------------------------------------------------------
# -Cleanup <id>
# ------------------------------------------------------------------------------------------------------------------
if ($Cleanup) {
    Remove-Stack $Cleanup (Join-Path $tempRoot "aero-e2e-$Cleanup")
    Write-Host "Removed the containers, processes and temp folder of stack aero-e2e-$Cleanup."
    return
}

# ------------------------------------------------------------------------------------------------------------------
# Preflight
# ------------------------------------------------------------------------------------------------------------------
foreach ($tool in 'docker', 'dotnet') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool was not found on the PATH." }
}
& docker info --format '{{.ServerVersion}}' 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Docker is not running. Start Docker Desktop and try again.' }

$id = -join (1..6 | ForEach-Object { 'abcdefghijklmnopqrstuvwxyz0123456789'[(Get-Random -Maximum 36)] })
$script:WorkDir = Join-Path $tempRoot "aero-e2e-$id"
$script:SourceCopy = Join-Path $script:WorkDir 'source'
$postgresName = "aero-e2e-$id-postgres"
$rabbitName = "aero-e2e-$id-rabbitmq"
$testExitCode = 1
$removeStack = -not $KeepStack
$credentials = @{}
$credentialsFile = $null

Write-Host "Aero E2E stack id: $id  (remove a leftover stack with: pwsh scripts/e2e/run-e2e.ps1 -Cleanup $id)" -ForegroundColor Green

try {
    New-Item -ItemType Directory -Force (Join-Path $script:WorkDir 'logs'), (Join-Path $script:WorkDir 'publish') | Out-Null

    # --------------------------------------------------------------------------------------------------------------
    # Containers: PostgreSQL and RabbitMQ, random loopback ports, no volumes, random passwords
    # --------------------------------------------------------------------------------------------------------------
    Write-Step 'Starting PostgreSQL and RabbitMQ'
    $pgPassword = New-Secret
    $rabbitUser = 'e2e' + (New-Secret 4)
    $rabbitPassword = New-Secret

    # The password goes in through the environment of the docker client ("-e NAME" without a value), not the command line.
    $env:AERO_E2E_PG_PASSWORD = $pgPassword
    $env:AERO_E2E_MQ_USER = $rabbitUser
    $env:AERO_E2E_MQ_PASSWORD = $rabbitPassword
    try {
        # tmpfs for the data directory: no anonymous volume, nothing on disk.
        Invoke-Docker run -d --name $postgresName --label "aero-e2e=$id" -p 127.0.0.1::5432 --tmpfs /var/lib/postgresql/data `
            -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=$pgPassword -e POSTGRES_DB=tenant postgres:17-alpine | Out-Null
        Invoke-Docker run -d --name $rabbitName --label "aero-e2e=$id" -p 127.0.0.1::5672 `
            -e RABBITMQ_DEFAULT_USER=$rabbitUser -e RABBITMQ_DEFAULT_PASS=$rabbitPassword rabbitmq:4 | Out-Null
    }
    finally {
        Remove-Item Env:AERO_E2E_PG_PASSWORD, Env:AERO_E2E_MQ_USER, Env:AERO_E2E_MQ_PASSWORD -ErrorAction SilentlyContinue
    }

    $pgPort = [int]((Invoke-Docker port $postgresName 5432/tcp | Select-Object -First 1) -replace '^.*:', '')
    $rabbitPort = [int]((Invoke-Docker port $rabbitName 5672/tcp | Select-Object -First 1) -replace '^.*:', '')

    # --------------------------------------------------------------------------------------------------------------
    # Build the services from a copy of the checkout (the running apps lock the bin folders of the checkout)
    # --------------------------------------------------------------------------------------------------------------
    Write-Step 'Copying the sources to a temp folder (without bin and obj)'
    New-Item -ItemType Directory -Force $script:SourceCopy | Out-Null
    foreach ($folder in 'src', 'tests/Aero.E2E.Tests') {
        & robocopy (Join-Path $repo $folder) (Join-Path $script:SourceCopy $folder) /MIR /XD bin obj node_modules .vs logs /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE." }
    }
    foreach ($file in 'Directory.Build.props', 'Directory.Packages.props', 'global.json', '.editorconfig') {
        Copy-Item (Join-Path $repo $file) $script:SourceCopy -ErrorAction SilentlyContinue
    }

    # The tests are built from the copy too, into this run's own folder, so two runs at the same time (or an open Visual Studio)
    # never meet in the same bin and obj folders.
    Write-Step 'Building the E2E tests and making sure Chromium is installed'
    $testOutput = Join-Path $script:WorkDir 'e2e-tests'
    $testBuild = & dotnet build (Join-Path $script:SourceCopy 'tests/Aero.E2E.Tests/Aero.E2E.Tests.csproj') -c Release -o $testOutput --nologo -v q -nodeReuse:false 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Building the E2E test project failed:`n$($testBuild -join "`n")" }
    # Browsers live in the shared Playwright cache (%LOCALAPPDATA%\ms-playwright); this downloads only what is missing.
    & pwsh -NoProfile -File (Join-Path $testOutput 'playwright.ps1') install chromium
    if ($LASTEXITCODE -ne 0) { throw 'playwright install chromium failed.' }

    Write-Step 'Publishing the services (Release)'
    $projects = [ordered]@{
        'tenant-migrations' = 'src/Tenancy/Aero.Tenant.Migrations/Aero.Tenant.Migrations.csproj'
        'flight-migrations' = 'src/Flight/Aero.Flight.Migrations/Aero.Flight.Migrations.csproj'
        'fids-migrations'   = 'src/Fids/Aero.Fids.Migrations/Aero.Fids.Migrations.csproj'
        'flight-api'        = 'src/Flight/Aero.Flight.Api/Aero.Flight.Api.csproj'
        'gateway'           = 'src/Gateway/Aero.Gateway/Aero.Gateway.csproj'
        'flight-web'        = 'src/Flight/Aero.Flight.Web/Aero.Flight.Web.csproj'
        'fids-web'          = 'src/Fids/Aero.Fids.Web/Aero.Fids.Web.csproj'
    }
    foreach ($entry in $projects.GetEnumerator()) { Publish-App $entry.Key $entry.Value }

    # --------------------------------------------------------------------------------------------------------------
    # Wait for the containers, then migrate and seed
    # --------------------------------------------------------------------------------------------------------------
    Write-Step 'Waiting for PostgreSQL and RabbitMQ'
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    do {
        & docker exec $postgresName pg_isready -h 127.0.0.1 -U postgres 2>&1 | Out-Null
        $pgReady = $LASTEXITCODE -eq 0
        if (-not $pgReady) { Start-Sleep -Milliseconds 500 }
    } until ($pgReady -or [DateTime]::UtcNow -gt $deadline)
    if (-not $pgReady) { throw 'PostgreSQL did not become ready.' }
    do {
        & docker exec $rabbitName rabbitmq-diagnostics -q ping 2>&1 | Out-Null
        $mqReady = $LASTEXITCODE -eq 0
        if (-not $mqReady) { Start-Sleep -Seconds 1 }
    } until ($mqReady -or [DateTime]::UtcNow -gt $deadline)
    if (-not $mqReady) { throw 'RabbitMQ did not become ready.' }

    $tenantConnection = "Host=127.0.0.1;Port=$pgPort;Database=tenant;Username=postgres;Password=$pgPassword"
    $rabbitConnection = "amqp://${rabbitUser}:${rabbitPassword}@127.0.0.1:$rabbitPort"
    $encryptionKey = [Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    $script:Secrets.Add($encryptionKey)
    $flightJwtKey = New-Secret 32
    $fidsJwtKey = New-Secret 32
    $migrationsJwtKey = New-Secret 32
    $gatewaySecret = New-Secret 24
    $adminPassword = New-UserPassword
    $viewerPassword = New-UserPassword
    $operatorPassword = New-UserPassword
    $fidsAdminPassword = New-UserPassword
    $tenantId = 'ZMA' # the one tenant a Release build seeds

    # An empty APPDATA: the migrations add the user secrets of their project as a configuration source, and this
    # keeps them from finding the ones of this machine. (Release builds read them only through that explicit call.)
    $emptyAppData = Join-Path $script:WorkDir 'appdata'
    New-Item -ItemType Directory -Force $emptyAppData | Out-Null
    $common = @{
        APPDATA                    = $emptyAppData
        DOTNET_ENVIRONMENT         = 'Production'
        ASPNETCORE_ENVIRONMENT     = 'Production'
        ConnectionStrings__tenant  = $tenantConnection
        Tenancy__EncryptionKey     = $encryptionKey
        Logging__Console__FormatterName = 'simple'
    }

    Write-Step 'Migrating and seeding the tenant catalog, Flight and FIDS databases'
    # The catalog first (it creates the tenant); then Flight and FIDS, which only need the catalog, run side by side.
    Wait-Migration (Start-Migration 'tenant-migrations' 'Aero.Tenant.Migrations.dll' ($common + @{ Jwt__Key = $migrationsJwtKey }))
    Write-Step 'Tenant catalog done'
    $flightMigration = Start-Migration 'flight-migrations' 'Aero.Flight.Migrations.dll' ($common + @{
            Seed__AdminPassword = $adminPassword; Seed__NormalPassword = $operatorPassword; Seed__ReadOnlyPassword = $viewerPassword })
    $fidsMigration = Start-Migration 'fids-migrations' 'Aero.Fids.Migrations.dll' ($common + @{ Seed__AdminPassword = $fidsAdminPassword })
    Wait-Migration $flightMigration
    Wait-Migration $fidsMigration
    # --------------------------------------------------------------------------------------------------------------
    # The services
    # --------------------------------------------------------------------------------------------------------------
    Write-Step 'Starting Flight API, gateway, Flight Web and FIDS Web'
    $apiPort = Get-FreePort
    $gatewayPort = Get-FreePort
    $flightWebPort = Get-FreePort
    $fidsWebPort = Get-FreePort
    $apiUrl = "http://127.0.0.1:$apiPort"
    $gatewayUrl = "http://127.0.0.1:$gatewayPort"
    $flightWebUrl = "http://127.0.0.1:$flightWebPort"
    $fidsWebUrl = "http://127.0.0.1:$fidsWebPort"

    $api = Start-App 'flight-api' 'Aero.Flight.Api.dll' ($common + @{
            ASPNETCORE_URLS = $apiUrl; ConnectionStrings__rabbitmq = $rabbitConnection
            Jwt__Key = $flightJwtKey; Gateway__SharedSecret = $gatewaySecret })
    $gateway = Start-App 'gateway' 'Aero.Gateway.dll' @{
        APPDATA = $emptyAppData; ASPNETCORE_ENVIRONMENT = 'Production'; DOTNET_ENVIRONMENT = 'Production'
        ASPNETCORE_URLS = $gatewayUrl; Gateway__SharedSecret = $gatewaySecret
        'services__flight-api__http__0' = $apiUrl; 'services__fids-service__http__0' = $fidsWebUrl }
    $flightWeb = Start-App 'flight-web' 'Aero.Flight.Web.dll' @{
        APPDATA = $emptyAppData; ASPNETCORE_ENVIRONMENT = 'Production'; DOTNET_ENVIRONMENT = 'Production'
        ASPNETCORE_URLS = $flightWebUrl; FlightApi__BaseAddress = $gatewayUrl
        DataProtection__KeyPath = (Join-Path $script:WorkDir 'dataprotection/flight-web') }
    $fidsWeb = Start-App 'fids-web' 'Aero.Fids.Web.dll' ($common + @{
            ASPNETCORE_URLS = $fidsWebUrl; ConnectionStrings__rabbitmq = $rabbitConnection
            Jwt__Key = $fidsJwtKey; FlightApi__BaseAddress = $gatewayUrl
            DataProtection__KeyPath = (Join-Path $script:WorkDir 'dataprotection/fids-web') })

    Write-Step 'Waiting until the services answer'
    Wait-ForPage 'flight-api' $apiUrl $api $null
    Wait-ForPage 'gateway' $gatewayUrl $gateway $null
    # The login pages load the tenant list through gateway and Flight API (Flight Web) or the catalog (FIDS), so they prove the chain.
    Wait-ForPage 'flight-web' "$flightWebUrl/login" $flightWeb 'login-username'
    Wait-ForPage 'fids-web' "$fidsWebUrl/login" $fidsWeb 'login-username'

    # --------------------------------------------------------------------------------------------------------------
    # The tests
    # --------------------------------------------------------------------------------------------------------------
    $resultsDir = Join-Path $repo "test-results/e2e/$id"
    $credentials = [ordered]@{
        AERO_E2E_FLIGHT_WEB_URL     = $flightWebUrl
        AERO_E2E_FIDS_WEB_URL       = $fidsWebUrl
        AERO_E2E_GATEWAY_URL        = $gatewayUrl
        AERO_E2E_TENANT             = $tenantId
        AERO_E2E_ADMIN_USER         = 'admin'
        AERO_E2E_ADMIN_PASSWORD     = $adminPassword
        AERO_E2E_VIEWER_USER        = 'viewer'
        AERO_E2E_VIEWER_PASSWORD    = $viewerPassword
        AERO_E2E_FIDS_ADMIN_USER    = 'admin'
        AERO_E2E_FIDS_ADMIN_PASSWORD = $fidsAdminPassword
        AERO_E2E_RESULTS_DIR        = $resultsDir
        AERO_E2E_HEADED             = [string]$Headed.IsPresent
    }

    if ($KeepStack) {
        # The passwords are written to a file in the stack's own temp folder (removed with the stack), not printed.
        $credentialsFile = Join-Path $script:WorkDir 'credentials.env.ps1'
        ($credentials.GetEnumerator() | ForEach-Object { "`$env:$($_.Key) = '$($_.Value)'" }) | Set-Content $credentialsFile
    }

    foreach ($entry in $credentials.GetEnumerator()) { Set-Item "Env:$($entry.Key)" $entry.Value }

    # The tests are an xunit v3 executable. Its simple filters: -method "*word*", or a query filter: -filter "/*/*/Class/Method".
    $testDll = Join-Path $testOutput 'Aero.E2E.Tests.dll'
    Write-Step 'Warming up the stack (the first requests of a fresh stack are slow)'
    $env:AERO_E2E_WARMUP = '1'
    $warmUpOutput = & dotnet $testDll -class 'Aero.E2E.Tests.Support.WarmUpTests' 2>&1
    $warmUpExitCode = $LASTEXITCODE
    Remove-Item Env:AERO_E2E_WARMUP
    if ($warmUpExitCode -ne 0) { Write-Host 'The warm-up did not finish cleanly; the tests run anyway. Its output:' -ForegroundColor Yellow; Write-Host (Hide-Secrets ($warmUpOutput -join "`n")) }

    Write-Step 'Running the browser tests'
    $testArgs = @($testDll, '-reporter', 'verbose')
    if ($Filter) {
        if ($Filter.StartsWith('/')) { $testArgs += @('-filter', $Filter) } else { $testArgs += @('-method', "*$Filter*") }
    }
    & dotnet @testArgs
    $testExitCode = $LASTEXITCODE
}
catch {
    Write-Host (Hide-Secrets ($_ | Out-String)) -ForegroundColor Red
    $testExitCode = 1
    $removeStack = $true # the stack did not come up: nothing to debug, so -KeepStack does not apply
    $KeepStack = $false
}
finally {
    foreach ($name in $credentials.Keys) { Remove-Item "Env:$name" -ErrorAction SilentlyContinue }
    if ($removeStack) {
        Write-Step 'Cleaning up: stopping the processes and removing the containers and the temp folder'
        Remove-Stack $id $script:WorkDir
    }
}

if ($KeepStack) {
    Write-Host ''
    Write-Host "The stack is still running (id $id)." -ForegroundColor Yellow
    Write-Host "  Flight Web: $flightWebUrl"
    Write-Host "  FIDS Web:   $fidsWebUrl"
    Write-Host "  Credentials (load them into your shell to run the tests again): . '$credentialsFile'"
    Write-Host "  Run tests against it:  dotnet '$testOutput/Aero.E2E.Tests.dll' [--filter-method '*name*']   (after loading the credentials)"
    Write-Host "  Remove it:             pwsh scripts/e2e/run-e2e.ps1 -Cleanup $id"
}

Write-Step "Done, exit code $testExitCode"
exit $testExitCode
