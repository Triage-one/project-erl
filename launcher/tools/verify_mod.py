"""Verification script for the rFactor F1 Challenge 1999-2002 mod."""

from __future__ import annotations

import argparse
import hashlib
import pathlib
import re
import sys
from collections import Counter, defaultdict

DEFAULT_DEV_RFACTOR_ROOT = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\rFactor")
REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent
RFACTOR_ROOT = DEFAULT_DEV_RFACTOR_ROOT if DEFAULT_DEV_RFACTOR_ROOT.is_dir() else (REPO_ROOT / "rFChallenge99-02_v2" / "rFactor")
BACKUP_ROOT = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_20261215_0043")
SKIP_BACKUPS = False

VEHICLES_DIR = RFACTOR_ROOT / "ModData" / "F1_Challenge" / "Vehicles"
TEAMS_DIR = VEHICLES_DIR / "Teams"
BACKUP_TEAMS_DIR = BACKUP_ROOT / "ModData" / "F1_Challenge" / "Vehicles" / "Teams"

TALENT_DIR = RFACTOR_ROOT / "ModData" / "F1_Challenge" / "Talent"
ACADEMY_DIR = TEAMS_DIR / "Academy" / "Academy_Racer"
BACKUP_WETFIX_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_wetfix_20261215")
BACKUP_THERMAL_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_tyre_thermal_20261215")
BACKUP_20261218_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_20261218")
BACKUP_GEARBOX_OPT_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_gearbox_opt_20261219")
BACKUP_GEARBOX_FINAL_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_gearbox_final_20261219")
BACKUP_20261220_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_20261220")
BACKUP_20261220_B_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_backup_20261220_b")
DISABLED_PLUGINS_DIR = pathlib.Path(r"d:\Programlar\AntiGravity\rFChallange99-02\_disabled_plugins")
RFM_PATH = RFACTOR_ROOT / "rFm" / "F1_Challenge.rfm"
LOCATIONS_DIR = RFACTOR_ROOT / "GameData" / "Locations"
BACKUP_LOCATIONS_DIR = BACKUP_ROOT / "GameData" / "Locations"
PLUGINS_DIR = RFACTOR_ROOT / "Plugins"

CURATED_GDB_STEMS = {
    "melbourne2006",
    "sepang2006",
    "interlagos2006",
    "silverstone2006",
    "a1ring2003",
    "indianapolis2006",
    "2001_imola",
    "montecarlo98",
    "2001_barcelona",
    "magnycours98",
    "hungaroring98",
    "2001_spa",
    "suzuka98",
    "2001_montreal",
    "montreal2006",
    "nurburgring2001",
    "nuerburgring2006",
    "hockenheim_rfe",
    "hockenheim2006",
    "monza98",
    "monza2006",
}
EXPECTED_GDB_STEMS = CURATED_GDB_STEMS | {f"{s}_b" for s in CURATED_GDB_STEMS}

YEARS = ("1999", "2000", "2001", "2002")
EXPECTED_VEH_PER_YEAR = 22
REQUIRED_TIRE_BRAND = {
    "1999": "1999_Bridgestone",
    "2000": "2000_Bridgestone",
    "2001": "2001_Michelin",
    "2002": "2002_Michelin",
}
ALLOWED_VEH_CHANGED_KEYS = {"hdvehicle", "headphysics", "upgrades", "sounds"}
PROTECTED_UNCHANGED_FIELDS = ("graphics", "defaultlivery", "cockpit")

SAUBER_2001_SFX_TEAMS = {("1999", "Sauber"), ("2000", "Sauber")}
ROOT_SFX_TEAMS = {
    ("1999", "Stewart"),
    ("2000", "Jaguar"),
    ("2001", "Jaguar"),
    ("2002", "Jaguar"),
    ("2002", "Toyota"),
}


def read_text(path: pathlib.Path) -> str:
    return path.read_text(encoding="cp1252", errors="replace")


def strip_comment(line: str) -> str:
    idx = line.find("//")
    if idx != -1:
        line = line[:idx]
    return line.strip()


def parse_kv_lines(text: str) -> dict[str, list[str]]:
    """Parse key=value pairs (case-insensitive keys), preserving order."""
    result: dict[str, list[str]] = defaultdict(list)
    for raw in text.splitlines():
        clean = strip_comment(raw)
        if not clean or "=" not in clean:
            continue
        k, v = clean.split("=", 1)
        key = k.strip().lower()
        val = v.strip().strip('"').strip()
        result[key].append(val)
    return result


def parse_ini_sections(text: str) -> dict[str, dict[str, str]]:
    """Parse INI-style [SECTION] key=value pairs (case-insensitive)."""
    sections: dict[str, dict[str, str]] = defaultdict(dict)
    current = ""
    for raw in text.splitlines():
        clean = strip_comment(raw)
        if not clean:
            continue
        if clean.startswith("[") and clean.endswith("]"):
            current = clean[1:-1].strip().upper()
            continue
        if "=" in clean:
            k, v = clean.split("=", 1)
            sections[current][k.strip().lower()] = v.strip().strip('"').strip()
    return sections


def resolve_file(name: str, default_ext: str, search_dirs: list[pathlib.Path]) -> pathlib.Path | None:
    """Resolve a filename (with optional default extension) case-insensitively across search_dirs."""
    candidates = [name]
    if default_ext and not name.lower().endswith(default_ext.lower()):
        candidates.append(name + default_ext)

    for d in search_dirs:
        if not d.is_dir():
            continue
        entries = {p.name.lower(): p for p in d.iterdir() if p.is_file()}
        for cand in candidates:
            hit = entries.get(cand.lower())
            if hit is not None:
                return hit
    return None


