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


def app_is_resumed():
    return any(PACKAGE in line and "resumedactivity" in line.lower()
               for line in activity().splitlines())


def notification_posted():
    return f"|{PACKAGE}|1|" in shell("cmd", "notification", "list")


def app_pids():
    return shell("pidof", PACKAGE, check=False).split()


def internal_display():
    dump = shell("dumpsys", "display")
    return re.search(
        r"^\s*DisplayDeviceInfo\{[^\n]*\btype INTERNAL\b[^\n]*\bcommittedState (\w+)[^\n]*",
        dump,
        re.MULTILINE,
    )


def wait_for_display(state):
    def match():
        display = internal_display()
        return display[0].strip() if display and display[1] == state else None

    return poll(f"display reports {state}", match, 12)


def wake_display():
    shell("input", "keyevent", "KEYCODE_WAKEUP")
    wait_for_display("ON")
    shell("wm", "dismiss-keyguard")


def save_dump(output, name, *args):
    (output / f"{name}.txt").write_bytes(adb("shell", "dumpsys", *args))


def wait_for_user_boot(output):
    # The emulator action's boot property can be set before user 0's boot broadcast completes.
    def finished():
        log = adb("logcat", "-b", "system", "-d", "-s", "ActivityManager:I").decode(errors="replace")
        return next((line for line in log.splitlines() if "Finished processing BOOT_COMPLETED for u0" in line), None)

    line = poll("Android finishes delivering user 0's BOOT_COMPLETED broadcast", finished, 150)
    (output / "emulator-boot.txt").write_text(line + "\n", encoding="utf-8")


def deep_doze_power():
    power = shell("dumpsys", "power")
    if ("mIsPowered=false" in power and "mDeviceIdleMode=true" in power
            and shell("cmd", "deviceidle", "get", "deep") == "IDLE"):
        return power
    return None


def save_doze_state(output, stage, power):
    (output / f"power-{stage}.txt").write_text(power + "\n", encoding="utf-8")
    save_dump(output, f"deviceidle-{stage}", "deviceidle")
    save_dump(output, f"battery-{stage}", "battery")


def enter_deep_doze(output):
    whitelist = shell("cmd", "deviceidle", "whitelist")
    (output / "deviceidle-whitelist.txt").write_text(whitelist + "\n", encoding="utf-8")
    if PACKAGE in whitelist:
        raise AssertionError("the app is exempt from Doze on this emulator")
    shell("cmd", "deviceidle", "force-idle", "deep")
    power = poll("the unplugged emulator enters deep Doze (IDLE)", deep_doze_power, 15)
    save_doze_state(output, "before", power)
    print(f"{output.name}: emulator running on battery in deep Doze (IDLE)", flush=True)


def save_process_events(output):
    raw = adb("logcat", "-d", "-b", "events", "-v", "time", "-s", "am_proc_start", "am_proc_died")
    events = [line for line in raw.decode(errors="replace").splitlines() if PACKAGE in line]
    (output / "process-events.txt").write_text("\n".join(events) + "\n", encoding="utf-8")
    return events


def verify_receiver_start(output, original_pids):
    events = save_process_events(output)
    original_pids = "|".join(map(re.escape, original_pids))
    death = re.compile(rf"am_proc_died\s*\([^)]*\): \[\d+,(?:{original_pids}),{re.escape(PACKAGE)},")
    for index, event in enumerate(events):
        if death.search(event):
            if any("am_proc_start" in later and ",broadcast," in later and "ReminderReceiver}" in later
                   for later in events[index + 1:]):
                return
    raise AssertionError("Android did not log a cold start for ReminderReceiver after the original process exited")


def write_app_file(path, contents):
    adb("shell", "-T", f"run-as {PACKAGE} sh -c 'cat > {path}'", data=contents)


def prepare_catalog(names, mode):
    shell("pm", "grant", PACKAGE, "android.permission.POST_NOTIFICATIONS")
    shell("run-as", PACKAGE, "mkdir", "-p", "files/catalog-imports", "shared_prefs")
    now = device_time()
    due = now.replace(second=0) + timedelta(minutes=1)
    if (due - now).total_seconds() < 45:
        due += timedelta(minutes=1)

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
                "birthday": {"month": due.month, "day": due.day},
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


