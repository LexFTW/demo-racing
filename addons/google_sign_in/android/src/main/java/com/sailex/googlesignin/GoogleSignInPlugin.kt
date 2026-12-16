package com.sailex.googlesignin

import androidx.credentials.CredentialManager
import androidx.credentials.CustomCredential
import androidx.credentials.GetCredentialRequest
import androidx.credentials.exceptions.GetCredentialCancellationException
import androidx.credentials.exceptions.GetCredentialException
import androidx.credentials.exceptions.NoCredentialException
import com.google.android.libraries.identity.googleid.GetGoogleIdOption
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import org.godotengine.godot.Godot
import org.godotengine.godot.plugin.GodotPlugin
import org.godotengine.godot.plugin.SignalInfo
import org.godotengine.godot.plugin.UsedByGodot

/**
 * The Android account picker ("Choose an account") for Google sign-in, through Credential Manager.
 * signIn(webClientId, hashedNonce) shows it and answers with one of two signals:
 *   sign_in_succeeded(idToken)  — a Google ID token for that client, to hand to Supabase
 *   sign_in_failed(code, message) — code: "cancelled", "no_account" or "error"
 */
class GoogleSignInPlugin(godot: Godot) : GodotPlugin(godot) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)

    override fun getPluginName() = "GoogleSignIn"

    override fun getPluginSignals() = setOf(
        SignalInfo("sign_in_succeeded", String::class.java),
        SignalInfo("sign_in_failed", String::class.java, String::class.java),
    )

    @UsedByGodot
    fun signIn(webClientId: String, hashedNonce: String) {
        val activity = activity ?: run { emitSignal("sign_in_failed", "error", "Sin actividad"); return }
        val manager = CredentialManager.create(activity)
        scope.launch {
            // First the bottom sheet with the accounts on the phone; if that finds none, the full
            // "Sign in with Google" dialog (which can also add an account).
            val sheet = GetGoogleIdOption.Builder()
                .setServerClientId(webClientId)
                .setFilterByAuthorizedAccounts(false)
                .setAutoSelectEnabled(false)
                .setNonce(hashedNonce)
                .build()
            val dialog = GetSignInWithGoogleOption.Builder(webClientId).setNonce(hashedNonce).build()
            try {
                val result = try {
                    manager.getCredential(activity, GetCredentialRequest.Builder().addCredentialOption(sheet).build())
                } catch (e: NoCredentialException) {
                    manager.getCredential(activity, GetCredentialRequest.Builder().addCredentialOption(dialog).build())
                }
                val credential = result.credential
                if (credential is CustomCredential && credential.type == GoogleIdTokenCredential.TYPE_GOOGLE_ID_TOKEN_CREDENTIAL) {
                    emitSignal("sign_in_succeeded", GoogleIdTokenCredential.createFrom(credential.data).idToken)
                } else {
                    emitSignal("sign_in_failed", "error", "Credencial inesperada")
                }
            } catch (e: GetCredentialCancellationException) {
                emitSignal("sign_in_failed", "cancelled", "Inicio de sesión cancelado")
            } catch (e: NoCredentialException) {
                emitSignal("sign_in_failed", "no_account", "No hay ninguna cuenta de Google en el móvil")
            } catch (e: GetCredentialException) {
                emitSignal("sign_in_failed", "error", e.message ?: e.type)
            } catch (e: Exception) {
                emitSignal("sign_in_failed", "error", e.message ?: e.javaClass.simpleName)
            }
        }
    }
}
