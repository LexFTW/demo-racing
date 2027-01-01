package com.sailex.push

import android.app.Activity
import android.app.ActivityManager
import android.app.PendingIntent
import android.content.Intent
import android.graphics.Color
import android.os.Bundle
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import com.google.firebase.messaging.FirebaseMessagingService
import com.google.firebase.messaging.RemoteMessage
import com.sailex.googlesignin.R

/**
 * What the server sends (always data: title, body, league, link, kind, tag, test) becomes a notification
 * here. With the game on screen nothing is shown: it already tells its news itself.
 */
class PushService : FirebaseMessagingService() {
    override fun onMessageReceived(message: RemoteMessage) {
        val data = message.data
        val title = data["title"] ?: return
        val test = data["test"] == "1"
        if (!test && onScreen()) return
        PushSetup.channels(this)
        val tag = data["tag"] ?: "news"
        val open = Intent(this, PushOpenActivity::class.java)
            .setAction("com.sailex.push.OPEN.$tag")
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            .putExtra("league", data["league"] ?: "")
            .putExtra("link", data["link"] ?: "")
        val tap = PendingIntent.getActivity(this, tag.hashCode(), open, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        val body = data["body"] ?: ""
        val kind = data["kind"]?.takeIf { it in KINDS } ?: "decisions"
        val notification = NotificationCompat.Builder(this, kind)
            .setSmallIcon(R.drawable.ic_stat_push)
            .setColor(Color.rgb(225, 6, 0))
            .setContentTitle(title)
            .setContentText(body.replace('\n', ' '))
            .setStyle(NotificationCompat.BigTextStyle().bigText(body))
            .setPriority(if (kind == "race") NotificationCompat.PRIORITY_HIGH else NotificationCompat.PRIORITY_DEFAULT)
            .setAutoCancel(true)
            .setContentIntent(tap)
            .build()
        try {
            // A newer one of the same league takes the place of the one still there.
            NotificationManagerCompat.from(this).notify(tag, 1, notification)
        } catch (e: SecurityException) {
            Log.w(PushSetup.TAG, "No permission to notify", e)
        }
    }

    /** The token changed: the game tells its server the next time it opens. */
    override fun onNewToken(token: String) {
        PushSetup.prefs(this).edit().putString("token", token).apply()
    }

    private fun onScreen(): Boolean {
        val me = ActivityManager.RunningAppProcessInfo()
        ActivityManager.getMyMemoryState(me)
        return PushPlugin.resumed && me.importance == ActivityManager.RunningAppProcessInfo.IMPORTANCE_FOREGROUND
    }

    private companion object {
        val KINDS = setOf("race", "factory", "market", "decisions")
    }
}

/** A tapped notification: notes which league and screen it was about, and opens the game (or brings it back). */
class PushOpenActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        PushSetup.prefs(this).edit()
            .putString("open_league", intent.getStringExtra("league") ?: "")
            .putString("open_link", intent.getStringExtra("link") ?: "")
            .putLong("open_at", System.currentTimeMillis())
            .commit()
        packageManager.getLaunchIntentForPackage(packageName)?.let { startActivity(it.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
        finish()
    }
}