def check_vehicles_and_physics(errors: list[str], report_lines: list[str]) -> set[pathlib.Path]:
    """Checks (a), (b), (c), and collects referenced engine .ini files for (d)."""
    referenced_engines: set[pathlib.Path] = set()
    shared_tracker: dict[str, Counter[str]] = {
        "graphics": Counter(),
        "sounds": Counter(),
        "defaultlivery": Counter(),
        "cockpit": Counter(),
    }

    vehicles_file_index: dict[str, list[pathlib.Path]] = defaultdict(list)
    for p in VEHICLES_DIR.rglob("*"):
        if p.is_file():
            vehicles_file_index[p.name.lower()].append(p)

    report_lines.append("=== CHECK (a)-(c): Vehicles, HDV, Engine, Tires, Sounds, Backup Diffs ===")

    for year in YEARS:
        year_dir = TEAMS_DIR / year
        backup_year_dir = BACKUP_TEAMS_DIR / year
        vehs = sorted(year_dir.rglob("*.veh"))

        if len(vehs) != EXPECTED_VEH_PER_YEAR:
            errors.append(f"[{year}] Expected {EXPECTED_VEH_PER_YEAR} .veh files, found {len(vehs)}")

        hdv_vals: set[str] = set()
        head_vals: set[str] = set()
        upg_vals: set[str] = set()
        year_drivers: list[str] = []
        year_pitgroups: Counter[str] = Counter()
        year_sfx_hashes: dict[str, list[str]] = defaultdict(list)
        year_bak_sfx_hashes: dict[str, list[str]] = defaultdict(list)
        checked_teams_sfx: set[str] = set()

        for veh in vehs:
            rel = veh.relative_to(TEAMS_DIR)
            team = veh.parent.name
            backup_veh = BACKUP_TEAMS_DIR / rel

            cur_text = read_text(veh)
            kv = parse_kv_lines(cur_text)
            veh_sections = parse_ini_sections(cur_text)
            rfe_compat = veh_sections.get("RFETIRE", {}).get("rfetirecompat", "")
            if rfe_compat != "1":
                errors.append(f"[{rel}] Missing or invalid [RFETire] RFETireCompat=1 (got {rfe_compat!r})")

            hdv = kv.get("hdvehicle", [""])[0]
            head = kv.get("headphysics", [""])[0]
            upg = kv.get("upgrades", [""])[0]

            if not hdv:
                errors.append(f"[{rel}] Missing HDVehicle=")
            if not head:
                errors.append(f"[{rel}] Missing HeadPhysics=")
            if not upg:
                errors.append(f"[{rel}] Missing Upgrades=")

            hdv_vals.add(hdv.lower())
            head_vals.add(head.lower())
            upg_vals.add(upg.lower())

            # Championship completeness per year: Driver, PitGroup, Classes=F1_<year>
            drv = kv.get("driver", [""])[0]
            pg = kv.get("pitgroup", [""])[0]
            cls_tokens = {t.lower() for t in kv.get("classes", [""])[0].split()}
            if not drv:
                errors.append(f"[{rel}] Missing Driver=")
            else:
                year_drivers.append(drv.lower())
            if not pg:
                errors.append(f"[{rel}] Missing PitGroup=")
            else:
                year_pitgroups[pg.lower()] += 1
            if f"f1_{year}" not in cls_tokens:
                errors.append(f"[{rel}] Classes={kv.get('classes', [''])[0]!r} missing 'F1_{year}'")

            for field in ("graphics", "sounds", "defaultlivery", "cockpit"):
                vals = kv.get(field, [])
                if vals:
                    shared_tracker[field][vals[0]] += 1

            # Compare against backup for (b) and (c)
            if SKIP_BACKUPS:
                continue
            if not backup_veh.exists():
                errors.append(f"[{rel}] Missing backup file: {backup_veh}")
                continue

            bak_text = read_text(backup_veh)
            bak_kv = parse_kv_lines(bak_text)

            for field in PROTECTED_UNCHANGED_FIELDS:
                cur_v = kv.get(field, [])
                bak_v = bak_kv.get(field, [])
                if cur_v != bak_v:
                    errors.append(
                        f"[{rel}] Protected field '{field}' changed vs backup: {bak_v!r} -> {cur_v!r}"
                    )

            # Check Sounds= uniqueness, own-folder location, and byte-identity to backup source
            sfx_val = kv.get("sounds", [""])[0]
            expected_sfx = f"{year}_{team}_sounds.sfx"
            if not sfx_val:
                errors.append(f"[{rel}] Missing Sounds=")
            elif sfx_val.lower() != expected_sfx.lower():
                errors.append(f"[{rel}] Sounds={sfx_val!r}, expected {expected_sfx!r}")
            else:
                hits = vehicles_file_index.get(sfx_val.lower(), [])
                if len(hits) != 1:
                    errors.append(
                        f"[{rel}] Sounds={sfx_val!r} appears {len(hits)} times in Vehicles tree (must be 1): {hits}"
                    )
                elif hits[0].parent.resolve() != veh.parent.resolve():
                    errors.append(
                        f"[{rel}] Sounds={sfx_val!r} is at {hits[0]}, not in own folder {veh.parent}"
                    )
                elif team not in checked_teams_sfx:
                    checked_teams_sfx.add(team)
                    if (year, team) in SAUBER_2001_SFX_TEAMS:
                        bak_src = BACKUP_TEAMS_DIR / "2001" / "Sauber" / "f1sounds.sfx"
                    elif (year, team) in ROOT_SFX_TEAMS:
                        bak_src = BACKUP_ROOT / "ModData" / "F1_Challenge" / "Vehicles" / "f1sounds.sfx"
                    else:
                        bak_src = BACKUP_TEAMS_DIR / year / team / "f1sounds.sfx"

                    if not bak_src.exists():
                        errors.append(f"[{rel}] Expected backup source .sfx missing: {bak_src}")
                    else:
                        cur_sfx_lines = read_text(hits[0]).splitlines()
                        bak_sfx_lines = read_text(bak_src).splitlines()
                        remapped_old_wavs = {
                            "hit__bodywork.wav",
                            "hit__wheel.wav",
                            "hit__flex_post.wav",
                            "hit_cone_flexible_post_1.wav",
                            "free_bodywork_hits_vehicle.wav",
                            "free_wheel_tyre_hits_vehicle.wav",
                            "internal_backfire_5.wav",
                            "external_brakedisc.wav",
                            "internal_brakedisc.wav",
                        }
                        if len(cur_sfx_lines) != len(bak_sfx_lines):
                            errors.append(f"[{rel}] {hits[0].name} line count differs from {bak_src}")
                        else:
                            for s_idx, (b_ln, c_ln) in enumerate(zip(bak_sfx_lines, cur_sfx_lines), start=1):
                                if b_ln != c_ln:
                                    if not any(old_w in b_ln.lower() for old_w in remapped_old_wavs):
                                        errors.append(
                                            f"[{rel}] {hits[0].name}:{s_idx} non-remapped line changed vs {bak_src}: {b_ln!r} -> {c_ln!r}"
                                        )
                        cur_hash = hashlib.sha256(hits[0].read_bytes()).hexdigest()
                        bak_hash = hashlib.sha256(bak_src.read_bytes()).hexdigest()
                        year_sfx_hashes[cur_hash].append(team)
                        year_bak_sfx_hashes[bak_hash].append(team)

            # (c) Line-by-line diff check: only allowed keys may change
            cur_lines = cur_text.splitlines()
            bak_lines = bak_text.splitlines()
            if len(cur_lines) != len(bak_lines):
                errors.append(
                    f"[{rel}] Line count changed vs backup ({len(bak_lines)} -> {len(cur_lines)})"
                )
            else:
                allowed_keys = set(ALLOWED_VEH_CHANGED_KEYS)
                if veh.name.lower() == "2001_jordan12.veh":
                    allowed_keys.add("classes")
                    if kv.get("classes", [""])[0] != "F1 F1_2001":
                        errors.append(f"[{rel}] Expected Classes=\"F1 F1_2001\", got {kv.get('classes')!r}")
                diff_count = 0
                for idx, (b_line, c_line) in enumerate(zip(bak_lines, cur_lines), start=1):
                    if b_line != c_line:
                        diff_count += 1
                        clean_c = strip_comment(c_line)
                        clean_b = strip_comment(b_line)
                        key_c = clean_c.split("=", 1)[0].strip().lower() if "=" in clean_c else ""
                        key_b = clean_b.split("=", 1)[0].strip().lower() if "=" in clean_b else ""
                        if key_c not in allowed_keys or key_c != key_b:
                            errors.append(
                                f"[{rel}:{idx}] Disallowed line change vs backup: {b_line!r} -> {c_line!r}"
                            )
                max_diffs = 3 if veh.name.lower() == "2001_jordan12.veh" else 2
                if diff_count > max_diffs:
                    errors.append(f"[{rel}] Expected <= {max_diffs} changed lines vs backup, got {diff_count}")

        if len(hdv_vals) != 1:
            errors.append(f"[{year}] .veh files do not share identical HDVehicle: {sorted(hdv_vals)}")
        if len(head_vals) != 1:
            errors.append(f"[{year}] .veh files do not share identical HeadPhysics: {sorted(head_vals)}")
        if len(upg_vals) != 1:
            errors.append(f"[{year}] .veh files do not share identical Upgrades: {sorted(upg_vals)}")
        if len(set(year_drivers)) != EXPECTED_VEH_PER_YEAR:
            errors.append(f"[{year}] Expected {EXPECTED_VEH_PER_YEAR} unique drivers, found {len(set(year_drivers))}")
        if len(year_pitgroups) != 11 or any(cnt != 2 for cnt in year_pitgroups.values()):
            errors.append(f"[{year}] Expected 11 PitGroups with 2 cars each, got {dict(year_pitgroups)}")

        # Verify no two teams in the same year share .sfx content unless already shared in backup
        bak_groups = {tuple(sorted(ts)) for ts in year_bak_sfx_hashes.values() if len(ts) > 1}
        for h, teams in year_sfx_hashes.items():
            if len(teams) > 1 and tuple(sorted(teams)) not in bak_groups:
                errors.append(
                    f"[{year}] Teams {teams} share identical .sfx content not shared in backup"
                )

        # Resolve the shared HDV and check TireBrand + ENGINE
        hdv_name = next(iter(hdv_vals)) if hdv_vals else ""
        search_dirs = [year_dir, VEHICLES_DIR] + ([vehs[0].parent] if vehs else [])
        hdv_path = resolve_file(hdv_name, ".hdv", search_dirs) if hdv_name else None
        if hdv_path is None:
            errors.append(f"[{year}] Referenced HDVehicle '{hdv_name}' not found in {search_dirs}")
            continue

        hdv_sections = parse_ini_sections(read_text(hdv_path))
        tire_brand = hdv_sections.get("GENERAL", {}).get("tirebrand", "")
        expected_brand = REQUIRED_TIRE_BRAND[year]
        if tire_brand.lower() != expected_brand.lower():
            errors.append(
                f"[{year}] {hdv_path.name} TireBrand={tire_brand!r}, expected {expected_brand!r}"
            )
        else:
            tbc_path = resolve_file(tire_brand, ".tbc", [hdv_path.parent, year_dir, VEHICLES_DIR])
            if tbc_path is None:
                errors.append(f"[{year}] TireBrand '{tire_brand}' .tbc file not found")

        engine_sec = hdv_sections.get("ENGINE", {})
        for eng_key in ("normal", "restrictorplate"):
            eng_name = engine_sec.get(eng_key, "")
            if not eng_name:
                errors.append(f"[{year}] {hdv_path.name} [ENGINE] missing {eng_key}=")
                continue
            eng_path = resolve_file(eng_name, ".ini", [hdv_path.parent, year_dir, VEHICLES_DIR])
            if eng_path is None:
                errors.append(f"[{year}] {hdv_path.name} [ENGINE] {eng_key}={eng_name!r} .ini not found")
            else:
                referenced_engines.add(eng_path)

        report_lines.append(
            f"  {year}: {len(vehs)} .veh OK | HDV={hdv_path.name} | TireBrand={tire_brand} | "
            f"HeadPhysics={next(iter(head_vals), '')} | Upgrades={next(iter(upg_vals), '')}"
        )

    # Report shared vs unique assets for (b)
    report_lines.append("")
    report_lines.append("=== CHECK (b) Shared-by-Design Asset Summary ===")
    for field, counter in shared_tracker.items():
        if not counter:
            report_lines.append(f"  {field}: none present")
            continue
        shared = {k: v for k, v in counter.items() if v > 1}
        unique_count = sum(1 for v in counter.values() if v == 1)
        report_lines.append(
            f"  {field}: {len(counter)} distinct values ({unique_count} unique per-car, "
            f"shared={dict(shared) if shared else 'none'})"
        )

    return referenced_engines


