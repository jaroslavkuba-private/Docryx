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
    - the starter settings (settings.seed.json, e.g. lookups/pageSize) likewise go only into an
      empty settings list;
    - the starter entries of a lookup list (DocryxDMS/squidex/lookups, lookup-currencies, ...) are
      imported only while that list is empty, because lookup lists are edited in Squidex afterwards;
    - long lists from official sources come from a CSV file (lookup-postal-codes.csv: about 15 800
      Czech postal codes and places, source RÚIAN by ČÚZK, CC BY 4.0) and are kept in sync with it
      on every run: missing rows are created, entries no longer in the file and duplicates are
      hidden (never deleted); jobs are sent in batches of 500. Squidex returns at most 200 entries
      per request, so existing entries are read page by page.

    Imported schemas: access-roles and access-users (DocryxAD), document-metadata, document-types,
    metadata-fields, folders, number-series, structure-fields, lookups (register of lookup lists),
    settings (configuration tree, global and per user),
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
    (Join-Path $root "lookups.schema.json"),
    (Join-Path $root "settings.schema.json")
) + @(Get-ChildItem (Join-Path $root "dictionaries\*.schema.json") | ForEach-Object FullName) + @(Get-ChildItem (Join-Path $root "lookups\*.schema.json") | ForEach-Object FullName) + @(Get-ChildItem (Join-Path $root "structures\*.schema.json") | ForEach-Object FullName) + @(Get-ChildItem (Join-Path $PSScriptRoot "..\DocryxAD\squidex\*.schema.json") | ForEach-Object FullName)

# Reference fields name the schemas they point to (lookup lists); Squidex needs their ids.
function Resolve-SchemaIds($fields) {
    $ids = @{}
    foreach ($s in (Invoke-RestMethod "$Url/api/apps/$App/schemas" -Headers $headers).items) { $ids[$s.name] = $s.id }
    foreach ($field in @($fields) + @($fields | ForEach-Object { $_.nested } | Where-Object { $_ })) {
        if ($field.properties.schemaIds) {
            $field.properties.schemaIds = @($field.properties.schemaIds | ForEach-Object {
                    if ($ids.ContainsKey($_)) { $ids[$_] } else { throw "Schema $_ (referenced by field $($field.name)) does not exist." } })
        }
    }
}

$existing = @((Invoke-RestMethod "$Url/api/apps/$App/schemas" -Headers $headers).items | ForEach-Object name)

foreach ($file in $files) {
    $schema = Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
    $name = $schema.name
    Resolve-SchemaIds $schema.fields

    if ($existing -contains $name) {
        # Add missing fields only; keep existing fields and data. Content structures (struct-*) hold
        # no content, so a field whose type changed (e.g. text -> lookup reference) is recreated.
        $schema | Add-Member -NotePropertyName noFieldDeletion -NotePropertyValue $true
        $schema | Add-Member -NotePropertyName noFieldRecreation -NotePropertyValue (-not $name.StartsWith("struct-"))
        Send-Json Put "$Url/api/apps/$App/schemas/$name/sync" ($schema | ConvertTo-Json -Depth 32)
        Write-Host "Schema $name updated."
    }
    else {
        Send-Json Post "$Url/api/apps/$App/schemas" ($schema | ConvertTo-Json -Depth 32)
        Write-Host "Schema $name created."
    }
}

$lists = @("document-types", "metadata-fields", "structure-fields", "lookups")
$series = Invoke-RestMethod "$Url/api/content/$App/number-series?`$top=1" -Headers ($headers + @{ "X-Unpublished" = "1" })
if ($series.total -eq 0) { $lists += "number-series" }
else { Write-Host "Number series already exist; starter series skipped." }
# Settings are changed by administrators and users: starter settings go only into an empty list.
$settings = Invoke-RestMethod "$Url/api/content/$App/settings?`$top=1" -Headers ($headers + @{ "X-Unpublished" = "1" })
if ($settings.total -eq 0) { $lists += "settings" }
else { Write-Host "Settings already exist; starter settings skipped." }

# Jobs of every starter list: list name -> array of bulk jobs.
$jobs = [ordered]@{}
foreach ($list in $lists) {
    $jobs[$list] = @((Get-Content (Join-Path $root "$list.seed.json") -Raw -Encoding UTF8 | ConvertFrom-Json).jobs)
}

