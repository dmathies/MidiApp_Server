param(
	[ValidateSet("Debug", "Release")]
	[string]$Configuration = "Release",
	[string]$OutputPath = ".\Releases"
)

Write-Host "Starting MidiApp deployment packaging..." -ForegroundColor Green
Write-Host "Configuration: $Configuration" -ForegroundColor Cyan
Write-Host "Output Path: $OutputPath" -ForegroundColor Cyan

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrEmpty($scriptDir)) {
	$scriptDir = Get-Location
}

Write-Host "Working directory: $(Get-Location)" -ForegroundColor Cyan

# Verify binaries exist
$serverBin = ".\bin\$Configuration"
$clientBin = ".\Follow_Spot_Controller\bin\$Configuration"

if (!(Test-Path $serverBin)) {
	Write-Host "ERROR: Server binaries not found at $serverBin" -ForegroundColor Red
	Write-Host "Please build the solution in Visual Studio first (Build > Build Solution)" -ForegroundColor Yellow
	exit 1
}

if (!(Test-Path $clientBin)) {
	Write-Host "ERROR: Client binaries not found at $clientBin" -ForegroundColor Red
	Write-Host "Please build the solution in Visual Studio first (Build > Build Solution)" -ForegroundColor Yellow
	exit 1
}

Write-Host "Build binaries found" -ForegroundColor Green

# Setup output directories
Write-Host "Creating output directories..." -ForegroundColor Cyan
$serverDir = Join-Path $OutputPath "MidiApp_Server"
$clientDir = Join-Path $OutputPath "FollowSpotController"

if (Test-Path $OutputPath) {
	Remove-Item -Path $OutputPath -Recurse -Force
}

New-Item -Path $serverDir -ItemType Directory -Force | Out-Null
New-Item -Path $clientDir -ItemType Directory -Force | Out-Null
Write-Host "Output directories created" -ForegroundColor Green

# Copy server
Write-Host "Packaging MidiApp_Server..." -ForegroundColor Cyan
$serverBin = ".\bin\$Configuration"
if (!(Test-Path $serverBin)) {
	Write-Host "ERROR: Server build not found" -ForegroundColor Red
	exit 1
}
Copy-Item "$serverBin\*" -Destination $serverDir -Recurse -Force

if (Test-Path ".\resources.json") {
	Copy-Item ".\resources.json" -Destination $serverDir -Force
}
Write-Host "Server packaged" -ForegroundColor Green

# Copy client
Write-Host "Packaging FollowSpotController..." -ForegroundColor Cyan
$clientBin = ".\Follow_Spot_Controller\bin\$Configuration"
if (!(Test-Path $clientBin)) {
	Write-Host "ERROR: Client build not found" -ForegroundColor Red
	exit 1
}
Copy-Item "$clientBin\*" -Destination $clientDir -Recurse -Force

if (Test-Path ".\Follow_Spot_Controller\Markers.json") {
	Copy-Item ".\Follow_Spot_Controller\Markers.json" -Destination $clientDir -Force
}
else {
	"[]" | Out-File -FilePath "$clientDir\Markers.json" -Encoding UTF8
}
Write-Host "Client packaged" -ForegroundColor Green

# Rename executables
Write-Host "Renaming executables..." -ForegroundColor Cyan
if (Test-Path "$serverDir\MidiApp.exe") {
	Rename-Item -Path "$serverDir\MidiApp.exe" -NewName "MidiApp_Server.exe" -Force
}
if (Test-Path "$clientDir\MidiApp.exe") {
	Rename-Item -Path "$clientDir\MidiApp.exe" -NewName "FollowSpotController.exe" -Force
}
Write-Host "Executables renamed" -ForegroundColor Green

# Create README files
Write-Host "Creating README files..." -ForegroundColor Cyan

$serverReadme = @'
MidiApp Server Setup
====================

Installation:
1. Extract to a folder (e.g., C:\MidiApp_Server\)
2. Edit resources.json with your settings:
   - Network.MAgicQIP (MQ server IP)
   - Network.ArtNet (RX IP, subnet, universe)
   - Lights (fixture definitions)
   - FixtureTypes (custom fixtures)

Running:
1. Double-click MidiApp_Server.exe
2. Server listens on port 11000

Requirements:
- Windows 7+
- .NET Framework 4.7.2+
'@

$serverReadme | Out-File -FilePath "$serverDir\README.txt" -Encoding UTF8

$clientReadme = @'
FollowSpot Controller Setup
===========================

Installation:
1. Extract to a folder (e.g., C:\FollowSpot_Controller\)
2. Note the IP address of MidiApp_Server

Running:
1. Double-click FollowSpotController.exe
2. Enter server IP address
3. Use 3D interface to control lights

Requirements:
- Windows 7+
- .NET Framework 4.7.2+
- Network access to MidiApp_Server
'@

$clientReadme | Out-File -FilePath "$clientDir\README.txt" -Encoding UTF8
Write-Host "README files created" -ForegroundColor Green

# Create ZIPs
Write-Host "Creating distribution packages..." -ForegroundColor Cyan
$serverZip = Join-Path $OutputPath "MidiApp_Server.zip"
$clientZip = Join-Path $OutputPath "FollowSpotController.zip"

Compress-Archive -Path $serverDir -DestinationPath $serverZip -Force
Compress-Archive -Path $clientDir -DestinationPath $clientZip -Force
Write-Host "Packages created" -ForegroundColor Green

# Summary
Write-Host ""
Write-Host "SUCCESS: Deployment complete!" -ForegroundColor Green
Write-Host ""
Write-Host "Output packages:" -ForegroundColor White
Write-Host "  $(Resolve-Path $serverZip)"
Write-Host "  $(Resolve-Path $clientZip)"
Write-Host ""
