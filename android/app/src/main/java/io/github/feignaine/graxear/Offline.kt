package io.github.feignaine.graxear

import android.content.Context
import android.net.Uri
import androidx.media3.common.util.UnstableApi
import androidx.media3.database.StandaloneDatabaseProvider
import androidx.media3.datasource.DataSource
import androidx.media3.datasource.DataSpec
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.datasource.TransferListener
import androidx.media3.datasource.cache.CacheDataSource
import androidx.media3.datasource.cache.CacheWriter
import androidx.media3.datasource.cache.NoOpCacheEvictor
import androidx.media3.datasource.cache.SimpleCache
import java.io.File
import java.util.concurrent.ConcurrentHashMap

/**
 * Songs saved for listening without internet, like the offline mode of other streaming apps.
 *
 * They are kept inside the app's private storage, in Media3's cache format, and only Graxify plays them: they are not
 * music files that can be taken out or shared. Each song is stored under its path ("ytm:…" or "subsonic:…").
 */
@UnstableApi
object Offline {
    private var cache: SimpleCache? = null
    private lateinit var doneFile: File
    private val done = ConcurrentHashMap.newKeySet<String>()

    @Synchronized
    fun init(context: Context): SimpleCache {
        cache?.let { return it }
        val app = context.applicationContext
        val folder = File(app.filesDir, "offline")
        doneFile = File(folder, "saved.txt")
        val made = SimpleCache(File(folder, "songs"), NoOpCacheEvictor(), StandaloneDatabaseProvider(app))
        if (doneFile.exists()) doneFile.readLines().filter { it.isNotBlank() }.forEach { done += it }
        // A song counts as saved only when every byte of it is there.
        done.retainAll { key -> isWhole(made, key) }
        cache = made
        return made
    }

    private fun isWhole(cache: SimpleCache, key: String): Boolean {
        val length = androidx.media3.datasource.cache.ContentMetadata.getContentLength(cache.getContentMetadata(key))
        return length > 0 && cache.isCached(key, 0, length)
    }

    fun has(path: String): Boolean = path in done

    fun saved(): Set<String> = HashSet(done)

    /** Bytes used by saved songs. */
    fun size(context: Context): Long = init(context).cacheSpace

    private fun writeDone() {
        doneFile.parentFile?.mkdirs()
        doneFile.writeText(done.joinToString("\n"))
    }

    /** Where the song is fetched from to save it: the best quality there is. */
    private fun sourceUri(song: Song): Uri = when {
        song.youtube -> Uri.fromParts(YouTubeScheme, song.path.removePrefix(YouTubePrefix), null)
        song.remote -> Uri.parse(ServerLinks.config?.streamUrl(song.path.removePrefix(RemotePrefix), 0) ?: "about:blank")
        else -> song.uri
    }

    private fun http(): DataSource.Factory = DefaultHttpDataSource.Factory()
        .setDefaultRequestProperties(mapOf("User-Agent" to "Graxify/${BuildConfig.VERSION_NAME} (Android; +$ProjectUrl)"))
        .setAllowCrossProtocolRedirects(true)
        .setConnectTimeoutMs(15000)
        .setReadTimeoutMs(20000)

    /** A writer that saves one song when its cache() runs (blocking; it throws when the song cannot be saved). Null when already saved. */
    fun save(context: Context, song: Song, progress: (Float) -> Unit): CacheWriter? {
        val cache = init(context)
        if (has(song.path)) return null
        val upstream = ResolvingDataSource.Factory(http()) { spec ->
            if (spec.uri.scheme == YouTubeScheme) YouTube.resolve(spec, 0) else spec
        }
        val source = CacheDataSource.Factory().setCache(cache).setUpstreamDataSourceFactory(upstream).createDataSource()
        val spec = DataSpec.Builder().setUri(sourceUri(song)).setKey(song.path).build()
        return CacheWriter(source, spec, null) { length, cached, _ ->
            if (length > 0) progress((cached.toFloat() / length).coerceIn(0f, 1f))
        }
    }

    /** Marks a song as saved once its [CacheWriter] finished. */
    fun finished(context: Context, song: Song) {
        val cache = init(context)
        if (isWhole(cache, song.path)) {
            done += song.path
            writeDone()
        }
    }

    fun remove(context: Context, paths: Collection<String>) {
        val cache = init(context)
        paths.forEach { path ->
            done -= path
            try {
                cache.removeResource(path)
            } catch (e: Exception) {
            }
        }
        writeDone()
    }

    /** Removes every saved song, and pieces of songs that were never finished. */
    fun removeAll(context: Context) {
        val cache = init(context)
        done.clear()
        cache.keys.toList().forEach { key ->
            try {
                cache.removeResource(key)
            } catch (e: Exception) {
            }
        }
        writeDone()
    }

    /**
     * For the player: a saved song plays from the phone, every other song streams as before. A song still being saved
     * streams too, so the two are never mixed.
     */
    fun playerSources(context: Context, normal: DataSource.Factory): DataSource.Factory {
        val cache = init(context)
        val saved = CacheDataSource.Factory().setCache(cache).setUpstreamDataSourceFactory(normal).setCacheWriteDataSinkFactory(null)
        return DataSource.Factory { SavedFirst(saved.createDataSource(), normal.createDataSource()) }
    }

    /** The song path a player link belongs to: "ytm:<id>" links and the music server's stream links. */
    fun keyOf(uri: Uri): String? = when {
        uri.scheme == YouTubeScheme -> uri.schemeSpecificPart?.let { YouTubePrefix + it }
        uri.path?.endsWith("/rest/stream.view") == true -> uri.getQueryParameter("id")?.let { RemotePrefix + it }
        else -> null
    }

    private class SavedFirst(private val saved: DataSource, private val normal: DataSource) : DataSource {
        private var current: DataSource? = null

        override fun addTransferListener(transferListener: TransferListener) {
            saved.addTransferListener(transferListener)
            normal.addTransferListener(transferListener)
        }

        override fun open(dataSpec: DataSpec): Long {
            val key = dataSpec.key ?: keyOf(dataSpec.uri)
            if (key != null && has(key)) {
                current = saved
                return saved.open(dataSpec.buildUpon().setKey(key).build())
            }
            current = normal
            return normal.open(dataSpec)
        }

        override fun read(buffer: ByteArray, offset: Int, length: Int): Int = current!!.read(buffer, offset, length)

        override fun getUri(): Uri? = current?.uri

        override fun getResponseHeaders(): Map<String, List<String>> = current?.responseHeaders ?: emptyMap()

        override fun close() {
            try {
                current?.close()
            } finally {
                current = null
            }
        }
    }
}
