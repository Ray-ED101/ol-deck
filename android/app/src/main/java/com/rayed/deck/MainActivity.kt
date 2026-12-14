package com.rayed.deck

import android.content.pm.ActivityInfo
import android.os.Bundle
import android.view.MotionEvent
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.rayed.deck.data.PairingStore
import com.rayed.deck.ui.DeckApp

class MainActivity : ComponentActivity() {

    /**
     * Installed only while the landscape panel is on screen, for idle
     * dimming: it sees every touch before Compose does, resets the idle
     * timer, and returns true to swallow the waking gesture whole, so
     * that touch can never reach a control, the slider or the pager
     * underneath (see util/IdleDimmer.kt). Null on the typing screens,
     * which never dim. Confirmation dialogs are their own window, so
     * their touches never come through here; the panel holds the timer
     * while one is open instead.
     */
    var panelTouchInterceptor: ((MotionEvent) -> Boolean)? = null

    override fun dispatchTouchEvent(event: MotionEvent): Boolean {
        if (panelTouchInterceptor?.invoke(event) == true) return true
        return super.dispatchTouchEvent(event)
    }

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
