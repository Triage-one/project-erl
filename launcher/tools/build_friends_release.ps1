[CmdletBinding()]
param(
    [string]$Version = "2.1.0.2",
    [string]$OutputDir = "_release",
    [string]$GameDir = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$v2Root = Join-Path $repoRoot "rFChallenge99-02_v2"
$sourceGameDir = if ([string]::IsNullOrWhiteSpace($GameDir)) { Join-Path $v2Root "rFactor" } else { (Resolve-Path $GameDir).Path }
$releaseRoot = Join-Path $repoRoot $OutputDir
$stageRoot = Join-Path $releaseRoot "rFChallenge99-02"
$stageV2 = Join-Path $stageRoot "rFChallenge99-02_v2"
$zipPath = Join-Path $releaseRoot "rFChallenge99-02_Friends_v$Version.zip"

function Invoke-Robocopy {
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination,
        [string[]]$ExcludeDirs = @(),
        [string[]]$ExcludeFiles = @()
    )

    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    $argsList = @($Source, $Destination, "/E", "/NFL", "/NDL", "/NJH", "/NJS", "/NP", "/R:2", "/W:1")
    if ($ExcludeDirs.Count -gt 0) {
        $argsList += "/XD"
        $argsList += $ExcludeDirs
    }
    if ($ExcludeFiles.Count -gt 0) {
        $argsList += "/XF"
        $argsList += $ExcludeFiles
    }

    & robocopy @argsList | Out-Null
    # Robocopy exit codes 0-7 indicate success; >= 8 indicates failure.
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed (exit code $LASTEXITCODE) copying '$Source' -> '$Destination'."
    }
}

Write-Host "=== 1. Cleaning previous staging directory ==="
if (Test-Path $stageRoot) {
    Remove-Item -Path $stageRoot -Recurse -Force
}
if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}
New-Item -ItemType Directory -Path $stageV2 -Force | Out-Null

Write-Host "=== 2. Building AdminCli and publishing self-contained win-x64 Rf1Launcher ==="
$env:DOTNET_CLI_HOME = Join-Path $repoRoot ".tools\dotnet-home"

& dotnet build (Join-Path $repoRoot "src\Rf1Launcher.AdminCli\Rf1Launcher.AdminCli.csproj") --no-restore -c Release --disable-build-servers -m:1
if ($LASTEXITCODE -ne 0) { throw "AdminCli build failed ($LASTEXITCODE)." }

$publishOut = Join-Path $stageRoot "Rf1Launcher"
& dotnet publish (Join-Path $repoRoot "src\Rf1Launcher.UI\Rf1Launcher.UI.csproj") `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false `
    --disable-build-servers -m:1 `
    -o $publishOut
if ($LASTEXITCODE -ne 0) { throw "Self-contained publish of Rf1Launcher.UI failed ($LASTEXITCODE)." }

# Move published single-file executable to root as Rf1Launcher.exe if single-file produced cleanly;
# otherwise keep Rf1Launcher\ folder and create a tiny root launcher .cmd.
$publishedFiles = @(Get-ChildItem -Path $publishOut -File)
$exeFile = $publishedFiles | Where-Object { $_.Name -ieq "Rf1Launcher.UI.exe" } | Select-Object -First 1
if (-not $exeFile) {
    throw "Expected Rf1Launcher.UI.exe in '$publishOut' but did not find it."
}

if ($publishedFiles.Count -eq 1) {
    Move-Item -Path $exeFile.FullName -Destination (Join-Path $stageRoot "Rf1Launcher.exe")
    Remove-Item -Path $publishOut -Recurse -Force
    $launcherExeForSmoke = Join-Path $stageRoot "Rf1Launcher.exe"
} else {
    $launcherExeForSmoke = $exeFile.FullName
    $rootCmd = "@echo off`r`nstart `"`" `"%~dp0Rf1Launcher\Rf1Launcher.UI.exe`"`r`n"
    [System.IO.File]::WriteAllText((Join-Path $stageRoot "Rf1Launcher.cmd"), $rootCmd, [System.Text.Encoding]::ASCII)
}

