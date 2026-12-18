package io.github.feignaine.graxear

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class JamTest {
    @Test
    fun readsCodesAndInviteLinks() {
        assertEquals("K7Q2XM", JamCodes.from("K7Q2XM"))
        assertEquals("K7Q2XM", JamCodes.from(" k7q-2xm "))
        assertEquals("K7Q2XM", JamCodes.from("https://graxify.my.id/jam/?c=K7Q2XM"))
        assertEquals("K7Q2XM", JamCodes.from("Join my Jam! Code: K7Q2XM\nhttps://graxify.my.id/jam/?c=k7q2xm"))
        assertNull(JamCodes.from("K0Q2XM")) // no 0 or O in codes
        assertNull(JamCodes.from("K7Q2X"))
        assertNull(JamCodes.from(""))
    }

    @Test
    fun followsTheServerClock() {
        val state = JamSnapshot.parse(JSONObject(
            """{"type":"state","code":"K7Q2XM","host":"h","hostName":"Host","settings":{"guestsControl":false},
               "queue":[{"key":1,"videoId":"UnHPk4yyPVQ","title":"One","artist":"A","seconds":200,"cover":"","by":"g","byName":"Guest"},
                        {"key":2,"videoId":"dQw4w9WgXcQ","title":"Two","seconds":210}],
               "index":0,"playing":true,"pos":10.0,"updated":1000000,"version":3,
               "members":[{"member":"h","name":"Host","platform":"windows","host":true},{"member":"g","name":"Guest","platform":"android","host":false}]}"""
        ))
        assertEquals("One", state.current?.title)
        assertEquals("Guest", state.current?.byName)
        assertFalse(state.guestsControl)
        assertEquals(2, state.members.size)
        assertTrue(state.members[0].host)
        assertEquals(15.5, state.positionAt(1_005_500), 0.001)
        assertEquals(10.0, state.positionAt(990_000), 0.001) // a clock a bit behind never goes backwards
        val paused = state.copy(playing = false)
        assertEquals(10.0, paused.positionAt(1_060_000), 0.001)
        assertNull(state.copy(index = 2).current)
    }
}
