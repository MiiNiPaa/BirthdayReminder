"""Remove catalog packages through the Android picker on a disposable emulator."""

import argparse
from hashlib import sha256
import json
from pathlib import Path
import re

from notifications import (
    MAIN, PACKAGE, adb, node_by_text, poll, read_screen, save_screen, shell, tap, wake_display, write_app_file,
)

FIRST = "00 Downloaded patch"
SECOND = "01 Downloaded universe"
KEPT = "02 Unselected download"
IMPORTED_BASE = "03 Imported base"
IMPORTED_OTHER = "04 Other import"


def catalog(universe, name, *, patch=False):
    return {
        "universeId": universe,
        "language": "EN-US",
        "timestamp": "2026-01-02T00:00:00Z" if patch else "2026-01-01T00:00:00Z",
        "name": name,
    }


def download_path(universe):
    return f"files/catalog-downloads/{sha256(universe.encode()).hexdigest()}.json"


def seed_catalogs():
    assert shell("pm", "clear", PACKAGE) == "Success", "Could not reset the disposable app"
    shell("run-as", PACKAGE, "mkdir", "-p", "files/catalog-downloads", "files/catalog-imports", "shared_prefs")
    write_app_file("shared_prefs/birthday-reminder.xml", b'<map><string name="language">EN-US</string></map>')
    imported = {
        "files/catalog-imports/base.json": catalog("overlap", IMPORTED_BASE),
        "files/catalog-imports/other.json": catalog("manual", IMPORTED_OTHER),
    }
    downloaded = {
        download_path("overlap"): {"catalogs": [catalog("overlap", FIRST, patch=True)]},
        download_path("download-only"): {"catalogs": [catalog("download-only", SECOND)]},
        download_path("keep"): {"catalogs": [catalog("keep", KEPT)]},
    }
    files = {path: json.dumps(content).encode() for path, content in (imported | downloaded).items()}
    for path, content in files.items():
        write_app_file(path, content)
    return files, {download_path("overlap"), download_path("download-only")}


def check_files(files, removed=()):
    for path, contents in files.items():
        if path in removed:
            for suffix in ("", ".bak", ".new"):
                result = shell("run-as", PACKAGE, "sh", "-c", f"'test ! -e {path}{suffix} && echo absent'")
                assert result == "absent", f"Removed package still exists: {path}{suffix}"
        else:
            assert adb("exec-out", "run-as", PACKAGE, "cat", path) == contents, f"Unexpected change to {path}"


def set_network(offline, output):
    shell("cmd", "connectivity", "airplane-mode", "enable" if offline else "disable")
    shell("svc", "wifi", "disable" if offline else "enable")
    shell("svc", "data", "disable" if offline else "enable")

    def state():
        airplane_mode = shell("settings", "get", "global", "airplane_mode_on")
        dump = shell("dumpsys", "connectivity")
        active = re.search(r"^\s*Active default network: (.+)$", dump, re.MULTILINE)
        if active and airplane_mode == ("1" if offline else "0"):
            has_network = active[1].strip().lower() not in ("none", "null")
            if has_network != offline:
                return dump
        return None

    network = poll("Android has no default network" if offline else "Android has a default network", state, 45)
    (output / "connectivity.txt").write_text(network, encoding="utf-8")


def verify_removal(offline, output):
    files, removed = seed_catalogs()
    set_network(offline, output)
    wake_display()
    shell("am", "start", "-W", "-n", MAIN)

    def screen(description, predicate):
        def match():
            tree = read_screen(output / "ui.xml")
            return predicate(tree) if tree is not None else None

        return poll(description, match, 55, interval=1)

    def click(label):
        tap(screen(f"enabled {label} control", lambda tree: node_by_text(tree, (label, label.upper()))))

    def catalog_visible(tree, names, absent):
        labels = {
            description.split(" ", 1)[1]
            for node in tree.iter("node")
            if (description := node.get("content-desc", "")).startswith(("Expand ", "Collapse "))
        }
        return set(names) <= labels and not set(absent) & labels

    def picker_visible(tree):
        labels = {node.get("text", "") for node in tree.iter("node")}
        has_repository_rows = any(re.search(r"\d+ characters? · ", label) for label in labels)
        return (all(f"{name} · Downloaded" in labels for name in (FIRST, SECOND, KEPT))
                and has_repository_rows != offline)

    click("Catalog")
    screen("both selected downloads, the unselected download and the separate import are in the catalog",
           lambda tree: catalog_visible(tree, (FIRST, SECOND, KEPT, IMPORTED_OTHER), (IMPORTED_BASE,)))
    click("Download catalogs")
    screen("the picker lists the three downloaded packages in the expected network mode", picker_visible)
    save_screen(output / "picker-before.png")
    click(f"{FIRST} · Downloaded")
    click(f"{SECOND} · Downloaded")
    click("Remove")
    screen("confirmation shows two selected downloads", lambda tree: node_by_text(
        tree, ("Remove downloaded copies of the selected catalogs (2)?",)))
    save_screen(output / "confirm-two.png")
    click("Cancel")
    screen("cancel returns to the picker", picker_visible)
    check_files(files)

    click("Remove")
    screen("confirmation shows two selected downloads again", lambda tree: node_by_text(
        tree, ("Remove downloaded copies of the selected catalogs (2)?",)))
    tap(screen("enabled confirmation button", lambda tree: next(
        (node for node in tree.iter("node") if node.get("resource-id") == "android:id/button1"
         and node.get("text", "").lower() == "remove" and node.get("enabled") == "true"), None)))
    screen("catalog shows the restored import and only the unselected download",
           lambda tree: catalog_visible(tree, (KEPT, IMPORTED_BASE, IMPORTED_OTHER), (FIRST, SECOND)))
    check_files(files, removed)
    save_screen(output / "catalog-after.png")

    shell("am", "force-stop", PACKAGE)
    shell("am", "start", "-W", "-n", MAIN)
    click("Catalog")
    screen("catalog remains correct after restarting the app",
           lambda tree: catalog_visible(tree, (KEPT, IMPORTED_BASE, IMPORTED_OTHER), (FIRST, SECOND)))
    check_files(files, removed)
    print(f"PASS {'offline' if offline else 'online'}: removed two packages, kept the unselected download "
          "and both imports byte-for-byte, restored the imported base after removal and restart", flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--disposable-emulator", action="store_true", required=True)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if "1" not in (shell("getprop", "ro.boot.qemu"), shell("getprop", "ro.kernel.qemu")):
        parser.error("This check requires a disposable Android emulator.")

    for offline in (False, True):
        output = args.output / ("offline" if offline else "online")
        output.mkdir(parents=True, exist_ok=True)
        try:
            verify_removal(offline, output)
        except Exception:
            save_screen(output / "failure.png")
            (output / "logcat.txt").write_bytes(adb("logcat", "-d", "-t", "400"))
            raise


if __name__ == "__main__":
    main()
