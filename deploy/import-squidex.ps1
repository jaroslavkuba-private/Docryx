<#
.SYNOPSIS
    Creates or updates the DocryxDMS schemas in Squidex and imports the starter lists.

.DESCRIPTION
    Safe to run repeatedly:
    - a schema that does not exist yet is created;
    - an existing schema is synchronized: new fields are added, existing fields and their data
      are kept (nothing is deleted or recreated);
    - starter document types, metadata fields, structure field labels and the register of lookup
      lists are upserted by their code, so existing
      entries are updated and nothing is duplicated;
    - the starter number series are imported only while the number-series schema is empty, because
      series are managed from the app afterwards and must not be overwritten;
    - the starter entries of a lookup list (DocryxDMS/squidex/lookups, lookup-currencies, ...) are
      imported only while that list is empty, because lookup lists are edited in Squidex afterwards.

    Imported schemas: access-roles and access-users (DocryxAD), document-metadata, document-types,
    metadata-fields, folders, number-series, structure-fields, lookups (register of lookup lists),
    every data dictionary in
    DocryxDMS/squidex/dictionaries (dms-invoices, dms-contracts, ...) and every content structure
    in DocryxDMS/squidex/structures (struct-invoice, ...) and every lookup list in
    DocryxDMS/squidex/lookups (lookup-currencies, ...).

    The client needs the Squidex role Developer or Owner (it changes schemas).

.EXAMPLE
    ./deploy/import-squidex.ps1 -Url http://localhost:8081 -ClientId docryx:kuba -ClientSecret <secret>
#>
param(
    [string]$Url = "http://localhost:8080",
    [string]$App = "docryx",
    [Parameter(Mandatory = $true)][string]$ClientId,
    [Parameter(Mandatory = $true)][string]$ClientSecret
)

$ErrorActionPreference = "Stop"
$Url = $Url.TrimEnd("/")
if ($ClientId -notlike "*:*") { $ClientId = "${App}:$ClientId" }

$token = (Invoke-RestMethod -Method Post "$Url/identity-server/connect/token" -Body @{
        grant_type    = "client_credentials"
        client_id     = $ClientId
        client_secret = $ClientSecret
        scope         = "squidex-api"
    }).access_token
$headers = @{ Authorization = "Bearer $token" }

function Send-Json([string]$Method, [string]$Uri, [string]$Json) {
    # Send UTF-8 bytes so that Czech texts survive on Windows PowerShell 5.1.
    Invoke-RestMethod -Method $Method $Uri -Headers $headers -ContentType "application/json; charset=utf-8" `
        -Body ([System.Text.Encoding]::UTF8.GetBytes($Json)) | Out-Null
}

$root = Join-Path $PSScriptRoot "..\DocryxDMS\squidex"
$files = @(
    (Join-Path $root "document-metadata.schema.json"),
    (Join-Path $root "document-types.schema.json"),
    (Join-Path $root "metadata-fields.schema.json"),
    (Join-Path $root "folders.schema.json"),
    (Join-Path $root "number-series.schema.json"),
    (Join-Path $root "structure-fields.schema.json"),
    (Join-Path $root "lookups.schema.json")
) + @(Get-ChildItem (Join-Path $root "dictionaries\*.schema.json") | ForEach-Object FullName) + @(Get-ChildItem (Join-Path $root "structures\*.schema.json") | ForEach-Object FullName) + @(Get-ChildItem (Join-Path $root "lookups\*.schema.json") | ForEach-Object FullName) + @(Get-ChildItem (Join-Path $PSScriptRoot "..\DocryxAD\squidex\*.schema.json") | ForEach-Object FullName)

$existing = @((Invoke-RestMethod "$Url/api/apps/$App/schemas" -Headers $headers).items | ForEach-Object name)

foreach ($file in $files) {
    $json = Get-Content $file -Raw -Encoding UTF8
    $schema = $json | ConvertFrom-Json
    $name = $schema.name

    if ($existing -contains $name) {
        # Add missing fields only; keep existing fields and data.
        $schema | Add-Member -NotePropertyName noFieldDeletion -NotePropertyValue $true
        $schema | Add-Member -NotePropertyName noFieldRecreation -NotePropertyValue $true
        Send-Json Put "$Url/api/apps/$App/schemas/$name/sync" ($schema | ConvertTo-Json -Depth 32)
        Write-Host "Schema $name updated."
    }
    else {
        Send-Json Post "$Url/api/apps/$App/schemas" $json
        Write-Host "Schema $name created."
    }
}

$lists = @("document-types", "metadata-fields", "structure-fields", "lookups")
$series = Invoke-RestMethod "$Url/api/content/$App/number-series?`$top=1" -Headers ($headers + @{ "X-Unpublished" = "1" })
if ($series.total -eq 0) { $lists += "number-series" }
else { Write-Host "Number series already exist; starter series skipped." }

$seeds = @{}
foreach ($list in $lists) { $seeds[$list] = Join-Path $root "$list.seed.json" }
foreach ($file in Get-ChildItem (Join-Path $root "lookups\*.seed.json")) {
    $list = $file.Name -replace '\.seed\.json$', ''
    $entries = Invoke-RestMethod "$Url/api/content/$App/$list`?`$top=1" -Headers ($headers + @{ "X-Unpublished" = "1" })
    if ($entries.total -eq 0) { $lists += $list; $seeds[$list] = $file.FullName }
    else { Write-Host "Lookup list $list already has entries; starter entries skipped." }
}

foreach ($list in $lists) {
    $json = Get-Content $seeds[$list] -Raw -Encoding UTF8
    # The bulk API answers 200 even when single jobs fail, so check every result.
    $results = Invoke-RestMethod -Method Post "$Url/api/content/$App/$list/bulk" -Headers $headers `
        -ContentType "application/json; charset=utf-8" -Body ([System.Text.Encoding]::UTF8.GetBytes($json))
    $failed = @($results | Where-Object { $_.error })
    foreach ($f in $failed) {
        $details = ($f.error.details -join "; ")
        Write-Warning "$list, job $($f.jobIndex): $($f.error.message) $details"
    }
    Write-Host "Starter list ${list}: $(@($results).Count - $failed.Count) imported, $($failed.Count) failed."
}

Write-Host "Done."
