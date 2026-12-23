<#
.SYNOPSIS
    Validates the FHIR server's Azure Local secrets port on a local k3d cluster.

.DESCRIPTION
    Stands in for AKS on Azure Local with k3d (k3s in Docker), and checks that the R4 FHIR server
    reads its secrets from a Kubernetes Secret with KeyVault__Endpoint unset, and keeps working with
    every route to Azure blocked:

      T1  The server starts and is healthy (/health/check, /metadata).
      T2  A Patient can be created and read back.
      T3  A changed Secret is used after a restart (rotation).
      T4  A missing SqlServer__ConnectionString fails startup naming the setting, without its value.
      T5  With the node rejecting all pod traffic that leaves the cluster (a cut site uplink), the
          server restarts and still serves requests. A pod reaches login.microsoftonline.com before
          the cut and not after it, which proves the cut.
      T6  Control: with KeyVault__Endpoint set and egress blocked, startup fails trying to reach
          Azure, which shows that the endpoint really selects the Key Vault path.

    Ports that aren't done yet are switched off in fhir.yaml: security, telemetry, export and import,
    $convert-data and vector search.

    The SQL Server login uses TrustServerCertificate=True because this local cluster has no site CA.
    That's test-harness configuration only; Azure Local uses a certificate from the site CA.

.EXAMPLE
    ./test-secrets-k3d.ps1
    ./test-secrets-k3d.ps1 -SkipPublish -DeleteCluster
#>
[CmdletBinding()]
param(
    [string] $ClusterName = 'fhir-azure-local',
    [string] $Namespace = 'fhir-local',
    [string] $Image = 'fhir-r4:azure-local-test',
    [string] $PublishDir = (Join-Path $env:TEMP 'fhir-r4-publish'),
    [switch] $SkipPublish,
    [switch] $DeleteCluster,
    [int] $LocalPort = 18080,
    [string] $ReportPath = (Join-Path $env:TEMP 'azure-local-secrets-k3d-report.md')
)

$ErrorActionPreference = 'Continue'
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here '..\..\..')).Path
$ctx = "k3d-$ClusterName"
$sqlImage = 'mcr.microsoft.com/mssql/server:2025-latest'
$curlImage = 'curlimages/curl:8.11.1'
$results = New-Object System.Collections.Generic.List[object]
$script:portForward = $null

$localBin = Join-Path $env:USERPROFILE '.local\bin'
if ((Test-Path $localBin) -and ($env:PATH -notlike "*$localBin*")) { $env:PATH = "$localBin;$env:PATH" }

function Step([string] $Text) { Write-Host "`n==> $Text" -ForegroundColor Cyan }

function Assert-Tool([string] $Name) {
    if (-not (Get-Command $Name -ErrorAction SilentlyContinue)) { throw "$Name isn't on PATH." }
}

function Kube {
    & kubectl --context $ctx -n $Namespace @args
    if ($LASTEXITCODE -ne 0) { throw "kubectl $($args -join ' ') failed with exit code $LASTEXITCODE." }
}

function Add-Result([string] $Id, [string] $Check, [bool] $Pass, [string] $Detail) {
    $status = if ($Pass) { 'PASS' } else { 'FAIL' }
    $results.Add([pscustomobject]@{ Id = $Id; Check = $Check; Result = $status; Detail = $Detail })
    $color = if ($Pass) { 'Green' } else { 'Red' }
    Write-Host ("  [{0}] {1}: {2}  {3}" -f $Id, $Check, $status, $Detail) -ForegroundColor $color
}

function Set-Secret([string] $Name, [hashtable] $Data) {
    # An env file keeps secret values off the command line.
    $file = New-TemporaryFile
    try {
        $Data.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" } | Set-Content $file.FullName -Encoding ascii
        $yaml = & kubectl --context $ctx -n $Namespace create secret generic $Name --from-env-file=$($file.FullName) --dry-run=client -o yaml
        $yaml | & kubectl --context $ctx -n $Namespace apply -f - | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Couldn't apply Secret $Name." }
    }
    finally {
        Remove-Item $file.FullName -Force -ErrorAction SilentlyContinue
    }
}

