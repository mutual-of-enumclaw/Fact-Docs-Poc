<#
.SYNOPSIS
    Uploads the Washington dec page template bundles to DocGen's custom document template container.

.DESCRIPTION
    Each folder under .\custom-document-templates is one DocGen template version ({template}/{major.minor.patch}/ holding
    template.liquid, print.css, manifest.json, and model.json, the data the template reads, which DocGen ignores). They were
    exported from the DocDesigner with "Export DocGen Bundle (.zip)". Layout and rules: fact-docgen docs/CUSTOM_DOCUMENT_ASSETS.md.

    - A published version never changes: a version already in the container is skipped, never overwritten. Publish a new
      version in the designer (version N exports as N.0.0) to change a template.
    - The bundles use the "brand" asset (manifest.json), so custom-document-assets/brand/ must be seeded in the account first
      (CUSTOM_DOCUMENT_ASSETS.md, "Seeding an environment").
    - -WhatIf only reads: it checks the brand asset and which versions are already there, and uploads nothing.

.EXAMPLE
    .\upload-washington-decs.ps1 -Account commercialcorestdev -WhatIf
    .\upload-washington-decs.ps1 -Account commercialcorestdev
    .\upload-washington-decs.ps1 -Account commercialcorestdev -Template DA0193-1224
#>
[CmdletBinding()]
param(
    # The environment's storage account (BlobStorage:StorageAccountUri), e.g. commercialcorestdev.
    [Parameter(Mandatory = $true)][string]$Account,
    # Only these templates (folder names, e.g. DA0193-1224). Default: every bundle in this folder.
    [string[]]$Template,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'
$container = 'custom-document-templates'
$source = Join-Path $PSScriptRoot $container

if (-not (Get-Command az -ErrorAction SilentlyContinue)) { throw 'The Azure CLI (az) is not installed.' }

function Invoke-Az {
    # --only-show-errors keeps CLI warnings (e.g. "a newer version is available") out of the values read below.
    $output = & az @args --only-show-errors 2>&1
    if ($LASTEXITCODE -ne 0) { throw "az $($args -join ' ') failed: $output" }
    return $output
}

$versions = @(Get-ChildItem $source -Directory | Where-Object { -not $Template -or $Template -contains $_.Name } | ForEach-Object {
    $name = $_.Name
    Get-ChildItem $_.FullName -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } | ForEach-Object {
        [pscustomobject]@{ Template = $name; Version = $_.Name; Folder = $_.FullName }
    }
})
if ($versions.Count -eq 0) { throw "No bundles to upload under $source." }
foreach ($v in $versions) {
    foreach ($file in 'template.liquid', 'print.css', 'manifest.json') {
        if (-not (Test-Path (Join-Path $v.Folder $file))) { throw "$($v.Template) $($v.Version) has no $file." }
    }
}

$brand = Invoke-Az storage blob exists --account-name $Account --container-name custom-document-assets --name brand/moe-document.css --auth-mode login --query exists -o tsv
if ($brand -ne 'true') {
    Write-Warning "custom-document-assets/brand/ isn't seeded in $Account. These templates need it: see CUSTOM_DOCUMENT_ASSETS.md, 'Seeding an environment'."
    if (-not $WhatIf) { throw 'Seed the brand asset first.' }
}

$containerExists = (Invoke-Az storage container exists --account-name $Account --name $container --auth-mode login --query exists -o tsv) -eq 'true'
if (-not $containerExists) {
    if ($WhatIf) { Write-Host "Would create container $container." }
    else { Invoke-Az storage container create --account-name $Account --name $container --auth-mode login | Out-Null }
}

foreach ($v in $versions) {
    $prefix = "$($v.Template)/$($v.Version)/"
    $existing = if ($containerExists) {
        # names, counted here: a JMESPath function like length(@) has parentheses, which az.cmd (a batch file) can't pass on
        @(Invoke-Az storage blob list --account-name $Account --container-name $container --prefix $prefix --auth-mode login --query '[].name' -o tsv |
            Where-Object { $_ }).Count
    } else { 0 }
    if ($existing -gt 0) {
        Write-Host "SKIP   $prefix is already in $Account ($existing files). Published versions never change: publish a new version instead."
        continue
    }
    if ($WhatIf) {
        Write-Host "UPLOAD $prefix (what if: nothing uploaded)"
        continue
    }
    Invoke-Az storage blob upload-batch --account-name $Account --destination $container --destination-path ($prefix.TrimEnd('/')) --source $v.Folder --auth-mode login | Out-Null
    Write-Host "DONE   $prefix uploaded to $Account/$container."
}
