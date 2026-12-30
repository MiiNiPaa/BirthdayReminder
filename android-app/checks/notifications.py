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
YESTERDAY_NAME = "Nettle Example"
CHARACTER_DESCRIPTION = "Notification check character profile."
REBOOT_PIN = "2468"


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


def set_emulator_time(target):
    # Only used by the calendar-rollover cases on disposable userdebug emulators.
    shell("su", "0", "date", target.strftime("%m%d%H%M%Y.%S"))

    def clock_matches():
        now = device_time()
        return now if timedelta(0) <= now - target < timedelta(seconds=15) else None

    return poll("the emulator clock reaches the requested date and time", clock_matches, 10)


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


def wait_for_user_boot(output, filename="emulator-boot.txt"):
    # The emulator action's boot property can be set before user 0's boot broadcast completes.
    def finished():
        log = adb("logcat", "-b", "system", "-d", "-s", "ActivityManager:I").decode(errors="replace")
        return next((line for line in log.splitlines() if "Finished processing BOOT_COMPLETED for u0" in line), None)

    line = poll("Android finishes delivering user 0's BOOT_COMPLETED broadcast", finished, 150)
    (output / filename).write_text(line + "\n", encoding="utf-8")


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


def prepare_catalog(names, mode, minimum_lead, next_day=False, minutes_before_midnight=0):
    shell("pm", "grant", PACKAGE, "android.permission.POST_NOTIFICATIONS")
    shell("run-as", PACKAGE, "mkdir", "-p", "files/catalog-imports", "shared_prefs")
    now = device_time()
    earliest = now + timedelta(seconds=minimum_lead)
    due = earliest.replace(second=0) + timedelta(minutes=1)
    midnight = (due + timedelta(days=1)).replace(hour=0, minute=0)
    if midnight - due <= timedelta(minutes=minutes_before_midnight):
        due = midnight

    birthdays = [(name, due) for name in names]
    if next_day:
        birthdays = [(YESTERDAY_NAME, due)] + [(name, due + timedelta(days=1)) for name in names]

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
                "birthday": {"month": birthday.month, "day": birthday.day},
                "seriesIds": ["test"],
            }
            for index, (name, birthday) in enumerate(birthdays)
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
    path = "/data/local/tmp/birthday-notification-ui.xml"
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


def node_center(node):
    bounds = re.fullmatch(r"\[(\d+),(\d+)\]\[(\d+),(\d+)\]", node.get("bounds", ""))
    if bounds is None:
        raise AssertionError("The on-screen target has no bounds")
    x1, y1, x2, y2 = map(int, bounds.groups())
    return (x1 + x2) // 2, (y1 + y2) // 2


def tap(node):
    shell("input", "tap", *node_center(node))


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


def start_scenario(mode, names, output, environment="screen-on"):
    reboot = environment.startswith("reboot")
    next_day = environment.startswith("reboot-next-day")
    reboot_after_delivery = environment == "reboot-delivered"
    fresh_install = environment == "deep-doze" or reboot
    wake_display()
    shell("cmd", "statusbar", "collapse")
    if fresh_install:
        wait_for_user_boot(output)
        if environment == "deep-doze":
            shell("dumpsys", "battery", "unplug")
        if next_day:
            shell("settings", "put", "global", "auto_time", "0")
            shell("settings", "put", "global", "auto_time_zone", "0")
            set_emulator_time(device_time().replace(hour=18, minute=0, second=0))
        shell("am", "wait-for-broadcast-barrier", "--flush-broadcast-loopers", timeout=60)
    else:
        shell("am", "force-stop", PACKAGE)
    minutes_before_midnight = {"reboot-late": 2, "reboot-delivered": 6}.get(environment, 0)
    due = prepare_catalog(names, mode, minimum_lead=210 if reboot and not reboot_after_delivery else 45,
                          next_day=next_day, minutes_before_midnight=minutes_before_midnight)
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
    due = start_scenario(mode, names, output, environment)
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
    delay = record_delivery(output, due)
    if screen_off:
        verify_receiver_start(output, original_pids)
    if app_is_resumed():
        raise AssertionError("the reminder opened the app without a tap")

    if deep_doze:
        shell("cmd", "deviceidle", "unforce")
    if screen_off:
        wake_display()
    target_name = verify_notification_tap(names, output)
    return f"notification observed {delay}s after the configured time; tap opened {target_name}"