# All entries of a list (drafts included). Squidex returns at most 200 items per request whatever
# $top asks for, so read page by page until "total" entries arrived.
function Get-AllContent([string]$list) {
    $all = [System.Collections.Generic.List[object]]::new()
    while ($true) {
        $page = Invoke-RestMethod "$Url/api/content/$App/$list`?`$top=200&`$skip=$($all.Count)&`$orderby=id" -Headers ($headers + @{ "X-Unpublished" = "1" })
        foreach ($item in @($page.items)) { $all.Add($item) }
        if (@($page.items).Count -eq 0 -or $all.Count -ge $page.total) { return , $all.ToArray() }
    }
}

# Search text of a postal code entry: code without and with the space, place and municipality.
# Folded (lower case, no diacritics) search text, the same as the schema script computes: the app
# searches large lists on the server with contains() over this field.
function Get-SearchText($code, $text, $municipality, $district, $region) {
    $s = ("$($code -replace ' ', '') $code $text $municipality $district $region" -replace '\s+', ' ').Trim().ToLowerInvariant().Normalize([Text.NormalizationForm]::FormD)
    -join ($s.ToCharArray() | Where-Object { [Globalization.CharUnicodeInfo]::GetUnicodeCategory($_) -ne [Globalization.UnicodeCategory]::NonSpacingMark })
}

# Lookup lists: starter entries from <list>.seed.json, imported only into an empty list.
foreach ($file in Get-ChildItem (Join-Path $root "lookups\*.seed.json")) {
    $list = $file.Name -replace '\.seed\.json$', ''
    $entries = Invoke-RestMethod "$Url/api/content/$App/$list`?`$top=1" -Headers ($headers + @{ "X-Unpublished" = "1" })
    if ($entries.total -ne 0) {
        Write-Host "Lookup list $list already has entries; starter entries skipped."
        continue
    }

    $jobs[$list] = @((Get-Content $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json).jobs)
}

# Long lists from official sources (lookup-postal-codes.csv: semicolon separated, header = field
# names) are kept in sync with their file on every run: rows missing in Squidex are created, and
# entries that are no longer in the file (e.g. an older version of the list) are hidden, never
# deleted, so documents that use them stay valid. An entry is matched by all its text columns.
foreach ($file in Get-ChildItem (Join-Path $root "lookups\*.csv")) {
    $list = $file.Name -replace '\.csv$', ''
    $rows = @(Import-Csv $file.FullName -Delimiter ";" -Encoding UTF8)
    $columns = @($rows[0].PSObject.Properties.Name)
    function Get-Key($values) { ($columns | ForEach-Object { "$($values[$_])".Trim().ToLowerInvariant() }) -join "|" }

    $existing = @{}
    $listJobs = [System.Collections.Generic.List[object]]::new()
    $duplicates = 0
    foreach ($item in (Get-AllContent $list)) {
        $values = @{}
        foreach ($c in $columns) { $values[$c] = $item.data.$c.iv }
        $key = Get-Key $values
        if ($existing.ContainsKey($key)) {
            # The same row twice (e.g. from an interrupted earlier import): keep one, hide the other.
            if ($item.data.isActive.iv -ne $false) {
                $listJobs.Add(@{ type = "Patch"; id = $item.id; data = @{ isActive = @{ iv = $false } } })
                $duplicates++
            }
            continue
        }
        $existing[$key] = $item
    }

    $wanted = @{}
    $created = 0
    foreach ($row in $rows) {
        $values = @{}
        foreach ($c in $columns) { $values[$c] = $row.$c }
        $key = Get-Key $values
        $wanted[$key] = $true
        $item = $existing[$key]
        if ($null -ne $item) {
            if ($item.data.isActive.iv -eq $false) {
                $listJobs.Add(@{ type = "Patch"; id = $item.id; data = @{ isActive = @{ iv = $true } } })
            }
            continue
        }

        $data = [ordered]@{}
        foreach ($c in $columns) { if ($row.$c) { $data[$c] = @{ iv = $row.$c } } }
        $data["display"] = @{ iv = "$($row.code) - $($row.description)" }
        $data["search"] = @{ iv = (Get-SearchText $row.code $row.description $row.municipality $row.district $row.region) }
        $data["isActive"] = @{ iv = $true }
        $listJobs.Add(@{ type = "Upsert"; status = "Published"; data = $data })
        $created++
    }

    $hidden = 0
    foreach ($key in $existing.Keys) {
        $item = $existing[$key]
        if (-not $wanted.ContainsKey($key) -and $item.data.isActive.iv -ne $false) {
            $listJobs.Add(@{ type = "Patch"; id = $item.id; data = @{ isActive = @{ iv = $false } } })
            $hidden++
        }
    }

    Write-Host "Lookup list ${list}: $($rows.Count) rows in the file, $($existing.Count) entries in Squidex, $created new, $hidden old entries hidden, $duplicates duplicates hidden."
    if ($listJobs.Count -gt 0) { $jobs[$list] = $listJobs.ToArray() }
}

