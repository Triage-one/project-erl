# rFChallenge99-02 — League Launcher & Integrity Architecture

**Status:** Approved Design Specification  
**Target Game:** rFactor 1 v1.255 (`rFactor.exe` / `rFactor Dedicated.exe`, 32-bit x86 PE `0x014C`) + F1 Challenge 1999–2002 Mod + RFE Plugin Series v1.2  
**Target Platform:** Windows 10/11 (x64 host running WOW64 32-bit `rFactor.exe`), .NET 8.0 (`Rf1Launcher.*`)

---

## 1. Workspace & 2nd Copy Backup Isolation

To guarantee that the original curated mod installation is never corrupted by launcher development, automated tests, or runtime lock/config experiments, the workspace enforces strict **2-copy isolation**:

| Copy | Path | Role | Mutability |
| :--- | :--- | :--- | :--- |
| **1st Copy (Backup)** | `d:\Programlar\AntiGravity\rFChallange99-02\rFactor\` | Canonical golden backup of the mod + RFE v1.2 | **Strictly Read-Only** (never launched, locked, or modified) |
| **2nd Copy (Active)** | `d:\Programlar\AntiGravity\rFChallange99-02\rFChallenge99-02_v2\rFactor\` | Active runtime target for `Rf1Launcher.UI`, `Rf1Launcher.AdminCli`, and integration tests | Managed by launcher/admin workflows |
| **Baseline Vault** | `d:\Programlar\AntiGravity\rFChallange99-02\rFChallenge99-02_v2\vault\baseline\` | Offline reference copies of `rFactor.exe` and `rFactor Dedicated.exe` | Read-only reference for PE/hash verification & restore |

### Provisioning Rules for `rFChallenge99-02_v2\rFactor\`
- **Included directories:** `GameData`, `ModData`, `Plugins`, `ReplayFridge`, `rFm`, `Support`, `UIData`, `UserData`.
- **Included root files:** `rFactor.exe`, `rFactor Dedicated.exe`, `rF Config.exe`, `Config.ini`, `DrmStubKey`, `DRMStub-AM.txt`, `ReadMe.txt`, `ReadMe.chm`, `binkw32.dll`, `d3d8.dll`, `d3d9.dll`, `dsetup.dll`, `dxgi.dll`, `libmysql.dll`, `mss32.dll`.
- **Excluded from 2nd copy:** Third-party installer/uninstaller executables (`*Trackpack*.exe`, `*TrackPack*.exe`, `RFE Plugin Series 1.2.exe`, `Uninstall*.exe`, `*Unistall*.exe`) and stale runtime artifacts (`*.log`, `*.dxvk-cache`).
- **Repository Hygiene (`.gitignore` & `NuGet.config`):** `.tools/`, `bin/`, `obj/`, `.vs/`, `rFactor/`, `rFChallenge99-02_v2/`, `_backup_*/`, `_disabled_plugins/`, `_removed_tracks/`, `*.key`, `*.pem`, `*.priv*`, `*private*.json`, `admin-keys/`, and `AuditLogs/` are excluded from Git. NuGet packages resolve into `.tools/nuget-packages`.

---

## 2. System Architecture Diagram

```mermaid
flowchart TB
    subgraph OfflineAdmin["Offline Admin Environment (Air-Gapped / Admin-Only)"]
        PrivKey["Ed25519 Private Key (admin-keys/, gitignored)"]
        AdminCli["Rf1Launcher.AdminCli"]
        PrivKey --> AdminCli
    end

    subgraph Repo["Workspace & Active Game Copy"]
        Manifest["manifest.json + manifest.sig"]
        Vault["rFChallenge99-02_v2/vault/baseline/"]
        GameCopy["rFChallenge99-02_v2/rFactor/"]
        UserData["UserData/<Player>/ & Config.ini (Unlocked)"]
        Replays["ReplayFridge/Replays/*.Vcr"]
        AuditLogs["AuditLogs/*.json"]
    end

    AdminCli -->|"1. Hash & Sign raw UTF-8 bytes"| Manifest

    subgraph Launcher["Rf1Launcher.UI (x64 .NET 8)"]
        TrustStore["LauncherTrustStore (Embedded Ed25519 PubKey)"]
        Gate["Pre-Launch Integrity Gate"]
        Lease["IntegritySessionLease (Open FileStream Read Locks)"]
        Wow64["WOW64 Module & Process Monitor (TH32CS_SNAPMODULE32)"]
        Redactor["CLI/Log Secret Redactor"]
    end

    subgraph Server["League Server Host"]
        Companion["Rf1Launcher.CompanionApi"]
        DedServer["rFactor Dedicated.exe"]
        Companion <-->|"Rotating Join Password / Session State"| DedServer
    end

    TrustStore -->|"2. Verify manifest.sig"| Gate
    Manifest --> Gate
    Vault -.->|"Baseline PE / Binary Ref"| Gate
    GameCopy -->|"3. Single-pass Read+Share.Read Hash"| Gate
    Gate -->|"4. Hold open handles"| Lease
    Launcher -->|"5. GET /status, POST /challenge, POST /join-ticket"| Companion
    Companion -->|"6. Rotating Join Token"| Redactor
    Redactor -->|"7. Spawn +connect +password (redacted in UI/logs)"| GameProc["rFactor.exe (32-bit WOW64)"]
    Lease -.->|"8. Locks held until exit"| GameProc
    Wow64 -->|"9. Snapshot 32-bit modules + /heartbeat"| GameProc
    Wow64 -->|"10. Periodic Attestation"| Companion
    GameProc -->|"11. Writes replay"| Replays
    Replays -->|"12. Post-session SHA-256"| AuditLogs