Write-Host "=== 3. Staging clean rFactor directory (excluding personal profiles, replays, logs, caches) ==="
$srcGame = $sourceGameDir
$dstGame = Join-Path $stageV2 "rFactor"
Invoke-Robocopy -Source $srcGame -Destination $dstGame `
    -ExcludeDirs @(
        (Join-Path $srcGame "UserData"),
        (Join-Path $srcGame "ReplayFridge\Replays"),
        (Join-Path $srcGame "Plugins\RFE\Log")
    ) `
    -ExcludeFiles @(
        "rFactor.dxvk-cache",
        "*.log",
        "*.Vcr",
        "*.tmp"
    )

# Recreate clean UserData with standard Controller presets only (no personal driver profiles/results/HAT).
$dstUserData = Join-Path $dstGame "UserData"
New-Item -ItemType Directory -Path (Join-Path $dstUserData "LOG") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $dstUserData "ScreenShots") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $dstGame "ReplayFridge\Replays") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $dstGame "Plugins\RFE\Log") -Force | Out-Null
$srcController = Join-Path $srcGame "UserData\Controller"
if (Test-Path $srcController) {
    Invoke-Robocopy -Source $srcController -Destination (Join-Path $dstUserData "Controller")
}

# Reset staged Config.ini to hardware-neutral safe defaults (Turkish.dic + clean GPU detection).
$dstConfigIni = Join-Path $dstGame "Config.ini"
if (Test-Path $dstConfigIni) {
    $cfgLines = Get-Content -Path $dstConfigIni -Encoding Default
    $replacements = @{
        "LanguagesFile" = "Turkish.dic"
        "VideoGUID"     = ""
        "VideoDriver"   = "0"
        "VideoMode"     = "0"
        "VideoRefresh"  = "0"
        "WindowedMode"  = "0"
        "RunBenchmarks" = "1"
        "FSAA"          = "0"
        "VSync"         = "0"
        "WidescreenUI"  = "1"
    }
    $updatedLines = foreach ($line in $cfgLines) {
        $replaced = $false
        foreach ($key in $replacements.Keys) {
            if ($line -match "^\s*$([regex]::Escape($key))\s*=") {
                "$key=$($replacements[$key])"
                $replaced = $true
                break
            }
        }
        if (-not $replaced) { $line }
    }
    [System.IO.File]::WriteAllLines($dstConfigIni, $updatedLines, [System.Text.Encoding]::ASCII)
}

Write-Host "=== 4. Staging clean vault baseline ==="
Invoke-Robocopy -Source (Join-Path $v2Root "vault") -Destination (Join-Path $stageV2 "vault")

# Sanitize developer machine path in staged vault-metadata.json (keep all hashes/PE metadata intact).
$stagedVaultMeta = Join-Path $stageV2 "vault\vault-metadata.json"
if (Test-Path $stagedVaultMeta) {
    $vaultJson = Get-Content -Path $stagedVaultMeta -Raw | ConvertFrom-Json
    $vaultJson.sourceGameDir = "rFChallenge99-02_v2\rFactor"
    $sanitizedJson = $vaultJson | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText($stagedVaultMeta, $sanitizedJson, (New-Object System.Text.UTF8Encoding($false)))
}

Write-Host "=== 5. Staging clean HUD bundle (no personal layout, PB cache, or runtime logs) ==="
$srcHud = Join-Path $v2Root "hud"
$dstHud = Join-Path $stageV2 "hud"
Invoke-Robocopy -Source $srcHud -Destination $dstHud `
    -ExcludeDirs @("runtime", "__pycache__", "backups") `
    -ExcludeFiles @("hud_layout.json", "game.json", "*.pyc", "*.log", "*.tmp")
