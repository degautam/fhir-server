<#
.SYNOPSIS
    Checks that the R4 FHIR server switches between Azure Key Vault and a Kubernetes Secret with
    KeyVault__Endpoint alone, on a real AKS cluster with a real Key Vault and managed identity.

.DESCRIPTION
    Uses the same image and manifests as the k3d harness (samples/azure-local/k3d). Each source writes a
    different Application Name into the SQL connection string, so the SQL sessions show which source the
    running server read:

      S1  KeyVault__Endpoint unset: the connection string comes from the Kubernetes Secret.
      S2  Endpoint set, connection string only in the vault: the server starts from the vault through the
          node's managed identity, and reads the Patient written in S1.
      S3  Endpoint set, different values in the vault and the Secret: the vault value wins.
      S4  New vault secret version, then a restart: the new version is used.
      S5  Endpoint unset again: the Secret is used again, with no vault value.

    Expects the resource group, AKS cluster (ACR attached), ACR and Key Vault to exist, and the image
    fhir-r4:<tag> and mssql/server:2025-latest to be in the ACR. Grants the AKS kubelet identity
    "Key Vault Secrets User" and the signed-in user "Key Vault Secrets Officer" on the vault.

.EXAMPLE
    ./test-keyvault-switch-aks.ps1 -SubscriptionId <id> -ResourceGroup rg-fhir-azure-local-test `
        -ClusterName aks-fhir-alt-test -AcrName acrfhiraltj0ghk1 -KeyVaultName kv-fhir-alt-j0ghk1
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $SubscriptionId,
    [Parameter(Mandatory)] [string] $ResourceGroup,
    [Parameter(Mandatory)] [string] $ClusterName,
    [Parameter(Mandatory)] [string] $AcrName,
    [Parameter(Mandatory)] [string] $KeyVaultName,
    [string] $Namespace = 'fhir-local',
    [string] $ImageTag = 'azure-local-test',
    [int] $LocalPort = 18081,
    [string] $ReportPath = (Join-Path $env:TEMP 'azure-local-keyvault-switch-aks-report.md')
)

$ErrorActionPreference = 'Continue'
$here = $PSScriptRoot
$k3dDir = Join-Path $here '..\k3d'
$repo = (Resolve-Path (Join-Path $here '..\..\..')).Path
$ctx = $ClusterName
$acr = "$AcrName.azurecr.io"
$vaultUri = "https://$KeyVaultName.vault.azure.net/"
$vaultSecretName = 'SqlServer--ConnectionString'
$results = New-Object System.Collections.Generic.List[object]
$script:portForward = $null

function Step([string] $Text) { Write-Host "`n==> $Text" -ForegroundColor Cyan }

function Kube {
    & kubectl --context $ctx -n $Namespace @args
    if ($LASTEXITCODE -ne 0) { throw "kubectl $($args -join ' ') failed with exit code $LASTEXITCODE." }
}

function Invoke-Az {
    $output = & az @args 2>&1
    $stdout = @($output | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] })
    if ($LASTEXITCODE -ne 0) { throw "az $($args[0..1] -join ' ') failed: $($output -join ' ')" }
    $stdout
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