function Wait-FhirReady([int] $TimeoutSec = 900) {
    & kubectl --context $ctx -n $Namespace rollout status deploy/fhir-server --timeout="$($TimeoutSec)s" | Out-Null
    return ($LASTEXITCODE -eq 0)
}

function Get-FhirPodNames {
    $pods = & kubectl --context $ctx -n $Namespace get pods -l app=fhir-server -o json | ConvertFrom-Json
    @($pods.items | ForEach-Object { $_.metadata.name })
}

function Wait-FhirCrash([string[]] $IgnorePods, [int] $TimeoutSec = 300) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep 5
        $pods = & kubectl --context $ctx -n $Namespace get pods -l app=fhir-server -o json | ConvertFrom-Json
        $pod = $pods.items | Where-Object { -not $_.metadata.deletionTimestamp -and $IgnorePods -notcontains $_.metadata.name } | Select-Object -First 1
        if (-not $pod) { continue }
        $status = $pod.status.containerStatuses | Select-Object -First 1
        if ($status -and ($status.restartCount -ge 1 -or $status.lastState.terminated)) {
            # The previous container's log can be briefly unavailable right after the restart is recorded.
            $logs = ''
            for ($attempt = 0; $attempt -lt 12 -and $logs -notmatch 'exception'; $attempt++) {
                if ($attempt -gt 0) { Start-Sleep 5 }
                $logs = & kubectl --context $ctx -n $Namespace logs $pod.metadata.name --previous 2>&1 | Out-String
            }
            return [pscustomobject]@{ Crashed = $true; Logs = $logs }
        }
        if ($status -and $status.ready) { return [pscustomobject]@{ Crashed = $false; Logs = '' } }
    }
    return [pscustomobject]@{ Crashed = $false; Logs = 'timed out waiting for the pod to fail' }
}

function Stop-PortForward {
    if ($script:portForward -and -not $script:portForward.HasExited) { Stop-Process -Id $script:portForward.Id -Force }
    $script:portForward = $null
}

function Start-PortForward {
    Stop-PortForward
    $script:portForward = Start-Process kubectl -PassThru -WindowStyle Hidden -ArgumentList @(
        '--context', $ctx, '-n', $Namespace, 'port-forward', 'svc/fhir-server', "$($LocalPort):8080")
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep 1
        if ((Invoke-Fhir GET '/health/check').Status -ne 0) { return }
    }
}

function Invoke-Fhir([string] $Method, [string] $Path, [string] $Body) {
    $request = @{
        Method = $Method; Uri = "http://localhost:$LocalPort$Path"; UseBasicParsing = $true; TimeoutSec = 60
        Headers = @{ Accept = 'application/fhir+json' }
    }
    if ($Body) { $request.Body = $Body; $request.ContentType = 'application/fhir+json' }
    try {
        $response = Invoke-WebRequest @request
        $content = $response.Content
        # FHIR responses use application/fhir+json, which PowerShell returns as bytes.
        if ($content -is [byte[]]) { $content = [System.Text.Encoding]::UTF8.GetString($content) }
        return [pscustomobject]@{ Status = [int] $response.StatusCode; Content = $content }
    }
    catch {
        $code = 0
        if ($_.Exception.Response) { $code = [int] $_.Exception.Response.StatusCode }
        return [pscustomobject]@{ Status = $code; Content = $_.Exception.Message }
    }
}

function Invoke-Sql([string] $Query) {
    # The query goes through stdin and the password stays inside the SQL Server pod.
    $command = '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P $MSSQL_SA_PASSWORD -h -1 -W -i /dev/stdin'
    ("SET NOCOUNT ON;`n$Query`nGO") | & kubectl --context $ctx -n $Namespace exec -i deploy/mssql -- bash -c $command 2>&1 | Out-String
}

