package io.github.feignaine.graxear

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.viewModels

class MainActivity : ComponentActivity() {
    private val model: MainViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            GraxifyTheme(model.state) {
                GraxifyApp(model.state)
            }
        }
    }

    override fun onStart() {
        super.onStart()
        model.state.player.connect()
        model.state.onScreen = true
    }

    override fun onStop() {
        model.state.onScreen = false
        model.state.player.disconnect()
        super.onStop()
    }
}
