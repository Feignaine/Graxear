package io.github.feignaine.graxear

import java.nio.ByteBuffer
import java.nio.channels.FileChannel
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction

// Reading lyrics from text (.lrc) and from the tags of music files. Plain Kotlin, so it can be unit tested.

data class LyricLine(val timeMs: Long, val text: String)

/** [synced]: every line has a time. Otherwise the times are all 0 and the lines are plain text. */
data class Lyrics(val lines: List<LyricLine>, val synced: Boolean) {
    /** The line being sung at this moment, or -1 before the first one. */
    fun indexAt(positionMs: Long): Int {
        var low = 0
        var high = lines.size
        while (low < high) {
            val middle = (low + high) / 2
            if (lines[middle].timeMs <= positionMs) low = middle + 1 else high = middle
        }
        return low - 1
    }
}

object Lrc {
    private val stamp = Regex("""\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?]""")
    private val wordStamp = Regex("""<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>""")
    private val header = Regex("""^\[(ar|ti|al|au|by|re|ve|length|offset|la|id|tool|#)\s*:(.*)]$""", RegexOption.IGNORE_CASE)

    /** LRC when the text has time stamps, otherwise plain lyrics; null when there is nothing to show. */
    fun parse(text: String): Lyrics? {
        val timed = ArrayList<LyricLine>()
        val plain = ArrayList<String>()
        var offset = 0L
        for (raw in text.removePrefix("\uFEFF").lineSequence()) {
            val line = raw.trim().trim('\u0000')
            val tag = header.find(line)
            if (tag != null) {
                if (tag.groupValues[1].equals("offset", true)) offset = tag.groupValues[2].trim().removePrefix("+").toLongOrNull() ?: 0L
                continue
            }
            // One line can have several times: [00:12.00][01:15.00]Chorus
            val times = ArrayList<Long>()
            var rest = line
            while (true) {
                val match = stamp.matchAt(rest, 0) ?: break
                val (minutes, seconds, fraction) = match.destructured
                times += minutes.toLong() * 60_000 + seconds.toLong() * 1000 + (if (fraction.isEmpty()) 0L else fraction.padEnd(3, '0').toLong())
                rest = rest.substring(match.range.last + 1).trimStart()
            }
            val words = rest.replace(wordStamp, "").replace(Regex(" {2,}"), " ").trim()
            if (times.isEmpty()) plain += words else times.forEach { timed += LyricLine(it, words) }
        }
        if (timed.any { it.text.isNotEmpty() }) {
            // A positive [offset:] means the lyrics should come earlier.
            return Lyrics(timed.map { it.copy(timeMs = (it.timeMs - offset).coerceAtLeast(0)) }.sortedBy { it.timeMs }, true)
        }
        while (plain.isNotEmpty() && plain.first().isEmpty()) plain.removeAt(0)
        while (plain.isNotEmpty() && plain.last().isEmpty()) plain.removeAt(plain.lastIndex)
        return if (plain.isEmpty()) null else Lyrics(plain.map { LyricLine(0, it) }, false)
    }

    fun format(lines: List<LyricLine>): String = lines.joinToString("\n") {
        val t = it.timeMs.coerceAtLeast(0)
        "[%02d:%02d.%03d]%s".format(java.util.Locale.ROOT, t / 60_000, t / 1000 % 60, t % 1000, it.text)
    }

    /** Text files come in UTF-8, UTF-16 or an old Windows code page. */
    fun decode(bytes: ByteArray): String {
        fun at(i: Int) = bytes.getOrNull(i)?.toInt()?.and(0xFF) ?: -1
        if (at(0) == 0xFF && at(1) == 0xFE) return String(bytes, 2, bytes.size - 2, Charsets.UTF_16LE)
        if (at(0) == 0xFE && at(1) == 0xFF) return String(bytes, 2, bytes.size - 2, Charsets.UTF_16BE)
        return try {
            Charsets.UTF_8.newDecoder().onMalformedInput(CodingErrorAction.REPORT).decode(ByteBuffer.wrap(bytes)).toString().removePrefix("\uFEFF")
        } catch (e: Exception) {
            String(bytes, Charset.forName("windows-1252"))
        }
    }
}

/** Finds lyrics inside FLAC, MP3 (ID3v2), M4A and Ogg/Opus files. Returns the text, timed lyrics first. */
object TagLyrics {
    private const val MAX = 32 * 1024 * 1024

    fun read(file: FileChannel): String? {
        val found = try {
            candidates(file)
        } catch (e: Exception) {
            emptyList() // a damaged file simply has no lyrics
        }
        val usable = found.mapNotNull { text -> Lrc.parse(text)?.let { text to it.synced } }
        return (usable.firstOrNull { it.second } ?: usable.firstOrNull())?.first
    }

