"""Check that the published test APKs upgrade in place on a disposable Android emulator."""

import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

from catalog_removal import download_path, set_network
from notifications import MAIN, PACKAGE, adb, node_by_text, poll, read_screen, save_screen, shell, tap, wake_display, write_app_file

DOWNLOADS = (("attack-on-titan", "Attack on Titan"), ("clampverse", "CLAMPverse"))
IMPORT_FILE = "Birthday-Upgrade-Check.json"
IMPORT_ID = "upgrade-import"
IMPORT_NAME = "Upgrade check import"
PREFS = "shared_prefs/birthday-reminder.xml"


def preference_key(prefix, *ids):
    return prefix + "".join(f":{len(id)}:{id}" for id in ids)


def app_file(path):
    return adb("exec-out", "run-as", PACKAGE, "cat", path)


def version(expected, output):
    package = shell("dumpsys", "package", PACKAGE)
    (output / f"package-{expected}.txt").write_text(package, encoding="utf-8")
    assert re.search(rf"^\s*versionName={re.escape(expected)}\s*$", package, re.MULTILINE), package
    return re.search(r"^\s*firstInstallTime=(.+)$", package, re.MULTILINE)[1]


def launch_app():
    wake_display()
    shell("am", "start", "-W", "-n", MAIN)


def download_names_visible(tree):
    names = {label.split(" ", 1)[1] for node in tree.iter("node")
             if (label := node.get("content-desc", "")).startswith(("Expand ", "Collapse "))}
    return ({name for _, name in DOWNLOADS} | {IMPORT_NAME}) <= names


def configure_preferences():
    preferences = ET.fromstring(app_file(PREFS))
    expected = {
        "mode": ("string", "manual"),
        "language": ("string", "EN-US"),
        "minutes": ("int", "1122"),
        "leap": ("string", "mar1"),
        preference_key("universe", DOWNLOADS[0][0]): ("boolean", "false"),
        preference_key("series", IMPORT_ID): ("set", ("enabled",)),
        preference_key("override", IMPORT_ID, "included"): ("string", "include"),
        preference_key("override", IMPORT_ID, "excluded"): ("string", "exclude"),
    }
    for name, (kind, value) in expected.items():
        for previous in preferences.findall(f"./*[@name='{name}']"):
            preferences.remove(previous)
        node = ET.SubElement(preferences, kind, name=name)
        if kind in ("int", "boolean"):
            node.set("value", value)
        elif kind == "set":
            for item in value:
                ET.SubElement(node, "string").text = item
        else:
            node.text = value
    write_app_file(PREFS, ET.tostring(preferences, encoding="utf-8"))