function Test-Egress([string] $Name) {
    $output = & kubectl --context $ctx -n $Namespace run $Name --rm -i --quiet --restart=Never `
        --image=$curlImage --image-pull-policy=IfNotPresent --command -- `
        curl -sS -m 8 -o /dev/null -w '%{http_code}' https://login.microsoftonline.com/ 2>&1 | Out-String
    return [pscustomobject]@{ Reached = ($LASTEXITCODE -eq 0); Output = $output.Trim() }
}

# Simulates the site losing its uplink: the node rejects traffic from pods to anything outside the pod
# network, so every Azure endpoint is unreachable while in-cluster services, including SQL Server, still
# work. A NetworkPolicy would be the AKS-native way, but k3s's embedded policy controller doesn't
# enforce egress rules on Docker Desktop's kernel, so the cut is made on the node itself.
$egressRule = '-s 10.42.0.0/16 ! -d 10.42.0.0/16 -j REJECT'

function Set-EgressCut([bool] $Cut) {
    $node = "k3d-$ClusterName-server-0"
    if ($Cut) {
        & docker exec $node sh -c "iptables -C FORWARD $egressRule 2>/dev/null || iptables -I FORWARD 1 $egressRule" | Out-Null
    }
    else {
        & docker exec $node sh -c "while iptables -C FORWARD $egressRule 2>/dev/null; do iptables -D FORWARD $egressRule; done" | Out-Null
    }
}

function Get-ConnectionString([string] $Password, [string] $ApplicationName) {
    "Server=tcp:mssql,1433;Initial Catalog=FHIR;User ID=sa;Password=$Password;Encrypt=True;TrustServerCertificate=True;Application Name=$ApplicationName"
}

