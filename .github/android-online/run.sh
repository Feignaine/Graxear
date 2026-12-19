#!/bin/bash
# Online test on an emulator: connects Graxify to a Navidrome server (running on the host, 10.0.2.2 from the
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
# Back to the home page (its tabs scroll sideways); restarts the app if it was left.
is_home() { python3 .github/android-online/ui.py texts | python3 -c "import ast,sys; t=ast.literal_eval(sys.stdin.read()); sys.exit(0 if 'Graxify' in t and any(x in t for x in ('Albums','Artists','Songs','Playlists','Online','Radio')) else 1)"; }
home() {
  for _ in 1 2 3 4 5; do
    is_home && return
    python3 .github/android-online/ui.py texts | grep -q "Google app" && break
    adb shell input keyevent 4; sleep 1
  done
  is_home || { adb shell am start -W -n $PKG/.MainActivity > /dev/null; sleep 2; }
}
tab() { ui tab "$1"; }
expect_playing() {
  local state=""
  for _ in $(seq 1 20); do
    state=$(session_state)
    [ "$state" = "3" ] && break
    sleep 1
  done
  if [ "$state" = "3" ]; then pass "$1 is playing"; else fail "$1 is not playing (session state '$state')"; fi
}

adb install -r android/app/build/outputs/apk/release/app-release.apk
adb shell pm grant $PKG android.permission.READ_MEDIA_AUDIO
adb shell pm grant $PKG android.permission.POST_NOTIFICATIONS
# Two songs on the phone: one with timed lyrics inside, one whose lyrics are only on lrclib.net.
adb push local-music /sdcard/Music/
adb shell content call --method scan_volume --uri content://media --arg external_primary > /dev/null
# No "Pixel Launcher isn't responding" dialogs over the app on a slow emulator.
adb shell settings put global hide_error_dialogs 1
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
adb shell input text "graxify"
ui tap Password
adb shell input text "graxifyTest1"
adb shell input keyevent 66
sleep 1
ui shot 03-server-dialog
ui tap Connect
if python3 .github/android-online/ui.py wait "3 songs on the server" 60; then pass "server songs loaded"; else fail "server songs not loaded"; fi
ui shot 04-server-connected
# Smart autoplay stays off until the YouTube part, so the songs from the server play as they are.
ui scrollto "Smart autoplay"
ui tap "Smart autoplay"
adb shell input keyevent 4
sleep 1
tab Albums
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

echo "== Calls =="
# The helper app behaves like Discord or WhatsApp: it takes the audio focus and switches to call mode.
call() { adb shell am start -W -n io.github.feignaine.fakecall/.Main --es do "$1" > /dev/null; sleep "${2:-5}"; }
expect_state() { local s; s=$(session_state); if [ "$s" = "$1" ]; then pass "$2"; else fail "$2 (session state '$s')"; fi; }
# Graxify's own audio player as Android sees it: usage, state and whether it is muted.
graxify_audio() {
  local uid; uid=$(adb shell pm list packages -U $PKG | grep -oE 'uid:[0-9]+' | head -1 | cut -d: -f2)
  adb shell dumpsys audio | grep 'AudioPlaybackConfiguration' | grep "u/pid:$uid/" | grep 'state:started' | tail -1
}
adb install -r fakecall.apk
# A song from the server: public radio stations sometimes refuse GitHub's computers.
home
tab Albums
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
  line=$(graxify_audio); echo "audio: $line"
  if echo "$line" | grep -q USAGE_UNKNOWN; then pass "sound is really coming out during $kind"; else fail "no sound during $kind"; fi
  call end 9
  expect_state 3 "music goes on after $kind"
  line=$(graxify_audio); echo "audio: $line"
  if echo "$line" | grep -q USAGE_MEDIA; then pass "normal sound after $kind"; else fail "not back to normal after $kind"; fi
done
call video
expect_state 2 "setting on: another app's video still pauses the music"
call end 1
adb shell am start -W -n $PKG/.MainActivity > /dev/null
sleep 2

echo "== Radio =="
home
tab Radio
ui wait "~Prambors" 60
first=$(python3 .github/android-online/ui.py texts | python3 -c "import ast,sys; t=ast.literal_eval(sys.stdin.read()); i=t.index('Popular'); print(next(x for x in t[i+1:] if x not in ('Saved',)))")
if echo "$first" | grep -qi prambors; then pass "the Indonesia list starts with Prambors"; else fail "the Indonesia list starts with '$first'"; fi
ui shot 07a-radio-indonesia
ui tap "~Prambors"
sleep 8
echo "Prambors session state: $(session_state) (3 = playing; GitHub's computers abroad may be refused)"
ui tap Popular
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
home
ui tap "Save station"
ui tap Saved
if python3 .github/android-online/ui.py wait "~Groove Salad" 10; then pass "station saved"; else fail "station not in Saved"; fi
ui shot 09-radio-saved