def check_engines(referenced_engines: set[pathlib.Path], errors: list[str], report_lines: list[str]) -> None:
    """Check (d): Referenced engine .ini files have LifetimeVar=0."""
    report_lines.append("")
    report_lines.append("=== CHECK (d): Engine LifetimeVar ===")
    if not referenced_engines:
        errors.append("[engines] No referenced engine .ini files found to check")
        return

    for eng_path in sorted(referenced_engines):
        kv = parse_kv_lines(read_text(eng_path))
        lvar_list = kv.get("lifetimevar", [])
        lavg_list = kv.get("lifetimeavg", [])
        if not lvar_list:
            errors.append(f"[{eng_path.name}] Missing LifetimeVar=")
            continue
        try:
            lvar = float(lvar_list[0])
        except ValueError:
            errors.append(f"[{eng_path.name}] Non-numeric LifetimeVar={lvar_list[0]!r}")
            continue
        if lvar != 0.0:
            errors.append(f"[{eng_path.name}] LifetimeVar={lvar_list[0]!r} (expected 0)")
        else:
            lavg = lavg_list[0] if lavg_list else "?"
            report_lines.append(f"  {eng_path.relative_to(TEAMS_DIR)}: LifetimeVar={lvar_list[0]}, LifetimeAvg={lavg}")


def extract_scene_orders(rfm_text: str) -> list[tuple[str, list[str]]]:
    """Extract all SceneOrder { ... } blocks with their context name."""
    results: list[tuple[str, list[str]]] = []
    lines = rfm_text.splitlines()
    current_season = "Global"
    depth = 0
    i = 0
    while i < len(lines):
        clean = strip_comment(lines[i])
        if depth == 0:
            m_season = re.match(r"^Season\s*=\s*(.+)$", clean, re.I)
            if m_season:
                current_season = f"Season:{m_season.group(1).strip()}"
        if re.match(r"^SceneOrder\b", clean, re.I):
            ctx = current_season
            entries: list[str] = []
            # Advance to '{'
            while i < len(lines) and "{" not in strip_comment(lines[i]):
                i += 1
            depth += strip_comment(lines[i]).count("{") - strip_comment(lines[i]).count("}")
            i += 1
            while i < len(lines):
                c = strip_comment(lines[i])
                if "}" in c:
                    depth += c.count("{") - c.count("}")
                    break
                if c:
                    entries.append(c)
                i += 1
            results.append((ctx, entries))
        else:
            prev_depth = depth
            depth += clean.count("{") - clean.count("}")
            if prev_depth > 0 and depth == 0:
                current_season = "Global"
        i += 1
    return results


def extract_mas_filenames(mas_path: pathlib.Path, cache: dict[pathlib.Path, set[str]]) -> set[str]:
    """Extract lowercase filenames from a rF1 .mas archive header."""
    resolved = mas_path.resolve()
    if resolved in cache:
        return cache[resolved]
    data = resolved.read_bytes()[:131072]
    names = {
        m.decode("ascii", errors="ignore").lower()
        for m in re.findall(rb"([A-Za-z0-9_.\-]+\.(?:tga|dds|bmp|gmt))\x00", data, re.I)
    }
    cache[resolved] = names
    return names


def resolve_relative_or_search(ref: str, base_dir: pathlib.Path, search_dirs: list[pathlib.Path]) -> pathlib.Path | None:
    """Resolve a possibly relative path (e.g. '..\\foo.tdf') or bare filename across search_dirs."""
    ref_norm = ref.replace("\\", "/").strip()
    if not ref_norm:
        return None
    # Try direct relative path from base_dir (case-insensitive)
    direct = base_dir / ref_norm
    if direct.is_file():
        return direct
    if direct.parent.is_dir():
        target_name = direct.name.lower()
        for p in direct.parent.iterdir():
            if p.is_file() and p.name.lower() == target_name:
                return p
    # Fallback: search bare filename in search_dirs
    return resolve_file(pathlib.Path(ref_norm).name, "", search_dirs)


