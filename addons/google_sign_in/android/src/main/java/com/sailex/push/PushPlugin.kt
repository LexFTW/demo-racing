package com.sailex.push

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import androidx.core.app.ActivityCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.content.ContextCompat
import com.google.firebase.messaging.FirebaseMessaging
import org.godotengine.godot.Godot
import org.godotengine.godot.plugin.GodotPlugin
import org.godotengine.godot.plugin.SignalInfo
import org.godotengine.godot.plugin.UsedByGodot

/**
 * Phone notifications (Firebase Cloud Messaging), for the game:
 *   configure(project, app, key, sender)  the server's Firebase project
 *   state()                               "granted", "denied" (only from the phone's settings) or "ask"
 *   askPermission()                       → permission_answered(granted)
 *   fetchToken()                          → token_ready(token) / token_failed(message)
 *   forgetToken()                         this phone gets no more, whoever sends them
 *   takeOpened()                          "league|link" of the notification that opened the game, once ("" if none)
 */
class PushPlugin(godot: Godot) : GodotPlugin(godot) {
    companion object {
        /** The game is on screen (PushService shows nothing then). */
        @Volatile var resumed = false
        private const val REQUEST = 7319
    }

    override fun getPluginName() = "PushNotifications"

    override fun getPluginSignals() = setOf(
        SignalInfo("permission_answered", Boolean::class.javaObjectType),
        SignalInfo("token_ready", String::class.java),
        SignalInfo("token_failed", String::class.java),
    )

    override fun onMainResume() { resumed = true }
    override fun onMainPause() { resumed = false }
    override fun onMainDestroy() { resumed = false }

    @UsedByGodot
    fun configure(projectId: String, appId: String, apiKey: String, senderId: String): Boolean {
        val context = activity ?: return false
        PushSetup.save(context, projectId, appId, apiKey, senderId)
        PushSetup.channels(context)
        return PushSetup.start(context)
    }

    @UsedByGodot
    fun state(): String {
        val activity = activity ?: return "denied"
        if (NotificationManagerCompat.from(activity).areNotificationsEnabled()) return "granted"
        if (Build.VERSION.SDK_INT < 33) return "denied"
        if (ContextCompat.checkSelfPermission(activity, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED) return "denied"
        // Android asks twice at most; after that, only from the settings.
        val asked = PushSetup.prefs(activity).getBoolean("asked", false)
        return if (!asked || ActivityCompat.shouldShowRequestPermissionRationale(activity, Manifest.permission.POST_NOTIFICATIONS)) "ask" else "denied"
    }

    @UsedByGodot
    fun askPermission() {
        val activity = activity ?: return
        if (Build.VERSION.SDK_INT < 33 || state() != "ask") { emitSignal("permission_answered", state() == "granted"); return }
        PushSetup.prefs(activity).edit().putBoolean("asked", true).apply()
        activity.runOnUiThread { ActivityCompat.requestPermissions(activity, arrayOf(Manifest.permission.POST_NOTIFICATIONS), REQUEST) }
    }

    override fun onMainRequestPermissionsResult(requestCode: Int, permissions: Array<out String>?, grantResults: IntArray?) {
        if (requestCode == REQUEST) emitSignal("permission_answered", grantResults?.firstOrNull() == PackageManager.PERMISSION_GRANTED)
    }

    @UsedByGodot
    fun openSettings() {
        val activity = activity ?: return
        val intent = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O)
            Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, activity.packageName)
        else Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, android.net.Uri.parse("package:" + activity.packageName))
        activity.startActivity(intent)
    }

    @UsedByGodot
    fun fetchToken() {
        val activity = activity ?: return
        if (!PushSetup.start(activity)) { emitSignal("token_failed", "Firebase sin configurar"); return }
        try {
            FirebaseMessaging.getInstance().token.addOnCompleteListener { task ->
                if (task.isSuccessful) emitSignal("token_ready", task.result ?: "")
                else emitSignal("token_failed", task.exception?.message ?: "Firebase no responde")
            }
        } catch (e: Exception) {
            emitSignal("token_failed", e.message ?: e.javaClass.simpleName)
        }
    }

    @UsedByGodot
    fun forgetToken() {
        val activity = activity ?: return
        NotificationManagerCompat.from(activity).cancelAll()
        if (PushSetup.start(activity)) try { FirebaseMessaging.getInstance().deleteToken() } catch (_: Exception) { }
    }

    @UsedByGodot
    fun takeOpened(): String {
        val prefs = PushSetup.prefs(activity ?: return "")
        val league = prefs.getString("open_league", null) ?: return ""
        val link = prefs.getString("open_link", "") ?: ""
        // (Tapped long ago, and the game never got to it.)
        val fresh = System.currentTimeMillis() - prefs.getLong("open_at", 0) < 5 * 60_000
        prefs.edit().remove("open_league").remove("open_link").remove("open_at").apply()
        return if (fresh && league.isNotEmpty()) "$league|$link" else ""
    }
}
