# rFChallenge99-02 — League Launcher, Integrity Gate & Server Companion

A user-mode hardened league launcher, manifest signer, dedicated server supervisor, and anti-bypass companion API for **rFactor 1 v1.255** running the **F1 Challenge 1999–2002** mod and **RFE Plugin Series v1.2**.

---

## 1. Architecture Overview

The solution (`Rf1Launcher.sln`) is built on **.NET 8.0** and organized into five projects:

| Project | Target | Purpose |
| :--- | :--- | :--- |
| `src/Rf1Launcher.Core` | `net8.0` | Shared cryptography (`Ed25519`), PE/LAA inspection, protected vault, manifest builder/verifier, zero-TOCTOU `IntegritySessionLease`, WOW64 `Win32ModuleEnumerator`, `RuntimeIntegrityMonitor`, `SessionAuditor`, `RfactorConfigManager`, `DedicatedServerSupervisor`, `HudOverlaySupervisor`, and `CompanionClient`. |
| `src/Rf1Launcher.UI` | `net8.0-windows` (WPF) | Classic rFactor-inspired dark MVVM desktop launcher (`Home`, `Multiplayer`, `Dedicated Server`, `Integrity & Content`, `Settings`, `Admin Manifest Tool`) with Turkish-default bilingual UI (TR/EN flag selector) and managed in-game HUD controls. |
| `src/Rf1Launcher.AdminCli` | `net8.0` | Offline league admin CLI for Ed25519 key generation, manifest building/signing, integrity verification, and PE LAA inspection. |
| `src/Rf1Launcher.CompanionApi` | `net8.0` (ASP.NET Core) | Server-side anti-bypass companion service (`/api/v1/status`, `/api/v1/challenge`, `/api/v1/join-ticket`, `/api/v1/heartbeat`) with rotating join-password sync. |
| `tests/Rf1Launcher.Tests` | `net8.0` (xUnit) | Automated unit and integration tests using isolated temporary mock game directories and `WebApplicationFactory<Program>`. |

### Security Layers (User-Mode Hardened)
1. **Ed25519 Detached Manifest Signing:** `manifest.sig` signs the exact raw UTF-8 bytes of `manifest.json` using pure-managed RFC 8032 `BouncyCastle.Cryptography` (`Ed25519Signer`). `LauncherTrustStore` embeds only the 32-byte public key.
2. **Strict Root DLL & Plugin Allowlists:** Permits hash-verified baseline DXVK/runtime DLLs (`d3d8.dll`, `d3d9.dll`, `dxgi.dll`, `binkw32.dll`, `dsetup.dll`, `libmysql.dll`, `mss32.dll`) and approved `Plugins/` / `ReplayFridge/Plugins/` files while blocking rogue proxy DLLs (`dinput8.dll`, modified `d3d9.dll`, etc.) and any `.dll`/`.asi`/`.flt`/`.exe`/`.ini`/`.wet` placed inside `Plugins/RFE/Log/`. Benign `.txt`/`.log` files under `Plugins/RFE/Log/` are permitted.
3. **Zero-TOCTOU Single-Pass Lock Lease (`IntegritySessionLease`):** Opens each tracked file once with `FileAccess.Read` and `FileShare.Read`, computes SHA-256 directly from that open `FileStream`, and holds the handles open until `rFactor.exe` exits. If any check fails mid-scan, all acquired handles are immediately disposed.
4. **WOW64-Aware Runtime Module Monitor:** Uses `CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid)` so the x64 launcher enumerates 32-bit modules loaded inside 32-bit `rFactor.exe`, flagging unexpected injected DLLs outside the verified game directory and `%SystemRoot%\System32|SysWOW64|WinSxS|System32\DriverStore`.
5. **User Settings Isolation & Replay Stewarding:** `UserData/<Player>/` and `Config.ini` are never locked or overwritten by the integrity gate. After exit, `SessionAuditor` hashes newly created/modified `ReplayFridge/Replays/*.Vcr` files and writes redacted JSON audit logs to `AuditLogs/`.

---

## 2. 1st-Copy Backup Preservation vs. 2nd-Copy Runtime Setup

To ensure the curated original installation is never altered by runtime locks, config updates, or testing, the workspace enforces **2-copy isolation**:

