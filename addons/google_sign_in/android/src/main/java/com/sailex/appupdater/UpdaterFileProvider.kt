package com.sailex.appupdater

import androidx.core.content.FileProvider

/** The updater's own FileProvider (Godot's library declares the plain one, with other paths). */
class UpdaterFileProvider : FileProvider()
