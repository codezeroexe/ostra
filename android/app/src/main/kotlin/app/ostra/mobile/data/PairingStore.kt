package app.ostra.mobile.data

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import app.ostra.core.Pairing
import app.ostra.core.SyncError
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * What is kept after pairing, encrypted with a key that never leaves this phone's keystore.
 * The Android stand-in for the iPhone's Keychain item (AfterFirstUnlockThisDeviceOnly).
 */
class PairingStore(context: Context) {
    private val prefs = context.getSharedPreferences("ostra.pairing", Context.MODE_PRIVATE)
    @Volatile private var cached: Pairing? = null

    fun load(): Pairing? {
        cached?.let { return it }
        val blob = prefs.getString(KEY, null) ?: return null
        return runCatching { Pairing.decode(decrypt(blob)) }.getOrNull()?.also { cached = it }
    }

    fun save(pairing: Pairing) {
        val ok = runCatching { prefs.edit().putString(KEY, encrypt(pairing.encode())).commit() }.getOrDefault(false)
        if (!ok) throw SyncError.Failed("Could not store the pairing.")
        cached = pairing
    }

    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build(),
        )
        return generator.generateKey()
    }

    private fun encrypt(text: String): String {
        val cipher = Cipher.getInstance(TRANSFORM).apply { init(Cipher.ENCRYPT_MODE, key()) }
        val sealed = cipher.iv + cipher.doFinal(text.encodeToByteArray())
        return Base64.encodeToString(sealed, Base64.NO_WRAP)
    }

    private fun decrypt(blob: String): String {
        val sealed = Base64.decode(blob, Base64.NO_WRAP)
        val cipher = Cipher.getInstance(TRANSFORM)
        cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, sealed, 0, IV))
        return cipher.doFinal(sealed, IV, sealed.size - IV).decodeToString()
    }

    private companion object {
        const val ALIAS = "app.ostra.mobile.pairing"
        const val KEY = "pairing"
        const val TRANSFORM = "AES/GCM/NoPadding"
        const val IV = 12
    }
}