function Set-VaultSecret([string] $Value) {
    # A file keeps the value off the command line.
    $file = New-TemporaryFile
    try {
        [IO.File]::WriteAllText($file.FullName, $Value)
        for ($attempt = 0; ; $attempt++) {
            & az keyvault secret set --vault-name $KeyVaultName --name $vaultSecretName --file $file.FullName --encoding utf-8 `
                --subscription $SubscriptionId --query id -o tsv 2>&1 | Out-Null
            if ($LASTEXITCODE -eq 0) { return }
            # A new role assignment can take a few minutes to apply.
            if ($attempt -ge 20) { throw "Couldn't write the vault secret $vaultSecretName." }
            Start-Sleep 15
        }
    }
    finally {
        Remove-Item $file.FullName -Force -ErrorAction SilentlyContinue
    }
}

function Restart-Fhir {
    Stop-PortForward
    & kubectl --context $ctx -n $Namespace rollout restart deploy/fhir-server | Out-Null
    & kubectl --context $ctx -n $Namespace rollout status deploy/fhir-server --timeout=900s | Out-Null
    $ready = ($LASTEXITCODE -eq 0)
    if ($ready) { Start-PortForward }
    return $ready
}

function Get-FhirLogTail {
    (& kubectl --context $ctx -n $Namespace logs deploy/fhir-server --tail=5 2>&1 | Out-String) -replace '\s+', ' '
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

function Get-Sessions([string] $ApplicationName) {
    $count = (Invoke-Sql "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE program_name = '$ApplicationName';").Trim()
    if ($count -match '^\d+$') { [int] $count } else { -1 }
}

function Get-ConnectionString([string] $Password, [string] $ApplicationName) {
    "Server=tcp:mssql,1433;Initial Catalog=FHIR;User ID=sa;Password=$Password;Encrypt=True;TrustServerCertificate=True;Application Name=$ApplicationName"
}

function Get-Manifest([string] $FileName) {
    # The k3d manifests, with images from the ACR.
    (Get-Content (Join-Path $k3dDir $FileName) -Raw) `
        -replace 'image: fhir-r4:\S+', "image: $acr/fhir-r4:$ImageTag" `
        -replace 'image: mcr\.microsoft\.com/mssql/server:', "image: $acr/mssql/server:" `
        -replace 'imagePullPolicy: Never', 'imagePullPolicy: Always'
}

function Test-Source([string] $Id, [string] $Check, [bool] $Ready, [string] $Expected, [string[]] $Absent, [string] $PatientId) {
    $read = Invoke-Fhir GET "/Patient/$PatientId"
    $expectedSessions = Get-Sessions $Expected
    $absentCounts = @($Absent | ForEach-Object { [pscustomobject]@{ Name = $_; Count = (Get-Sessions $_) } })
    $absentOk = -not ($absentCounts | Where-Object Count -ne 0)
    $detail = "ready=$Ready read=$($read.Status) $Expected=$expectedSessions $(($absentCounts | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ' ')"
    if (-not $Ready) { $detail += " log=$(Get-FhirLogTail)" }
    Add-Result $Id $Check ($Ready -and $read.Status -eq 200 -and $expectedSessions -gt 0 -and $absentOk) $detail.Trim()
}

try {
    Step 'Cluster credentials and vault access'
    Invoke-Az aks get-credentials -g $ResourceGroup -n $ClusterName --subscription $SubscriptionId --overwrite-existing -o none | Out-Null
    $kubeletObjectId = Invoke-Az aks show -g $ResourceGroup -n $ClusterName --subscription $SubscriptionId --query identityProfile.kubeletidentity.objectId -o tsv
    $vaultId = Invoke-Az keyvault show -n $KeyVaultName -g $ResourceGroup --subscription $SubscriptionId --query id -o tsv
    $userObjectId = Invoke-Az ad signed-in-user show --query id -o tsv
    foreach ($grant in @(@($kubeletObjectId, 'ServicePrincipal', 'Key Vault Secrets User'), @($userObjectId, 'User', 'Key Vault Secrets Officer'))) {
        $existing = Invoke-Az role assignment list --scope $vaultId --assignee $grant[0] --role $grant[2] --query "[].id" -o tsv
        if (-not $existing) {
            Invoke-Az role assignment create --scope $vaultId --assignee-object-id $grant[0] --assignee-principal-type $grant[1] --role $grant[2] -o none | Out-Null
        }
    }

    & kubectl --context $ctx create namespace $Namespace --dry-run=client -o yaml | & kubectl --context $ctx apply -f - | Out-Null

    Step 'SQL Server 2025'
    $password = 'Fl' + [guid]::NewGuid().ToString('N') + '#9'
    Set-Secret 'mssql-admin' @{ password = $password }
    Get-Manifest 'mssql.yaml' | & kubectl --context $ctx apply -f - | Out-Null
    # SQL Server reads MSSQL_SA_PASSWORD only when it starts, so restart it with this run's password.
    Kube rollout restart deploy/mssql | Out-Null
    Kube rollout status deploy/mssql --timeout=600s | Out-Null
    $sqlReady = $false
    for ($i = 0; $i -lt 40 -and -not $sqlReady; $i++) {
        Start-Sleep 5
        $sqlReady = (Invoke-Sql 'SELECT 1;').Trim() -eq '1'
    }
    if (-not $sqlReady) { throw 'SQL Server did not accept the sa login.' }

    # S1
    Step 'S1: KeyVault__Endpoint unset, connection string from the Kubernetes Secret'
    Set-Secret 'fhir-secrets' @{ SqlServer__ConnectionString = (Get-ConnectionString $password 'from-secret-1') }
    Get-Manifest 'fhir.yaml' | & kubectl --context $ctx apply -f - | Out-Null
    & kubectl --context $ctx -n $Namespace set env deploy/fhir-server KeyVault__Endpoint- | Out-Null
    $ready = Restart-Fhir
    $created = Invoke-Fhir POST '/Patient' '{"resourceType":"Patient","name":[{"family":"AzureLocal","given":["KeyVaultSwitch"]}]}'
    $patientId = if ($created.Status -eq 201) { ($created.Content | ConvertFrom-Json).id } else { 'none' }
    Test-Source 'S1' 'Endpoint unset: reads the Kubernetes Secret' $ready 'from-secret-1' @() $patientId

    # S2
    Step 'S2: KeyVault__Endpoint set, connection string only in Key Vault'
    Set-VaultSecret (Get-ConnectionString $password 'from-vault-1')
    Set-Secret 'fhir-secrets' @{ Unrelated__Setting = 'x' }
    & kubectl --context $ctx -n $Namespace set env deploy/fhir-server "KeyVault__Endpoint=$vaultUri" | Out-Null
    $ready = Restart-Fhir
    Test-Source 'S2' 'Endpoint set: reads Key Vault with the managed identity' $ready 'from-vault-1' @('from-secret-1') $patientId

    # S3
    Step 'S3: Key Vault and the Secret both have a value'
    Set-Secret 'fhir-secrets' @{ SqlServer__ConnectionString = (Get-ConnectionString $password 'from-secret-2') }
    $ready = Restart-Fhir
    Test-Source 'S3' 'Endpoint set: Key Vault wins over the Secret' $ready 'from-vault-1' @('from-secret-2') $patientId

    # S4
    Step 'S4: new Key Vault secret version'
    Set-VaultSecret (Get-ConnectionString $password 'from-vault-2')
    $ready = Restart-Fhir
    Test-Source 'S4' 'Endpoint set: a new vault version is used after a restart' $ready 'from-vault-2' @('from-vault-1', 'from-secret-2') $patientId

    # S5
    Step 'S5: KeyVault__Endpoint removed again'
    Set-Secret 'fhir-secrets' @{ SqlServer__ConnectionString = (Get-ConnectionString $password 'from-secret-3') }
    & kubectl --context $ctx -n $Namespace set env deploy/fhir-server KeyVault__Endpoint- | Out-Null
    $ready = Restart-Fhir
    Test-Source 'S5' 'Endpoint unset again: back to the Secret, vault value ignored' $ready 'from-secret-3' @('from-vault-2') $patientId
}
catch {
    Add-Result 'ERR' 'Harness error' $false $_.Exception.Message
}
finally {
    Stop-PortForward
    $passed = ($results | Where-Object Result -eq 'PASS').Count
    $lines = @(
        '# Azure Local secrets port: Key Vault switch on AKS',
        '',
        "Run: $(Get-Date -Format 'yyyy-MM-dd HH:mm zzz') | Cluster: $ClusterName | Image: $acr/fhir-r4:$ImageTag | Commit: $(git -C $repo rev-parse --short HEAD)",
        '',
        'Each source puts a different Application Name in the SQL connection string; the counts are SQL Server sessions with that name.',
        '',
        '| Id | Check | Result | Detail |',
        '|---|---|---|---|'
    ) + ($results | ForEach-Object { "| $($_.Id) | $($_.Check) | $($_.Result) | $($_.Detail) |" }) + @(
        '',
        "Passed $passed of $($results.Count).",
        '',
        'Not covered: security, telemetry, export and import, $convert-data and vector search are off until their ports are done. SQL Server runs in the cluster with TrustServerCertificate=True.'
    )
    $lines | Set-Content $ReportPath -Encoding utf8
    Step "Report: $ReportPath"
    $results | Format-Table -AutoSize | Out-String | Write-Host
}
