package com.sailex.push

import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.ContentProvider
import android.content.ContentValues
import android.content.Context
import android.content.SharedPreferences
import android.net.Uri
import android.os.Build
import android.util.Log
import com.google.firebase.FirebaseApp
import com.google.firebase.FirebaseOptions

/**
 * Firebase without google-services.json in the app: the game gets the project's identifiers from its server
 * (GET /push/config) and they are kept here, so that a notification finds Firebase ready even if the game
 * is closed (PushInitProvider runs at every start of the process).
 */
internal object PushSetup {
    const val TAG = "PushNotifications"

    fun prefs(context: Context): SharedPreferences = context.getSharedPreferences("push", Context.MODE_PRIVATE)

    fun save(context: Context, projectId: String, appId: String, apiKey: String, senderId: String) {
        prefs(context).edit().putString("project", projectId).putString("app", appId).putString("key", apiKey).putString("sender", senderId).apply()
    }

    /** True with Firebase ready for the project that is saved (false: none saved yet). */
    fun start(context: Context): Boolean {
        val p = prefs(context)
        val project = p.getString("project", null) ?: return false
        val app = p.getString("app", null) ?: return false
        val key = p.getString("key", null) ?: return false
        val running = FirebaseApp.getApps(context).firstOrNull { it.name == FirebaseApp.DEFAULT_APP_NAME }
        if (running != null) {
            if (running.options.applicationId == app && running.options.projectId == project) return true
            running.delete()   // the server moved to another project
        }
        return try {
            FirebaseApp.initializeApp(
                context.applicationContext,
                FirebaseOptions.Builder().setProjectId(project).setApplicationId(app).setApiKey(key).setGcmSenderId(p.getString("sender", "")).build(),
            )
            true
        } catch (e: Exception) {
            Log.w(TAG, "Firebase couldn't start", e)
            false
        }
    }

    /** One channel for each kind, so that the phone's settings can treat them apart. */
    fun channels(context: Context) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
        val manager = context.getSystemService(NotificationManager::class.java) ?: return
        fun add(id: String, name: String, text: String, importance: Int) =
            manager.createNotificationChannel(NotificationChannel(id, name, importance).apply { description = text })
        add("race", "Carreras", "El día de carrera y la sala previa", NotificationManager.IMPORTANCE_HIGH)
        add("factory", "Fábrica y sede", "Piezas terminadas y obras", NotificationManager.IMPORTANCE_DEFAULT)
        add("market", "Mercado y pilotos", "Subastas, ofertas y contratos", NotificationManager.IMPORTANCE_DEFAULT)
        add("decisions", "Decisiones y votaciones", "Mensajes por contestar, votaciones y novedades de la liga", NotificationManager.IMPORTANCE_DEFAULT)
    }
}

/** Not a provider of anything: Android creates it before everything else in the process. */
class PushInitProvider : ContentProvider() {
    override fun onCreate(): Boolean {
        context?.let { PushSetup.start(it) }
        return true
    }
    override fun query(uri: Uri, projection: Array<String>?, selection: String?, args: Array<String>?, order: String?): android.database.Cursor? = null
    override fun getType(uri: Uri): String? = null
    override fun insert(uri: Uri, values: ContentValues?): Uri? = null
    override fun delete(uri: Uri, selection: String?, args: Array<String>?) = 0
    override fun update(uri: Uri, values: ContentValues?, selection: String?, args: Array<String>?) = 0
}
