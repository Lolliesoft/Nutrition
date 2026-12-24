"""Check signed CalorieContext APKs against the previous test build and local assets.

Run from the repository root. Requires Java and Android build-tools on the build host.
This checks upgrade compatibility, not eligibility for store publication.
"""

import argparse
import hashlib
from pathlib import Path
import re
import ssl
import subprocess
import xml.etree.ElementTree as ET
import zipfile


ROOT = Path(__file__).resolve().parents[1]
APP = "com.lolliesoft.caloriecontext"
ABIS = {
    "ARM64-Phone": {"arm64-v8a"},
    "x86_64-Emulator": {"x86_64"},
    "Release-Test": {"arm64-v8a", "x86_64"},
}
ASSETS = {
    "assets/usda-branded.ccb": ROOT / "src/CalorieContext.Mobile/Resources/Raw/usda-branded.ccb",
    "assets/third-party-notices.txt": ROOT / "docs/ANDROID_DEPENDENCY_NOTICES.txt",
}


def require(condition, detail):
    if not condition:
        raise SystemExit(detail)


def check_control_ids(mobile):
    """MAUI throws on the second assignment, even before the page is visible."""
    name_key = "{http://schemas.microsoft.com/winfx/2009/xaml}Name"
    for markup in mobile.glob("*.xaml"):
        code = markup.with_suffix(".xaml.cs")
        if not code.is_file():
            continue
        source = code.read_text(encoding="utf-8-sig")
        assigned = set(re.findall(r"\b(\w+)\s*\.\s*AutomationId\s*=(?!=|>)", source))
        if not assigned:
            continue
        for control in ET.parse(markup).iter():
            name = control.get(name_key)
            require(name not in assigned or "AutomationId" not in control.attrib,
                    f"{markup.name}: {name}.AutomationId assigned in both XAML and code")


def run(*args):
    return subprocess.run(args, check=True, capture_output=True, text=True,
                          encoding="utf-8", errors="replace").stdout


def digest(stream):
    sha = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b""):
        sha.update(block)
    return sha.hexdigest()


def read_hash(path):
    with path.open("rb") as stream:
        return digest(stream)


def manifest_components(xml):
    """Read aapt's packaged manifest, including generated .NET activities."""
    components = {}
    for element, block in re.findall(
            r"^ +E: (application|activity|activity-alias) .*\n((?: +A: .*\n)+)", xml, re.MULTILINE):
        attrs = {key: value.split(' (Raw:')[0].strip('"') for key, value in
                 re.findall(r"android:(\w+)\([^)]+\)=(.+)", block)}
        components["application" if element == "application" else attrs.get("name")] = attrs
    return components


def check_widgets(xml):
    """Keep existing home screen placements working across an APK replacement."""
    receivers = re.findall(r"^( +)E: receiver .*\n((?:\1 .*\n)+)", xml, re.MULTILINE)
    for name in ("DailyWidget", "QuickWidget", "CompactWidget", "WidgetActions"):
        matches = [block for _, block in receivers if f'"{APP}.{name}"' in block]
        require(len(matches) == 1, f"Check registered widget receiver {name}")
        receiver = matches[0]
        require(re.search(r"android:exported\([^)]+\)=\(type 0x12\)0x0\b", receiver)
                and re.search(r"android:enabled\([^)]+\)=\(type 0x12\)0xffffffff\b", receiver),
                f"Expected an enabled, non-exported receiver for {name}")
        if name == "WidgetActions":
            for action in ("MY_PACKAGE_REPLACED", "DATE_CHANGED", "TIME_SET", "TIMEZONE_CHANGED"):
                require(f'"android.intent.action.{action}"' in receiver, f"Missing widget refresh on {action}")
        else:
            require('"android.appwidget.provider"' in receiver
                    and '"android.appwidget.action.APPWIDGET_UPDATE"' in receiver,
                    f"Missing widget provider metadata or update handler for {name}")