try {
    Step 'Tools'
    'docker', 'kubectl', 'k3d' | ForEach-Object { Assert-Tool $_ }

    if (-not $SkipPublish) {
        Step 'Publish the R4 server on the host'
        & dotnet publish (Join-Path $repo 'src/Microsoft.Health.Fhir.R4.Web/Microsoft.Health.Fhir.R4.Web.csproj') `
            -c Release -f net11.0 -o $PublishDir | Select-Object -Last 2
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
    }

    Step "Build the image $Image"
    & docker build -q -f (Join-Path $here 'Dockerfile.local') -t $Image $PublishDir
    if ($LASTEXITCODE -ne 0) { throw 'docker build failed.' }

    Step "Cluster $ClusterName"
    $clusters = & k3d cluster list -o json | ConvertFrom-Json
    if (-not ($clusters | Where-Object name -eq $ClusterName)) {
        & k3d cluster create $ClusterName --servers 1 --agents 0 --k3s-arg '--disable=traefik@server:0' --wait --timeout 300s
        if ($LASTEXITCODE -ne 0) { throw 'k3d cluster create failed.' }
    }
    & docker pull -q --platform linux/amd64 $sqlImage | Out-Null
    & docker pull -q --platform linux/amd64 $curlImage | Out-Null
    # Docker's containerd image store saves multi-platform images without the other platforms' layers,
    # and k3d image import mishandles Windows paths. Save each image for linux/amd64, copy the tarball
    # into the node and import it with the node's own containerd.
    $node = "k3d-$ClusterName-server-0"
    foreach ($img in @($Image, $sqlImage, $curlImage)) {
        $tar = Join-Path $env:TEMP (($img -replace '[/:]', '_') + '.tar')
        & docker save --platform linux/amd64 -o $tar $img
        if ($LASTEXITCODE -ne 0) { throw "docker save failed for $img." }
        & docker cp $tar "$($node):/tmp/image.tar" | Out-Null
        & docker exec $node ctr -n k8s.io images import --platform linux/amd64 /tmp/image.tar | Out-Null
        & docker exec $node rm -f /tmp/image.tar | Out-Null
        Remove-Item $tar -Force -ErrorAction SilentlyContinue
        $repository = ($img -split ':')[0] -replace '^(?![^/]+\.[^/]+/)', 'docker.io/' -replace '^docker\.io/(?=[^/]+$)', 'docker.io/library/'
        $present = & docker exec $node crictl images 2>&1 | Select-String -SimpleMatch $repository
        if (-not $present) { throw "Image $img isn't in the cluster after import." }
    }

    & kubectl --context $ctx create namespace $Namespace --dry-run=client -o yaml | & kubectl --context $ctx apply -f - | Out-Null
    Set-EgressCut $false

    Step 'SQL Server 2025'
    $password = 'Fl' + [guid]::NewGuid().ToString('N') + '#9'
    Set-Secret 'mssql-admin' @{ password = $password }
    Kube apply -f (Join-Path $here 'mssql.yaml') | Out-Null
    # SQL Server reads MSSQL_SA_PASSWORD only when it starts, and keeps no volume here, so restart it
    # to start fresh with this run's password.
    Kube rollout restart deploy/mssql | Out-Null
    Kube rollout status deploy/mssql --timeout=300s | Out-Null
    $sqlReady = $false
    for ($i = 0; $i -lt 30 -and -not $sqlReady; $i++) {
        Start-Sleep 5
        $sqlReady = (Invoke-Sql 'SELECT 1;').Trim() -eq '1'
    }
    if (-not $sqlReady) { throw 'SQL Server did not accept the sa login.' }

    Step 'FHIR server, secrets from a Kubernetes Secret, KeyVault__Endpoint unset'
    Set-Secret 'fhir-secrets' @{ SqlServer__ConnectionString = (Get-ConnectionString $password 'fhir-initial') }
    Kube apply -f (Join-Path $here 'fhir.yaml') | Out-Null
    & kubectl --context $ctx -n $Namespace set env deploy/fhir-server KeyVault__Endpoint- | Out-Null
    & kubectl --context $ctx -n $Namespace rollout restart deploy/fhir-server | Out-Null
    $ready = Wait-FhirReady 900
    Start-PortForward

    # T1, T2
    $health = Invoke-Fhir GET '/health/check'
    $metadata = Invoke-Fhir GET '/metadata'
    Add-Result 'T1' 'Starts healthy from the Kubernetes Secret' ($ready -and $health.Status -eq 200 -and $metadata.Status -eq 200) "ready=$ready health=$($health.Status) metadata=$($metadata.Status)"

    $created = Invoke-Fhir POST '/Patient' '{"resourceType":"Patient","name":[{"family":"AzureLocal","given":["Secrets"]}]}'
    $patientId = $null
    if ($created.Status -eq 201) { $patientId = ($created.Content | ConvertFrom-Json).id }
    $read = if ($patientId) { Invoke-Fhir GET "/Patient/$patientId" } else { [pscustomobject]@{ Status = 0 } }
    Add-Result 'T2' 'Creates and reads a Patient' ($created.Status -eq 201 -and $read.Status -eq 200) "create=$($created.Status) read=$($read.Status) id=$patientId"

    # T3
    Step 'T3: rotation'
    Stop-PortForward
    Set-Secret 'fhir-secrets' @{ SqlServer__ConnectionString = (Get-ConnectionString $password 'fhir-rotated') }
    & kubectl --context $ctx -n $Namespace rollout restart deploy/fhir-server | Out-Null
    $ready = Wait-FhirReady 600
    Start-PortForward
    $null = Invoke-Fhir GET "/Patient/$patientId"
    $rotated = (Invoke-Sql "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = 'fhir-rotated';").Trim()
    $initial = (Invoke-Sql "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = 'fhir-initial';").Trim()
    Add-Result 'T3' 'Uses the changed Secret after a restart' ($ready -and $rotated -match '^[1-9]\d*$' -and $initial -eq '0') "ready=$ready sessions: rotated=$rotated initial=$initial"

    # T4
    Step 'T4: missing secret'
    Stop-PortForward
    Set-Secret 'fhir-secrets' @{ Unrelated__Setting = 'x' }
    $before = Get-FhirPodNames
    & kubectl --context $ctx -n $Namespace rollout restart deploy/fhir-server | Out-Null
    $crash = Wait-FhirCrash $before 300
    $namesSetting = $crash.Logs -match 'SqlServer:ConnectionString'
    $leaksPassword = $crash.Logs -match [regex]::Escape($password)
    $t4Detail = "crashed=$($crash.Crashed) namesSetting=$namesSetting leaksValue=$leaksPassword"
    if (-not $namesSetting) { $t4Detail += " log=" + (($crash.Logs -replace '\s+', ' ').Trim() | ForEach-Object { $_.Substring(0, [Math]::Min(200, $_.Length)) }) }
    Add-Result 'T4' 'Missing secret fails startup, naming the setting only' ($crash.Crashed -and $namesSetting -and -not $leaksPassword) $t4Detail
    Set-Secret 'fhir-secrets' @{ SqlServer__ConnectionString = (Get-ConnectionString $password 'fhir-rotated') }
    & kubectl --context $ctx -n $Namespace rollout restart deploy/fhir-server | Out-Null
    $null = Wait-FhirReady 600

    # T5
    Step 'T5: link to Azure cut'
    $open = Test-Egress 'netcheck-open'
    Set-EgressCut $true
    $blocked = Test-Egress 'netcheck-blocked'
    Stop-PortForward
    & kubectl --context $ctx -n $Namespace rollout restart deploy/fhir-server | Out-Null
    $ready = Wait-FhirReady 600
    Start-PortForward
    $health = Invoke-Fhir GET '/health/check'
    $read = Invoke-Fhir GET "/Patient/$patientId"
    $enforced = ($open.Reached -and -not $blocked.Reached)
    Add-Result 'T5' 'Restarts and serves requests with egress cut' ($enforced -and $ready -and $health.Status -eq 200 -and $read.Status -eq 200) "beforeCutReachedAzure=$($open.Reached) afterCutReachedAzure=$($blocked.Reached) ready=$ready health=$($health.Status) read=$($read.Status)"

    # T6
    Step 'T6: control, Key Vault path selected while Azure is unreachable'
    Stop-PortForward
    $before = Get-FhirPodNames
    & kubectl --context $ctx -n $Namespace set env deploy/fhir-server KeyVault__Endpoint=https://fhir-local-test.vault.azure.net/ | Out-Null
    $crash = Wait-FhirCrash $before 420
    $vaultError = $crash.Logs -match 'ManagedIdentityCredential|vault\.azure\.net|AuthenticationFailed|CredentialUnavailable'
    Add-Result 'T6' 'Control: KeyVault__Endpoint set fails without Azure' ($crash.Crashed -and $vaultError) "crashed=$($crash.Crashed) keyVaultError=$vaultError"
    & kubectl --context $ctx -n $Namespace set env deploy/fhir-server KeyVault__Endpoint- | Out-Null
    $null = Wait-FhirReady 600
}
catch {
    Add-Result 'ERR' 'Harness error' $false $_.Exception.Message
}
finally {
    Stop-PortForward
    Set-EgressCut $false
    $passed = ($results | Where-Object Result -eq 'PASS').Count
    $lines = @(
        '# Azure Local secrets port: k3d validation',
        '',
        "Run: $(Get-Date -Format 'yyyy-MM-dd HH:mm zzz') | Cluster: $ctx | Image: $Image | Commit: $(git -C $repo rev-parse --short HEAD)",
        '',
        '| Id | Check | Result | Detail |',
        '|---|---|---|---|'
    ) + ($results | ForEach-Object { "| $($_.Id) | $($_.Check) | $($_.Result) | $($_.Detail) |" }) + @(
        '',
        "Passed $passed of $($results.Count).",
        '',
        'Not covered: security, telemetry, export and import, $convert-data and vector search are off until their ports are done. SQL Server uses TrustServerCertificate=True because the local cluster has no site CA.'
    )
    $lines | Set-Content $ReportPath -Encoding utf8
    Step "Report: $ReportPath"
    $results | Format-Table -AutoSize | Out-String | Write-Host
    if ($DeleteCluster) { & k3d cluster delete $ClusterName }
}