foreach ($list in $jobs.Keys) {
    $all = $jobs[$list]
    $imported = 0
    $failedCount = 0
    # Sent in batches so long lists (thousands of postal codes) stay within request limits.
    for ($i = 0; $i -lt $all.Count; $i += 500) {
        $batch = @{ publish = $true; jobs = @($all[$i..([Math]::Min($i + 499, $all.Count - 1))]) } | ConvertTo-Json -Depth 32
        # The bulk API answers 200 even when single jobs fail, so check every result.
        $results = Invoke-RestMethod -Method Post "$Url/api/content/$App/$list/bulk" -Headers $headers `
            -ContentType "application/json; charset=utf-8" -Body ([System.Text.Encoding]::UTF8.GetBytes($batch))
        $failed = @($results | Where-Object { $_.error })
        foreach ($f in $failed) {
            $details = ($f.error.details -join "; ")
            Write-Warning "$list, job $($i + $f.jobIndex): $($f.error.message) $details"
        }
        $imported += @($results).Count - $failed.Count
        $failedCount += $failed.Count
    }
    Write-Host "Starter list ${list}: $imported imported, $failedCount failed."
}

# Lookup entries imported before the display field existed (or edited outside the schema script)
# get "code - description" (and the search text of postal codes) filled in.
foreach ($file in Get-ChildItem (Join-Path $root "lookups\*.schema.json")) {
    $list = ($file.Name -replace '\.schema\.json$', '')
    $hasSearch = $null -ne ((Get-Content $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json).fields | Where-Object { $_.name -eq "search" })
    $patches = [System.Collections.Generic.List[object]]::new()
    foreach ($item in (Get-AllContent $list)) {
        $code = "$($item.data.code.iv)"
        $d = $item.data.description
        $text = if ($d.iv) { $d.iv } elseif ($d.cs) { $d.cs } else { @($d.PSObject.Properties.Value)[0] }
        $display = if ($text) { "$code - $text" } else { $code }
        $data = @{}
        if ($item.data.display.iv -ne $display) { $data["display"] = @{ iv = $display } }
        if ($hasSearch) {
            $search = Get-SearchText $code $text $item.data.municipality.iv $item.data.district.iv $item.data.region.iv
            if ($item.data.search.iv -ne $search) { $data["search"] = @{ iv = $search } }
        }
        if ($data.Count -gt 0) { $patches.Add(@{ type = "Patch"; id = $item.id; data = $data }) }
    }

    for ($i = 0; $i -lt $patches.Count; $i += 500) {
        $batch = @{ jobs = @($patches[$i..([Math]::Min($i + 499, $patches.Count - 1))]) } | ConvertTo-Json -Depth 32
        $results = Invoke-RestMethod -Method Post "$Url/api/content/$App/$list/bulk" -Headers $headers `
            -ContentType "application/json; charset=utf-8" -Body ([System.Text.Encoding]::UTF8.GetBytes($batch))
        foreach ($f in @($results | Where-Object { $_.error })) { Write-Warning "$list, display of entry $($i + $f.jobIndex): $($f.error.message)" }
    }
    if ($patches.Count -gt 0) { Write-Host "Lookup list ${list}: display filled for $($patches.Count) entries." }
}

Write-Host "Done."