def check_health_privacy(xml, grants):
    """Check the final read-only scopes and the system entry to the in-app privacy notice."""
    disclosed = {"android.permission.health.READ_" + kind for kind in (
        "STEPS", "DISTANCE", "ACTIVE_CALORIES_BURNED", "HEART_RATE", "SLEEP",
        "WEIGHT", "BODY_FAT", "EXERCISE", "RESTING_HEART_RATE", "BLOOD_PRESSURE", "BLOOD_GLUCOSE")}
    requested = {item for item in grants if item.startswith("android.permission.health.")}
    require(requested == disclosed, f"Review Health Connect disclosure for {requested ^ disclosed}")

    components = manifest_components(xml)
    activity = APP + ".HealthPrivacyActivity"
    require(components.get(activity, {}).get("exported") == "(type 0x12)0x0",
            "Missing or directly exported Health Connect privacy activity")
    entry = APP + ".ViewPermissionUsageActivity"
    alias = components.get(entry, {})
    require(alias.get("targetActivity") == activity and alias.get("exported") == "(type 0x12)0xffffffff"
            and alias.get("permission") == "android.permission.START_VIEW_PERMISSION_USAGE",
            "Check Health Connect privacy alias and its system permission")
    # The same strings also appear in <queries>. Inspect only the intended alias.
    blocks = re.findall(r"^( +)E: activity-alias .*\n((?:\1 .*\n)+)", xml, re.MULTILINE)
    require(any(f'"{entry}"' in block and "E: intent-filter " in block
                and '"android.intent.action.VIEW_PERMISSION_USAGE"' in block
                and '"android.intent.category.HEALTH_PERMISSIONS"' in block for _, block in blocks),
            "Health Connect cannot find the privacy notice")


def check_task_icons(xml):
    components = manifest_components(xml)

    prefix = APP + ".launcher."
    aliases = {name: attrs for name, attrs in components.items()
               if attrs.get("targetActivity") == APP + ".LauncherActivity"}
    enabled = [a for a in aliases.values() if a.get("enabled") != "(type 0x12)0x0"]
    require(len(enabled) == 1, "Expected a single default launcher")
    palettes = {name.removeprefix(prefix): a.get("icon") for name, a in aliases.items()
                if name and name.startswith(prefix)}
    require(len(palettes) >= 12 and len(set(palettes.values())) == len(palettes),
            "Missing or duplicated launcher icons")
    require(enabled[0].get("icon") == palettes.get("ocean_blue"), "Unexpected default launcher icon")
    for palette, icon in palettes.items():
        if palette == "ocean_blue":
            # MainActivity inherits both icons from the application.
            root = {**components["application"], **components[APP + ".MainActivity"]}
        else:
            name = APP + ".task." + palette.title().replace("_", "")
            root = components.get(name, {})
            require(root.get("exported") == "(type 0x12)0x0", f"Missing or exported task for {palette}")
        require(icon and icon == root.get("icon") == root.get("roundIcon"),
                f"Launcher and Recent apps icons differ for {palette}")


def check_health_network(apk, manifest, aapt):
    # Legacy Health Canada compatibility must stay limited to one exact host.
    require("android:networkSecurityConfig(" in manifest, "Missing network security configuration")
    with zipfile.ZipFile(apk) as archive:
        pem = archive.read("res/raw/sectigo_r46.pem").decode("ascii")
        fingerprint = hashlib.sha256(ssl.PEM_cert_to_DER_cert(pem)).hexdigest()
        require(fingerprint == "7bb647a62aeeac88bf257aa522d01ffea395e0ab45c73f93f65654ec38f25a06",
                "Unexpected Health Canada compatibility CA")
    for folder in ("xml", "xml-v35"):
        config = run(aapt, "dump", "xmltree", apk, f"res/{folder}/health_network.xml")
        require("cleartextTrafficPermitted" in config and "0xffffffff" not in config,
                "Review cleartext or wildcard network policy")
        if folder == "xml":
            require(config.count("E: domain-config") == 1 and config.count("E: domain ") == 1
                    and "health-products.canada.ca" in config and "includeSubdomains" in config
                    and config.count("E: certificates") == 2 and '"system"' in config,
                    "Check Health Canada hostname and additional root scope")
        else:
            require("E: domain-config" not in config and "E: trust-anchors" not in config,
                    "Use only system trust on Android 15 and above")


