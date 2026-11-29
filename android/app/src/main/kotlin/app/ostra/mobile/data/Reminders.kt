package app.ostra.mobile.data

import android.Manifest
import android.annotation.SuppressLint
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.text.format.DateFormat
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import androidx.work.workDataOf
import app.ostra.core.ReminderPlan
import app.ostra.core.Snapshot
import app.ostra.mobile.MainActivity
import app.ostra.mobile.R
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.time.Duration
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import java.util.concurrent.TimeUnit

/** Due reminders on this phone only: 9:00 three days before, and 9:00 on the day. */
object Reminders {
    const val CHANNEL = "due"
    private const val TAG = "ostra.due"

    fun createChannel(context: Context) {
        val channel = NotificationChannel(CHANNEL, "Due dates", NotificationManager.IMPORTANCE_HIGH).apply {
            description = "3 days before, and at 9:00 on the day."
        }
        context.getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
    }

    /** "5 Dec", in the phone's own order. */
    fun dayLabel(date: LocalDate): String =
        DateTimeFormatter.ofPattern(DateFormat.getBestDateTimePattern(Locale.getDefault(), "dMMM")).format(date)

    /** Replace this phone's due notifications with what the snapshot says now. */
    suspend fun replace(context: Context, reminders: List<Snapshot.Reminder>) {
        val zone = ZoneId.systemDefault()
        val now = Instant.now()
        val planned = ReminderPlan.notifications(reminders, now, zone, ::dayLabel)
        val work = WorkManager.getInstance(context)
        val pending = withContext(Dispatchers.IO) { work.getWorkInfosByTag(TAG).get() }
            .filter { !it.state.isFinished }
            .flatMap { it.tags }
            .filter { it.startsWith(ReminderPlan.PREFIX) }
            .distinct()
        ReminderPlan.stale(pending, planned).forEach { work.cancelUniqueWork(it) }
        for (item in planned) {
            val request = OneTimeWorkRequestBuilder<DueWorker>()
                .setInitialDelay(Duration.between(now, item.fire.atZone(zone).toInstant()))
                .setInputData(workDataOf("id" to item.id, "title" to item.title, "body" to item.body))
                .addTag(TAG)
                .addTag(item.id)
                .build()
            // The same id replaces the earlier request.
            work.enqueueUniqueWork(item.id, ExistingWorkPolicy.REPLACE, request)
        }
    }
}

/** Shows one due reminder. Android shows it as a banner even while Ostra is open. */
class DueWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    @SuppressLint("MissingPermission") // checked just below
    override suspend fun doWork(): Result {
        val context = applicationContext
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) return Result.success()
        val id = inputData.getString("id") ?: return Result.success()
        val open = PendingIntent.getActivity(
            context, 0,
            Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TOP),
            PendingIntent.FLAG_IMMUTABLE,
        )
        val notification = NotificationCompat.Builder(context, Reminders.CHANNEL)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(inputData.getString("title"))
            .setContentText(inputData.getString("body"))
            .setCategory(NotificationCompat.CATEGORY_REMINDER)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setContentIntent(open)
            .setAutoCancel(true)
            .build()
        NotificationManagerCompat.from(context).notify(id.hashCode(), notification)
        return Result.success()
    }
}

/** Best effort, like the iPhone's background refresh: Android decides when, at most hourly. */
object Refresh {
    fun schedule(context: Context) {
        val request = PeriodicWorkRequestBuilder<RefreshWorker>(1, TimeUnit.HOURS)
            .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build())
            .build()
        WorkManager.getInstance(context).enqueueUniquePeriodicWork("ostra.refresh", ExistingPeriodicWorkPolicy.KEEP, request)
    }
}

class RefreshWorker(context: Context, params: WorkerParameters) : CoroutineWorker(context, params) {
    override suspend fun doWork(): Result {
        val store = Graph.store(applicationContext)
        withContext(Dispatchers.Main) { store.sync() }
        return Result.success()
    }
}