def record_delivery(output, due):
    delivered_at = device_time()
    if delivered_at < due:
        raise AssertionError("system posted the daily notification before the configured time")
    delay = int((delivered_at - due).total_seconds())
    print(f"{output.name}: notification observed at {delivered_at:%H:%M:%S} (due + {delay}s)", flush=True)
    save_dump(output, "notification", "notification", "--noredact")
    save_dump(output, "alarm-after", "alarm")
    return delay


def show_notification_in_shade(names, output, excluded_name=None):
    if excluded_name is not None:
        keys = [line for line in shell("cmd", "notification", "list").splitlines() if f"|{PACKAGE}|" in line]
        (output / "birthday-notification-keys.txt").write_text("\n".join(keys) + "\n", encoding="utf-8")
        if len(keys) != 1 or f"|{PACKAGE}|1|" not in keys[0]:
            raise AssertionError("expected only one active Birthday Reminder notification")
    shell("cmd", "statusbar", "expand-notifications")
    titles = (names[0],) if len(names) == 1 else (f"{len(names)} birthdays", names[0])
    shade_xml = output / "shade.xml"

    def shade_target():
        tree = read_screen(shade_xml)
        if tree is None:
            return None
        if excluded_name is not None:
            shade_text = "\n".join(node.get("text", "") for node in tree.iter("node"))
            if excluded_name in shade_text:
                raise AssertionError("yesterday's birthday appeared in the notification shade")
            if names[0] not in shade_text:
                return None
            return node_by_text(tree, titles[:1])
        return node_by_text(tree, titles)

    target = poll("real notification visible in Android shade", shade_target, 35)
    save_screen(output / "notification.png")
    return target


def verify_notification_tap(names, output, excluded_name=None):
    tap(show_notification_in_shade(names, output, excluded_name))
    destination_xml = output / "destination.xml"
    expected = (names[0], CHARACTER_DESCRIPTION) if len(names) == 1 else ("Today", *names)

    def destination():
        tree = read_screen(destination_xml)
        return tree is not None and all(node_by_text(tree, (text,)) is not None for text in expected)

    poll("notification opens the expected app screen", destination, 35)
    save_screen(output / "destination.png")
    return "the character profile" if len(names) == 1 else "the Today list"


def reboot_device(output):
    before = int(shell("settings", "get", "global", "boot_count"))
    # Let the framework save package state during shutdown, as it does for a user restart.
    shell("svc", "power", "reboot", timeout=60, check=False)
    adb("wait-for-device", timeout=120)

    def new_boot():
        if shell("getprop", "sys.boot_completed", check=False) == "1":
            after = shell("settings", "get", "global", "boot_count", check=False)
            if after.isdecimal() and int(after) > before:
                return int(after)
        return None

    after = poll("Android boots again and increments its boot counter", new_boot, 120)
    (output / "reboot.txt").write_text(f"boot_count before={before}, after={after}\n", encoding="utf-8")
    print(f"{output.name}: Android rebooted (boot_count {before} -> {after})", flush=True)


def user_state():
    return shell("am", "get-started-user-state", "0", check=False)


