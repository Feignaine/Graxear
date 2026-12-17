"""Makes a small music library for the self-test: FLAC with an embedded cover and ReplayGain tags,
MP3 with a cover.png in the folder, Ogg Vorbis without an album, and Opus. Needs gst-launch-1.0 and mutagen."""

import os
import struct
import subprocess
import sys
import zlib

import mutagen
from mutagen.flac import FLAC, Picture

SECONDS = 4


def png(width, height, color_a, color_b):
    rows = []
    for y in range(height):
        row = bytearray([0])
        for x in range(width):
            f = (x + y) / float(width + height)
            row += bytes(int(a + (b - a) * f) for a, b in zip(color_a, color_b))
        rows.append(bytes(row))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(b"".join(rows), 9)) + chunk(b"IEND", b""))


def encode(path, frequency, encoder):
    buffers = int(SECONDS * 44100 / 1024)
    subprocess.run(
        ["gst-launch-1.0", "-q", "audiotestsrc", "wave=sine", "freq=%d" % frequency, "volume=0.3", "num-buffers=%d" % buffers,
         "!", "audio/x-raw,rate=44100,channels=2", "!", "audioconvert", "!", "audioresample"] + encoder + ["!", "filesink", "location=" + path],
        check=True)


def tag(path, values):
    audio = mutagen.File(path, easy=True)
    if audio.tags is None:
        audio.add_tags()
    for key, value in values.items():
        audio[key] = value
    audio.save()


def main(root):
    os.makedirs(root, exist_ok=True)
    flac_dir = os.path.join(root, "Test Artist", "Sunrise Sessions")
    mp3_dir = os.path.join(root, "Another Artist", "Night Drive")
    misc_dir = os.path.join(root, "Misc")
    for folder in (flac_dir, mp3_dir, misc_dir):
        os.makedirs(folder, exist_ok=True)

    cover = png(300, 300, (183, 243, 107), (40, 60, 120))
    for number, (title, frequency) in enumerate((("Morning Light", 440), ("Golden Hour", 554), ("Daybreak", 659)), 1):
        path = os.path.join(flac_dir, "%02d %s.flac" % (number, title))
        encode(path, frequency, ["!", "audio/x-raw,format=S16LE", "!", "flacenc"])
        audio = FLAC(path)
        audio["title"] = title
        audio["artist"] = "Test Artist"
        audio["albumartist"] = "Test Artist"
        audio["album"] = "Sunrise Sessions"
        audio["date"] = "2021-05-01"
        audio["tracknumber"] = str(number)
        audio["genre"] = "Ambient"
        if number == 1:
            audio["replaygain_track_gain"] = "-6.00 dB"
            audio["replaygain_track_peak"] = "0.500000"
        picture = Picture()
        picture.type = 3
        picture.mime = "image/png"
        picture.width = picture.height = 300
        picture.depth = 24
        picture.data = cover
        audio.add_picture(picture)
        audio.save()

    with open(os.path.join(mp3_dir, "cover.png"), "wb") as handle:
        handle.write(png(200, 200, (200, 60, 120), (20, 20, 40)))
    for number, (title, frequency) in enumerate((("Neon Night", 330), ("City Lights", 392)), 1):
        path = os.path.join(mp3_dir, "%02d - %s.mp3" % (number, title))
        encode(path, frequency, ["!", "lamemp3enc", "bitrate=192", "target=bitrate", "cbr=true"])
        tag(path, {"title": title, "artist": "Another Artist", "album": "Night Drive", "tracknumber": "%d/2" % number, "date": "2019"})

    path = os.path.join(misc_dir, "loose.ogg")
    encode(path, 523, ["!", "vorbisenc", "!", "oggmux"])
    tag(path, {"title": "Loose Track", "artist": "Solo Person"})

    path = os.path.join(misc_dir, "ocean.opus")
    encode(path, 294, ["!", "audioresample", "!", "audio/x-raw,rate=48000", "!", "opusenc", "!", "oggmux"])
    tag(path, {"title": "Ocean Breeze", "artist": "Sea Band", "album": "Waves", "tracknumber": "1"})
    print("test music in", root)


if __name__ == "__main__":
    main(sys.argv[1])