echo "== Swiping, file name and sound device =="
see() { if python3 .github/android-online/ui.py wait "$1" "${3:-15}"; then pass "$2"; else fail "$2"; fi; }
home
tab Albums
ui tap "Album Lokal"
ui tap Play
expect_playing "song on the phone"
ui swipe up 0.94
see "Now playing" "swiping up on the mini player opens the player"
see "01 - Lagu Lokal.flac" "the player shows the file name"
see "Phone speaker" "the player shows the sound device"
ui shot 12-player
ui swipe down 0.3
if python3 .github/android-online/ui.py texts | grep -q "Now playing"; then fail "swiping down does not close the player"; else pass "swiping down closes the player"; fi
ui swipe up 0.94
ui swipe up 0.7
see "Lyrics options" "swiping up in the player opens the lyrics"

echo "== Lyrics =="
# The line numbers count up every 4 seconds, so the highlighted line tells the time it was sung.
line_number() { python3 .github/android-online/ui.py selected | grep -oE '[0-9]+' | sed 's/^0*//'; }
check_lyrics() {
  local first second
  first=$(line_number); sleep 10; second=$(line_number)
  if [ -n "$first" ] && [ -n "$second" ] && [ "$second" -gt "$first" ] && [ "$second" -le $((first + 6)) ]; then
    pass "$1: the highlight follows the song ($first, then $second)"
  else fail "$1: the highlight does not follow the song ('$first', then '$second')"; fi
}
check_lyrics "lyrics inside the file"
ui shot 13-lyrics-local
next=$(printf 'Baris %02d' $(($(line_number) + 3)))
ui tap "$next"
tapped=$(line_number)
if [ "$tapped" -ge "${next#Baris }" ] 2> /dev/null || [ "$tapped" = "$(echo "${next#Baris }" | sed 's/^0*//')" ]; then pass "tapping a line jumps to it"; else fail "tapped '$next', now at '$tapped'"; fi
ui swipe down 0.09
ui shot 14-after-lyrics
if python3 .github/android-online/ui.py texts | grep -q "Now playing"; then pass "swiping down on the title closes the lyrics"; else fail "swiping down does not close the lyrics"; fi
home
ui tap Settings
ui scrollto "Folder with .lrc files"
ui tap Choose
ui tap "~use this folder"
ui tap "~allow"
see "~Music" "the .lrc folder is chosen"
ui shot 14b-lrc-folder
home
ui tap Songs
ui tap "Punya LRC"
ui swipe up 0.94
ui tap Lyrics
see "~Samping 0" "lyrics from an .lrc file next to the song"
check_lyrics "the .lrc file"
see "Lyrics options" "lyrics menu"
ui tap "Lyrics options"
ui tap "Adjust timing"
before=$(line_number)
for _ in 1 2 3 4 5 6 7 8; do ui tap Earlier; done # 4 seconds: one line further, besides the time that passed
see "+4.0 s" "the timing can be adjusted"
echo "line before: $before, after: $(line_number)"
ui shot 14c-timing
home
tab Albums
ui tap "Server Album"
ui tap "Cloud Song 1"
ui swipe up 0.94
ui tap Lyrics
see "~Baris 0" "lyrics from the music server"
check_lyrics "lyrics from the server"
home
tab Albums
ui tap "A Night at the Opera"
ui tap Play
ui swipe up 0.94
ui tap Lyrics
see "~Is this the real life" "lyrics from lrclib.net" 40
sleep 12
ui shot 15-lyrics-online
if [ -n "$(python3 .github/android-online/ui.py selected)" ]; then pass "online lyrics are timed"; else fail "online lyrics are not timed"; fi
# Without a connection they must still be there.
adb shell svc wifi disable; adb shell svc data disable
adb shell am force-stop $PKG
sleep 2
adb shell am start -W -n $PKG/.MainActivity > /dev/null
ui tap Albums 30
ui tap "A Night at the Opera"
ui tap Play
ui swipe up 0.94
ui tap Lyrics
see "~Is this the real life" "lyrics found earlier work offline"
adb shell svc wifi enable; adb shell svc data enable
sleep 10
adb shell input keyevent 3
sleep 2
adb shell am start -W -n $PKG/.MainActivity > /dev/null # coming back retries the server

echo "== Appearance =="
home
ui tap Settings
ui tap Appearance
ui shot 20-appearance
ui tap Light
ui shot 21-light
ui tap Monet
ui shot 22-light-monet
ui tap Dark
ui shot 23-dark-monet
ui tap "Black (OLED)"
ui tap "Album cover"
ui shot 24-black-cover
ui tap Custom
ui tap "Color 9"
ui tap Dark
ui shot 25-dark-custom
ui scrollto "Floating card"
ui tap Thick
ui shot 26-bar-thick
ui tap "Floating card"
ui scrollto "Tinted mini player"
ui tap "Tinted mini player"
ui shot 27-mini-floating
adb shell input keyevent 4
adb shell input keyevent 4
sleep 1
ui swipe up 0.9
ui shot 28-player-custom
adb shell input keyevent 4
sleep 1
# The wave moves all the time, which uiautomator cannot read, so it comes last, with the song paused.
adb shell input keyevent 127
ui tap Settings
ui tap Appearance
ui tap Light
ui scrollto Wave
ui tap Wave
adb shell input keyevent 126
sleep 2
ui shot 29-bar-wave
adb shell input keyevent 127
sleep 1
ui swipe up 0.6
ui tap Classic
adb shell input keyevent 4
adb shell input keyevent 4
sleep 1

echo "== YouTube Music =="
position() { adb shell dumpsys media_session | grep -oE 'PlaybackState \{state=[A-Z_]*\(?[0-9]+\)?, position=[0-9]+' | head -1 | grep -oE '[0-9]+$'; }
home
tab Online
ui shot 30-online-empty
ui tap "Search songs on YouTube Music"
adb shell input text "raisa%skali%skedua"
adb shell input keyevent 66
if python3 .github/android-online/ui.py wait "~Kali Kedua" 60; then pass "YouTube Music search found the song"; else fail "YouTube Music search found nothing"; fi
ui shot 31-online-results
python3 .github/android-online/ui.py texts | tee out/online-results.txt
ui tap "~Kali Kedua"
sleep 10
# YouTube refuses to play for data-center addresses such as GitHub's ("confirm you're not a bot"); phones are not affected.
yt_blocked() { adb logcat -d | grep -qiE "not a bot|blocked anonymous|Got HTML document"; }
if yt_blocked; then
  echo "SKIP: YouTube blocks playback from GitHub's network; checking the message instead"
  ui shot 31b-online-blocked
  python3 .github/android-online/ui.py texts | tee out/online-blocked.txt
else
  expect_playing "YouTube Music song"
  sleep 3
  p1=$(position); sleep 6; p2=$(position)
  echo "YouTube position: $p1 -> $p2"
  if [ -n "$p1" ] && [ -n "$p2" ] && [ "$p2" -gt "$((p1 + 3000))" ]; then pass "the YouTube song keeps playing"; else fail "the YouTube song does not move ($p1 -> $p2)"; fi
fi
ui swipe up 0.94
see "▶ YouTube Music" "the player shows YouTube Music"
ui shot 32-online-player
ui tap "Add to favorites"
ui tap "~Song radio"
sleep 12
ui tap Queue
ui shot 33-online-radio-queue
count=$(python3 .github/android-online/ui.py texts | python3 -c "import ast,sys; print(len(ast.literal_eval(sys.stdin.read())))")
echo "queue screen texts: $count"
if [ "$count" -gt 12 ]; then pass "the song radio filled the queue"; else fail "the song radio did not fill the queue"; fi
ui tap "~Kali Kedua"
yt_blocked || expect_playing "YouTube song after the radio"
adb shell input keyevent 4
ui swipe up 0.7
sleep 6
ui shot 34-online-lyrics
home
tab Playlists
ui tap Favorites
see "~Kali Kedua" "the YouTube song is in Favorites"
ui shot 35-online-favorites
# Smart autoplay: playing the only favorite fills the queue with similar songs.
home
ui tap Settings
ui scrollto "Smart autoplay"
ui tap "Smart autoplay"
adb shell input keyevent 4
home
tab Playlists
ui tap Favorites
ui tap "~Kali Kedua"
if python3 .github/android-online/ui.py wait "~Autoplay:" 40; then pass "autoplay said it added songs"; else echo "note: the autoplay message was not caught"; fi
sleep 4
ui swipe up 0.94
ui tap Queue
ui shot 35b-online-autoplay-queue
count=$(python3 .github/android-online/ui.py texts | python3 -c "import ast,sys; print(len(ast.literal_eval(sys.stdin.read())))")
echo "queue screen texts after autoplay: $count"
if [ "$count" -gt 12 ]; then pass "smart autoplay filled the queue"; else fail "smart autoplay did not fill the queue"; fi
adb shell input keyevent 4
adb shell input keyevent 4
home
tab Online
# The tab keeps where it was scrolled; the search box is at the top (the list below loads more without end).
for i in 1 2 3 4 5 6 7 8 9 10; do ui swipe down 0.3; done
ui tap "Clear search"
see "Recently played" "Online shows recently played songs"
ui shot 36-online-recent
adb logcat -d | grep -iE "YouTube|newpipe|ExoPlayer.*Error|PlaybackException" | tail -40 > out/online-log.txt
adb shell input keyevent 127

echo "== Jam =="
# A friend on the runner starts a Jam on the real Jam server; the phone joins it with the code and follows.
rm -f out/jam-code.txt out/jam-state.json out/jam-cmd.txt
python3 .github/android-online/jamfriend.py out > out/jam-friend.txt 2>&1 &
for _ in $(seq 1 30); do [ -s out/jam-code.txt ] && break; sleep 1; done
code=$(cat out/jam-code.txt 2>/dev/null)
jam_has() { [ -s out/jam-state.json ] && python3 -c "import json,sys; s=json.load(open('out/jam-state.json')); sys.exit(0 if ($1) else 1)"; }
wait_jam() { for _ in $(seq 1 "${3:-30}"); do jam_has "$1" && { pass "$2"; return; }; sleep 1; done; fail "$2"; }
if [ -z "$code" ]; then
  fail "the Jam server could not start a Jam"; cat out/jam-friend.txt
else
  home
  tab Jam
  ui shot 40-jam-start
  ui tap "Your name in the Jam"
  adb shell input text "Emulator"
  adb shell input keyevent 66 # Done: the keyboard closes, so the code box below is not covered
  sleep 1
  ui tap "Code or invite link"
  adb shell input text "$code"
  ui tap Join
  see "JAM CODE" "the phone joined the Jam" 30
  wait_jam "any(m['platform'] == 'android' for m in s['members'])" "the Jam server sees the phone"
  echo add > out/jam-cmd.txt
  see "~Jam Song One" "the shared queue shows the friend's songs" 30
  jam_song=""
  for _ in $(seq 1 30); do
    jam_song=$(adb shell dumpsys media_session | grep -o 'description=Jam Song [A-Za-z]*' | head -1)
    [ -n "$jam_song" ] && break; sleep 1
  done
  if [ "$jam_song" = "description=Jam Song One" ]; then pass "the phone plays the Jam's song"; else fail "the phone plays '$jam_song'"; fi
  ui shot 41-jam-room
  if ! yt_blocked; then
    echo pause > out/jam-cmd.txt
    sleep 4
    expect_state 2 "the friend pauses: paused on the phone"
    echo play > out/jam-cmd.txt
    expect_playing "Jam song after the friend's play"
  fi
  ui tap Next
  wait_jam "s['index'] == 1" "Next on the phone moves the whole Jam" 20
  for _ in $(seq 1 20); do
    adb shell dumpsys media_session | grep -q 'description=Jam Song Two' && break; sleep 1
  done
  if adb shell dumpsys media_session | grep -q 'description=Jam Song Two'; then pass "the phone follows to the next song"; else fail "the phone did not follow to the next song"; fi
  echo nocontrol > out/jam-cmd.txt
  wait_jam "not s['settings']['guestsControl']" "the host turns guest control off" 15
  ui tap Next
  sleep 3
  if jam_has "s['index'] == 1"; then pass "a guest can't skip when control is off"; else fail "the guest skipped although control is off"; fi
  ui shot 42-jam-not-allowed
  echo end > out/jam-cmd.txt
  see "Start a Jam" "ending the Jam brings the phone back to the start" 20
  ui shot 43-jam-ended
fi
cat out/jam-friend.txt

echo "== Friends =="
# Only the sign-in screen and a refused email: a real code would go to a real inbox.
home
tab Friends
see "Send code" "the Friends tab shows the sign-in" 15
ui shot 44-friends-sign-in
ui tap "Email"
adb shell input text "not-an-email"
adb shell input keyevent 66
see "~doesn't look right" "the server refuses a wrong email" 20
ui shot 45-friends-bad-email

echo "== Offline =="
# Download a server album, switch the server off, and the album still plays from the phone.
home
tab Albums
ui tap "Server Album" 30
ui tap "Download all"
see "Remove download" "the album is downloaded" 90
ui shot 46-offline-downloaded
docker stop navidrome > /dev/null
ui tap Play
expect_playing "a downloaded song with the server off"
sleep 4
expect_state 3 "the downloaded song keeps playing"
ui shot 47-offline-playing
docker start navidrome > /dev/null
for _ in $(seq 1 60); do curl -sf http://localhost:4533/ping > /dev/null && break; sleep 1; done
home
tab Playlists
ui scrollto "Downloads"
ui tap "Downloads"
see "Cloud Song 1" "the Downloads page lists the downloaded songs" 10
ui shot 48-downloads-page

echo "== Indonesian =="
home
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