| Copy | Path | Role | Mutability |
| :--- | :--- | :--- | :--- |
| **1st Copy (Golden Backup)** | `rFactor\` | Original mod + RFE v1.2 installation | **Strictly Read-Only** — never launched, locked, or edited |
| **2nd Copy (Active Runtime)** | `rFChallenge99-02_v2\rFactor\` | Active game copy used by launcher, dedicated server, and signing | Managed runtime copy |
| **Protected Baseline Vault** | `rFChallenge99-02_v2\vault\baseline\` | Reference copies of `rFactor.exe` and `rFactor Dedicated.exe` + `vault-metadata.json` | Offline restore & PE/hash reference |

- Both `rFactor/` and `rFChallenge99-02_v2/` are gitignored in `.gitignore`.
- The 2nd copy excludes third-party installer/uninstaller executables (`*Trackpack*.exe`, `RFE Plugin Series 1.2.exe`, `Uninstall*.exe`) and stale `*.log` / `*.dxvk-cache` files.

---

## 3. Ed25519 Key Generation & Secret Hygiene

**Never commit private keys to the repository.** `.gitignore` explicitly excludes `*.key`, `*.pem`, `*.priv*`, `*private*.json`, and `admin-keys/`.

1. **Generate an offline league keypair** (store the private key outside the repo or in `admin-keys/`):
   ```powershell
   dotnet run --project src\Rf1Launcher.AdminCli -- keygen --out admin-keys\league-admin.private.json --pub-out admin-keys\league-admin.pub.txt
   ```
2. **Pin the public key** in `src/Rf1Launcher.Core/Crypto/LauncherTrustStore.cs` (`EmbeddedLeaguePublicKeyBase64`) before compiling release builds for drivers.
3. **Build & sign the manifest** against the 2nd copy:
   ```powershell
   dotnet run --project src\Rf1Launcher.AdminCli -- build-manifest --game-dir rFChallenge99-02_v2\rFactor --key admin-keys\league-admin.private.json --mod F1_Challenge_1999_2002_v2 --enroll-vault rFChallenge99-02_v2\vault
   ```
4. **Verify a game directory**:
   ```powershell
   dotnet run --project src\Rf1Launcher.AdminCli -- verify --game-dir rFChallenge99-02_v2\rFactor --vault-dir rFChallenge99-02_v2\vault
   ```

---

## 4. Baseline Vault & 4GB Patch / Large Address Aware (LAA) Setup

rFactor 1 (`rFactor.exe`) is a 32-bit x86 binary (`Machine = 0x014C`). By default, `IMAGE_FILE_LARGE_ADDRESS_AWARE` (`0x0020`) is unset, limiting virtual memory to 2 GB.

- The launcher **never** redistributes or silently patches `rFactor.exe`.
- Admins can inspect PE headers and optionally create an LAA copy for testing or league-approved distribution:
  ```powershell
  dotnet run --project src\Rf1Launcher.AdminCli -- inspect-exe --exe rFChallenge99-02_v2\rFactor\rFactor.exe --make-laa-copy rFChallenge99-02_v2\rFactor\rFactor.laa.exe
  ```
- If a league approves an LAA-patched `rFactor.exe`, its exact SHA-256 must be enrolled in `vault/` and signed in `manifest.json` with `AllowLargeAddressAware = true`. Otherwise, `IntegrityGateService` rejects unapproved LAA modifications.

---

## 5. Direct IP & Companion-Protected Hosting

### Direct IP Mode
Drivers can connect directly via `IP:Port` (with an optional static password) from the **Multiplayer** tab or Quick-Connect header. The launcher runs the Pre-Launch Integrity Gate, acquires `IntegritySessionLease`, and spawns `rFactor.exe +profile "<Player>" +connect <ip>:<port> +password "<pwd>"` (redacting `+password` from all UI displays and `AuditLogs/`).

### Companion-Protected Mode (`Rf1Launcher.CompanionApi`)
To prevent drivers from bypassing the launcher via Direct IP:
1. Host `Rf1Launcher.CompanionApi` alongside `rFactor Dedicated.exe` (configured via `appsettings.json` or environment variables: `GameDir`, `VaultDir`, `GameHost`, `GamePort`, `ServerProfile`, `RotatePasswordMinutes`, `TrustedPublicKeyBase64`).
2. `RotatingPasswordService` rotates the server's join password and updates `UserData\<ServerProfile>\Multiplayer.ini` via `RfactorConfigManager`.
3. Client handshake flow:
   - `GET /api/v1/status` — returns server endpoint and expected `ManifestSha256`.
   - `POST /api/v1/challenge` — issues a single-use, short-lived nonce.
   - `POST /api/v1/join-ticket` — validates the unused nonce and matching `ManifestSha256`, returning an ephemeral `JoinPassword` and `TicketId`.
   - `POST /api/v1/heartbeat` — periodically attests `LeaseActive` and `Wow64Clean`; revokes the ticket if tampering is reported.

---

## 6. Dedicated Server Administration

The **Dedicated Server** tab and `DedicatedServerSupervisor` / `RfactorConfigManager` manage `rFactor Dedicated.exe` non-destructively:
- **Mod & Track Discovery:** Scans `rFm/*.rfm` and `GameData/Locations/**/*.gdb`.
- **Non-Destructive Config Updates:** Preserves existing comments and unrelated settings in:
  - `Config.ini` (`[COMPONENTS]` unquoted `LanguagesFile`, `WindowedMode`)
  - `UserData\<Profile>\Multiplayer.ini` (`Port Start`, `Query Port Start`, `Join Password`, `Max MP Players`, `Practice 1 Time`, `Qualifying Time`)
  - `UserData\<Profile>\<Profile>.plr` (`Game Description`, `Record Replays`, `MULTI Failure Rate`, `MULTI Tire Wear Multiplier`, `MULTI Fuel Consumption Multiplier`, `MULTI Race Laps`)
  - `UserData\<Profile>\Dedicated<Mod>.ini` (`[SETTINGS] MaxClients`, `[TRACKS]`)
- **Lifecycle:** Launches `rFactor Dedicated.exe +profile "<Profile>" +maxplayers <N> +oneclick`, monitors PID/uptime/port reachability, and supports one-click manifest re-signing.

---

## 7. Localization (TR / EN) & In-Game HUD Integration

### Turkish / English UI & In-Game Translation
- **Default Turkish Startup & Flag Selector:** The desktop launcher starts in **Turkish (`tr`)** by default and provides a top-center **Turkish / English flag selector** to switch the entire launcher interface live between Turkish and English.
- **In-Game `Turkish.dic` Option:** Enabling the in-game Turkish translation toggle updates `Config.ini` under `[COMPONENTS]` with unquoted `LanguagesFile=Turkish.dic` before launch (falling back to `English-USA.dic` when disabled).

### Managed Oyun İçi Paneller (HUD)
- **Bundled Package Discovery:** `HudOverlaySupervisor` automatically discovers `rFChallenge99-02_v2\hud\` (with embedded `_python\pythonw.exe` and `Oyun Ici Paneller.pyw`), starts the overlay attached to the launched `rFactor.exe` PID (`--managed --parent-pid <pid> --game-dir <dir>`), and shuts it down cleanly via `Local\RFactorOverlaysQuit` on exit.
- **Signed Telemetry Plugins:** Verifies that `rFactorSharedMemoryMap.dll` and `RCCPitRecorder.dll` are present in the signed `Plugins\` directory so telemetry HUD panels work under the strict Integrity Gate.
- **Automatic `WindowedMode=1` Handling:** When **Oyun İçi Paneller (HUD)** is enabled, `GameProcessLauncher` sets `WindowedMode=1` under `[COMPONENTS]` in `Config.ini` so borderless/transparent overlay panels render reliably over DirectX 9, and automatically restores the previous `WindowedMode` value after `rFactor.exe` exits.

---

## 8. Windows Defender & Authenticode Signing Considerations

- **Windows Defender / Controlled Folder Access:**
  - Because `IntegritySessionLease` holds open read locks on game assets and `Win32ModuleEnumerator` inspects `rFactor.exe` via `CreateToolhelp32Snapshot`, security software may flag unsigned launcher binaries or block process inspection.
  - Add exclusions for the active runtime folder (`rFChallenge99-02_v2\`) during local development, or ensure the launcher runs with standard user permissions matching `rFactor.exe` (do not run `rFactor.exe` elevated as Administrator if the launcher is non-elevated, or `CreateToolhelp32Snapshot` will fail with `ERROR_ACCESS_DENIED`).
- **Authenticode Code Signing:**
  - For public league distribution, sign `Rf1Launcher.UI.exe`, `Rf1Launcher.AdminCli.exe`, and `Rf1Launcher.CompanionApi.exe` with an Authenticode certificate (EV or organization-validated) to avoid Windows SmartScreen warnings and reduce false-positive AV heuristics.

---

## 9. Building & Running Tests

If using the repository-local `.tools\dotnet` SDK or system `.NET 8.0 SDK`:

```powershell
# Build entire solution
dotnet build Rf1Launcher.sln --no-restore --disable-build-servers -m:1

# Run xUnit test suite
dotnet test tests\Rf1Launcher.Tests\Rf1Launcher.Tests.csproj --no-restore --disable-build-servers -m:1
```
