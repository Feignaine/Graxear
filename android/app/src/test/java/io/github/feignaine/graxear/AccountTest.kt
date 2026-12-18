package io.github.feignaine.graxear

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class AccountTest {
    @Test
    fun readsPeople() {
        val reply = JSONObject("""{"following":[{"handle":"bob","name":"Bob","mutual":true}],"followers":[{"handle":"eve","name":"Eve","mutual":false}]}""")
        val following = AccountApi.people(reply.optJSONArray("following"))
        assertEquals("bob", following[0].handle)
        assertTrue(following[0].mutual)
        assertFalse(AccountApi.people(reply.optJSONArray("followers"))[0].mutual)
        assertTrue(AccountApi.people(null).isEmpty())
    }

    @Test
    fun blendSongsWithAndWithoutVideo() {
        val reply = JSONObject("""{"score":40,"songs":[{"title":"Never Gonna Give You Up","artist":"Rick Astley","videoId":"dQw4w9WgXcQ","from":["a","b"]},
            {"title":"Monokrom","artist":"Tulus","from":["b"]}]}""")
        val songs = AccountApi.blendSongs(reply)
        assertEquals(2, songs.size)
        assertNotNull(songs[0].found)
        assertEquals("yt:dQw4w9WgXcQ", songs[0].found!!.path)
        assertNull(songs[1].found)
        assertEquals("Tulus", songs[1].artist)
    }

    @Test
    fun handlesAreQuoted() {
        assertEquals("a.b_c", AccountApi.quote("a.b_c"))
        assertEquals("a%2Fb", AccountApi.quote("a/b"))
    }
}

/** Against `wrangler dev` with DEV_LOG_CODES=1: GRAXIFY_ACCOUNT_URL and GRAXIFY_WRANGLER_LOG must be set. */
class AccountLiveTest {
    private fun codeFor(log: String, email: String): String {
        repeat(50) {
            val found = Regex("DEV sign-in code for " + Regex.escape(email) + ": (\\d{6})").findAll(java.io.File(log).readText()).lastOrNull()
            if (found != null) return found.groupValues[1]
            Thread.sleep(200)
        }
        error("no code for $email")
    }

    @Test
    fun signInFollowAndBlend() {
        val url = System.getenv("GRAXIFY_ACCOUNT_URL")
        val log = System.getenv("GRAXIFY_WRANGLER_LOG")
        org.junit.Assume.assumeTrue(url != null && log != null)
        AccountApi.server = url!!
        val stamp = java.lang.Long.toHexString(System.nanoTime())
        fun signIn(email: String, name: String): JSONObject {
            AccountApi.call("POST", "/auth/start", JSONObject().put("email", email), null)
            return AccountApi.call("POST", "/auth/verify", JSONObject().put("email", email).put("code", codeFor(log!!, email)).put("name", name), null)
        }
        val a = signIn("a$stamp@example.com", "Ana")
        val b = signIn("b$stamp@example.com", "Budi")
        val wrong = try {
            AccountApi.call("GET", "/me", null, "nonsense"); null
        } catch (e: AccountException) { e.code }
        assertEquals("signed-out", wrong)
        AccountApi.call("PUT", "/me/taste", JSONObject("""{"songs":[{"title":"Monokrom","artist":"Tulus","plays":9,"videoId":"dQw4w9WgXcQ"}]}"""), a.getString("token"))
        AccountApi.call("PUT", "/me/taste", JSONObject("""{"songs":[{"title":"Monokrom","artist":"Tulus","plays":3},{"title":"Kali Kedua","artist":"Raisa","plays":2}]}"""), b.getString("token"))
        AccountApi.call("POST", "/follow/" + b.getString("handle"), null, a.getString("token"))
        val notYet = try { AccountApi.call("GET", "/blend/" + b.getString("handle"), null, a.getString("token")); null } catch (e: AccountException) { e.code }
        assertEquals("not-mutual", notYet)
        AccountApi.call("POST", "/follow/" + a.getString("handle"), null, b.getString("token"))
        val friends = AccountApi.call("GET", "/friends", null, a.getString("token"))
        assertTrue(AccountApi.people(friends.optJSONArray("following"))[0].mutual)
        val songs = AccountApi.blendSongs(AccountApi.call("GET", "/blend/" + b.getString("handle"), null, a.getString("token")))
        assertEquals("Monokrom", songs[0].title)
        assertNotNull(songs[0].found)
        assertEquals(2, songs.size)
        AccountApi.call("DELETE", "/me", null, a.getString("token"))
        AccountApi.call("DELETE", "/me", null, b.getString("token"))
    }
}
