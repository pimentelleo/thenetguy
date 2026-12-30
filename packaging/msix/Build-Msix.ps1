#Requires -Version 5.1
<#
.SYNOPSIS
    Builds x64 + ARM64 MSIX packages and combines them into an .msixbundle for the Microsoft Store
    (or signs locally for sideload testing on this PC).

.EXAMPLE
    # Build unsigned x64 + arm64 .msixbundle ready for Microsoft Partner Center upload:
    powershell -ExecutionPolicy Bypass -File packaging\msix\Build-Msix.ps1

.EXAMPLE
    # Build and sign locally for sideload testing on this machine:
    powershell -ExecutionPolicy Bypass -File packaging\msix\Build-Msix.ps1 -SignForLocalTest

.EXAMPLE
    # Build, sign, and install locally (x64 only for faster local testing):
    powershell -ExecutionPolicy Bypass -File packaging\msix\Build-Msix.ps1 -Architectures x64 -SignForLocalTest -Install
#>
[CmdletBinding()]
param(
    [string[]]$Architectures = @("x64", "arm64"),
    [string]$Version = "",
    [string]$IdentityFile = "",
    [string]$IdentityName = "",
    [string]$Publisher = "",
    [string]$DisplayName = "",
    [string]$PublisherDisplayName = "",
    [string]$Description = "",
    [string]$OutputDir = "",
    [switch]$SignForLocalTest,
    [switch]$Install
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..\..")).Path
$appCsproj = Join-Path $repoRoot "src\TheNetGuy.App\TheNetGuy.App.csproj"
$manifestTemplate = Join-Path $scriptDir "AppxManifest.template.xml"
$assetsDir = Join-Path $scriptDir "Assets"

if ([string]::IsNullOrWhiteSpace($IdentityFile)) {
    $IdentityFile = Join-Path $scriptDir "store-identity.json"
}
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\msix"
}

if ($Install -and -not $SignForLocalTest) {
    $SignForLocalTest = $true
}

# Load identity metadata
$identity = Get-Content -Path $IdentityFile -Raw -Encoding UTF8 | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($IdentityName)) { $IdentityName = $identity.IdentityName }
if ([string]::IsNullOrWhiteSpace($Publisher)) { $Publisher = $identity.Publisher }
if ([string]::IsNullOrWhiteSpace($DisplayName)) { $DisplayName = $identity.DisplayName }
if ([string]::IsNullOrWhiteSpace($PublisherDisplayName)) { $PublisherDisplayName = $identity.PublisherDisplayName }
if ([string]::IsNullOrWhiteSpace($Description)) { $Description = $identity.Description }

# Resolve version from TheNetGuy.App.csproj if omitted
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$csprojXml = Get-Content -Path $appCsproj -Raw
    $verNodes = $csprojXml.SelectNodes("//PropertyGroup/Version")
    if ($verNodes -and $verNodes.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($verNodes[0].InnerText)) {
        $Version = $verNodes[0].InnerText.Trim()
    }
    else {
        $Version = "1.0.0"
    }
}

$verParts = $Version.TrimStart('v', 'V').Split('.')
while ($verParts.Length -lt 4) { $verParts += "0" }
$threePartVersion = "$($verParts[0]).$($verParts[1]).$($verParts[2])"
$fourPartVersion = "$($verParts[0]).$($verParts[1]).$($verParts[2]).$($verParts[3])"

# Locate latest Windows 10/11 SDK tools
function Find-WinSdkTool {
    param([string]$ToolName)
    $kitsRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
    if (-not (Test-Path $kitsRoot)) {
        throw "Windows SDK not found at $kitsRoot. Install the Windows 10/11 SDK."
    }
    $found = Get-ChildItem -Path $kitsRoot -Directory |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\$ToolName" } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1

    if (-not $found) {
        throw "Required Windows SDK tool '$ToolName' not found under $kitsRoot."
    }
    return $found
}

$makeAppx = Find-WinSdkTool "makeappx.exe"
$makePri = Find-WinSdkTool "makepri.exe"
$signTool = Find-WinSdkTool "signtool.exe"

