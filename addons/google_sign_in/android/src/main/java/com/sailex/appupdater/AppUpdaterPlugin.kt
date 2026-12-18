package com.sailex.appupdater

import android.app.DownloadManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.Settings
import androidx.core.content.FileProvider
import org.godotengine.godot.Dictionary
import org.godotengine.godot.Godot
import org.godotengine.godot.plugin.GodotPlugin
import org.godotengine.godot.plugin.UsedByGodot
import java.io.File

/**
 * Installs a newer version of the game over this one (it keeps the data: same package, same signature).
 *
 * The download goes through Android's DownloadManager, so it carries on with the game in the background or
 * the phone locked (with its progress in the notifications). When it's done the game opens the installer
 * (install / installDownload), at once if it is in front, or as soon as the player comes back to it.
 * Apps need the player's permission to install APKs (once): canInstall() tells, openInstallSettings() asks.
 */
class AppUpdaterPlugin(godot: Godot) : GodotPlugin(godot) {
    override fun getPluginName() = "AppUpdater"

    private fun manager(): DownloadManager? =
        activity?.getSystemService(Context.DOWNLOAD_SERVICE) as? DownloadManager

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

    /** Starts downloading the APK in the background; returns the download's id (-1 if it couldn't). */
    @UsedByGodot
    fun startDownload(url: String, fileName: String, title: String): Long {
        val activity = activity ?: return -1
        val manager = manager() ?: return -1
        // A previous file of the same name would make the manager pick another one.
        File(activity.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), fileName).delete()
        val request = DownloadManager.Request(Uri.parse(url))
            .setTitle(title)
            .setDescription("Actualización del juego")
            .setMimeType("application/vnd.android.package-archive")
            .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED)
            .setAllowedOverMetered(true)
            .setAllowedOverRoaming(true)
            .setDestinationInExternalFilesDir(activity, Environment.DIRECTORY_DOWNLOADS, fileName)
        return try { manager.enqueue(request) } catch (e: Exception) { -1 }
    }

    /**
     * Where a download stands: status ("pending", "running", "paused", "done", "failed", "unknown"),
     * bytes ("done") and total.
     */
    @UsedByGodot
    fun downloadStatus(id: Long): Dictionary {
        val result = Dictionary()
        result["status"] = "unknown"
        result["done"] = 0L
        result["total"] = 0L
        val manager = manager() ?: return result
        manager.query(DownloadManager.Query().setFilterById(id))?.use { c ->
            if (!c.moveToFirst()) return result
            val status = c.getInt(c.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS))
            result["status"] = when (status) {
                DownloadManager.STATUS_PENDING -> "pending"
                DownloadManager.STATUS_RUNNING -> "running"
                DownloadManager.STATUS_PAUSED -> "paused"
                DownloadManager.STATUS_SUCCESSFUL -> "done"
                DownloadManager.STATUS_FAILED -> "failed"
                else -> "unknown"
            }
            result["done"] = c.getLong(c.getColumnIndexOrThrow(DownloadManager.COLUMN_BYTES_DOWNLOADED_SO_FAR))
            result["total"] = c.getLong(c.getColumnIndexOrThrow(DownloadManager.COLUMN_TOTAL_SIZE_BYTES))
        }
        return result
    }

    @UsedByGodot
    fun cancelDownload(id: Long) {
        manager()?.remove(id)
    }

    /** Opens Android's installer on a finished download. */
    @UsedByGodot
    fun installDownload(id: Long, fileName: String): Boolean {
        val activity = activity ?: return false
        return install(File(activity.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), fileName).absolutePath)
    }

    /** Opens Android's installer on an APK (an absolute path inside the app's own files). */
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
