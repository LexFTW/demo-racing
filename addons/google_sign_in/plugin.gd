@tool
extends EditorPlugin

## Adds the Android plugins (bin/*.aar, built from android/): Google Sign-In, the app updater
## (installs newer versions of the game) and the phone notifications (Firebase), and their libraries, to Android exports. The export must use the Gradle build (Project → Install Android Build Template, and
## "Use Gradle Build" in the Android preset).

var _export_plugin: AndroidExportPlugin


func _enter_tree() -> void:
	_export_plugin = AndroidExportPlugin.new()
	add_export_plugin(_export_plugin)


func _exit_tree() -> void:
	remove_export_plugin(_export_plugin)
	_export_plugin = null


class AndroidExportPlugin extends EditorExportPlugin:
	const AAR := "google_sign_in/bin/GoogleSignIn-release.aar"

	func _get_name() -> String:
		return "GoogleSignIn"

	func _supports_platform(platform: EditorExportPlatform) -> bool:
		return platform is EditorExportPlatformAndroid

	func _get_android_libraries(_platform: EditorExportPlatform, _debug: bool) -> PackedStringArray:
		if not FileAccess.file_exists("res://addons/" + AAR):
			push_warning("Google Sign-In: falta addons/%s. Compílalo con addons/google_sign_in/android (ver README)." % AAR)
			return PackedStringArray()
		return PackedStringArray([AAR])

	func _get_android_dependencies(_platform: EditorExportPlatform, _debug: bool) -> PackedStringArray:
		return PackedStringArray([
			"androidx.credentials:credentials:1.3.0",
			"androidx.credentials:credentials-play-services-auth:1.3.0",
			"com.google.android.libraries.identity.googleid:googleid:1.1.1",
			"org.jetbrains.kotlinx:kotlinx-coroutines-android:1.8.1",
			"androidx.core:core:1.13.1",
			"com.google.firebase:firebase-messaging:24.1.0",
		])