def unlock_after_reboot(output):
    shell("svc", "power", "stayon", "true")
    shell("input", "keyevent", "KEYCODE_WAKEUP")
    wait_for_display("ON")
    pressed_lock_icon = False
    pin_buttons = [f"com.android.systemui:id/key{digit}" for digit in REBOOT_PIN]
    enter_button = "com.android.systemui:id/key_enter"

    def find_pin_buttons():
        nonlocal pressed_lock_icon
        tree = read_screen(output / "pin-screen.xml")
        if tree is None:
            return None
        nodes = {node.get("resource-id"): node for node in tree.iter("node")}
        if all(button in nodes for button in [*pin_buttons, enter_button]):
            return nodes
        icon = nodes.get("com.android.systemui:id/device_entry_icon_view")
        if icon is not None:
            x, y = node_center(icon)
            if not pressed_lock_icon:
                shell("input", "swipe", x, y, x, y, 800)
                pressed_lock_icon = True
            else:
                # The lock icon sits just above the bottom indication area.
                shell("input", "swipe", x, y * 11 // 10, x, y // 4, 300)
        return None

    buttons = poll("the Android PIN keypad is visible", find_pin_buttons, 35)
    if user_state() != "RUNNING_LOCKED" or notification_posted():
        raise AssertionError("the user unlocked or the notification appeared before PIN entry")
    for button in pin_buttons:
        tap(buttons[button])
    pin_submitted = time.monotonic()
    tap(buttons[enter_button])
    poll("Android unlocks credential-protected storage", lambda: user_state() == "RUNNING_UNLOCKED", 30, interval=0.5)
    return pin_submitted


def wait_locked_past_due(due, output):
    missed_at = due + timedelta(seconds=10)

    def still_locked():
        if user_state() != "RUNNING_LOCKED" or notification_posted():
            raise AssertionError("the user unlocked or the notification appeared while waiting to miss the schedule")
        now = device_time()
        return now if now >= missed_at else None

    timeout = max(0, (missed_at - device_time()).total_seconds()) + 30
    locked_at = poll("the scheduled time passes while Android stays locked", still_locked, timeout)
    (output / "missed-while-locked.txt").write_text(
        f"due={due.isoformat()}\nlocked_at={locked_at.isoformat()}\n", encoding="utf-8"
    )
    print(f"{output.name}: the scheduled time passed with user 0 still locked", flush=True)


def advance_to_next_day_while_locked(due, output):
    next_due = due + timedelta(days=1)
    before = device_time()
    after = set_emulator_time(next_due - timedelta(seconds=150))
    shell("am", "wait-for-broadcast-barrier", "--flush-broadcast-loopers", timeout=60)
    if user_state() != "RUNNING_LOCKED" or notification_posted():
        raise AssertionError("the user unlocked or a notification appeared during the date change")
    (output / "date-rollover.txt").write_text(
        f"before={before.isoformat()}\nafter={after.isoformat()}\n"
        f"yesterday_due={due.isoformat()}\ntoday_due={next_due.isoformat()}\n", encoding="utf-8"
    )
    print(f"{output.name}: emulator clock advanced to {after:%Y-%m-%d %H:%M:%S} while locked", flush=True)
    return next_due


def verify_delivery_marker(due, output, stage):
    key = f"delivered:{due.date().isoformat()}"

    def marker_present():
        contents = shell("run-as", PACKAGE, "cat", "shared_prefs/birthday-reminder.xml", check=False)
        try:
            prefs = ET.fromstring(contents)
        except ET.ParseError:
            return False
        return prefs.find(f"./boolean[@name='{key}'][@value='true']") is not None

    poll(f"the app persists its delivery marker {stage}", marker_present, 10)
    (output / f"delivery-marker-{stage}.txt").write_text(f"{key}=true\n", encoding="utf-8")


def verify_no_redelivery(due, output):
    def check_no_duplicate():
        now = device_time()
        if now.date() != due.date() or now < due:
            raise AssertionError("the test left the original calendar day or went back before the alarm time")
        if notification_posted():
            save_dump(output, "duplicate-notification", "notification", "--noredact")
            raise AssertionError("the already delivered notification was posted again after unlock")

    next_due = due + timedelta(days=1)

    def next_alarm_without_notification():
        check_no_duplicate()
        dump = shell("dumpsys", "alarm")
        return dump if pending_alarm(dump, next_due) else None

    alarm = poll("tomorrow's alarm is restored without a duplicate", next_alarm_without_notification, 90)
    (output / "alarm-next-day.txt").write_text(alarm, encoding="utf-8")
    verify_delivery_marker(due, output, "after-reboot")
    observe_until = time.monotonic() + 60

    def no_duplicate_for_full_window():
        check_no_duplicate()
        return time.monotonic() >= observe_until

    poll("the notification stays absent for 60 seconds after alarm restoration",
         no_duplicate_for_full_window, 65, interval=0.5)
    wait_for_user_boot(output, "after-reboot-boot-completed.txt")
    check_no_duplicate()
    save_dump(output, "notification-after-reboot", "notification", "--noredact")
    return "no duplicate for 60s after restoring tomorrow's alarm"


def verify_receiver_without_opening_app(output, activity_log):
    processes = save_process_events(output)
    if not any(",broadcast," in event and "ReminderReceiver}" in event for event in processes):
        raise AssertionError("the broadcast receiver did not start after reboot")
    raw = adb("logcat", "-d", "-b", "events", "-v", "time", "-s",
              "wm_create_activity", "wm_resume_activity", "wm_new_intent")
    launches = [line for line in raw.decode(errors="replace").splitlines() if PACKAGE in line]
    (output / activity_log).write_text("\n".join(launches), encoding="utf-8")
    if launches or app_is_resumed():
        raise AssertionError("Birthday Reminder opened without user interaction")


def verify_reboot(mode, names, output, environment):
    late_unlock = environment.endswith("-late")
    next_day = environment.startswith("reboot-next-day")
    reboot_after_delivery = environment == "reboot-delivered"
    shell("svc", "power", "stayon", "true")
    due = start_scenario(mode, names, output, environment=environment)

    def go_home():
        if not app_is_resumed():
            return True
        shell("input", "keyevent", "KEYCODE_HOME")
        return False

    poll("app is in the background before reboot", go_home, 15)
    if reboot_after_delivery:
        remaining = max(0, (due - device_time()).total_seconds())
        poll("notification is posted before reboot", notification_posted, remaining + 180)
        record_delivery(output, due)
        verify_delivery_marker(due, output, "before-reboot")
        show_notification_in_shade(names, output)
        shell("cmd", "statusbar", "collapse")
    shell("locksettings", "set-pin", REBOOT_PIN)
    save_dump(output, "package-before-reboot", "package", PACKAGE)
    if reboot_after_delivery and not notification_posted():
        raise AssertionError("the original notification was no longer active before reboot")
    reboot_device(output)

    poll("user 0 stays locked before entering the PIN", lambda: user_state() == "RUNNING_LOCKED", 20)
    package = shell("dumpsys", "package", PACKAGE)
    (output / "package-after-reboot.txt").write_text(package, encoding="utf-8")
    if not re.search(r"^\s*User 0: .*\bstopped=false\b", package, re.MULTILINE):
        raise AssertionError("the app did not retain its launched package state across reboot")
    delivery_due = advance_to_next_day_while_locked(due, output) if next_day else due
    if late_unlock:
        wait_locked_past_due(delivery_due, output)
    save_dump(output, "user-before-unlock", "user")
    alarm = shell("dumpsys", "alarm")
    (output / "alarm-before-unlock.txt").write_text(alarm, encoding="utf-8")
    if pending_alarm(alarm, due) or pending_alarm(alarm, delivery_due) or notification_posted():
        raise AssertionError("the app's alarm or notification was present before the first unlock")
    pin_submitted = unlock_after_reboot(output)
    if reboot_after_delivery:
        save_dump(output, "user-after-unlock", "user")
        result = verify_no_redelivery(due, output)
        verify_receiver_without_opening_app(output, "app-activities-after-reboot.txt")
        return result
    if late_unlock:
        poll("missed notification appears after the late unlock", notification_posted, 60, interval=0.5)
        catchup_delay = time.monotonic() - pin_submitted
        (output / "catchup-delay.txt").write_text(f"seconds_from_pin_submission={catchup_delay:.1f}\n", encoding="utf-8")
        record_delivery(output, delivery_due)
        save_dump(output, "user-after-unlock", "user")
        wait_for_user_boot(output, "after-reboot-boot-completed.txt")
        next_due = delivery_due + timedelta(days=1)
        (output / "alarm-next-day.txt").write_text(wait_for_alarm(next_due), encoding="utf-8")
        reminder = "today's missed notification" if next_day else "missed notification"
        result = f"{reminder} observed {catchup_delay:.1f}s after PIN submission; next day's alarm registered"
        if next_day:
            result = f"no yesterday reminder; {result}"
    else:
        save_dump(output, "user-after-unlock", "user")
        wait_for_user_boot(output, "after-reboot-boot-completed.txt")
        (output / "alarm-restored.txt").write_text(wait_for_alarm(delivery_due), encoding="utf-8")
        remaining = (delivery_due - device_time()).total_seconds()
        if remaining <= 0:
            raise AssertionError("first unlock and alarm restoration did not finish before scheduled delivery")
        print(f"{output.name}: Android restored the alarm after unlocking", flush=True)

        def posted_on_schedule():
            if not notification_posted():
                return False
            if device_time() < delivery_due:
                raise AssertionError("a notification appeared after unlocking before today's scheduled time")
            return True

        poll("notification posted at the restored schedule", posted_on_schedule, remaining + 300)
        delay = record_delivery(output, delivery_due)
        result = f"alarm restored after unlock; notification observed {delay}s after the configured time"
        if next_day:
            result = f"no yesterday reminder; today's notification observed {delay}s after the configured time"

    verify_receiver_without_opening_app(output, "app-activities-before-tap.txt")
    target_name = verify_notification_tap(names, output, excluded_name=YESTERDAY_NAME if next_day else None)
    return f"{result}; tap opened {target_name}"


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
    modes = (("colored", SINGLE), ("standard", GROUP))
    scenarios = {
        "background": [
            (f"{environment}-{mode}", verify_mode, (mode, names), {"environment": environment})
            for environment in ("screen-on", "screen-off") for mode, names in modes
        ] + [("force-stop", verify_force_stop, (), {})],
        **{
            f"doze-{mode}": [(f"deep-doze-{mode}", verify_mode, (mode, names), {"environment": "deep-doze"})]
            for mode, names in modes
        },
        **{
            f"{suite}-{mode}": [(f"{suite}-{mode}", verify_reboot, (mode, names), {"environment": suite})]
            for suite in ("reboot", "reboot-late", "reboot-next-day", "reboot-next-day-late", "reboot-delivered")
            for mode, names in modes
        },
    }
    parser.add_argument("--suite", choices=scenarios, default="background",
                        help="Run each Doze or reboot suite on a fresh emulator.")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    if "1" not in (shell("getprop", "ro.boot.qemu"), shell("getprop", "ro.kernel.qemu")):
        parser.error("This check requires a disposable Android emulator.")
    args.output.mkdir(parents=True, exist_ok=True)
    sdk = shell("getprop", "ro.build.version.sdk")
    shell("svc", "power", "stayon", "false")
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
            try:
                for service in ("alarm", "power", "display", "activity", "deviceidle", "battery", "user"):
                    save_dump(output, f"failure-{service}", service)
                save_process_events(output)
                (output / "failure-logcat.txt").write_bytes(adb("logcat", "-d", "-b", "all", "-t", "1500"))
            except (RuntimeError, subprocess.TimeoutExpired) as diagnostic_error:
                print(f"{name}: could not collect diagnostics: {diagnostic_error}", flush=True)
        finally:
            if args.suite.startswith("doze-"):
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