def check_archives(apk, abis, assets):
    with zipfile.ZipFile(apk) as archive:
        names = archive.namelist()
        require(len(names) == len(set(names)), f"Duplicate entries in {apk.name}")
        require(archive.testzip() is None, f"Bad archive in {apk.name}")
        native = {p.split("/")[1] for p in names if p.startswith("lib/") and p.endswith(".so")}
        require(native == abis, f"Unexpected architectures {native}")
        ocr = "libmlkit_google_ocr_pipeline.so"
        require({name for name in names if name.endswith("/" + ocr)} ==
                {f"lib/{abi}/{ocr}" for abi in abis}, "Check OCR payload per architecture")
        require("META-INF/NOTICE.txt" in names and archive.read("META-INF/NOTICE.txt").strip(),
                f"Missing dependency notice in {apk.name}. Rebuild from clean release outputs.")
        require(all(name in names for name in assets), f"Missing catalog or dependency assets in {apk.name}")
        require(archive.getinfo("assets/usda-branded.ccb").compress_type == zipfile.ZIP_STORED,
                "Offline food catalog must remain directly accessible")
        for name, expected in assets.items():
            with archive.open(name) as stream:
                require(digest(stream) == expected, f"Asset mismatch in {apk.name} for {name}")
        unexpected = [name for name in names if name.lower().endswith(
            (".keystore", ".jks", ".pfx", ".sqlite", ".sqlite3", ".env", ".p12", ".ccbackup", ".ccdiary"))]
        require(not unexpected, f"Review unexpected files in {apk.name} {unexpected}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--previous", required=True, type=Path)
    parser.add_argument("--build-tools", required=True, type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--build", required=True, type=int)
    args = parser.parse_args()

    def executable(name):
        program = args.build_tools / name
        return program if program.is_file() else program.with_suffix(".exe")

    def identity(path):
        info = run(executable("aapt"), "dump", "badging", path)
        package = re.search(r"^package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'",
                            info, re.MULTILINE)
        require(package and package[1] == APP, f"Unexpected app identifier in {path.name}")
        require("application-debuggable" not in info, f"Debuggable application {path.name}")
        signature = run("java", "-jar", args.build_tools / "lib/apksigner.jar",
                        "verify", "--print-certs", path)
        signers = re.findall(r"Signer #\d+ certificate SHA-256 digest: ([0-9a-fA-F]{64})", signature)
        require(len(signers) == 1, f"Check signing certificate of {path.name}")
        permissions = run(executable("aapt"), "dump", "permissions", path)
        grants = set(re.findall(r"uses-permission[^:]*: name='([^']+)'", permissions))
        require("android.permission.CAMERA" in grants, "Could not read expected permissions")
        return int(package[2]), package[3], signers[0], grants

    check_control_ids(ROOT / "src/CalorieContext.Mobile")
    old_code, old_version, certificate, permissions = identity(args.previous)
    require(old_code < args.build, "The version code must increase for an upgrade")
    assets = {name: read_hash(source) for name, source in ASSETS.items()}
    if args.build >= 325:
        assets["assets/chunky-corduroy.png"] = read_hash(
            ROOT / "src/CalorieContext.Mobile/Resources/Raw/chunky-corduroy.png")
    if args.build >= 357:
        assets["assets/apache-2.0.txt"] = read_hash(ROOT / "docs/APACHE-2.0.txt")
    checksums = (args.directory / "SHA256.txt").read_text(encoding="utf-8-sig").splitlines()
    require(len(checksums) == len(ABIS), "Check SHA256.txt entry count")
    packages = {f"CalorieContext_v{args.version}_Android-{key}.apk": abis for key, abis in ABIS.items()}
    require({apk.name for apk in args.directory.glob("*.apk")} == set(packages), "Check package set")
    for name, abis in packages.items():
        apk = args.directory / name
        require(f"{read_hash(apk)}  {name}" in checksums, f"Incorrect SHA-256 for {name}")
        code, version, signer, grants = identity(apk)
        require((version, code) == (args.version, args.build), f"Incorrect version in {name}")
        require(signer == certificate, f"Signing certificate changed in {name}")
        require(grants == permissions, f"Review permission changes in {name} {grants ^ permissions}")
        xml = run(executable("aapt"), "dump", "xmltree", apk, "AndroidManifest.xml")
        if code >= 343:
            check_task_icons(xml)
        if code >= 357:
            check_health_privacy(xml, grants)
        if code >= 372:
            check_health_network(apk, xml, executable("aapt"))
        if code >= 381:
            check_widgets(xml)
        require(re.search(r"android:allowBackup\([^)]+\)=\(type 0x12\)0x0\b", xml),
                "Android system backup must be disabled")
        require(not re.search(r"android:(?:testOnly|debuggable|usesCleartextTraffic)\([^)]+\)="
                              r"\(type 0x12\)0x[1-9a-fA-F]", xml), "Review Android manifest settings")
        run(executable("zipalign"), "-c", "-P", "16", "4", apk)
        check_archives(apk, abis, assets)
        print(f"Verified {name} ({apk.stat().st_size / 1e6:.1f} MB)")
    print(f"Signer and {len(permissions)} requested permissions match v{old_version}.")


if __name__ == "__main__":
    main()