    private fun candidates(file: FileChannel): List<String> {
        val head = bytes(file, 0, 12)
        if (head.size < 12) return emptyList()
        if (ascii(head, 0, 3) == "ID3") {
            val size = syncsafe(head, 6)
            val fromId3 = id3(bytes(file, 10, size), head[3].toInt(), head[5].toInt() and 0xFF)
            // Some programs put an ID3 tag in front of a FLAC file.
            return fromId3 + if (ascii(bytes(file, 10L + size, 4), 0, 4) == "fLaC") flac(file, 10L + size) else emptyList()
        }
        return when {
            ascii(head, 0, 4) == "fLaC" -> flac(file, 0)
            ascii(head, 0, 4) == "OggS" -> ogg(file)
            ascii(head, 4, 4) == "ftyp" -> mp4(file)
            else -> emptyList()
        }
    }

    private fun bytes(file: FileChannel, position: Long, count: Int): ByteArray {
        if (count < 0 || count > MAX) throw IllegalArgumentException("tag too large")
        val buffer = ByteBuffer.allocate(minOf(count.toLong(), (file.size() - position).coerceAtLeast(0)).toInt())
        while (buffer.hasRemaining()) if (file.read(buffer, position + buffer.position()) < 0) break
        return buffer.array().copyOf(buffer.position())
    }

    private fun ascii(b: ByteArray, at: Int, count: Int): String =
        if (at + count > b.size) "" else String(b, at, count, Charsets.ISO_8859_1)

    private fun u8(b: ByteArray, at: Int) = b[at].toInt() and 0xFF
    private fun be(b: ByteArray, at: Int, count: Int): Int = (0 until count).fold(0) { sum, i -> (sum shl 8) or u8(b, at + i) }
    private fun le32(b: ByteArray, at: Int): Int = u8(b, at) or (u8(b, at + 1) shl 8) or (u8(b, at + 2) shl 16) or (u8(b, at + 3) shl 24)
    private fun syncsafe(b: ByteArray, at: Int): Int = (0 until 4).fold(0) { sum, i -> (sum shl 7) or (u8(b, at + i) and 0x7F) }

    private fun isLyricsKey(key: String): Boolean = key.uppercase().replace(" ", "").replace("_", "").let {
        it == "LYRICS" || it == "SYNCEDLYRICS" || it == "UNSYNCEDLYRICS" || it == "SYNCLYRICS" || it == "LYRIC" || it == "USLT" || it.startsWith("LYRICS-")
    }

    // ── FLAC, Ogg Vorbis, Opus: "KEY=value" comments ──

    private fun comments(b: ByteArray, start: Int): List<String> {
        val result = ArrayList<String>()
        var at = start + 4 + le32(b, start)
        val count = le32(b, at)
        at += 4
        for (i in 0 until count) {
            if (at + 4 > b.size) break
            val length = le32(b, at)
            at += 4
            if (length < 0 || at + length > b.size) break
            // Only the key is decoded first: a comment can hold a whole cover picture.
            val equals = (at until minOf(at + length, at + 64)).firstOrNull { b[it] == '='.code.toByte() }
            if (equals != null && isLyricsKey(ascii(b, at, equals - at))) result += String(b, equals + 1, at + length - equals - 1, Charsets.UTF_8)
            at += length
        }
        return result
    }

    private fun flac(file: FileChannel, start: Long): List<String> {
        var at = start + 4
        while (true) {
            val h = bytes(file, at, 4)
            if (h.size < 4) return emptyList()
            val length = be(h, 1, 3)
            if (u8(h, 0) and 0x7F == 4) return comments(bytes(file, at + 4, length), 0)
            if (u8(h, 0) and 0x80 != 0) return emptyList()
            at += 4 + length
        }
    }

    private fun ogg(file: FileChannel): List<String> {
        // The comments are the second packet; it can span many pages.
        val packet = java.io.ByteArrayOutputStream()
        var packets = 0
        var at = 0L
        var serial: Int? = null
        while (packet.size() < MAX) {
            val h = bytes(file, at, 27)
            if (h.size < 27 || ascii(h, 0, 4) != "OggS") return emptyList()
            val table = bytes(file, at + 27, u8(h, 26))
            val body = bytes(file, at + 27 + table.size, table.sumOf { it.toInt() and 0xFF })
            at += 27L + table.size + body.size
            if (serial == null) serial = le32(h, 14)
            if (le32(h, 14) != serial) continue
            var offset = 0
            for (entry in table) {
                val size = entry.toInt() and 0xFF
                if (packets == 1) packet.write(body, offset, size)
                offset += size
                if (size < 255 && ++packets == 2) {
                    val b = packet.toByteArray()
                    return when {
                        ascii(b, 0, 8) == "OpusTags" -> comments(b, 8)
                        ascii(b, 1, 6) == "vorbis" -> comments(b, 7)
                        else -> emptyList()
                    }
                }
            }
        }
        return emptyList()
    }

    // ── MP3: ID3v2.2, 2.3 and 2.4 ──

