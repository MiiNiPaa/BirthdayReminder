"""Exercise the released debug APK using ADB and the real system notification shade."""

import argparse
from datetime import datetime, timedelta
import json
from pathlib import Path
import re
import subprocess
import time
import xml.etree.ElementTree as ET

PACKAGE = "io.github.miinipaa.birthdayreminder"
MAIN = f"{PACKAGE}/.MainActivity"
ALARM = f"{PACKAGE}.DAILY_ALARM"
SINGLE = ("Aster Example",)
GROUP = SINGLE + ("Birch Example", "Cedar Example", "Dahlia Example")
CHARACTER_DESCRIPTION = "Notification check character profile."


def adb(*args, data=None, timeout=30, check=True):
    completed = subprocess.run(
        ["adb", *map(str, args)], input=data, capture_output=True, timeout=timeout, check=False
    )
    if check and completed.returncode:
        error = completed.stderr.decode(errors="replace").strip()
        output = completed.stdout.decode(errors="replace").strip()
        raise RuntimeError(f"adb {' '.join(map(str, args))}: {error or output}")
    return completed.stdout


def shell(*args, **kwargs):
    return adb("shell", *args, **kwargs).decode(errors="replace").strip()


def poll(description, predicate, timeout, interval=2):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        value = predicate()
        if value is not None and value is not False:
            return value
        time.sleep(interval)
    raise AssertionError(f"Timed out: {description}")


def device_time():
    return datetime.fromisoformat(shell("date", "+%Y-%m-%dT%H:%M:%S"))


def activity():
    return shell("dumpsys", "activity", "activities")


def notification_posted():
    return f"|{PACKAGE}|1|" in shell("cmd", "notification", "list")


def write_app_file(path, contents):
    adb("shell", "-T", f"run-as {PACKAGE} sh -c 'cat > {path}'", data=contents)


def prepare_catalog(names, mode):
    shell("pm", "clear", PACKAGE)
    shell("pm", "grant", PACKAGE, "android.permission.POST_NOTIFICATIONS")
    shell("run-as", PACKAGE, "mkdir", "-p", "files/catalog-imports", "shared_prefs")
    now = device_time()
    due = now.replace(second=0) + timedelta(minutes=1)
    if (due - now).total_seconds() < 25:
        due += timedelta(minutes=1)
    if due.date() != now.date():
        raise RuntimeError("Cannot seed today's birthdays immediately before midnight.")

    catalog = {
        "universeId": "fixture",
        "language": "EN-US",
        "timestamp": "2026-01-01T00:00:00Z",
        "name": "Emulator Universe",
        "backgroundColor": "#65379C",
        "series": [{"id": "test", "name": "Notification checks"}],
        "characters": [
            {
                "id": f"character-{index}",
                "name": name,
                "description": CHARACTER_DESCRIPTION,
                "birthday": {"month": now.month, "day": now.day},
                "seriesIds": ["test"],
            }
            for index, name in enumerate(names)
        ],
    }
    prefs = ET.Element("map")
    ET.SubElement(prefs, "string", name="mode").text = mode
    ET.SubElement(prefs, "string", name="language").text = "EN-US"
    ET.SubElement(prefs, "int", name="minutes", value=str(due.hour * 60 + due.minute))
    series = ET.SubElement(prefs, "set", name="series:7:fixture")
    ET.SubElement(series, "string").text = "test"
    write_app_file("files/catalog-imports/fixture.json", json.dumps(catalog).encode())
    write_app_file("shared_prefs/birthday-reminder.xml", ET.tostring(prefs, encoding="utf-8"))
    return due


def save_screen(destination):
    destination.write_bytes(adb("exec-out", "screencap", "-p"))


def read_screen(output_file):
    path = "/sdcard/birthday-notification-ui.xml"
    try:
        dump = shell("uiautomator", "dump", path, timeout=18, check=False)
        if "dumped to" not in dump.lower():
            return None
        xml = adb("exec-out", "cat", path)
        result = ET.fromstring(xml)
        output_file.write_bytes(xml)
        return result
    except (RuntimeError, ET.ParseError, subprocess.TimeoutExpired):
        return None


def node_by_text(tree, candidates):
    for candidate in candidates:
        for node in tree.iter("node"):
            if node.get("text") == candidate and node.get("enabled") == "true":
                return node
    return None