Write-Host "=== TheNetGuy MSIX Packaging ==="
Write-Host "Version       : $fourPartVersion (app $threePartVersion)"
Write-Host "IdentityName  : $IdentityName"
Write-Host "Publisher     : $Publisher"
Write-Host "Architectures : $($Architectures -join ', ')"
Write-Host "MakeAppx      : $makeAppx"
Write-Host "MakePri       : $makePri"

# Ensure visual assets exist
if (-not (Test-Path (Join-Path $assetsDir "StoreLogo.png"))) {
    Write-Host "Generating MSIX visual assets..."
    & (Join-Path $scriptDir "Generate-Assets.ps1")
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$bundleInputDir = Join-Path $OutputDir "bundle-input"
if (Test-Path $bundleInputDir) { Remove-Item -Recurse -Force $bundleInputDir }
New-Item -ItemType Directory -Force -Path $bundleInputDir | Out-Null

$templateText = Get-Content -Path $manifestTemplate -Raw -Encoding UTF8
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$msixFiles = @()

foreach ($arch in $Architectures) {
    $archLower = $arch.ToLowerInvariant()
    if ($archLower -ne "x64" -and $archLower -ne "arm64") {
        throw "Unsupported architecture '$arch'. Use 'x64' or 'arm64'."
    }

    $rid = "win-$archLower"
    $stageDir = Join-Path $OutputDir "stage-$archLower"
    if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir }
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

    Write-Host "`n--- Publishing $rid (self-contained, multi-file for MSIX) ---"
    & dotnet publish $appCsproj `
        -c Release `
        -r $rid `
        --self-contained true `
        -p:PublishSingleFile=false `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:Version=$threePartVersion `
        -p:IncludeSourceRevisionInInformationalVersion=false `
        -o $stageDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $rid with exit code $LASTEXITCODE."
    }

    # Copy visual assets into stage\Assets
    $stageAssets = Join-Path $stageDir "Assets"
    New-Item -ItemType Directory -Force -Path $stageAssets | Out-Null
    Copy-Item -Path (Join-Path $assetsDir "*.png") -Destination $stageAssets -Force

    # Render AppxManifest.xml
    $manifestContent = $templateText
    $manifestContent = $manifestContent.Replace("{{IDENTITY_NAME}}", [System.Security.SecurityElement]::Escape($IdentityName))
    $manifestContent = $manifestContent.Replace("{{PUBLISHER}}", [System.Security.SecurityElement]::Escape($Publisher))
    $manifestContent = $manifestContent.Replace("{{VERSION}}", $fourPartVersion)
    $manifestContent = $manifestContent.Replace("{{ARCH}}", $archLower)
    $manifestContent = $manifestContent.Replace("{{DISPLAY_NAME}}", [System.Security.SecurityElement]::Escape($DisplayName))
    $manifestContent = $manifestContent.Replace("{{PUBLISHER_DISPLAY_NAME}}", [System.Security.SecurityElement]::Escape($PublisherDisplayName))
    $manifestContent = $manifestContent.Replace("{{DESCRIPTION}}", [System.Security.SecurityElement]::Escape($Description))

    $manifestPath = Join-Path $stageDir "AppxManifest.xml"
    [System.IO.File]::WriteAllText($manifestPath, $manifestContent, $utf8NoBom)

    # Generate single unified resources.pri indexing only \Assets (prevents Partner Center split-PRI errors)
    $priConfigPath = Join-Path $OutputDir "priconfig-$archLower.xml"
    $priOutPath = Join-Path $stageDir "resources.pri"
    Write-Host "--- Generating resources.pri ($archLower) ---"
    & $makePri createconfig /cf $priConfigPath /dq pt-BR_en-US /pv 10.0.0 /o
    if ($LASTEXITCODE -ne 0) {
        throw "makepri createconfig failed for $archLower with exit code $LASTEXITCODE."
    }

    [xml]$priXml = Get-Content -Path $priConfigPath -Raw -Encoding UTF8
    $pkgNode = $priXml.SelectSingleNode("/resources/packaging")
    if ($pkgNode) {
        [void]$pkgNode.ParentNode.RemoveChild($pkgNode)
    }
    $idxNode = $priXml.SelectSingleNode("/resources/index")
    if ($idxNode) {
        $idxNode.SetAttribute("startIndexAt", "\Assets")
    }
    $priXml.Save($priConfigPath)

    & $makePri new /pr $stageDir /cf $priConfigPath /mn $manifestPath /of $priOutPath /o
    if ($LASTEXITCODE -ne 0) {
        throw "makepri new failed for $archLower with exit code $LASTEXITCODE."
    }

    # Pack .msix
    $msixPath = Join-Path $bundleInputDir "TheNetGuy_${fourPartVersion}_${archLower}.msix"
    Write-Host "--- Packing $msixPath ---"
    & $makeAppx pack /v /o /d $stageDir /p $msixPath
    if ($LASTEXITCODE -ne 0) {
        throw "makeappx pack failed for $archLower with exit code $LASTEXITCODE."
    }

    $msixFiles += $msixPath
}

# Bundle into .msixbundle
$archSuffix = ($Architectures | ForEach-Object { $_.ToLowerInvariant() }) -join "_"
$bundlePath = Join-Path $OutputDir "TheNetGuy_${fourPartVersion}_${archSuffix}.msixbundle"
Write-Host "`n--- Bundling $bundlePath ---"
& $makeAppx bundle /v /o /bv $fourPartVersion /d $bundleInputDir /p $bundlePath
if ($LASTEXITCODE -ne 0) {
    throw "makeappx bundle failed with exit code $LASTEXITCODE."
}

if ($SignForLocalTest) {
    Write-Host "`n--- Signing for local sideload testing ---"
    $cert = Get-ChildItem -Path Cert:\CurrentUser\My |
        Where-Object { $_.Subject -eq $Publisher -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(1) } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1

    if (-not $cert) {
        Write-Host "Creating local self-signed Code Signing certificate for '$Publisher'..."
        $cert = New-SelfSignedCertificate `
            -Type Custom `
            -Subject $Publisher `
            -KeyUsage DigitalSignature `
            -FriendlyName "TheNetGuy Local MSIX Test" `
            -CertStoreLocation "Cert:\CurrentUser\My" `
            -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
            -NotAfter (Get-Date).AddYears(2)
    }

    $cerPath = Join-Path $OutputDir "TheNetGuy-LocalTest.cer"
    Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null

    foreach ($pkg in ($msixFiles + @($bundlePath))) {
        & $signTool sign /fd SHA256 /sha1 $cert.Thumbprint $pkg
        if ($LASTEXITCODE -ne 0) {
            throw "signtool failed signing $pkg with exit code $LASTEXITCODE."
        }
    }

    Write-Host "Signed with cert thumbprint: $($cert.Thumbprint)"
    Write-Host "Public cert exported to    : $cerPath"

    if ($Install) {
        Write-Host "`n--- Installing signed MSIX bundle locally ---"
        try {
            Import-Certificate -FilePath $cerPath -CertStoreLocation "Cert:\CurrentUser\TrustedPeople" | Out-Null
            Add-AppxPackage -Path $bundlePath -ForceApplicationShutdown
            Write-Host "Installed! Launch 'TheNetGuy' from the Start Menu to test MSIX Store mode."
        }
        catch {
            Write-Warning "Local install requires trusting '$cerPath' in LocalMachine\TrustedPeople (Admin PowerShell):"
            Write-Host "  Import-Certificate -FilePath `"$cerPath`" -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
            Write-Host "  Add-AppxPackage -Path `"$bundlePath`" -ForceApplicationShutdown"
            throw
        }
    }
    else {
        Write-Host "`nTo sideload on this PC, trust the cert once (Admin PowerShell) and install:"
        Write-Host "  Import-Certificate -FilePath `"$cerPath`" -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
        Write-Host "  Add-AppxPackage -Path `"$bundlePath`" -ForceApplicationShutdown"
    }
}

# Write SHA256SUMS.txt
$hash = (Get-FileHash -Path $bundlePath -Algorithm SHA256).Hash.ToLowerInvariant()
$bundleFileName = Split-Path -Leaf $bundlePath
$sumsPath = Join-Path $OutputDir "SHA256SUMS.txt"
"$hash  $bundleFileName" | Out-File -FilePath $sumsPath -Encoding ascii

$bundleSizeMb = [Math]::Round((Get-Item $bundlePath).Length / 1MB, 1)
Write-Host "`nSUCCESS: Created $bundlePath ($bundleSizeMb MB)"
Write-Host "SHA-256: $hash"