def check_tracks_and_rfm(errors: list[str], report_lines: list[str]) -> None:
    """Check (e): Curated tracks, SceneOrder, Filter Properties, SCN/MAS/AIW/TDF, and track RFE."""
    report_lines.append("")
    report_lines.append("=== CHECK (e): RFM SceneOrder, Curated Tracks, SCN/MAS/AIW/TDF, GDB Filter Properties ===")

    if not RFM_PATH.exists():
        errors.append(f"[rfm] Missing {RFM_PATH}")
        return

    all_gdbs = sorted(LOCATIONS_DIR.rglob("*.gdb"))
    gdb_by_stem: dict[str, list[pathlib.Path]] = defaultdict(list)
    for g in all_gdbs:
        gdb_by_stem[g.stem.lower()].append(g)

    # Check unique basenames and curated set membership (21 Smooth + 21 Bumpy = 42)
    for stem, hits in sorted(gdb_by_stem.items()):
        if len(hits) > 1:
            errors.append(f"[gdb] Duplicate .gdb basename {stem!r}: {[str(h.relative_to(LOCATIONS_DIR)) for h in hits]}")
        if stem not in EXPECTED_GDB_STEMS:
            errors.append(f"[gdb] Uncurated/leftover .gdb remaining: {hits[0].relative_to(LOCATIONS_DIR)}")

    missing_curated = sorted(EXPECTED_GDB_STEMS - set(gdb_by_stem.keys()))
    if missing_curated:
        errors.append(f"[gdb] Missing curated .gdb(s): {missing_curated}")

    scene_orders = extract_scene_orders(read_text(RFM_PATH))
    if not scene_orders:
        errors.append("[rfm] No SceneOrder blocks found in F1_Challenge.rfm")

    referenced_gdbs: set[pathlib.Path] = set()
    for ctx, entries in scene_orders:
        missing = []
        for entry in entries:
            hits = gdb_by_stem.get(entry.lower(), [])
            if not hits:
                missing.append(entry)
                errors.append(f"[rfm {ctx}] SceneOrder entry {entry!r} has no matching .gdb under GameData\\Locations")
            elif len(hits) > 1:
                errors.append(f"[rfm {ctx}] SceneOrder entry {entry!r} resolves to multiple .gdbs: {hits}")
            else:
                referenced_gdbs.update(hits)
        report_lines.append(f"  {ctx}: {len(entries)} entries ({len(missing)} missing)")

    # Check Filter Properties, SCN/MAS/AIW/CAM/TDF, and RFE keys for all remaining GDBs
    dup_failures = 0
    mas_total = 0
    tdf_tex_total = 0
    mas_cache: dict[pathlib.Path, set[str]] = {}
    tdf_info_by_stem: dict[str, tuple[pathlib.Path, float, float]] = {}
    venue_counts: Counter[str] = Counter()

    for g in all_gdbs:
        stem_low = g.stem.lower()
        is_bumpy = stem_low.endswith("_b")
        rel_g = g.relative_to(LOCATIONS_DIR)
        if len(g.stem) > 19:
            errors.append(f"[gdb {rel_g}] .gdb basename length {len(g.stem)} > 19 (rFactor 1 limit): {g.stem!r}")
        # Depth <= 2 means at most 3 path parts: <VenueDir>/<LayoutDir>/<Base>.gdb (2 dirs + file)
        if len(rel_g.parts) > 3:
            errors.append(f"[gdb {rel_g}] Folder depth > 2 ({len(rel_g.parts) - 1} dirs): {rel_g}")

        raw_bytes = g.read_bytes()
        if raw_bytes.startswith(b"\xef\xbb\xbf"):
            errors.append(f"[gdb {rel_g}] Contains UTF-8 BOM")
        non_ascii = [(idx, b) for idx, b in enumerate(raw_bytes) if b >= 128]
        if non_ascii:
            errors.append(f"[gdb {rel_g}] Contains {len(non_ascii)} non-ASCII byte(s) (first at byte {non_ascii[0][0]})")

        txt = read_text(g)
        kv = parse_kv_lines(txt)

        # Top-level block header must match <Base>
        first_header = ""
        for ln in txt.splitlines():
            c = strip_comment(ln)
            if c:
                first_header = c
                break
        if first_header.lower() != stem_low:
            errors.append(f"[gdb {rel_g}] Top-level block header {first_header!r} != {g.stem!r}")

        # VenueName / EventName length & group checks
        venue = kv.get("venuename", [""])[0]
        event = kv.get("eventname", [""])[0]
        if venue not in ("F1 99-02 Smooth", "F1 99-02 Bumpy"):
            errors.append(f"[gdb {rel_g}] Unexpected VenueName={venue!r} (expected 'F1 99-02 Smooth' or 'F1 99-02 Bumpy')")
        else:
            venue_counts[venue] += 1
        if not event:
            errors.append(f"[gdb {rel_g}] Missing EventName")
        elif len(event) > 30:
            errors.append(f"[gdb {rel_g}] EventName too long ({len(event)} > 30): {event!r}")

        # Filter Properties duplicate & required F1_9902 token check
        m = re.search(r"^\s*Filter\s+Properties\s*=\s*(.*)$", txt, re.M | re.I)
        if not m:
            errors.append(f"[gdb {rel_g}] Missing Filter Properties")
        else:
            raw_val = strip_comment(m.group(1))
            tokens = [t for t in re.split(r"[\s,]+", raw_val) if t]
            seen: dict[str, str] = {}
            dups: list[str] = []
            for tok in tokens:
                low = tok.lower()
                if low in seen:
                    dups.append(tok)
                else:
                    seen[low] = tok
            if dups:
                dup_failures += 1
                errors.append(f"[gdb {rel_g}] Duplicate Filter Properties tokens: {dups} (line={raw_val!r})")
            if "f1_9902" not in seen:
                errors.append(f"[gdb {rel_g}] Filter Properties missing 'F1_9902': {raw_val!r}")

        # RFE weather keys in .gdb
        for rfe_key in ("average rain", "average rain intensity", "average day temp"):
            if rfe_key not in kv:
                errors.append(f"[rfe gdb {rel_g}] Missing RFE weather key '{rfe_key}'")

        # Resolve .scn
        scn_ref = kv.get("scenefile", [f"{g.stem}.scn"])[0]
        scn_path = resolve_relative_or_search(scn_ref, g.parent, [g.parent, LOCATIONS_DIR])
        search_dirs: list[pathlib.Path] = [g.parent]
        resolved_mas_paths: list[pathlib.Path] = []
        if scn_path is None:
            errors.append(f"[scn {rel_g}] Missing .scn file {scn_ref!r}")
        else:
            scn_text = read_text(scn_path)
            scn_kv = parse_kv_lines(scn_text)
            for sp in scn_kv.get("searchpath", []):
                sp_clean = sp.replace("\\", "/").strip()
                sp_dir = LOCATIONS_DIR if sp_clean == "." else (LOCATIONS_DIR / sp_clean)
                if not sp_dir.is_dir():
                    errors.append(
                        f"[scn {scn_path.relative_to(LOCATIONS_DIR)}] SearchPath={sp!r} does not exist: {sp_dir}"
                    )
                search_dirs.append(sp_dir)
            if LOCATIONS_DIR not in search_dirs:
                search_dirs.append(LOCATIONS_DIR)

            for mas in scn_kv.get("masfile", []):
                mas_total += 1
                mas_path = resolve_relative_or_search(mas, scn_path.parent, search_dirs)
                if mas_path is None:
                    errors.append(
                        f"[scn {scn_path.relative_to(LOCATIONS_DIR)}] MASFile={mas!r} not found in SearchPath"
                    )
                else:
                    resolved_mas_paths.append(mas_path)
            # Check ClipPlanes far plane in [1000, 10000]
            for cp_val in scn_kv.get("clipplanes", []):
                m_cp = re.match(r"^\(\s*([0-9.+-eE]+)\s*,\s*([0-9.+-eE]+)\s*\)$", cp_val)
                if m_cp:
                    far_cp = float(m_cp.group(2))
                    if far_cp < 1000.0 or far_cp > 10000.0:
                        errors.append(
                            f"[scn {scn_path.relative_to(LOCATIONS_DIR)}] ClipPlanes far={far_cp} outside [1000, 10000]"
                        )

            # Check RFE dynamic rain/snow sky instances (CLOUDRNY / CLOUDSNY) and their GMT + DDS dependencies
            for sky_inst, exp_gmt, exp_dds in (
                ("CLOUDRNY", "rsky.gmt", "rsky.dds"),
                ("CLOUDSNY", "ssky.gmt", "ssky.dds"),
            ):
                m_sky = re.search(rf"Instance\s*=\s*{sky_inst}\s*\{{([^}}]+)\}}", scn_text, re.I)
                if not m_sky:
                    errors.append(
                        f"[scn {scn_path.relative_to(LOCATIONS_DIR)}] Missing Instance={sky_inst} for RFE dynamic rain sky"
                    )
                else:
                    sky_meshes = re.findall(r"MeshFile\s*=\s*([^\s\r\n]+)", m_sky.group(1), re.I)
                    if not sky_meshes:
                        errors.append(
                            f"[scn {scn_path.relative_to(LOCATIONS_DIR)}] Instance={sky_inst} has no MeshFile="
                        )
                    for sm in sky_meshes:
                        if resolve_file(sm, "", search_dirs) is None:
                            errors.append(
                                f"[scn {scn_path.relative_to(LOCATIONS_DIR)}] {sky_inst} MeshFile={sm!r} not found in SearchPath (causes gMotor2 load crash)"
                            )
                    if resolve_file(exp_dds, "", search_dirs) is None:
                        errors.append(
                            f"[scn {scn_path.relative_to(LOCATIONS_DIR)}] {sky_inst} texture {exp_dds!r} not found in SearchPath"
                        )

        # Check .gdb RaceLaps, GarageDepth, Pit speeds, Curcuit typo
        if "racelaps" in kv and len(kv["racelaps"]) > 1:
            errors.append(f"[gdb {rel_g}] Duplicate RaceLaps= keys: {kv['racelaps']}")
        expected_laps = {"hockenheim2006": "67", "suzuka98": "53", "magnycours98": "72"}
        base_stem_no_bumpy = stem_low[:-2] if is_bumpy else stem_low
        if base_stem_no_bumpy in expected_laps:
            got_laps = kv.get("racelaps", [""])[0]
            if got_laps != expected_laps[base_stem_no_bumpy]:
                errors.append(f"[gdb {rel_g}] RaceLaps={got_laps!r}, expected {expected_laps[base_stem_no_bumpy]!r}")
        if "curcuit" in kv.get("trackname", [""])[0].lower():
            errors.append(f"[gdb {rel_g}] 'Curcuit' typo in TrackName={kv['trackname'][0]!r}")
        if "garagedepth" in kv:
            try:
                if float(kv["garagedepth"][0]) < 1.5:
                    errors.append(f"[gdb {rel_g}] GarageDepth={kv['garagedepth'][0]} < 1.5")
            except ValueError:
                errors.append(f"[gdb {rel_g}] Non-numeric GarageDepth={kv['garagedepth'][0]!r}")
        elif base_stem_no_bumpy == "hockenheim2006":
            errors.append(f"[gdb {rel_g}] Missing GarageDepth=")
        if "normalpitkph" in kv and "racepitkph" in kv:
            try:
                npk = float(kv["normalpitkph"][0])
                rpk = float(kv["racepitkph"][0])
                if npk > rpk or npk > 80.0:
                    errors.append(f"[gdb {rel_g}] NormalPitKPH={npk} invalid vs RacePitKPH={rpk}")
            except ValueError:
                pass

        # Resolve .aiw and .cam
        aiw_ref = kv.get("aiwfile", [f"{g.stem}.aiw"])[0]
        if resolve_relative_or_search(aiw_ref, g.parent, search_dirs) is None:
            errors.append(f"[aiw {rel_g}] AIW file {aiw_ref!r} not found")

        cam_ref = kv.get("camfile", [f"{g.stem}.cam"])[0]
        if resolve_relative_or_search(cam_ref, g.parent, search_dirs) is None:
            errors.append(f"[cam {rel_g}] CAM file {cam_ref!r} not found")

        # Resolve .tdf and check RFE spray/wetskid reactions + road BumpAmp <= 0.006 (for Smooth)
        tdf_ref = kv.get("terraindatafile", ["terrain.tdf"])[0]
        tdf_path = resolve_relative_or_search(tdf_ref, g.parent, search_dirs)
        if tdf_path is None:
            errors.append(f"[tdf {rel_g}] TDF file {tdf_ref!r} not found")
        else:
            tdf_text = read_text(tdf_path)
            rel_tdf = tdf_path.relative_to(LOCATIONS_DIR)
            raw_lines_low = [ln.strip().lower() for ln in tdf_text.splitlines()]
            active_lines = [strip_comment(ln).lower() for ln in tdf_text.splitlines()]
            f1c_spray_ini = RFACTOR_ROOT / "F1CSpray.ini"
            f1c_spray_active = (
                f1c_spray_ini.is_file()
                and (RFACTOR_ROOT / "d3d9.dll").is_file()
                and "enabled=1" in read_text(f1c_spray_ini).lower()
            )
            has_spray = any("reaction=spray" in ln for ln in active_lines) or (
                f1c_spray_active and any("f1cspray_off reaction=spray" in ln for ln in raw_lines_low)
            )
            has_wetskid = any("reaction=wetskid" in ln for ln in active_lines)
            if not has_spray:
                errors.append(f"[rfe tdf {rel_tdf}] Missing active Reaction=spray (or F1CSpray.ini + //F1CSPRAY_OFF marker)")
            if not has_wetskid:
                errors.append(f"[rfe tdf {rel_tdf}] Missing active Reaction=wetskid")

            # Verify every active Tex= in .tdf resolves in a MASFile= or SearchPath= directory
            mas_tex_names: set[str] = set()
            for mp in resolved_mas_paths:
                mas_tex_names.update(extract_mas_filenames(mp, mas_cache))
            for ln in active_lines:
                for tex_match in re.findall(r"\btex=([^\s]+)", ln):
                    tdf_tex_total += 1
                    tex_low = tex_match.strip().lower()
                    if tex_low not in mas_tex_names and resolve_file(tex_low, "", search_dirs) is None:
                        errors.append(
                            f"[tdf tex {rel_tdf}] Tex={tex_match!r} not found in MASFile= or SearchPath"
                        )
            if base_stem_no_bumpy == "hockenheim_rfe":
                for h_tex in ("rfewetgroovehockenheim_rfe.tga", "rfeskidwet.tga"):
                    if not (LOCATIONS_DIR / h_tex).is_file() and h_tex not in mas_tex_names:
                        errors.append(f"[hockenheim_rfe] {h_tex} missing from Locations\\ and MASFile=")

            tdf_sections = parse_ini_sections(tdf_text)
            trackvars = tdf_sections.get("TRACKVARS", {})
            if "roadwetgrip" not in trackvars:
                errors.append(f"[tdf {rel_tdf}] Missing RoadWetGrip")
            else:
                try:
                    rwg = float(trackvars["roadwetgrip"])
                    if rwg < 0.68 or rwg > 0.76:
                        errors.append(f"[tdf {rel_tdf}] RoadWetGrip={rwg} outside [0.68, 0.76]")
                except ValueError:
                    errors.append(f"[tdf {rel_tdf}] Non-numeric RoadWetGrip={trackvars['roadwetgrip']!r}")
            if "rumblewetgrip" not in trackvars:
                errors.append(f"[tdf {rel_tdf}] Missing RumbleWetGrip")
            else:
                try:
                    rmb_wg = float(trackvars["rumblewetgrip"])
                    if abs(rmb_wg - 0.52) < 1e-6:
                        errors.append(f"[tdf {rel_tdf}] RumbleWetGrip=0.52 regressed by rain patch (must match pre-rain kerb grip)")
                except ValueError:
                    errors.append(f"[tdf {rel_tdf}] Non-numeric RumbleWetGrip={trackvars['rumblewetgrip']!r}")
            max_road_bump = 0.0
            road_bump_var = 0.0
            if "roadbumpamp" in trackvars:
                try:
                    road_bump_var = float(trackvars["roadbumpamp"])
                    max_road_bump = max(max_road_bump, road_bump_var)
                    bump_limit = 0.007 if stem_low == "interlagos2006" else 0.006
                    if not is_bumpy and road_bump_var > bump_limit:
                        errors.append(f"[tdf {rel_tdf}] Smooth RoadBumpAmp={road_bump_var} > {bump_limit}")
                except ValueError:
                    errors.append(f"[tdf {rel_tdf}] Non-numeric RoadBumpAmp={trackvars['roadbumpamp']!r}")

            in_feedback = False
            for ln in active_lines:
                if ln == "[feedback]":
                    in_feedback = True
                    continue
                if ln.startswith("["):
                    in_feedback = False
                    continue
                if in_feedback and "dry=roaddrygrip" in ln:
                    m_amp = re.search(r"\bbumpamp=([^\s]+)", ln)
                    m_len = re.search(r"\bbumpwavelen=([^\s]+)", ln)
                    if m_amp:
                        raw_amp = m_amp.group(1)
                        if raw_amp in ("rumblebumpamp", "miscbumpamp"):
                            continue
                        val_str = trackvars.get(raw_amp, raw_amp)
                        try:
                            amp_f = float(val_str)
                            max_road_bump = max(max_road_bump, amp_f)
                            bump_limit = 0.013 if stem_low == "interlagos2006" else 0.006
                            if not is_bumpy and amp_f > bump_limit:
                                errors.append(
                                    f"[tdf {rel_tdf}] Smooth Road [FEEDBACK] BumpAmp={amp_f} ({raw_amp}) > {bump_limit}"
                                )
                        except ValueError:
                            errors.append(f"[tdf {rel_tdf}] Invalid Road [FEEDBACK] BumpAmp={raw_amp!r}")
                    if m_len:
                        raw_len = m_len.group(1)
                        len_str = trackvars.get(raw_len, raw_len)
                        try:
                            float(len_str)
                        except ValueError:
                            errors.append(f"[tdf {rel_tdf}] Invalid Road [FEEDBACK] BumpWavelen={raw_len!r}")

            tdf_info_by_stem[stem_low] = (tdf_path.resolve(), road_bump_var, max_road_bump)

    # Verify TDF isolation and Smooth vs Bumpy surface difference
    for base_stem in sorted(CURATED_GDB_STEMS):
        bumpy_stem = f"{base_stem}_b"
        if base_stem not in tdf_info_by_stem or bumpy_stem not in tdf_info_by_stem:
            continue
        s_path, s_var, s_max = tdf_info_by_stem[base_stem]
        b_path, b_var, b_max = tdf_info_by_stem[bumpy_stem]
        if s_path == b_path:
            errors.append(f"[tdf isolation {base_stem}] Smooth and Bumpy resolve to same TDF: {s_path}")
        elif base_stem == "interlagos2006":
            if abs(s_var - 0.5 * b_var) > 1e-6 or abs(s_max - 0.5 * b_max) > 1e-6:
                errors.append(
                    f"[tdf interlagos2006] Smooth not exact 50% of Bumpy "
                    f"(Smooth var={s_var}/max={s_max} vs Bumpy var={b_var}/max={b_max})"
                )
        elif base_stem != "2001_barcelona":
            if b_max <= s_max and b_var <= s_var:
                errors.append(
                    f"[tdf isolation {base_stem}] Bumpy TDF is not bumpier than Smooth "
                    f"(Bumpy max={b_max}/var={b_var} vs Smooth max={s_max}/var={s_var})"
                )

    for v_name in ("F1 99-02 Smooth", "F1 99-02 Bumpy"):
        if venue_counts.get(v_name, 0) != 21:
            errors.append(f"[gdb] Expected 21 layouts in {v_name!r}, found {venue_counts.get(v_name, 0)}")

    # Check preview icons (*mini.tga and *Thmb.tga) across all 42 curated track layouts
    missing_icons = 0
    for g in all_gdbs:
        rel_g = g.relative_to(LOCATIONS_DIR)
        dir_files_low = {p.name.lower() for p in g.parent.iterdir() if p.is_file()}
        has_mini = any(fn.endswith("mini.tga") for fn in dir_files_low)
        has_thmb = any(fn.endswith("thmb.tga") for fn in dir_files_low)
        if not has_mini or not has_thmb:
            missing_icons += 1
            errors.append(f"[icons {rel_g}] Missing preview icon(s): mini={has_mini}, thmb={has_thmb}")

    report_lines.append(
        f"  Curated GDBs: {len(all_gdbs)}/42 (21 Smooth + 21 Bumpy, max stem len={max((len(g.stem) for g in all_gdbs), default=0)}) | "
        f"MASFiles checked: {mas_total} | TDF Tex checked: {tdf_tex_total} | Icons missing: {missing_icons} | Filter Properties duplicates: {dup_failures}"
    )