def tap(node):
    bounds = re.fullmatch(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", node.get("bounds", ""))
    if bounds is None:
        raise AssertionError("The on-screen target has no bounds")
    x1, y1, x2, y2 = map(int, bounds.groups())
    shell("input", "tap", (x1 + x2) // 2, (y1 + y2) // 2)


def verify_mode(mode, names, output):
    shell("cmd", "statusbar", "collapse")
    due = prepare_catalog(names, mode)
    print(f"{mode}: local alarm due at {due:%H:%M}, {len(names)} birthday(s)", flush=True)
    shell("am", "start", "-W", "-n", MAIN)
    alarm = poll("the app schedules its daily Android alarm", lambda: scheduled_alarm(), 18)
    (output / f"{mode}-alarm-before.txt").write_text(alarm, encoding="utf-8")
    if device_time() >= due or notification_posted():
        raise AssertionError(f"{mode}: setup did not finish before scheduled delivery")

    shell("input", "keyevent", "KEYCODE_HOME")
    time.sleep(1)
    shell("am", "kill", PACKAGE)
    # Android can keep the previous activity's process cached after am kill.
    # Signal only the debug app's own PID so its pending alarm stays registered.
    for pid in shell("pidof", PACKAGE, check=False).split():
        if pid.isdecimal():
            shell("run-as", PACKAGE, "kill", "-9", pid)
    poll("app process stops in background", lambda: not shell("pidof", PACKAGE, check=False), 15)
    if scheduled_alarm() is None:
        raise AssertionError(f"{mode}: stopping the process removed the pending alarm")
    if device_time() >= due:
        raise AssertionError(f"{mode}: process had not stopped before the alarm was due")
    print(f"{mode}: app process stopped on the home screen before the alarm", flush=True)

    poll(f"{mode}: notification posted from background", notification_posted, 230)
    delivered_at = device_time()
    if delivered_at < due:
        raise AssertionError(f"{mode}: system posted the daily notification before the configured time")
    delivered = shell("dumpsys", "notification", "--noredact")
    (output / f"{mode}-notification.txt").write_text(delivered, encoding="utf-8")
    (output / f"{mode}-alarm-after.txt").write_text(shell("dumpsys", "alarm"), encoding="utf-8")
    if f"{PACKAGE}/.MainActivity" in "\n".join(line for line in activity().splitlines() if "ResumedActivity" in line):
        raise AssertionError(f"{mode}: the reminder opened the app without a tap")
    print(f"{mode}: daily notification posted from the background at {delivered_at:%H:%M:%S}", flush=True)

    shell("cmd", "statusbar", "expand-notifications")
    titles = (names[0],) if len(names) == 1 else (f"{len(names)} birthdays", names[0])
    shade_xml = output / f"{mode}-shade.xml"

    def shade_target():
        tree = read_screen(shade_xml)
        return None if tree is None else node_by_text(tree, titles)

    target = poll(f"{mode}: real notification visible in Android shade", shade_target, 35)
    save_screen(output / f"{mode}-notification.png")
    tap(target)

    destination_xml = output / f"{mode}-destination.xml"
    expected = (CHARACTER_DESCRIPTION,) if len(names) == 1 else ("Today", *names)

    def destination():
        tree = read_screen(destination_xml)
        return tree is not None and all(node_by_text(tree, (text,)) is not None for text in expected)

    poll(f"{mode}: notification opens the expected app screen", destination, 35)
    save_screen(output / f"{mode}-destination.png")
    print(f"{mode}: tap opened {'the character profile' if len(names) == 1 else 'the Today list'}", flush=True)


def scheduled_alarm():
    alarm = shell("dumpsys", "alarm")
    return alarm if ALARM in alarm.split("Alarm Stats:", 1)[0] else None


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--disposable-emulator", action="store_true", required=True,
                        help="The test resets Birthday Reminder data on the emulator.")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if "1" not in (shell("getprop", "ro.boot.qemu"), shell("getprop", "ro.kernel.qemu")):
        parser.error("This check requires a disposable Android emulator.")
    args.output.mkdir(parents=True, exist_ok=True)
    sdk = shell("getprop", "ro.build.version.sdk")
    shell("input", "keyevent", "KEYCODE_WAKEUP")
    shell("wm", "dismiss-keyguard")
    shell("svc", "power", "stayon", "true")
    print(f"Android SDK {sdk}; verifying the release APK", flush=True)
    try:
        verify_mode("colored", SINGLE, args.output)
        verify_mode("standard", GROUP, args.output)
    except Exception:
        save_screen(args.output / "failure.png")
        (args.output / "failure-logcat.txt").write_bytes(
            adb("logcat", "-d", "-t", "800", check=False)
        )
        raise
    summary = (
        f"Android SDK {sdk}: both scheduled notifications were posted after the app process was stopped.\n"
        "Colored, one birthday: tap opens the character profile.\n"
        "Standard, multiple birthdays: tap opens Today.\n"
    )
    (args.output / "summary.txt").write_text(summary, encoding="utf-8")
    print(summary, end="")


if __name__ == "__main__":
    main()