New-Item -ItemType Directory -Path (Join-Path $dstHud "runtime") -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $dstHud "profiles") -Force | Out-Null

Write-Host "=== 6. Writing BENI_OKU.txt (TR + EN quick start) ==="
$readmeText = @"
============================================================
  rFChallenge 1999-2002 - Arkadas Paketi (v$Version)
============================================================

[TR - HIZLI BASLANGIC]
1. Bu klasoru istediginiz bir yere cikarin (ornek: C:\Games\rFChallenge99-02).
2. Rf1Launcher.exe dosyasini calistirin (.NET veya Python kurmaniza gerek yoktur).
3. Ilk acilista Ayarlar sekmesinden "rF Config.exe Calistir" butonuna basip ekran cozunurlugunuzu secin.
   (HUD acikken oyun otomatik kenarsiz tam ekran calisir.)
4. Ayarlar sekmesindeki "Surucu Profili Olusturucu" ile 6 hazir grafik profilinden (Alperen KISI Varsayilanlari dahil)
   biriyle hemen kendi surucu profilinizi olusturabilir veya mevcut rFactor .plr / profil klasorunuzu ice aktarabilirsiniz.
5. Sunucuya katilmak icin ustteki Hizli Baglan kutusuna arkadasinizin IP adresini yazin (ornek: 26.x.x.x veya 26.x.x.x:34297) ve KATIL'a basin.

[EN - QUICK START]
1. Extract this folder anywhere (e.g. C:\Games\rFChallenge99-02).
2. Double-click Rf1Launcher.exe (no .NET or Python installation required).
3. On first run, open Settings -> "Launch rF Config.exe" once to pick your display resolution.
   (With HUD enabled, the game automatically runs in borderless fullscreen.)
4. Open Settings -> "Driver Profile Creator & Importer" to instantly create a driver profile with one of 6 presets
   (including Alperen KISI Defaults) or import your existing rFactor .plr file / profile folder.