def pending_alarm(dump, due):
    # A canceled alarm's tag can still appear under Removal history or Alarm Stats.
    pending = dump.split("LazyAlarmStore stats:", 1)[0]
    for alarm in re.finditer(rf"tag=\*walarm\*:{re.escape(ALARM)}\s*\n\s*type=RTC_WAKEUP ([^\n]+)", pending):
        if f"origWhen={due:%Y-%m-%d %H:%M:%S}." in alarm[1]:
            return True
    return False


def wait_for_alarm(due):
    def match():
        dump = shell("dumpsys", "alarm")
        return dump if pending_alarm(dump, due) else None

    return poll("the app's daily Android alarm for the configured time", match, 18)


def start_scenario(mode, names, output, fresh_install=False):
    wake_display()
    shell("cmd", "statusbar", "collapse")
    if fresh_install:
        wait_for_user_boot(output)
        shell("dumpsys", "battery", "unplug")
        shell("am", "wait-for-broadcast-barrier", "--flush-broadcast-loopers", timeout=60)
    else:
        shell("am", "force-stop", PACKAGE)
    due = prepare_catalog(names, mode)
    print(f"{output.name}: local alarm due at {due:%H:%M}, {len(names)} birthday(s)", flush=True)
    shell("am", "start", "-W", "-n", MAIN)
    if fresh_install:
        shell("am", "wait-for-broadcast-barrier", "--flush-broadcast-loopers", timeout=60)
    (output / "alarm-before.txt").write_text(wait_for_alarm(due), encoding="utf-8")
    if device_time() >= due or notification_posted():
        raise AssertionError("setup did not finish before scheduled delivery")
    return due


def verify_mode(mode, names, output, environment):
    screen_off = environment != "screen-on"
    deep_doze = environment == "deep-doze"
    due = start_scenario(mode, names, output, fresh_install=deep_doze)
    original_pids = app_pids()
    if not original_pids:
        raise AssertionError("the launched app process was not found")
    shell("input", "keyevent", "KEYCODE_HOME")
    poll("app goes to the background", lambda: not app_is_resumed(), 15)
    if screen_off:
        shell("input", "keyevent", "KEYCODE_SLEEP")
        display = wait_for_display("OFF")
        (output / "display-before.txt").write_text(display + "\n", encoding="utf-8")
        # Terminate only the app process, leaving the package and its PendingIntent active.
        for pid in app_pids():
            shell("run-as", PACKAGE, "kill", "-9", pid, check=False)
        poll("the background app process has exited", lambda: not app_pids(), 12)
        print(f"{output.name}: display OFF and original PID(s) {', '.join(original_pids)} exited", flush=True)
    if deep_doze:
        alarm = shell("dumpsys", "alarm")
        (output / "alarm-before-doze.txt").write_text(alarm, encoding="utf-8")
        if not pending_alarm(alarm, due):
            raise AssertionError("the configured alarm disappeared before deep Doze")
        enter_deep_doze(output)

    alarm = shell("dumpsys", "alarm")
    (output / "alarm-background.txt").write_text(alarm, encoding="utf-8")
    if not pending_alarm(alarm, due):
        raise AssertionError("the configured alarm disappeared before delivery")
    if device_time() >= due:
        raise AssertionError("the background state was not established before the alarm was due")

    def posted():
        is_posted = notification_posted()
        power = None
        if deep_doze:
            power = deep_doze_power()
            if power is None:
                raise AssertionError("the emulator left deep Doze or switched to external power before delivery")
        if screen_off:
            if device_time() < due and app_pids():
                raise AssertionError("the package started another process before the alarm was due")
            display = internal_display()
            if display is None or display[1] != "OFF":
                raise AssertionError("the display was no longer OFF while checking delivery")
            if is_posted:
                (output / "display-at-delivery.txt").write_text(display[0].strip() + "\n", encoding="utf-8")
                if deep_doze:
                    save_doze_state(output, "at-delivery", power)
                else:
                    save_dump(output, "power-at-delivery", "power")
        return is_posted

    poll("notification posted by the scheduled alarm", posted, 300 if deep_doze else 230)
    delivered_at = device_time()
    if delivered_at < due:
        raise AssertionError("system posted the daily notification before the configured time")
    delay = int((delivered_at - due).total_seconds())
    print(f"{output.name}: notification observed at {delivered_at:%H:%M:%S} (due + {delay}s)", flush=True)
    save_dump(output, "notification", "notification", "--noredact")
    save_dump(output, "alarm-after", "alarm")
    if screen_off:
        verify_receiver_start(output, original_pids)
    if app_is_resumed():
        raise AssertionError("the reminder opened the app without a tap")

    if deep_doze:
        shell("cmd", "deviceidle", "unforce")
    if screen_off:
        wake_display()
    shell("cmd", "statusbar", "expand-notifications")
    titles = (names[0],) if len(names) == 1 else (f"{len(names)} birthdays", names[0])
    shade_xml = output / "shade.xml"

    def shade_target():
        tree = read_screen(shade_xml)
        return None if tree is None else node_by_text(tree, titles)

    target = poll("real notification visible in Android shade", shade_target, 35)
    save_screen(output / "notification.png")
    tap(target)

    destination_xml = output / "destination.xml"
    expected = (CHARACTER_DESCRIPTION,) if len(names) == 1 else ("Today", *names)

    def destination():
        tree = read_screen(destination_xml)
        return tree is not None and all(node_by_text(tree, (text,)) is not None for text in expected)

    poll("notification opens the expected app screen", destination, 35)
    save_screen(output / "destination.png")
    target_name = "the character profile" if len(names) == 1 else "the Today list"
    return f"notification observed {delay}s after the configured time; tap opened {target_name}"


