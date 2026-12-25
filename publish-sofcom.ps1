# Builds SOFCOM Radio and its installer: install-build/SOFCOM-Radio-<version>-Installation.exe
param(
    [string]$VersionPrefix = "2.4.1.0" # version of SRS this copy is based on
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

function Assert-Success([string]$step) {
    if ($LastExitCode -ne 0) { Write-Error "$step failed ($LastExitCode)"; exit 1 }
}

foreach ($folder in "install-build", "sofcom-build") {
    if (Test-Path $folder) { Remove-Item $folder -Recurse }
}

# Self-contained: nobody has to install .NET first
dotnet publish "./DCS-SR-Client/DCS-SR-Client.csproj" `
    --configuration Release --runtime win-x64 --self-contained --output "./sofcom-build" `
    "-p:VersionPrefix=$VersionPrefix" -p:IncludeSourceRevisionInInformationalVersion=false `
    -p:PublishReadyToRun=true -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false
Assert-Success "Publish"

# Same clean-up as publish.ps1
Remove-Item "./sofcom-build/*.config" -ErrorAction SilentlyContinue
if (Test-Path "./sofcom-build/runtimes") {
    Move-Item "./sofcom-build/runtimes/win-x64/native/*.dll" "./sofcom-build" -Force -ErrorAction SilentlyContinue
    Remove-Item "./sofcom-build/runtimes" -Recurse
}

# The Visual C++ files the sound libraries need, so the installer can work without administrator rights
$crt = Get-ChildItem "C:\Program Files*\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\x64\Microsoft.VC*.CRT" -Directory |
    Sort-Object FullName | Select-Object -Last 1
if (-not $crt) { Write-Error "Visual C++ redistributable files not found"; exit 1 }
foreach ($dll in "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll") { Copy-Item "$crt\$dll" "./sofcom-build" }

function Find-InnoSetup {
    Get-ChildItem "C:\Program Files*\Inno Setup *\ISCC.exe" -ErrorAction SilentlyContinue | Select-Object -Last 1
}
if (-not (Find-InnoSetup)) {
    choco install innosetup --yes --no-progress
    Assert-Success "Inno Setup installation"
}

$version = [regex]::Match((Get-Content "./DCS-SR-Client/Sofcom/SofcomInfo.cs" -Raw), 'Version = "([\d.]+)"').Groups[1].Value
& (Find-InnoSetup).FullName "/DAppVersion=$version" "./Installer-SOFCOM/sofcom-radio.iss"
Assert-Success "Installer"

$ErrorActionPreference = "Continue"
./essai.ps1
exit 0
