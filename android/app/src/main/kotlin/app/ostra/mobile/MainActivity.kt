package app.ostra.mobile

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import app.ostra.mobile.data.Graph
import app.ostra.mobile.ui.OstraTheme
import app.ostra.mobile.ui.RootView
import kotlinx.coroutines.launch

/**
 * Launch options, the twins of the iPhone's launch arguments:
 *   adb shell am start -n app.ostra.mobile/.MainActivity --ez demo true      (-demo: sample figures)
 *   ... --ez onboarding true                                                (-onboarding)
 *   ... --ez add true                                                       (-add: open Add expense)
 */
class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        val store = Graph.store(applicationContext, intent.getBooleanExtra("demo", false), intent.getBooleanExtra("onboarding", false))
        val adding = intent.getBooleanExtra("add", false)

        if (BuildConfig.DEBUG) {
            intent.getStringExtra("pair")?.let { code ->
                lifecycleScope.launch {
                    store.debugPair(code, intent.getStringExtra("password") ?: "", intent.getBooleanExtra("add_test", false))
                }
            }
        }

        // Sync each time Ostra comes to the front, like the iPhone app on becoming active.
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) { store.sync() }
        }

        setContent {
            OstraTheme { RootView(store, adding) }
        }
    }
}