```

---

## 3. Threat Model & Security Layers

### 3.1 Threat Model & Trust Boundaries
This architecture is **user-mode hardened** and designed specifically for organized rFactor 1 league racing:
- **In-Scope Threats Mitigated:**
  - Tampering with competitive physics, tyre, engine, track, or mod files (`.hdv`, `.tbc`, `*_engine.ini`, `.rfm`, `.tdf`, `.gdb`, `.scn`, `.aiw`, `.pm`, `.gen`, `.cam`, `.mas`).
  - Dropping or replacing root proxy DLLs (e.g., rogue `d3d9.dll`, `dinput8.dll`, `version.dll`, `winmm.dll`) or unauthorized plugins in `Plugins/` / `ReplayFridge/Plugins/`.
  - **TOCTOU (Time-of-Check to Time-of-Use)** file-swap attacks between hash verification and `rFactor.exe` reading the file.
  - Runtime 32-bit DLL injection into `rFactor.exe` (missed by naive x64 module enumeration unless `TH32CS_SNAPMODULE32` is used).
  - **Direct-IP Bypass** where a driver skips the launcher and joins the dedicated server directly with a static password.
  - Post-race `.Vcr` replay substitution or tampering prior to steward submission.
- **Explicitly Out-of-Scope (User-Mode Boundary):**
  - Kernel-mode (ring-0) rootkits, hypervisor cheats, hardware DMA devices, or external read-only overlays. Mitigating those requires a signed kernel anti-cheat driver, which is outside league-launcher scope.

### 3.2 Ed25519 Detached Signature & Zero-Repo-Secret Trust Store
- **Signing Unit:** `manifest.json` (canonical UTF-8 JSON, no BOM) and `manifest.sig` (detached 64-byte Ed25519 signature, Base64-encoded or raw binary with companion metadata).
- **Cryptographic Primitive:** `BouncyCastle.Cryptography` pure-managed RFC 8032 `Ed25519Signer` (`Org.BouncyCastle.Crypto.Signers.Ed25519Signer` + `Ed25519PublicKeyParameters` / `Ed25519PrivateKeyParameters`). Pure managed C# eliminates OpenSSL/native ABI drift.
- **Exact Bytes Signed:** `Ed25519Signer` signs and verifies the **exact raw UTF-8 byte sequence** of `manifest.json` on disk (`File.ReadAllBytes("manifest.json")`), avoiding JSON re-serialization canonicalization mismatches.
- **Key Custody:**
  - `LauncherTrustStore` embeds only the **32-byte Ed25519 public key** as a compile-time constant in `Rf1Launcher.Core`.
  - **Zero private keys exist in the repository.** League admins generate keys offline via `Rf1Launcher.AdminCli keygen` into an external or gitignored `admin-keys/` directory.

### 3.3 Protected Vault & PE Header / 4GB Patch Inspection
- The baseline executables (`rFactor.exe` and `rFactor Dedicated.exe`) are stored in `rFChallenge99-02_v2\vault\baseline\` for integrity reference and clean restoration.
- **PE Header Inspection (`PeHeaderInspector`):**
  - Reads DOS header `e_lfanew` (`0x3C`), COFF `Machine` (`0x014C` = x86 32-bit), and `Characteristics` (`IMAGE_FILE_LARGE_ADDRESS_AWARE` = `0x0020`).
  - **Observed Baseline State:** Both `rFactor.exe` and `rFactor Dedicated.exe` in the 1st copy have `Machine = 0x014C` and `Characteristics = 0x0103` (`LAA = False`).
  - **Policy:** The launcher never redistributes, patches, or cracks `rFactor.exe` binaries. If a league admin distributes a manifest authorizing a 4GB-patched `rFactor.exe` (`LAA = True`), its distinct SHA-256 is explicitly listed in the signed `manifest.json`; otherwise, only the baseline vault SHA-256 is accepted.

### 3.4 Pre-Launch Integrity Gate (Strict Allowlists & Competitive Assets)
Every file under the active game root is evaluated against a **fail-closed** policy before `rFactor.exe` is spawned:

1. **Core Executables:**
   - `rFactor.exe` must match the signed `manifest.json` SHA-256 (and pass PE `Machine == 0x014C` check).
2. **Strict Root DLL Allowlist:**
   - **Permitted (only if SHA-256 matches manifest):** Baseline DXVK (`d3d8.dll`, `d3d9.dll`, `dxgi.dll`) + `binkw32.dll`, `dsetup.dll`, `libmysql.dll`, `mss32.dll`.
   - **Blocked:** Any modified baseline DLL or any extra proxy/hook DLL in the game root (e.g., rogue `d3d9.dll`, `dinput8.dll`, `dxgi.dll`, `version.dll`, `winmm.dll`, `xinput1_3.dll`, `opengl32.dll`).
3. **Strict `Plugins/` & `ReplayFridge/Plugins/` Allowlist:**
   - **Permitted (hash-verified against manifest):**
     - `Plugins/*.dll`: `NetCommUtilPlugin.dll`, `rFactorTrackIRPlugin.dll`, `RFETire.dll`, `RFETrack.dll`, `RFEWeather.dll` (note: `RaceCastPlugin.dll` is disabled/excluded per `docs/mod_audit_report.md`).
     - `Plugins/Miles/*.flt` & `*.asi`: `mssdolby.flt`, `mssds3d.flt`, `mssdsp.flt`, `msseax.flt`, `mssmp3.asi`, `msssrs.flt`, `mssvoice.asi`.
     - `Plugins/RFE/Config/*.ini`: `RFETire.ini`, `rfetrack.ini`, `rfeweather.ini` (enforces `RFEWeatherMinimumFXSettings = 2`).
     - `Plugins/RFE/Scripts/Weather/*.wet`: `default.wet` and any league-signed track `.wet` scripts.
     - `ReplayFridge/Plugins/*.dll`: `AudioFilter.dll`, `AviExport.dll`, `ImageFilter.dll`, `ImageTransitions.dll`.
   - **Runtime Log Exclusion with Extension Guard (`Plugins/RFE/Log/`):**
     - Benign `.txt` and `.log` files inside `Plugins/RFE/Log/` (e.g., `Plugins/RFE/Log/RFETire/*.txt`) are excluded from manifest hashing so RFE can write session logs.
     - **Hard Block:** Any `.dll`, `.asi`, `.flt`, `.exe`, `.ini`, or `.wet` file found inside `Plugins/RFE/Log/` (or any unlisted file in `Plugins/` or `ReplayFridge/Plugins/`) immediately fails the Integrity Gate.
4. **Competitive Assets (`rFm/`, `GameData/`, `ModData/`):**
   - All competitive extensions are enumerated case-insensitively and hash-verified against `manifest.json` (plus unexpected-file detection for competitive extensions not in the manifest):
     - `.rfm` (`rFm/F1_Challenge.rfm`, etc.)
     - `.hdv`, `.tbc`, `.veh`, `.tdf`, `.gdb`, `.scn`, `.aiw`, `.pm`, `.gen`, `.cam`, `.mas` (covering `.MAS` and `.AIW` uppercase variants)
     - All `.ini` under `GameData/` and `ModData/` (including `*_engine.ini`, `Upgrades.ini`, `Damage.ini`).

### 3.5 Zero-TOCTOU Single-Pass Lock Acquisition (`IntegritySessionLease`)
To eliminate the Time-of-Check to Time-of-Use (TOCTOU) window between hashing a file and `rFactor.exe` loading it:
1. `IntegrityGate` opens each verified file **once** using `new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)` — allowing other readers (`rFactor.exe`) while denying `FileShare.Write` and `FileShare.Delete`.
2. `SHA256.HashData(stream)` (or incremental `IncrementalHash` / `SHA256.Create().ComputeHash(stream)`) computes the digest **directly from that open `FileStream`** without closing and re-opening.
3. Every verified `FileStream` is transferred into `IntegritySessionLease` (`IDisposable`), which holds all handles open for the entire lifetime of `rFactor.exe` and disposes them only after `rFactor.exe` exits.
4. If any file cannot be locked with `FileShare.Read` or fails hash comparison, `IntegritySessionLease.Dispose()` immediately releases all acquired handles and aborts launch.

### 3.6 WOW64-Aware Runtime Module & Process Monitor
Because `Rf1Launcher.UI` runs as a **64-bit (.NET 8 x64)** process while `rFactor.exe` is a **32-bit x86 (WOW64)** process, standard 64-bit module APIs miss 32-bit DLLs loaded into `rFactor.exe`.
- **Snapshot Mechanism:** P/Invoke `CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, (uint)pid)` with `Module32FirstW` / `Module32NextW` (`MODULEENTRY32W`).
- **Module Path Validation:** Every loaded 32-bit module path is normalized (`Path.GetFullPath`) and must match one of:
  1. A manifest-verified game path inside `rFChallenge99-02_v2\rFactor\` (e.g., `rFactor.exe`, allowed root DLLs, allowed `Plugins/*.dll`, `Plugins/Miles/*.flt|*.asi`, `ReplayFridge/Plugins/*.dll`), OR
  2. A trusted Windows OS system directory:
     - `%SystemRoot%\System32\`
     - `%SystemRoot%\SysWOW64\`
     - `%SystemRoot%\WinSxS\`
     - `%SystemRoot%\System32\DriverStore\`
- **Violation Handling:** Any module loaded from outside these paths (e.g., `C:\Users\...\cheat.dll` or an unverified DLL) triggers an immediate violation event, notifies `CompanionApi` (if connected) to invalidate the session, and optionally terminates `rFactor.exe` per league policy.
- **Optional Suspicious Process Check:** Configurable scan of running process names/window titles for known memory editors/debuggers (e.g., Cheat Engine, x64dbg, Process Hacker, ArtMoney) with an allowlist/opt-out flag for league admins to avoid false positives.

### 3.7 Anti-Bypass Server Companion Flow (`Rf1Launcher.CompanionApi`)
To prevent players from bypassing the launcher and joining the league server directly:

```mermaid
sequenceDiagram
    autonumber
    participant UI as Rf1Launcher.UI
    participant Gate as IntegrityGate + Lease
    participant API as Rf1Launcher.CompanionApi
    participant Ded as rFactor Dedicated.exe
    participant Game as rFactor.exe

    UI->>API: GET /api/v1/status
    API-->>UI: 200 OK (manifestSha256, serverIpPort, sessionState)
    UI->>Gate: Verify & Lock all files (IntegritySessionLease)
    Gate-->>UI: Lease acquired + local manifestSha256
    UI->>API: POST /api/v1/challenge (driverName, clientVersion)
    API-->>UI: 200 OK (nonce, expiresUtc) [single-use, 60s TTL]
    UI->>API: POST /api/v1/join-ticket (nonce, manifestSha256, integrityReport)
    API->>API: Verify nonce unused & not expired + manifestSha256 match
    API->>Ded: Sync rotating Join Password (if rotated)
    API-->>UI: 200 OK (ticketId, joinPassword, connectEndpoint)
    UI->>Game: Spawn rFactor.exe +connect ip:port +password "<redacted>"
    loop Every 15s while rFactor.exe running
        UI->>UI: WOW64 Snapshot (TH32CS_SNAPMODULE32)
        UI->>API: POST /api/v1/heartbeat (ticketId, wow64Clean, leaseActive)
        API-->>UI: 200 OK (continue)
    end
    Game-->>UI: Process Exits
    UI->>Gate: Dispose IntegritySessionLease
    UI->>UI: Hash new/modified .Vcr replays -> AuditLogs/
```

- **Secret Redaction:** The rotating `joinPassword` returned by `/api/v1/join-ticket` is held only in memory, passed to `ProcessStartInfo.ArgumentList` (or redacting wrapper), and **never** displayed in UI controls, crash dumps, or `AuditLogs/`.
- **Standalone Direct-IP Mode:** When no Companion API URL is configured (offline practice or non-companion server), the launcher still executes the full Pre-Launch Integrity Gate, holds `IntegritySessionLease`, runs the WOW64 Runtime Monitor, and writes `.Vcr` Audit Logs, launching `rFactor.exe` directly (or with `+connect <ip>:<port>`).

### 3.8 User Settings Isolation & Post-Session `.Vcr` Replay Audit Logs
- **User Settings Isolation:** `UserData\<Player>\` (`*.plr`, `Controller.ini`, `*.cch`, `tempGarage.svm`, `Multiplayer.ini`, `Dedicated*.ini`) and root `Config.ini` are **never locked** by `IntegritySessionLease` and **never overwritten** by the integrity gate. Drivers retain full control over FFB, FOV, graphics, and controller bindings.
- **Post-Session `.Vcr` Stewarding Audit Logs:** Upon `rFactor.exe` exit, the launcher scans `ReplayFridge\Replays\*.Vcr` for files created or modified during the `[SessionStartUtc, SessionEndUtc]` window, computes their SHA-256 digests (alongside any `UserData\LOG\Results\*.xml`), and writes a structured JSON audit record to `AuditLogs\session_<timestamp>.json` containing session ID, driver profile, manifest SHA-256, WOW64 monitor verdict, and `.Vcr` SHA-256 hashes.

---

## 4. JSON Schemas

### 4.1 `manifest.json`
```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "title": "Rf1IntegrityManifest",
  "type": "object",
  "required": ["schemaVersion", "modId", "generatedUtc", "pePolicy", "rootDllAllowlist", "entries"],
  "properties": {
    "schemaVersion": { "type": "integer", "const": 1 },
    "modId": { "type": "string", "example": "F1_Challenge_1999_2002_v2" },
    "generatedUtc": { "type": "string", "format": "date-time" },
    "pePolicy": {
      "type": "object",
      "required": ["requireX86", "allowLargeAddressAware"],
      "properties": {
        "requireX86": { "type": "boolean", "const": true },
        "allowLargeAddressAware": { "type": "boolean" }
      }
    },
    "rootDllAllowlist": {
      "type": "array",
      "items": { "type": "string" },
      "example": ["binkw32.dll", "d3d8.dll", "d3d9.dll", "dsetup.dll", "dxgi.dll", "libmysql.dll", "mss32.dll"]
    },
    "entries": {
      "type": "array",
      "items": {
        "type": "object",
        "required": ["relativePath", "sha256", "sizeBytes", "category"],
        "properties": {
          "relativePath": { "type": "string" },
          "sha256": { "type": "string", "pattern": "^[a-f0-9]{64}$" },
          "sizeBytes": { "type": "integer", "minimum": 0 },
          "category": { "type": "string", "enum": ["Executable", "RootDll", "Plugin", "ReplayPlugin", "RfeConfig", "CompetitiveAsset"] }
        }
      }
    }
  }
}
```
*Note: `manifest.sig` contains the Base64-encoded 64-byte Ed25519 signature over the exact raw UTF-8 bytes of `manifest.json`.*

### 4.2 Companion API Payloads
- **`POST /api/v1/challenge` Response:**
  ```json
  { "nonce": "base64url-32-bytes", "expiresUtc": "2026-12-18T18:05:00Z" }
  ```
- **`POST /api/v1/join-ticket` Request:**
  ```json
  {
    "nonce": "base64url-32-bytes",
    "driverName": "Alperen KISI",
    "manifestSha256": "e3b0c442...",
    "peLargeAddressAware": false,
    "verifiedFileCount": 412,
    "leaseActive": true
  }
  ```
- **`POST /api/v1/join-ticket` Response:**
  ```json
  {
    "ticketId": "uuid-v4",
    "connectEndpoint": "198.51.100.10:34397",
    "joinPassword": "rotating-ephemeral-secret",
    "heartbeatIntervalSeconds": 15,
    "expiresUtc": "2026-12-18T21:00:00Z"
  }
  ```
- **`POST /api/v1/heartbeat` Request:**
  ```json
  {
    "ticketId": "uuid-v4",
    "leaseActive": true,
    "wow64Clean": true,
    "unauthorizedModules": [],
    "suspiciousProcesses": []
  }
  ```

### 4.3 Post-Session Stewarding Audit Log (`AuditLogs/session_<utc>.json`)
```json
{
  "sessionId": "uuid-v4",
  "driverProfile": "Alperen KISI",
  "startedUtc": "2026-12-18T19:00:00Z",
  "endedUtc": "2026-12-18T19:45:12Z",
  "mode": "Companion | DirectIp",
  "manifestSha256": "e3b0c442...",
  "integrityGatePassed": true,
  "wow64MonitorClean": true,
  "violations": [],
  "replays": [
    {
      "relativePath": "ReplayFridge/Replays/Suzuka 1998 1.Vcr",
      "sizeBytes": 204159,
      "sha256": "..."
    }
  ]
}
```

---

## 5. Solution Project Breakdown (`Rf1Launcher.sln`)

| Project | Type | Target | Responsibilities |
| :--- | :--- | :--- | :--- |
| **`Rf1Launcher.Core`** | Class Library | `net8.0-windows` | `LauncherTrustStore` (embedded Ed25519 pubkey), `Ed25519ManifestVerifier` (`BouncyCastle.Cryptography`), `PeHeaderInspector` (`0x014C` / `0x0020` LAA), `PreLaunchIntegrityGate` (allowlists + competitive extensions), `IntegritySessionLease` (zero-TOCTOU `FileStream` locks), `Wow64ModuleMonitor` (`TH32CS_SNAPMODULE32` P/Invoke), `CompanionClient`, `ReplayAuditLogger`. |
| **`Rf1Launcher.UI`** | WPF Desktop App | `net8.0-windows` | User-facing launcher: profile selector (`UserData/<Player>/`), server/Direct-IP/Companion mode UI, integrity status & violation diagnostics, launch orchestration with `+password` redaction, live WOW64 monitor status, post-session `.Vcr` audit summary. |
| **`Rf1Launcher.AdminCli`** | Console App | `net8.0-windows` | Offline league-admin tool: `keygen` (generates Ed25519 keypair outside repo), `build-manifest` (scans `rFChallenge99-02_v2\rFactor`, computes SHA-256s, writes `manifest.json`), `sign-manifest` (signs raw UTF-8 bytes of `manifest.json` -> `manifest.sig`), `verify-manifest`, `inspect-pe`. |
| **`Rf1Launcher.CompanionApi`** | ASP.NET Core Web API | `net8.0` | Server-side anti-bypass companion: `/api/v1/status`, `/api/v1/challenge` (single-use nonce store), `/api/v1/join-ticket` (verifies manifest hash + issues rotating join password), `/api/v1/heartbeat` (tracks active driver attestation & revokes on WOW64 violation). |
| **`Rf1Launcher.Tests`** | xUnit Test Project | `net8.0-windows` | Unit & integration tests: Ed25519 signing/tamper rejection, PE LAA inspection, root DLL & `Plugins/RFE/Log/` extension-guard blocking, zero-TOCTOU lock enforcement (`FileShare.Read` blocking concurrent write), WOW64 monitor path filtering, CompanionApi nonce replay rejection, `.Vcr` audit hashing. |

---

## 6. Verified rFactor 1 CLI & Dedicated Server INI/PLR Mapping

Grounded directly in `rFactor\Config.ini`, `rFactor\UserData\Alperen KISI\Multiplayer.ini`, `Alperen KISI.plr`, and `DedicatedF1_Challenge.ini`:

### 6.1 `rFactor.exe` & `rFactor Dedicated.exe` CLI Options
- `rFactor.exe +connect <ip>:<port> +password "<token>"` — Direct-connects to a multiplayer server with the rotating join password (redacted from UI/logs).
- `rFactor.exe +profile "<PlayerName>"` — Selects the `UserData\<PlayerName>\` profile.
- `rFactor Dedicated.exe +mod "F1_Challenge" +maxplayers 30 +oneclick` — Starts dedicated server using `DedicatedF1_Challenge.ini` and `rFm\F1_Challenge.rfm`.
  - *Note (from `docs/mod_audit_report.md` §7):* `rFm\F1_Challenge.rfm` must retain active `Matchmaker`, `Matchmaker TCP Port = 39001`, `Matchmaker UDP Port = 39002`, and `RaceCast Location` keys to prevent the `0xc0000005` NULL-dereference crash in `NetCommUtil.cpp` at startup.

### 6.2 `UserData\<Profile>\Multiplayer.ini` Keys
- `Join Password="<token>"` (Line 111) — Server join password checked by `rFactor Dedicated.exe`.
- `Admin Password="..."` (Line 91) / `SuperAdminPassword=""` (Line 90) — In-game `/admin` chat commands.
- `Port Start="34397"` (Line 12) / `Query Port Start="34297"` (Line 11) — Default game & query ports.
- `Max MP Players="31"` (Line 80) — Max player cap (overridden by `DedicatedF1_Challenge.ini` `MaxClients=30` or `+maxplayers`).
- `Report Mismatches="3"` (Line 57) / `Mismatch Response="1"` (Line 58) — Server-side physics/GDB/RFM mismatch kick.
- `Enable Autodownloads="0"` (Line 102) — Disabled so clients must use the signed league package.

### 6.3 `UserData\<Profile>\<Profile>.plr` Keys
- `Record Replays="1"` (Line 281) — Ensures `.Vcr` replays are recorded for post-session stewarding.
- `Save All Replay Sessions="0"` (Line 282) — Can be set to `1` by league policy to retain Practice/Qualifying/Race `.Vcr`s separately.
- `Compress Replay="1"` (Line 284) / `Replay Fidelity="4"` (Line 289) — Replay compression & fidelity.

### 6.4 `UserData\<Profile>\DedicatedF1_Challenge.ini` Keys
- `[SETTINGS]` `MaxClients=30` — Overrides `Max MP Players`.
- `[TRACKS]` — Active track rotation list (e.g., `Indianapolis2006`).

---

## 7. Implementation Plan

1. **Phase 1 — Core Cryptography, PE Inspection & Integrity Gate (`Rf1Launcher.Core`):**
   - Implement `LauncherTrustStore`, `Ed25519ManifestVerifier` (`BouncyCastle.Cryptography`), `PeHeaderInspector`, `PreLaunchIntegrityGate`, and `IntegritySessionLease` (zero-TOCTOU single-pass `FileStream` locking).
2. **Phase 2 — Admin CLI & Signed Baseline Manifest (`Rf1Launcher.AdminCli`):**
   - Implement `keygen`, `build-manifest`, `sign-manifest`, `verify-manifest`, and `inspect-pe` against `rFChallenge99-02_v2\rFactor\`.
3. **Phase 3 — WOW64 Runtime Monitor & Replay Auditor (`Rf1Launcher.Core`):**
   - Implement `Wow64ModuleMonitor` (`CreateToolhelp32Snapshot` with `TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32`), suspicious process check, and `ReplayAuditLogger` (`.Vcr` SHA-256).
4. **Phase 4 — Anti-Bypass Companion API (`Rf1Launcher.CompanionApi`):**
   - Implement `/api/v1/status`, `/api/v1/challenge`, `/api/v1/join-ticket`, and `/api/v1/heartbeat` with single-use nonces and rotating join password sync.
5. **Phase 5 — WPF Launcher UI (`Rf1Launcher.UI`) & Automated Test Suite (`Rf1Launcher.Tests`):**
   - Build the WPF launcher supporting Companion + Direct-IP modes, redaction of `+password` in UI/logs, and comprehensive xUnit tests in `Rf1Launcher.Tests`.
