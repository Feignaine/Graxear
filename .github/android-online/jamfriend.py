"""A friend for the Jam part of the online test: starts a Jam on the real server (as its host), writes the
code to <out>/jam-code.txt and every state to <out>/jam-state.json, and does what run.sh writes into
<out>/jam-cmd.txt: add, pause, play, nocontrol, end. Uses the Linux version's WebSocket client."""

import importlib.util
import json
import os
import sys
import time

out = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("jam", os.path.join(here, "..", "..", "linux", "graxify", "jam.py"))
jam = importlib.util.module_from_spec(spec)
spec.loader.exec_module(jam)

code = jam.create("ci-friend", "Runner")
state_file = os.path.join(out, "jam-state.json")
command_file = os.path.join(out, "jam-cmd.txt")


def on_message(message):
    if message.get("type") == "state":
        with open(state_file + ".tmp", "w") as handle:
            json.dump(message, handle)
        os.replace(state_file + ".tmp", state_file)


def on_status(status):
    print("jam friend:", status, flush=True)


client = jam.JamClient(code, "ci-friend", "Runner", on_message, on_status, lambda fn: fn())
client.start()
with open(os.path.join(out, "jam-code.txt"), "w") as handle:
    handle.write(code)
print("jam friend: code", code, flush=True)

songs = [{"videoId": "UnHPk4yyPVQ", "title": "Jam Song One", "artist": "Graxify Test", "seconds": 240},
         {"videoId": "dQw4w9WgXcQ", "title": "Jam Song Two", "artist": "Graxify Test", "seconds": 213}]
deadline = time.time() + 1800
while time.time() < deadline:
    time.sleep(0.5)
    if not os.path.exists(command_file):
        continue
    with open(command_file) as handle:
        command = handle.read().strip()
    os.remove(command_file)
    print("jam friend: command", command, flush=True)
    if command == "add":
        client.send({"type": "add", "songs": songs})
    elif command == "pause":
        client.send({"type": "pause"})
    elif command == "play":
        client.send({"type": "play"})
    elif command == "nocontrol":
        client.send({"type": "settings", "guestsControl": False})
    elif command == "end":
        client.send({"type": "end"})
        time.sleep(1)
        break
client.close()