def verify_force_stop(output):
    due = start_scenario("colored", SINGLE, output)
    shell("am", "force-stop", PACKAGE)
    package = shell("dumpsys", "package", PACKAGE)
    (output / "package-after.txt").write_text(package, encoding="utf-8")
    if not re.search(r"^\s*User 0: .*\bstopped=true\b", package, re.MULTILINE):
        raise AssertionError("force-stop did not mark the package as stopped")

    def removed():
        dump = shell("dumpsys", "alarm")
        return dump if not pending_alarm(dump, due) else None

    alarm = poll("force-stop removes the registered alarm", removed, 12)
    (output / "alarm-after.txt").write_text(alarm, encoding="utf-8")
    if device_time() >= due or notification_posted():
        raise AssertionError("could not demonstrate cancellation before delivery")
    return "Android marked the package stopped and canceled its pending alarm before delivery"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--disposable-emulator", action="store_true", required=True,
                        help="The test replaces Birthday Reminder fixture data on the emulator.")
    parser.add_argument("--suite", choices=("background", "doze-colored", "doze-standard"),
                        default="background", help="Run each Doze suite on a fresh emulator.")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if "1" not in (shell("getprop", "ro.boot.qemu"), shell("getprop", "ro.kernel.qemu")):
        parser.error("This check requires a disposable Android emulator.")
    args.output.mkdir(parents=True, exist_ok=True)
    sdk = shell("getprop", "ro.build.version.sdk")
    shell("svc", "power", "stayon", "false")
    modes = (("colored", SINGLE), ("standard", GROUP))
    scenarios = {
        "background": [
            (f"{environment}-{mode}", verify_mode, (mode, names), {"environment": environment})
            for environment in ("screen-on", "screen-off") for mode, names in modes
        ] + [("force-stop", verify_force_stop, (), {})],
        **{
            f"doze-{mode}": [
                (f"deep-doze-{mode}", verify_mode, (mode, names), {"environment": "deep-doze"}),
            ]
            for mode, names in modes
        },
    }
    lines = [f"Android SDK {sdk}; verifying the release APK"]
    failed = False
    for name, check, arguments, options in scenarios[args.suite]:
        output = args.output / name
        output.mkdir(exist_ok=True)
        try:
            result = f"PASS {name}: {check(*arguments, output=output, **options)}"
        except (AssertionError, RuntimeError, subprocess.TimeoutExpired) as error:
            failed = True
            result = f"FAIL {name}: {error}"
            for service in ("alarm", "power", "display", "activity", "deviceidle", "battery"):
                save_dump(output, f"failure-{service}", service)
            save_process_events(output)
            (output / "failure-logcat.txt").write_bytes(adb("logcat", "-d", "-b", "all", "-t", "1500"))
        finally:
            if args.suite != "background":
                shell("cmd", "deviceidle", "unforce")
                shell("dumpsys", "battery", "reset")
        print(result, flush=True)
        lines.append(result)
    summary = "\n".join(lines) + "\n"
    (args.output / "summary.txt").write_text(summary, encoding="utf-8")
    if failed:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