5. To join a friend's server, enter their IP in Quick-Connect (e.g. 26.x.x.x or 26.x.x.x:34297) and click JOIN.
"@
[System.IO.File]::WriteAllText((Join-Path $stageRoot "BENI_OKU.txt"), $readmeText, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "=== 7. Verification Gate 1: AdminCli signed manifest + vault check ==="
$adminCli = Join-Path $repoRoot "src\Rf1Launcher.AdminCli\bin\Release\net8.0\Rf1Launcher.AdminCli.exe"
& $adminCli verify --game-dir $dstGame --vault-dir (Join-Path $stageV2 "vault")
if ($LASTEXITCODE -ne 0) {
    throw "Staged release failed AdminCli manifest/vault verification (exit code $LASTEXITCODE)!"
}

Write-Host "=== 8. Verification Gate 2: Published Rf1Launcher smoke test ==="
& $launcherExeForSmoke --smoke-test
if ($LASTEXITCODE -ne 0) {
    throw "Published launcher failed --smoke-test (exit code $LASTEXITCODE)!"
}

Write-Host "=== 9. Verification Gate 3: Zero secrets / zero personal data audit ==="
$allStaged = Get-ChildItem -Path $stageRoot -Recurse -Force
$forbiddenPatterns = @(
    "admin-keys",
    "private.json",
    "Alperen KISI",
    ".dxvk-cache",
    ".Vcr",
    "hud_layout.json",
    "delta-reference.json",
    "delta-debug.log",
    "__pycache__"
)
$leaks = @()
foreach ($item in $allStaged) {
    foreach ($pat in $forbiddenPatterns) {
        if ($item.FullName -like "*$pat*") {
            $leaks += $item.FullName
        }
    }
    if (-not $item.PSIsContainer -and $item.Extension -ieq ".log") {
        $leaks += $item.FullName
    }
}
if ($leaks.Count -gt 0) {
    throw "Forbidden/personal files detected in staging directory:`n$($leaks -join "`n")"
}
$cfgCheck = Get-Content -Path $dstConfigIni -Raw
if ($cfgCheck -match "2C6DD74A-1FFB-3AF6-F5BD-BAD1D6BD3747") {
    throw "Personal VideoGUID leaked into staged Config.ini!"
}
if (Test-Path $stagedVaultMeta) {
    $vaultCheck = Get-Content -Path $stagedVaultMeta -Raw
    if ($vaultCheck -match "Programlar|AntiGravity|C:\\\\Users\\\\") {
        throw "Developer machine path leaked into staged vault-metadata.json!"
    }
}
Write-Host "Security/privacy audit passed: 0 private keys, 0 personal files."

Write-Host "=== 9b. Verification Gate 4: Rain/Sky/Wet-Physics asset completeness check ==="
$dstLocations = Join-Path $dstGame "GameData\Locations"
$requiredSharedWetAssets = @(
    "F1C_RAINSPRAY.TGA",
    "F1C_SKIDWET.TGA",
    "RFEWETGROOVE.tga",
    "RFE_RACEGROOVE.TGA",
    "RAINDROP.DDS",
    "RSKY.GMT",
    "RSKY.DDS",
    "SSKY.GMT",
    "SSKY.DDS"
)
foreach ($asset in $requiredSharedWetAssets) {
    $assetPath = Join-Path $dstLocations $asset
    if (-not (Test-Path $assetPath)) {
        throw "Missing required wet/sky shared asset in staged GameData\Locations\: '$asset' (check you are building from the patched rFactor directory!)"
    }
}
$stagedScns = Get-ChildItem -Path $dstLocations -Filter "*.scn" -Recurse -File
$missingCloudRny = @($stagedScns | Where-Object { -not ((Get-Content -Path $_.FullName -Raw) -match "(?i)Instance\s*=\s*CLOUDRNY") })
if ($missingCloudRny.Count -gt 0) {
    throw "Staged release has $($missingCloudRny.Count) .scn file(s) missing CLOUDRNY (e.g. $($missingCloudRny[0].Name)). Wrong/unpatched sourceGameDir?"
}
$stagedTdfs = Get-ChildItem -Path $dstLocations -Filter "*.tdf" -Recurse -File
$unpatchedTdfs = @($stagedTdfs | Where-Object { -not ((Get-Content -Path $_.FullName -Raw) -match "Tex=F1C_RAINSPRAY\.TGA") })
if ($unpatchedTdfs.Count -gt 0) {
    throw "Staged release has $($unpatchedTdfs.Count) .tdf file(s) missing F1C_RAINSPRAY.TGA (e.g. $($unpatchedTdfs[0].Name)). Wrong/unpatched sourceGameDir?"
}
$staged2001Bs = Join-Path $dstGame "ModData\F1_Challenge\Vehicles\Teams\2001\2001_Bridgestone.tbc"
if (-not ((Get-Content -Path $staged2001Bs -Raw) -match "Temperatures=\(88\.0,\s*62\.0\)")) {
    throw "Staged 2001_Bridgestone.tbc does not contain calibrated v2 Temperatures=(88.0, 62.0). Wrong/unpatched sourceGameDir?"
}
Write-Host "Rain/Sky/Wet-Physics completeness gate passed (9/9 shared assets, $($stagedScns.Count) SCNs, $($stagedTdfs.Count) TDFs, calibrated TBCs)."

Write-Host "=== 10. Compressing ZIP archive ==="
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $stageRoot,
    $zipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $true
)

$zipInfo = Get-Item $zipPath
$zipSha = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ""
Write-Host "SUCCESS! Friends Release ZIP built and verified:"
Write-Host ("  File:   {0}" -f $zipInfo.FullName)
Write-Host ("  Size:   {0:N1} MB" -f ($zipInfo.Length / 1MB))
Write-Host ("  SHA256: {0}" -f $zipSha)