def check_rfe_plugins(errors: list[str], report_lines: list[str]) -> None:
    """Check (f): RFE Plugin Series DLLs, Config INIs, legacy cleanup, GEN LODs, TBC, RFM rules, Academy."""
    report_lines.append("")
    report_lines.append("=== CHECK (f): RFE, GEN LODs, TBCs, RFM Rules, Academy ===")
    required_files = [
        PLUGINS_DIR / "RFETire.dll",
        PLUGINS_DIR / "RFETrack.dll",
        PLUGINS_DIR / "RFEWeather.dll",
        PLUGINS_DIR / "NetCommUtilPlugin.dll",
        PLUGINS_DIR / "RFE" / "Config" / "RFETire.ini",
        PLUGINS_DIR / "RFE" / "Config" / "rfetrack.ini",
        PLUGINS_DIR / "RFE" / "Config" / "rfeweather.ini",
    ]
    if not SKIP_BACKUPS:
        required_files.append(DISABLED_PLUGINS_DIR / "RaceCastPlugin.dll")
    missing = [f for f in required_files if not f.is_file()]
    for f in missing:
        errors.append(f"[rfe] Missing required file: {f}")
    if (PLUGINS_DIR / "RaceCastPlugin.dll").exists():
        errors.append("[rfe] RaceCastPlugin.dll still present in Plugins\\")

    rfe_weather_kv = parse_kv_lines(read_text(PLUGINS_DIR / "RFE" / "Config" / "rfeweather.ini"))
    if rfe_weather_kv.get("rfeweatherminimumversion", [""])[0] != "0":
        errors.append(
            f"[rfe] RFEWeatherMinimumVersion={rfe_weather_kv.get('rfeweatherminimumversion')} (expected '0' to prevent RFEWeather version auto-DQ kicks)"
        )
    if rfe_weather_kv.get("rfeweatherminimumfxsettings", [""])[0] != "0":
        errors.append(
            f"[rfe] RFEWeatherMinimumFXSettings={rfe_weather_kv.get('rfeweatherminimumfxsettings')} (expected '0' to prevent random RFE visual-setting kicks)"
        )
    if rfe_weather_kv.get("rfeweatherminimumshadowsettings", [""])[0] != "0":
        errors.append(
            f"[rfe] RFEWeatherMinimumShadowSettings={rfe_weather_kv.get('rfeweatherminimumshadowsettings')} (expected '0' to prevent random RFE visual-setting kicks)"
        )
    if rfe_weather_kv.get("broadcastport", [""])[0] != "1975":
        errors.append(
            f"[rfe] BroadcastPort={rfe_weather_kv.get('broadcastport')} (expected '1975' for RFE/F1CSpray UDP sync)"
        )
    for w_mode in ("quick weather", "multi weather", "pract weather", "gprix weather", "champ weather"):
        if rfe_weather_kv.get(w_mode, [""])[0] != "0":
            errors.append(f"[rfe] {w_mode}={rfe_weather_kv.get(w_mode)} (expected '0' Sunny)")

    rfe_tire_kv = parse_kv_lines(read_text(PLUGINS_DIR / "RFE" / "Config" / "RFETire.ini"))
    if rfe_tire_kv.get("rfetireminimumversion", [""])[0] != "0":
        errors.append(
            f"[rfe] RFETireMinimumVersion={rfe_tire_kv.get('rfetireminimumversion')} (expected '0' to prevent RFETire version auto-DQ kicks)"
        )

    # Check _backup_tyre_thermal_20261215 backup files exist
    if not SKIP_BACKUPS:
        thermal_backup_files = [
            BACKUP_THERMAL_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / "Generic_F1.gen",
            BACKUP_THERMAL_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / "Unique_Logo_Suspension.gen",
            BACKUP_THERMAL_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / "1999" / "1999_Bridgestone.tbc",
            BACKUP_THERMAL_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / "2000" / "2000_Bridgestone.tbc",
            BACKUP_THERMAL_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / "2001" / "2001_Michelin.tbc",
            BACKUP_THERMAL_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / "2002" / "2002_Michelin.tbc",
        ]
        for bf in thermal_backup_files:
            if not bf.is_file():
                errors.append(f"[backup] Missing thermal/gen backup file: {bf}")

    # Check Generic_F1.gen & Unique_Logo_Suspension.gen RFETire 5-slot LODs (t*a, t*a, t*aI, t*aW, t*aM)
    rfe_tires_mas = TEAMS_DIR / "RFE_Tires.mas"
    rfe_mas_entries = extract_mas_filenames(rfe_tires_mas, {}) if rfe_tires_mas.is_file() else set()
    if not rfe_mas_entries:
        errors.append(f"[mas] Missing or empty {rfe_tires_mas}")

    for gen_name in ("Generic_F1.gen", "Unique_Logo_Suspension.gen"):
        gen_path = TEAMS_DIR / gen_name
        gen_txt = read_text(gen_path)
        for wheel_prefix in ("tlfa", "trfa", "tlra", "trra"):
            if re.search(rf"<1>{wheel_prefix}\.GMT.*LODIn=\(0\.00\)", gen_txt, re.I):
                errors.append(f"[gen {gen_name}] Overlapping LODIn=(0.00) on <1>{wheel_prefix}.GMT")
            slots = re.findall(
                rf"MeshFile=<1>({wheel_prefix}[IWM]?\.GMT)\b.*LODIn=\(800\.00\)", gen_txt, re.I
            )
            expected_slots = [
                f"{wheel_prefix}.GMT",
                f"{wheel_prefix}.GMT",
                f"{wheel_prefix}I.GMT",
                f"{wheel_prefix}W.GMT",
                f"{wheel_prefix}M.GMT",
            ]
            if [s.lower() for s in slots] != [e.lower() for e in expected_slots]:
                errors.append(f"[gen {gen_name}] {wheel_prefix} slots={slots}, expected {expected_slots}")

    # Verify all 110 .veh files (88 F1 + 22 Academy) resolve *I/*W/*M.GMT in RFE_Tires.mas
    all_110_vehs = sorted(
        list((TEAMS_DIR / "1999").rglob("*.veh"))
        + list((TEAMS_DIR / "2000").rglob("*.veh"))
        + list((TEAMS_DIR / "2001").rglob("*.veh"))
        + list((TEAMS_DIR / "2002").rglob("*.veh"))
        + list(ACADEMY_DIR.glob("*.veh"))
    )
    for vpath in all_110_vehs:
        vkv = parse_kv_lines(read_text(vpath))
        gstr = vkv.get("genstring", [""])[0]
        if not gstr:
            errors.append(f"[veh {vpath.name}] Missing GenString=")
            continue
        prefix = gstr[0].lower()
        for wp in ("tlfa", "trfa", "tlra", "trra"):
            for suf in ("i", "w", "m"):
                gmt = f"{prefix}{wp}{suf}.gmt"
                if gmt not in rfe_mas_entries:
                    errors.append(f"[mas {vpath.name}] {gmt} not found in RFE_Tires.mas")

    # Check Academy_Racer namespace & Talent .rcd
    acad_hdv = parse_ini_sections(read_text(ACADEMY_DIR / "Academy.hdv"))
    for k in ("normal", "restrictorplate"):
        if acad_hdv.get("ENGINE", {}).get(k, "").lower() != "academy_engine":
            errors.append(f"[academy] Academy.hdv [ENGINE] {k} != Academy_engine")
    if not (ACADEMY_DIR / "Academy_engine.ini").is_file():
        errors.append("[academy] Missing Academy_engine.ini")
    if not (ACADEMY_DIR / "Academy_sounds.sfx").is_file():
        errors.append("[academy] Missing Academy_sounds.sfx")

    talent_drivers: set[str] = set()
    for rcd in TALENT_DIR.glob("*.rcd"):
        first_line = strip_comment(read_text(rcd).splitlines()[0]) if read_text(rcd).splitlines() else ""
        if first_line:
            talent_drivers.add(first_line.lower())
    acad_vehs = sorted(ACADEMY_DIR.glob("*.veh"))
    if len(acad_vehs) != 22:
        errors.append(f"[academy] Expected 22 Academy .veh files, found {len(acad_vehs)}")
    for av in acad_vehs:
        akv = parse_kv_lines(read_text(av))
        if akv.get("sounds", [""])[0].lower() != "academy_sounds.sfx":
            errors.append(f"[academy {av.name}] Sounds != Academy_sounds.sfx")
        drv = akv.get("driver", [""])[0].lower()
        if drv not in talent_drivers:
            errors.append(f"[academy {av.name}] Driver {drv!r} missing .rcd in Talent\\")

    # Check 4 active .tbc files for rF1-native Temperatures, GripTempPress, wet DryLatLong, original DryLatLong & >50% WetLatLong reduction
    def parse_tbc_compounds(tbc_path: pathlib.Path) -> list[dict[str, dict[str, str]]]:
        """Parse [COMPOUND] blocks keeping both Front ('f') and Rear ('r') values."""
        active_lines = [strip_comment(ln) for ln in read_text(tbc_path).splitlines()]
        cmps: list[dict[str, dict[str, str]]] = []
        cur: dict[str, dict[str, str]] | None = None
        for ln in active_lines:
            if ln.lower() == "[compound]":
                cur = {"f": {}, "r": {}}
                cmps.append(cur)
            elif ln.startswith("["):
                cur = None
            elif cur is not None and "=" in ln:
                k, v = ln.split("=", 1)
                kl = k.strip().lower()
                val = v.strip().strip('"')
                if kl not in cur["f"]:
                    cur["f"][kl] = val
                elif kl not in cur["r"]:
                    cur["r"][kl] = val
        return cmps

    all_tbc_files = sorted(TEAMS_DIR.rglob("*.tbc"))
    tbc_files = [
        TEAMS_DIR / "1999" / "1999_Bridgestone.tbc",
        TEAMS_DIR / "2000" / "2000_Bridgestone.tbc",
        TEAMS_DIR / "2001" / "2001_Michelin.tbc",
        TEAMS_DIR / "2002" / "2002_Michelin.tbc",
    ]
    if len(all_tbc_files) != 7:
        errors.append(f"[tbc] Expected 7 .tbc files under Teams\\, found {len(all_tbc_files)}")
    for tbc in all_tbc_files:
        txt = read_text(tbc)
        if "islak" in txt.lower() or "ıslak" in txt.lower():
            errors.append(f"[tbc {tbc.name}] Found Turkish 'Islak' string")
        active = [strip_comment(ln) for ln in txt.splitlines()]
        for legacy in ("optimumtemp=", "optimumpressurebase=", "optimumpressuremult="):
            if any(ln.lower().startswith(legacy) for ln in active):
                errors.append(f"[tbc {tbc.name}] Legacy key {legacy} still present")

        compounds = parse_tbc_compounds(tbc)
        if len(compounds) != 5:
            errors.append(f"[tbc {tbc.name}] Expected 5 [COMPOUND] blocks, found {len(compounds)}")
            continue

        orig_tbc = BACKUP_TEAMS_DIR / tbc.parent.name / tbc.name
        orig_cmps = parse_tbc_compounds(orig_tbc) if orig_tbc.is_file() else []

        temp_ranges = {
            "intermediate": (88.0, 62.0),
            "wet": (78.0, 54.0),
            "monsoon": (68.0, 46.0),
        }
        for idx_c, cmp in enumerate(compounds):
            cf = cmp["f"]
            cname = cf.get("name", "").lower()
            ckey = cname.split()[0] if cname else ""
            if "temperatures" not in cf or "griptemppress" not in cf or "wearrate" not in cf or "weargrip1" not in cf:
                errors.append(f"[tbc {tbc.name} {cname}] Missing Temperatures/GripTempPress/WearRate/WearGrip1")
                continue
            t_parts = [float(x) for x in cf["temperatures"].strip("()").split(",")]
            if ckey in temp_ranges:
                exp_opt, exp_start = temp_ranges[ckey]
                if t_parts != [exp_opt, exp_start]:
                    errors.append(f"[tbc {tbc.name} {cname}] Temperatures={t_parts}, expected [{exp_opt}, {exp_start}]")

            if ckey in ("soft", "hard"):
                for axle in ("f", "r"):
                    cur_dry = [float(x) for x in cmp[axle]["drylatlong"].strip("()").split(",")]
                    cur_wet = [float(x) for x in cmp[axle]["wetlatlong"].strip("()").split(",")]
                    if len(orig_cmps) == 5:
                        bak_dry = [float(x) for x in orig_cmps[idx_c][axle]["drylatlong"].strip("()").split(",")]
                        if cur_dry != bak_dry:
                            errors.append(
                                f"[tbc {tbc.name} {cname} {axle.upper()}] DryLatLong={cur_dry} != original {bak_dry}"
                            )
                    for cv, dv in zip(cur_wet, cur_dry):
                        if cv > 0.35 * dv:
                            errors.append(
                                f"[tbc {tbc.name} {cname} {axle.upper()}] WetLatLong={cv} > 0.35 * DryLatLong ({dv})"
                            )

        # Monotonic wet grip & AIGripMult order
        for axle in ("f", "r"):
            wet_vals = [float(c[axle]["wetlatlong"].strip("()").split(",")[0]) for c in compounds]
            if not (max(wet_vals[0], wet_vals[1]) < wet_vals[2] < wet_vals[3] < wet_vals[4]):
                errors.append(f"[tbc {tbc.name} {axle.upper()}] WetLatLong not monotonic: {wet_vals}")
            ai_grips = [float(c[axle]["aigripmult"]) for c in compounds]
            if not (ai_grips[4] < ai_grips[3] < ai_grips[2] < ai_grips[0] and ai_grips[0] == ai_grips[1]):
                errors.append(f"[tbc {tbc.name} {axle.upper()}] AIGripMult order invalid: {ai_grips}")

    # Check F1_Challenge.rfm Mod Name v3.0, FreeSettings=255, QualifyDuration=10, PitKPH, and required Matchmaker/RaceCast keys
    rfm_txt = read_text(RFM_PATH)
    rfm_kv = parse_kv_lines(rfm_txt)
    if "3.0" not in rfm_kv.get("mod name", [""])[0]:
        errors.append(f"[rfm] Mod Name={rfm_kv.get('mod name')} does not contain '3.0'")
    for req_rfm_key in ("matchmaker", "matchmaker tcp port", "matchmaker udp port", "racecast location"):
        if not rfm_kv.get(req_rfm_key, [""])[0]:
            errors.append(f"[rfm] Missing/commented required key '{req_rfm_key}' (causes NetCommUtil NULL deref crash)")
    if rfm_kv.get("freesettings", [""])[0] != "255":
        errors.append(f"[rfm] FreeSettings={rfm_kv.get('freesettings')} (expected '255')")
    q_durs = rfm_kv.get("qualifyduration", [])
    if len(q_durs) < 6 or any(q != "10" for q in q_durs):
        errors.append(f"[rfm] QualifyDuration values={q_durs} (expected all '10')")
    for npk in rfm_kv.get("normalpitkph", []):
        if npk != "80":
            errors.append(f"[rfm] NormalPitKPH={npk} (expected '80')")
    for qpk in rfm_kv.get("qualpitkph", []):
        if qpk != "80":
            errors.append(f"[rfm] QualPitKPH={qpk} (expected '80')")
    for rpk in rfm_kv.get("racepitkph", []):
        if rpk != "100":
            errors.append(f"[rfm] RacePitKPH={rpk} (expected '100')")
    if rfm_kv.get("max opponents", [""])[0] != "21":
        errors.append(f"[rfm] Max Opponents={rfm_kv.get('max opponents')} (expected '21')")
    if rfm_kv.get("min championship opponents", [""])[0] != "21":
        errors.append(f"[rfm] Min Championship Opponents={rfm_kv.get('min championship opponents')} (expected '21')")

    # Check _backup_20261218 exists
    if not SKIP_BACKUPS:
        for b_rel in (
            pathlib.Path("rFm/F1_Challenge.rfm"),
            pathlib.Path("GameData/Locations/Interlagos2006/Interlagos2006/Interlagos2006.tdf"),
            pathlib.Path("ModData/F1_Challenge/Vehicles/Teams/1999/F1_1999_Std.hdv"),
            pathlib.Path("ModData/F1_Challenge/Vehicles/Teams/2000/F1_2000_Std.hdv"),
            pathlib.Path("ModData/F1_Challenge/Vehicles/Teams/2001/F1_2001_Std.hdv"),
            pathlib.Path("ModData/F1_Challenge/Vehicles/Teams/2002/F1_2002_Std.hdv"),
        ):
            if not (BACKUP_20261218_DIR / b_rel).is_file():
                errors.append(f"[backup] Missing _backup_20261218 file: {b_rel}")

        # Check _backup_gearbox_opt_20261219 & _backup_gearbox_final_20261219 exist
        for y in YEARS:
            gb_bak = BACKUP_GEARBOX_OPT_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / y / f"F1_{y}_Std.hdv"
            if not gb_bak.is_file():
                errors.append(f"[backup] Missing _backup_gearbox_opt_20261219 file: {gb_bak}")
            gb_fin = BACKUP_GEARBOX_FINAL_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / y / f"F1_{y}_Std.hdv"
            if not gb_fin.is_file():
                errors.append(f"[backup] Missing _backup_gearbox_final_20261219 file: {gb_fin}")

    # Check 1999-2002 gearbox ForwardGears, progressive step ratios & Vmax
    gear_ratios_path = VEHICLES_DIR / "gear_ratios.ini"
    gr_ratios: list[float] = []
    gr_finals: list[float] = []
    if not gear_ratios_path.is_file():
        errors.append(f"[gearbox] Missing {gear_ratios_path}")
    else:
        in_final = False
        bevel_r = 1.0
        for ln in read_text(gear_ratios_path).splitlines():
            cln = strip_comment(ln)
            if cln.lower() == "[final_drive]":
                in_final = True
                continue
            if cln.startswith("["):
                in_final = False
                continue
            m_b = re.match(r"^bevel=\(\s*(\d+)\s*,\s*(\d+)\s*\)", cln, re.I)
            if m_b and in_final:
                bevel_r = int(m_b.group(2)) / int(m_b.group(1))
                continue
            m_r = re.match(r"^ratio=\(\s*(\d+)\s*,\s*(\d+)\s*\)", cln, re.I)
            if m_r:
                val = int(m_r.group(2)) / int(m_r.group(1))
                if in_final:
                    gr_finals.append(val * bevel_r)
                else:
                    gr_ratios.append(val)

    # Check _backup_20261220 exists for 1999 Jordan switch
    if not SKIP_BACKUPS:
        for f20 in ("F1_1999_Std.hdv", "F1_1999_Std_engine.ini"):
            p20 = BACKUP_20261220_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / "1999" / f20
            if not p20.is_file():
                errors.append(f"[backup] Missing _backup_20261220 file: {p20}")

    # Check 1999 (Jordan baseline) and 2000-2002 (Ferrari baseline) [DRIVELINE] gear lines
    gear_report: list[str] = []
    if not SKIP_BACKUPS:
        for y in YEARS:
            hdv_p = TEAMS_DIR / y / f"F1_{y}_Std.hdv"
            eng_p = TEAMS_DIR / y / f"F1_{y}_Std_engine.ini"
            if y == "1999":
                orig_base_p = BACKUP_TEAMS_DIR / "1999" / "Jordan" / "1999_Jordan.hdv"
            else:
                orig_base_p = BACKUP_TEAMS_DIR / y / "Ferrari" / f"{y}_Ferrari.hdv"

            h_sec = parse_ini_sections(read_text(hdv_p))
            e_kv = parse_kv_lines(read_text(eng_p))
            drv_sec = h_sec.get("DRIVELINE", {})
            if not orig_base_p.is_file():
                errors.append(f"[gearbox {y}] Missing baseline HDV {orig_base_p}")
                continue
            orig_drv = parse_ini_sections(read_text(orig_base_p)).get("DRIVELINE", {})
            fg = int(orig_drv.get("forwardgears", "0"))
            gear_keys = ["finaldrivesetting", "reversesetting", "forwardgears"] + [
                f"gear{gi}setting" for gi in range(1, fg + 1)
            ]
            for gk in gear_keys:
                got = drv_sec.get(gk, "")
                exp = orig_drv.get(gk, "")
                if got != exp:
                    errors.append(f"[gearbox {y}] {gk}={got!r} != baseline {orig_base_p.name} {exp!r}")
            for gi in range(1, fg + 1):
                g_idx = int(drv_sec.get(f"gear{gi}setting", "-1"))
                if not (0 <= g_idx < len(gr_ratios)):
                    errors.append(f"[gearbox {y}] Invalid Gear{gi}Setting={g_idx}")
            f_idx = int(drv_sec.get("finaldrivesetting", "-1"))
            top_idx = int(drv_sec.get(f"gear{fg}setting", "-1"))
            if 0 <= f_idx < len(gr_finals) and 0 <= top_idx < len(gr_ratios):
                rev_range = [float(x) for x in e_kv.get("revlimitrange", ["0,0,0"])[0].strip("()").split(",")]
                rev_set = int(e_kv.get("revlimitsetting", ["0"])[0])
                rpm = rev_range[0] + rev_range[1] * rev_set
                v_kmh = (rpm / 60.0) / (gr_finals[f_idx] * gr_ratios[top_idx]) * (2.0 * 3.141592653589793 * 0.325) * 3.6
                tag = "jordan6spd" if y == "1999" else "orig7spd"
                gear_report.append(f"{y}:{tag}@{v_kmh:.1f}km/h")

    # Check _backup_20261220_b exists + DownshiftClutchTime + coast torque softening
    expected_clutch = {"1999": 0.128, "2000": 0.126, "2001": 0.124, "2002": 0.122}
    for y, exp_ct in expected_clutch.items():
        hdv_p = TEAMS_DIR / y / f"F1_{y}_Std.hdv"
        eng_p = TEAMS_DIR / y / f"F1_{y}_Std_engine.ini"
        drv_sec = parse_ini_sections(read_text(hdv_p)).get("DRIVELINE", {})
        ct_str = drv_sec.get("downshiftclutchtime", "")
        try:
            if abs(float(ct_str) - exp_ct) > 1e-6:
                errors.append(f"[hdv {y}] DownshiftClutchTime={ct_str!r}, expected {exp_ct}")
        except ValueError:
            errors.append(f"[hdv {y}] Non-numeric DownshiftClutchTime={ct_str!r}")
        if SKIP_BACKUPS:
            continue
        bak_hdv = BACKUP_20261220_B_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / y / f"F1_{y}_Std.hdv"
        bak_eng = BACKUP_20261220_B_DIR / "ModData" / "F1_Challenge" / "Vehicles" / "Teams" / y / f"F1_{y}_Std_engine.ini"
        if not bak_hdv.is_file() or not bak_eng.is_file():
            errors.append(f"[backup] Missing _backup_20261220_b file(s) for {y}")
            continue

        cur_rpm = []
        bak_rpm = []
        for ln in read_text(eng_p).splitlines():
            m = re.match(r"^\s*RPMTorque\s*=\s*\(\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^)]+)\)", strip_comment(ln), re.I)
            if m:
                cur_rpm.append((float(m.group(1)), float(m.group(2)), float(m.group(3))))
        for ln in read_text(bak_eng).splitlines():
            m = re.match(r"^\s*RPMTorque\s*=\s*\(\s*([^,]+)\s*,\s*([^,]+)\s*,\s*([^)]+)\)", strip_comment(ln), re.I)
            if m:
                bak_rpm.append((float(m.group(1)), float(m.group(2)), float(m.group(3))))
        if len(cur_rpm) != len(bak_rpm):
            errors.append(f"[engine {y}] RPMTorque line count changed vs _backup_20261220_b")
        else:
            softened_high = False
            for (r1, n1, p1), (r0, n0, p0) in zip(cur_rpm, bak_rpm):
                if r1 != r0 or p1 != p0:
                    errors.append(f"[engine {y}] Positive torque or RPM changed at {r0}: ({n0},{p0}) -> ({n1},{p1})")
                    break
                if r1 >= 16000 and n1 > n0:
                    softened_high = True
            if not softened_high:
                errors.append(f"[engine {y}] High-RPM (>=16000) negative coast torque was not softened vs _backup_20261220_b")

    # Check all 45 *_sounds.sfx files have 0 missing .wav references
    all_wavs: set[str] = set()
    for s_root in (RFACTOR_ROOT / "ModData" / "F1_Challenge" / "Sounds", RFACTOR_ROOT / "GameData" / "Sounds"):
        if s_root.is_dir():
            for wp in s_root.rglob("*.wav"):
                all_wavs.add(wp.name.lower())
    sfx_files = sorted(list(TEAMS_DIR.rglob("*_sounds.sfx")))
    if len(sfx_files) != 45:
        errors.append(f"[sfx] Expected 45 *_sounds.sfx files (44 F1 + Academy), found {len(sfx_files)}")
    sfx_wav_refs = 0
    for sfx_p in sfx_files:
        for ln in read_text(sfx_p).splitlines():
            cln = strip_comment(ln)
            for wm in re.findall(r"([A-Za-z0-9_.\-]+\.wav)\b", cln, re.I):
                sfx_wav_refs += 1
                if wm.lower() not in all_wavs:
                    errors.append(f"[sfx {sfx_p.name}] Missing .wav file: {wm}")

    # Skip old _backup_20261220_b player-key comparison (superseded by RainPhysicsVisual_Patch v3.0)

    # Check 12 new RFE .wet scripts
    wet_dir = PLUGINS_DIR / "RFE" / "Scripts" / "Weather"
    expected_wets = [
        "2001_Spa.wet", "2001_Spa_B.wet",
        "Silverstone2006.wet", "Silverstone2006_B.wet",
        "Interlagos2006.wet", "Interlagos2006_B.wet",
        "Nurburgring2001.wet", "Nurburgring2001_B.wet",
        "Nuerburgring2006.wet", "Nuerburgring2006_B.wet",
        "Sepang2006.wet", "Sepang2006_B.wet",
    ]
    for wn in expected_wets:
        wp = wet_dir / wn
        if not wp.is_file():
            errors.append(f"[rfe wet] Missing .wet script: {wp}")
            continue
        wtxt = read_text(wp)
        if wtxt.count("{") != wtxt.count("}") or wtxt.count("{") == 0:
            errors.append(f"[rfe wet {wn}] Unbalanced braces ({wtxt.count('{')} vs {wtxt.count('}')})")
        if "weather" not in wtxt.lower() or "race" not in wtxt.lower():
            errors.append(f"[rfe wet {wn}] Missing Weather or Race block")

    report_lines.append(
        f"  RFE & Legacy DLLs/INIs: {len(required_files) - len(missing)}/{len(required_files)} | "
        f"WET scripts=12 | GENs=2 (110/110 .veh *I/*W/*M.GMT OK) | SFX={len(sfx_files)} ({sfx_wav_refs} wavs OK) | "
        f"Academy=22 | TBCs=4 | RFM QualifyDuration={len(q_durs)}x10 | Gearbox={' '.join(gear_report)}"
    )

    # Self-test physics model: thermal equilibrium & wet/dry grip crossover (using 2002_Michelin as reference)
    ref_cmps = parse_tbc_compounds(tbc_files[-1])
    if len(ref_cmps) == 5:
        base_ht = 0.723 / 0.00612
        amb_c = 25.0
        report_lines.append("")
        report_lines.append("=== SELF-TEST: Wet Thermal Scaling & Grip Crossover (2002_Michelin) ===")
        ht_ratios: list[float] = []
        eff_wets: list[float] = []
        eff_drys: list[float] = []
        for cmp in ref_cmps:
            cf = cmp["f"]
            cname = cf.get("name", "")
            ckey = cname.lower().split()[0]
            dry_lat = float(cf["drylatlong"].strip("()").split(",")[0])
            wet_lat = float(cf["wetlatlong"].strip("()").split(",")[0])
            eff_dry = 1.00 * dry_lat
            eff_wet = 0.70 * wet_lat
            eff_drys.append(eff_dry)
            eff_wets.append(eff_wet)
            h0 = float(cf["heating"].strip("()").split(",")[0])
            t0 = float(cf["transfer"].strip("()").split(",")[0])
            ht_ratios.append(h0 / t0)
            if ckey in ("intermediate", "wet", "monsoon"):
                t_eq = amb_c + 70.0 * ((h0 / t0) / base_ht)
                report_lines.append(
                    f"  {cname:22s}: H/T={h0/t0:5.1f} | linear_est_wet={t_eq:4.1f}C (opt={cf['temperatures'].strip('()').split(',')[0]}C) | "
                    f"eff_dry={eff_dry:.3f} | eff_wet={eff_wet:.3f}"
                )
            else:
                report_lines.append(
                    f"  {cname:22s}: H/T={h0/t0:5.1f} | eff_dry={eff_dry:.3f} | eff_wet={eff_wet:.3f} (wet/dry={eff_wet/eff_dry:.1%})"
                )
        # Verify monotonic thermal scaling (Monsoon < Wet < Inter) and crossover
        if not (ht_ratios[4] < ht_ratios[3] < ht_ratios[2]):
            errors.append(f"[self-test] H/T thermal scaling not monotonic Monsoon<Wet<Inter: {ht_ratios}")
        if not (max(eff_wets[0], eff_wets[1]) < eff_wets[2] < eff_wets[3] < eff_wets[4]):
            errors.append(f"[self-test] Effective wet grip not monotonic: {eff_wets}")
        if not (eff_drys[4] < eff_drys[3] < eff_drys[2] < min(eff_drys[0], eff_drys[1])):
            errors.append(f"[self-test] Effective dry grip crossover invalid: {eff_drys}")


