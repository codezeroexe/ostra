package app.ostra.mobile

import android.app.Application
import app.ostra.mobile.data.Refresh
import app.ostra.mobile.data.Reminders

class OstraApplication : Application() {
    override fun onCreate() {
        super.onCreate()
        Reminders.createChannel(this)
        Refresh.schedule(this)
    }
}
