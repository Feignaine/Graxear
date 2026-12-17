#!/bin/bash
# Online test on an emulator: connects Graxear to a Navidrome server (running on the host, 10.0.2.2 from the
# emulator), plays an album from it, then finds and plays an internet radio station. Screenshots go to out/.
set -u
PKG=io.github.feignaine.graxear
mkdir -p out
failures=0
ui() { python3 .github/android-online/ui.py "$@" || { echo "FAIL: ui $*"; failures=$((failures + 1)); }; }
pass() { echo "PASS: $*"; }
fail() { echo "FAIL: $*"; failures=$((failures + 1)); }
# "PlaybackState {state=PLAYING(3), ..." (newer Android) or "PlaybackState {state=3, ..." (older).
session_state() { adb shell dumpsys media_session | grep -oE 'PlaybackState \{state=[A-Z_]*\(?[0-9]+' | head -1 | grep -oE '[0-9]+$'; }
expect_playing() {
  local state=""
  for _ in $(seq 1 20); do
    state=$(session_state)
    [ "$state" = "3" ] && break
    sleep 1
  done
  if [ "$state" = "3" ]; then pass "$1 is playing"; else fail "$1 is not playing (session state '$state')"; fi
}

adb install -r android/app/build/outputs/apk/debug/app-debug.apk
adb shell pm grant $PKG android.permission.READ_MEDIA_AUDIO
adb shell pm grant $PKG android.permission.POST_NOTIFICATIONS
adb logcat -c
adb shell am start -W -n $PKG/.MainActivity
sleep 6
ui shot 01-start

echo "== Music server =="
ui tap Settings
ui scrollto "Music server"
ui shot 02-settings
ui tap Connect
ui tap "Server address"
adb shell input text "http://10.0.2.2:4533"
ui tap Username
adb shell input text "graxear"
ui tap Password
adb shell input text "graxearTest1"
adb shell input keyevent 66
sleep 1
ui shot 03-server-dialog
ui tap Connect
if python3 .github/android-online/ui.py wait "3 songs on the server" 60; then pass "server songs loaded"; else fail "server songs not loaded"; fi
ui shot 04-server-connected
adb shell input keyevent 4
sleep 1
ui tap Albums
ui tap "Server Album" 30
ui shot 05-server-album
ui tap Play
expect_playing "server song"
sleep 4
ui shot 06-server-playing
if docker logs navidrome 2>&1 | grep -q "/rest/stream"; then pass "the server streamed a song"; else fail "the server got no stream request"; fi

echo "== Shuffle =="
# With shuffle on, all three songs must play, whichever comes first, and Play must leave shuffle on.
now_playing() { adb shell dumpsys media_session | grep -o 'description=Cloud Song [0-9]' | head -1; }
ui tap Shuffle
sleep 2
seen=$(now_playing)
for _ in 1 2; do adb shell input keyevent 87; sleep 2; seen="$seen
$(now_playing)"; done
if [ "$(echo "$seen" | sort -u | grep -c Cloud)" = "3" ]; then pass "shuffle played all three songs"; else fail "shuffle played:" $seen; fi

echo "== Radio =="
adb shell input keyevent 4
sleep 1
ui tap Radio
ui tap "Search stations"
adb shell input text "groove%ssalad"
adb shell input keyevent 66
ui wait "~Groove Salad" 60
ui shot 07-radio-list
ui tap "~Groove Salad"
expect_playing "radio station"
sleep 8
ui tap "~Groove Salad" 10 last
sleep 2
if python3 .github/android-online/ui.py wait "● LIVE" 10; then pass "player shows LIVE"; else fail "player does not show LIVE"; fi
ui shot 08-radio-player
adb shell dumpsys media_session | grep -i -m3 "metadata\|description" | tee out/radio-metadata.txt

echo "== Saved stations =="
adb shell input keyevent 4
sleep 1
ui tap "Save station"
ui tap Saved
if python3 .github/android-online/ui.py wait "~Groove Salad" 10; then pass "station saved"; else fail "station not in Saved"; fi
ui shot 09-radio-saved

echo "== Calls =="
# The helper app behaves like Discord or WhatsApp: it takes the audio focus and switches to call mode.
call() { adb shell am start -W -n io.github.feignaine.fakecall/.Main --es do "$1" > /dev/null; sleep "${2:-5}"; }
expect_state() { local s; s=$(session_state); if [ "$s" = "$1" ]; then pass "$2"; else fail "$2 (session state '$s')"; fi; }
# Graxear's own audio player as Android sees it: usage, state and whether it is muted.
graxear_audio() {
  local uid; uid=$(adb shell pm list packages -U $PKG | grep -oE 'uid:[0-9]+' | head -1 | cut -d: -f2)
  adb shell dumpsys audio | grep 'AudioPlaybackConfiguration' | grep "u/pid:$uid/" | grep 'state:started' | tail -1
}
adb install -r fakecall.apk
# A song from the server: public radio stations sometimes refuse GitHub's computers.
ui tap Albums
ui tap "Server Album"
ui tap Play
expect_playing "song before the calls"
adb shell input keyevent 4 # back to the home page, which has the Settings button
call call
expect_state 2 "setting off: a call pauses the music"
call end
adb shell am start -W -n $PKG/.MainActivity > /dev/null # the helper app covers the screen
sleep 2
ui tap Settings
ui tap "Keep playing during calls"
ui shot 11-settings-calls
adb shell input keyevent 4
for kind in call call-transient; do
  adb shell input keyevent 126
  expect_playing "song before $kind"
  call $kind 6
  adb shell dumpsys audio > "out/audio-$kind.txt"
  grep -iq "mode.*MODE_IN_COMMUNICATION" "out/audio-$kind.txt" || fail "the helper app is not in call mode"
  expect_state 3 "setting on: music goes on during $kind"
  line=$(graxear_audio); echo "audio: $line"
  if echo "$line" | grep -q USAGE_UNKNOWN; then pass "sound is really coming out during $kind"; else fail "no sound during $kind"; fi
  call end 9
  expect_state 3 "music goes on after $kind"
  line=$(graxear_audio); echo "audio: $line"
  if echo "$line" | grep -q USAGE_MEDIA; then pass "normal sound after $kind"; else fail "not back to normal after $kind"; fi
done
call video
expect_state 2 "setting on: another app's video still pauses the music"
call end 1
adb shell am start -W -n $PKG/.MainActivity > /dev/null
sleep 2

echo "== Indonesian =="
ui tap Settings
ui tap "Bahasa Indonesia" 10
sleep 1
ui scrollto "3 lagu di server"
ui shot 10-settings-id

adb logcat -d > out/logcat.txt
if grep -E "FATAL EXCEPTION" -A 30 out/logcat.txt; then fail "the app crashed"; fi
grep -iE "ExoPlayer|PlaybackException" out/logcat.txt | grep -iE "error" | head -20 || true
docker logs navidrome > out/navidrome.txt 2>&1 || true
echo "failures: $failures"
exit $failures