def run(apks, output):
    wake_display()
    shell("settings", "put", "system", "time_12_24", "24")
    assert "Success" in adb("install", apks / "BirthdayReminder-Android-1.0.0-test.apk").decode()
    initial_install = version("1.0.0", output)
    shell("pm", "grant", PACKAGE, "android.permission.POST_NOTIFICATIONS")
    launch_app()

    def screen(description, predicate):
        def match():
            tree = read_screen(output / "ui.xml")
            return predicate(tree) if tree is not None else None
        return poll(description, match, 75, interval=1)

    def click(text):
        tap(screen(f"enabled {text} control", lambda tree: node_by_text(tree, (text, text.upper()))))

    click("Catalog")
    click("Download catalogs")
    for _, name in DOWNLOADS:
        tap(screen(f"{name} in the GitHub Pages catalog", lambda tree: next((
            node for node in tree.iter("node")
            if re.match(re.escape(name) + r"\s+\d+ characters?", node.get("text", ""))
        ), None)))
    click("Download selected")
    for universe, _ in DOWNLOADS:
        path = download_path(universe)
        poll(f"download of {universe}", lambda: shell(
            "run-as", PACKAGE, "sh", "-c", f"'test -s {path} && echo ready'", check=False) == "ready", 120)
    print("Downloaded two catalogs through Android 1.0.0 Test", flush=True)

    imported = {
        "universeId": IMPORT_ID,
        "language": "EN-US",
        "timestamp": "2026-01-01T00:00:00Z",
        "name": IMPORT_NAME,
        "series": [{"id": "enabled", "name": "Enabled series"}, {"id": "disabled", "name": "Disabled series"}],
        "characters": [
            {"id": "included", "name": "Included character", "seriesIds": ["disabled"], "birthday": {"month": 1, "day": 12}},
            {"id": "excluded", "name": "Excluded character", "seriesIds": ["enabled"], "birthday": {"month": 2, "day": 14}},
        ],
    }
    local_source = output / IMPORT_FILE
    local_source.write_bytes(json.dumps(imported, ensure_ascii=False).encode())
    adb("push", local_source, f"/sdcard/Download/{IMPORT_FILE}")
    click("Import JSON")
    # DocumentsUI may open Recent or remember the Downloads folder.
    controls = screen("Android document picker", lambda tree: next((
        node for node in tree.iter("node") if node.get("text") == IMPORT_FILE
        or node.get("content-desc") == "Show roots"
    ), None))
    if controls.get("text") != IMPORT_FILE:
        tap(controls)
        click("Downloads")
    click(IMPORT_FILE)
    screen("both downloaded catalogs and the manual import in version 1.0.0", download_names_visible)
    save_screen(output / "catalog-1.0.0.png")

    shell("am", "force-stop", PACKAGE)
    configure_preferences()
    # Keep networking off so the updated app cannot repopulate missing catalog packages.
    set_network(True, output)
    expected_files = [download_path(universe) for universe, _ in DOWNLOADS]
    import_path = f"files/catalog-imports/{sha256(local_source.read_bytes()).hexdigest()}.json"
    expected_files.append(import_path)
    before = {path: app_file(path) for path in expected_files}
    assert before[import_path] == local_source.read_bytes()
    for universe, _ in DOWNLOADS:
        documents = json.loads(before[download_path(universe)])["catalogs"]
        assert documents and all(doc["universeId"] == universe for doc in documents), universe

    def check_settings_ui():
        click("Settings")
        screen("stored reminder mode, time and leap-day policy", lambda tree: {
            "Manual only", "18:42", "March 1",
        } <= {node.get("text") for node in tree.iter("node")})

    launch_app()
    check_settings_ui()
    save_screen(output / "settings-1.0.0.png")
    shell("am", "force-stop", PACKAGE)
    before[PREFS] = app_file(PREFS)
    assert "Success" in adb("install", "-r", apks / "BirthdayReminder-Android-1.0.1-test.apk").decode()
    assert initial_install == version("1.0.1", output), "The original install timestamp changed"

    def check_files():
        for path, original in before.items():
            assert app_file(path) == original, f"Upgrade changed {path}"

    check_files()
    launch_app()
    check_settings_ui()
    save_screen(output / "settings-1.0.1.png")
    click("Catalog")
    screen("all three catalogs available offline after updating", download_names_visible)
    save_screen(output / "catalog-1.0.1.png")
    check_files()
    (output / "preserved-sha256.txt").write_text(
        "".join(f"{sha256(contents).hexdigest()}  {path}\n" for path, contents in before.items()),
        encoding="utf-8",
    )
    print("PASS: 1.0.0 Test → 1.0.1 in-place upgrade preserved both downloaded catalogs, the manually "
          "imported JSON and all preferences byte-for-byte; catalog and settings were verified offline.", flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--disposable-emulator", action="store_true", required=True)
    parser.add_argument("apks", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if "1" not in (shell("getprop", "ro.boot.qemu"), shell("getprop", "ro.kernel.qemu")):
        parser.error("This check requires a disposable Android emulator.")
    args.output.mkdir(parents=True, exist_ok=True)
    try:
        run(args.apks, args.output)
    except Exception:
        save_screen(args.output / "failure.png")
        (args.output / "logcat.txt").write_bytes(adb("logcat", "-d", "-t", "500"))
        raise


if __name__ == "__main__":
    main()