def configure_paths(game_dir: pathlib.Path, skip_backups: bool) -> None:
    global RFACTOR_ROOT, VEHICLES_DIR, TEAMS_DIR, TALENT_DIR, ACADEMY_DIR, RFM_PATH, LOCATIONS_DIR, PLUGINS_DIR, SKIP_BACKUPS
    RFACTOR_ROOT = game_dir.resolve()
    VEHICLES_DIR = RFACTOR_ROOT / "ModData" / "F1_Challenge" / "Vehicles"
    TEAMS_DIR = VEHICLES_DIR / "Teams"
    TALENT_DIR = RFACTOR_ROOT / "ModData" / "F1_Challenge" / "Talent"
    ACADEMY_DIR = TEAMS_DIR / "Academy" / "Academy_Racer"
    RFM_PATH = RFACTOR_ROOT / "rFm" / "F1_Challenge.rfm"
    LOCATIONS_DIR = RFACTOR_ROOT / "GameData" / "Locations"
    PLUGINS_DIR = RFACTOR_ROOT / "Plugins"
    SKIP_BACKUPS = skip_backups


def main() -> int:
    parser = argparse.ArgumentParser(description="Verify rFactor F1 Challenge 1999-2002 mod integrity.")
    parser.add_argument("--game-dir", type=pathlib.Path, default=None, help="Path to rFactor directory to verify.")
    parser.add_argument("--skip-backups", action="store_true", help="Skip developer-machine _backup_* comparisons.")
    args = parser.parse_args()
    if args.game_dir is not None or args.skip_backups:
        configure_paths(args.game_dir or RFACTOR_ROOT, args.skip_backups)

    errors: list[str] = []
    report_lines: list[str] = []

    referenced_engines = check_vehicles_and_physics(errors, report_lines)
    check_engines(referenced_engines, errors, report_lines)
    check_tracks_and_rfm(errors, report_lines)
    check_rfe_plugins(errors, report_lines)

    report_lines.append("")
    if errors:
        report_lines.append(f"RESULT: FAIL ({len(errors)} error(s))")
        for err in errors:
            report_lines.append(f"  ERROR: {err}")
    else:
        report_lines.append("RESULT: PASS (0 errors)")

    print("\n".join(report_lines))
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
