package com.sailex.appupdater

import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.core.content.FileProvider
import org.godotengine.godot.Godot
import org.godotengine.godot.plugin.GodotPlugin
import org.godotengine.godot.plugin.UsedByGodot
import java.io.File

/**
 * Installs a newer version of the game over this one (it keeps the data: same package, same signature).
 * The game downloads the APK into its own files (user://) and calls install(path); Android then asks the
 * player to confirm. Apps need the player's permission to install APKs (once): canInstall() tells, and
 * openInstallSettings() opens the screen to give it.
 */
class AppUpdaterPlugin(godot: Godot) : GodotPlugin(godot) {
    override fun getPluginName() = "AppUpdater"

    @UsedByGodot
    fun canInstall(): Boolean {
        val activity = activity ?: return false
        return Build.VERSION.SDK_INT < Build.VERSION_CODES.O || activity.packageManager.canRequestPackageInstalls()
    }

    @UsedByGodot
    fun openInstallSettings() {
        val activity = activity ?: return
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
        activity.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + activity.packageName)))
    }

    /** Opens Android's installer on the downloaded APK (an absolute path inside the app's files). */
    @UsedByGodot
    fun install(path: String): Boolean {
        val activity = activity ?: return false
        val file = File(path)
        if (!file.exists()) return false
        return try {
            val uri = FileProvider.getUriForFile(activity, activity.packageName + ".updater.fileprovider", file)
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, "application/vnd.android.package-archive")
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            }
            activity.startActivity(intent)
            true
        } catch (e: Exception) {
            false
        }
    }
}
