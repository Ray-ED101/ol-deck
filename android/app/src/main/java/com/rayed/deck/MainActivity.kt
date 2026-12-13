package com.rayed.deck

import android.content.pm.ActivityInfo
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.rayed.deck.data.PairingStore
import com.rayed.deck.ui.DeckApp

class MainActivity : ComponentActivity() {

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // A desk panel stays awake and uses the whole screen; a swipe from
        // the edge still brings the system bars back.
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior =
                WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }
        val store = PairingStore(this)
        // Typing screens are portrait, the panel is landscape. Pick the
        // right one before the first frame; DeckApp keeps it in sync as
        // the user moves between screens, and configChanges in the
        // manifest means rotating never recreates the activity or its state.
        requestedOrientation =
            if (store.firstName() != null && store.load() != null) {
                ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
            } else {
                ActivityInfo.SCREEN_ORIENTATION_PORTRAIT
            }
        setContent { DeckApp(store) }
    }
}
