#!/usr/bin/env python3
"""Drives Graxify on an emulator through adb and uiautomator, for the online test.

  ui.py wait TEXT [SECONDS]     wait until TEXT is on screen
  ui.py tap TEXT [SECONDS] [last]  tap it (the lowest match on screen with "last")
  ui.py scrollto TEXT           scroll down until TEXT shows
  ui.py shot NAME               save a screenshot to out/NAME.png
  ui.py swipe DIRECTION [Y]     a quick swipe "up" or "down", starting at height Y (0 to 1) of the screen
  ui.py selected                print the text of the selected item (the current lyrics line)
  ui.py texts                   print what is on screen

TEXT matches a text or content description exactly; start it with ~ to match a part of it (any case).
Text fields are skipped, so typing a search never matches itself.
"""
import os
import re
import subprocess
import sys
import time
import xml.etree.ElementTree as ET


def adb(*args):
    return subprocess.run(["adb", *args], capture_output=True, text=True, errors="replace").stdout


def nodes():
    for _ in range(5):
        out = adb("exec-out", "uiautomator", "dump", "/dev/tty")
        start, end = out.find("<?xml"), out.rfind(">")
        if start >= 0 and end > start:
            try:
                return list(ET.fromstring(out[start:end + 1]).iter("node"))
            except ET.ParseError:
                pass
        time.sleep(1)
    return []


def matches(node, text):
    if node.get("class", "").endswith("EditText"):
        return False
    for attr in ("text", "content-desc"):
        value = node.get(attr) or ""
        if text.startswith("~"):
            if text[1:].lower() in value.lower():
                return True
        elif value == text:
            return True
    return False


def center(node):
    x1, y1, x2, y2 = map(int, re.findall(r"\d+", node.get("bounds", "[0,0][0,0]")))
    return (x1 + x2) // 2, (y1 + y2) // 2


def find(text, last=False):
    found = [n for n in nodes() if matches(n, text)]
    if not found:
        return None
    return center(max(found, key=lambda n: center(n)[1]) if last else found[0])


def texts():
    seen = []
    for n in nodes():
        for attr in ("text", "content-desc"):
            value = n.get(attr)
            if value and value not in seen:
                seen.append(value)
    return seen


def wait(text, seconds=20, last=False):
    deadline = time.time() + seconds
    while True:
        point = find(text, last)
        if point:
            return point
        if find("~isn't responding"): # the emulator's own apps; not ours
            x, y = find("Wait") or (0, 0)
            adb("shell", "input", "tap", str(x), str(y))
        if time.time() > deadline:
            print(f"NOT FOUND: {text!r}. On screen: {texts()}")
            sys.exit(1)
        time.sleep(1)


def main():
    command, args = sys.argv[1], sys.argv[2:]
    if command == "wait":
        wait(args[0], float(args[1]) if len(args) > 1 else 20)
    elif command == "tap":
        x, y = wait(args[0], float(args[1]) if len(args) > 1 else 20, last="last" in args)
        adb("shell", "input", "tap", str(x), str(y))
        time.sleep(1.2)
    elif command == "scrollto":
        down, before = True, None
        for _ in range(40):
            point = find(args[0])
            if point:
                if point[1] > 1700:  # at the bottom edge: show what sits under it too
                    adb("shell", "input", "swipe", "540", "1500", "540", "1000", "700")
                    time.sleep(1)
                return
            seen = texts()
            if seen == before:  # reached the end: look the other way
                down = not down
            before = seen
            if down:
                adb("shell", "input", "swipe", "540", "1500", "540", "1000", "700")
            else:
                adb("shell", "input", "swipe", "540", "1000", "540", "1500", "700")
            time.sleep(1)
        wait(args[0], 2)
    elif command == "tab":
        # Home tabs scroll sideways: swipe the tab row until the tab shows up.
        for i in range(6):
            point = find(args[0])
            if point:
                adb("shell", "input", "tap", str(point[0]), str(point[1]))
                time.sleep(1.2)
                return
            row = find("Songs") or find("Playlists") or find("Online") or find("Artists") or (540, 400)
            x1, x2 = ("900", "150") if i < 3 else ("150", "900")
            adb("shell", "input", "swipe", x1, str(row[1]), x2, str(row[1]), "300")
            time.sleep(1)
        x, y = wait(args[0], 5)
        adb("shell", "input", "tap", str(x), str(y))
        time.sleep(1.2)
    elif command == "shot":
        os.makedirs("out", exist_ok=True)
        with open(f"out/{args[0]}.png", "wb") as f:
            f.write(subprocess.run(["adb", "exec-out", "screencap", "-p"], capture_output=True).stdout)
    elif command == "swipe":
        width, height = map(int, re.findall(r"(\d+)x(\d+)", adb("shell", "wm", "size"))[-1])
        start = float(args[1]) if len(args) > 1 else 0.5
        end = min(0.97, start + 0.35) if args[0] == "down" else max(0.03, start - 0.35)
        adb("shell", "input", "swipe", str(width // 2), str(int(height * start)), str(width // 2), str(int(height * end)), "200")
        time.sleep(1.5)
    elif command == "selected":
        print(next((n.get("text") for n in nodes() if "true" in (n.get("selected"), n.get("checked")) and n.get("text")), ""))
    elif command == "texts":
        print(texts())
    else:
        sys.exit(f"unknown command {command}")


if __name__ == "__main__":
    main()