    private fun id3(tag: ByteArray, version: Int, flags: Int): List<String> {
        var b = if (flags and 0x80 != 0 && version < 4) unsync(tag) else tag
        val result = ArrayList<String>()
        var at = 0
        if (flags and 0x40 != 0 && version >= 3) at = if (version == 4) syncsafe(b, 0) else 4 + be(b, 0, 4)
        val idSize = if (version == 2) 3 else 4
        val headerSize = if (version == 2) 6 else 10
        while (at + headerSize < b.size && b[at] != 0.toByte()) {
            val id = ascii(b, at, idSize)
            val size = when (version) {
                2 -> be(b, at + 3, 3)
                4 -> syncsafe(b, at + 4)
                else -> be(b, at + 4, 4)
            }
            val frameFlags = if (version == 2) 0 else u8(b, at + 9)
            at += headerSize
            if (size <= 0 || at + size > b.size) break
            if (id in setOf("USLT", "ULT", "SYLT", "SLT", "TXXX", "TXX")) {
                var frame = b.copyOfRange(at, at + size)
                if (version == 4) {
                    if (frameFlags and 0x01 != 0 && frame.size > 4) frame = frame.copyOfRange(4, frame.size)
                    if (frameFlags and 0x02 != 0) frame = unsync(frame)
                }
                // Compressed or encrypted frames are skipped.
                val packed = if (version == 4) frameFlags and 0x0C != 0 else frameFlags and 0xC0 != 0
                if (!packed) lyricsFrame(id, frame)?.let { result += it }
            }
            at += size
        }
        return result
    }

    private fun unsync(b: ByteArray): ByteArray {
        val out = java.io.ByteArrayOutputStream(b.size)
        var i = 0
        while (i < b.size) {
            out.write(b[i].toInt())
            if (b[i] == 0xFF.toByte() && i + 1 < b.size && b[i + 1] == 0.toByte()) i++
            i++
        }
        return out.toByteArray()
    }

    private fun lyricsFrame(id: String, f: ByteArray): String? {
        val encoding = f[0].toInt()
        val wide = encoding == 1 || encoding == 2
        fun end(from: Int): Int {
            var i = from
            while (i < f.size) {
                if (wide) {
                    if (i + 1 >= f.size) return f.size
                    if (f[i] == 0.toByte() && f[i + 1] == 0.toByte()) return i
                    i += 2
                } else {
                    if (f[i] == 0.toByte()) return i
                    i++
                }
            }
            return f.size
        }
        fun text(from: Int, to: Int): String {
            if (to <= from) return ""
            return when (encoding) {
                1 -> String(f, from, to - from, if (u8(f, from) == 0xFE) Charsets.UTF_16BE else Charsets.UTF_16LE).removePrefix("\uFEFF")
                2 -> String(f, from, to - from, Charsets.UTF_16BE)
                3 -> String(f, from, to - from, Charsets.UTF_8)
                else -> String(f, from, to - from, Charset.forName("windows-1252"))
            }
        }
        val terminator = if (wide) 2 else 1
        when (id) {
            "USLT", "ULT" -> return text(end(4) + terminator, f.size)
            "TXXX", "TXX" -> {
                val stop = end(1)
                return if (isLyricsKey(text(1, stop))) text(stop + terminator, f.size) else null
            }
        }
        // SYLT: text and time pairs. Only times in milliseconds (2) are usable, and only real lyrics (type 1 or 0).
        if (f.size < 6 || f[4].toInt() != 2 || f[5].toInt() > 1) return null
        val lines = ArrayList<LyricLine>()
        var at = end(6) + terminator
        var line: LyricLine? = null
        while (at < f.size) {
            val stop = end(at)
            if (stop + terminator + 4 > f.size) break
            val words = text(at, stop)
            val time = be(f, stop + terminator, 4).toLong() and 0xFFFFFFFFL
            at = stop + terminator + 4
            // Some files time every syllable; a line break starts a new line.
            val current = line
            if (current == null || words.startsWith("\n") || words.startsWith("\r")) {
                current?.let { lines += it }
                line = LyricLine(time, words.trim('\r', '\n'))
            } else {
                line = current.copy(text = current.text + words)
            }
        }
        line?.let { lines += it }
        return if (lines.isEmpty()) null else Lrc.format(lines.map { it.copy(text = it.text.trim()) })
    }

    // ── M4A ──

    private fun mp4(file: FileChannel): List<String> {
        var from = 0L
        var to = file.size()
        for (name in listOf("moov", "udta", "meta", "ilst", "\u00A9lyr", "data")) {
            val atom = atom(file, from, to, name) ?: return emptyList()
            from = atom.first + if (name == "meta") 4 else 0
            to = atom.second
        }
        val b = bytes(file, from, (to - from).toInt())
        return if (b.size <= 8) emptyList() else listOf(String(b, 8, b.size - 8, Charsets.UTF_8))
    }

    private fun atom(file: FileChannel, start: Long, end: Long, name: String): Pair<Long, Long>? {
        var at = start
        while (at + 8 <= end) {
            val h = bytes(file, at, 16)
            if (h.size < 8) return null
            var size = be(h, 0, 4).toLong() and 0xFFFFFFFFL
            var header = 8
            if (size == 1L && h.size == 16) {
                size = (be(h, 8, 4).toLong() shl 32) or (be(h, 12, 4).toLong() and 0xFFFFFFFFL)
                header = 16
            } else if (size == 0L) size = end - at
            if (size < header) return null
            if (ascii(h, 4, 4) == name) return Pair(at + header, minOf(at + size, end))
            at += size
        }
        return null
    }
}
