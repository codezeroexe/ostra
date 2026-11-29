package app.ostra.mobile.data

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import app.ostra.core.Pairing
import app.ostra.core.PairingCode
import app.ostra.core.Protocol
import app.ostra.core.SyncConnection
import app.ostra.core.SyncError
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager
import kotlin.coroutines.resume

/** HTTPS to the computer, trusting only the certificate from the QR code. */
object SyncClient {
    suspend fun pair(context: Context, code: PairingCode, password: String, deviceId: String, deviceName: String): Pairing =
        withContext(Dispatchers.IO) {
            val body = Protocol.pairBody(code, password, deviceId, deviceName)
            val http = pinned(code.certSha256)
            try {
                for (base in candidates(context, code.serverId, code.hosts, code.port)) {
                    val (status, data) = call(http, base, "v1/pair", body, null) ?: continue
                    val token = Protocol.pairResult(status, data)
                    return@withContext Pairing(code.serverId, code.hosts, code.port, code.certSha256, token)
                }
                throw SyncError.NotFound
            } finally {
                close(http)
            }
        }

    /**
     * The first address that answers at all. Any answer over the pinned connection counts, so a fault
     * in the snapshot never stops entries from being sent.
     * The probe is a snapshot fetch, so its body is handed back and need not be asked for twice.
     */
    suspend fun connect(context: Context, pairing: Pairing): Pair<SyncConnection, ByteArray?> =
        withContext(Dispatchers.IO) {
            val http = pinned(pairing.certSha256)
            for (base in candidates(context, pairing.serverId, pairing.hosts, pairing.port)) {
                val (status, data) = call(http, base, "v1/snapshot", null, pairing.token) ?: continue
                if (status == 401) { close(http); throw SyncError.Unpaired }
                return@withContext Connection(http, base, pairing.token) to (if (status == 200) data else null)
            }
            close(http)
            throw SyncError.NotFound
        }

    private class Connection(val http: OkHttpClient, val base: String, val token: String) : SyncConnection {
        override suspend fun send(entry: ByteArray): String? = withContext(Dispatchers.IO) {
            val (status, data) = execute(http, base, "v1/entries", entry, token)
            Protocol.sendResult(status, data)
        }

        override suspend fun snapshot(): ByteArray = withContext(Dispatchers.IO) {
            val (status, data) = execute(http, base, "v1/snapshot", null, token)
            Protocol.snapshotResult(status, data)
        }

        override fun close() = close(http)
    }

    private fun call(http: OkHttpClient, base: String, path: String, body: ByteArray?, token: String?): Pair<Int, ByteArray>? =
        try { execute(http, base, path, body, token) } catch (e: IOException) { null }

    private fun execute(http: OkHttpClient, base: String, path: String, body: ByteArray?, token: String?): Pair<Int, ByteArray> {
        val request = Request.Builder().url("$base/$path").apply {
            if (body != null) post(body.toRequestBody("application/json".toMediaType()))
            if (token != null) header("Authorization", "Bearer $token")
        }.build()
        return http.newCall(request).execute().use { it.code to (it.body?.bytes() ?: ByteArray(0)) }
    }

    private fun close(http: OkHttpClient) {
        http.dispatcher.executorService.shutdown()
        http.connectionPool.evictAll()
    }

    private fun pinned(sha256: String): OkHttpClient {
        val wanted = sha256.lowercase()
        val trust = object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = throw CertificateException()

            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                val leaf = chain.firstOrNull() ?: throw CertificateException("No certificate")
                val hash = MessageDigest.getInstance("SHA-256").digest(leaf.encoded).joinToString("") { "%02x".format(it) }
                if (hash != wanted) throw CertificateException("Not the paired computer")
            }

            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        }
        val ssl = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }
        return OkHttpClient.Builder()
            .sslSocketFactory(ssl.socketFactory, trust)
            // The pinned certificate is the computer's identity; its name never matches a home Wi-Fi address.
            .hostnameVerifier { _, _ -> true }
            .connectTimeout(8, TimeUnit.SECONDS)
            .callTimeout(8, TimeUnit.SECONDS)
            .build()
    }

    /** Addresses to try: the one network discovery finds, then the ones from the QR code. */
    private suspend fun candidates(context: Context, serverId: String, hosts: List<String>, port: Int): List<String> =
        listOfNotNull(Discovery.find(context, serverId)) + hosts.map { Protocol.url(it, port) }
}

/** One short look for `_ostra._tcp` with this server id, the Android twin of the iPhone's Bonjour browse. */
private object Discovery {
    @Suppress("DEPRECATION") // resolveService and host still work; their replacements need Android 14.
    suspend fun find(context: Context, serverId: String): String? = withTimeoutOrNull(3000) {
        suspendCancellableCoroutine { continuation ->
            val nsd = context.getSystemService(NsdManager::class.java)
            val found = ArrayDeque<NsdServiceInfo>()
            var resolving = false
            var finished = false
            lateinit var listener: NsdManager.DiscoveryListener

            // NSD calls back on one thread, so these flags need no lock.
            fun finish(url: String?) {
                if (finished) return
                finished = true
                runCatching { nsd.stopServiceDiscovery(listener) }
                if (continuation.isActive) continuation.resume(url)
            }

            fun next() {
                if (resolving || finished) return
                val info = found.removeFirstOrNull() ?: return
                resolving = true
                nsd.resolveService(info, object : NsdManager.ResolveListener {
                    override fun onResolveFailed(info: NsdServiceInfo, errorCode: Int) {
                        resolving = false
                        next()
                    }

                    override fun onServiceResolved(info: NsdServiceInfo) {
                        resolving = false
                        val id = info.attributes["id"]?.decodeToString()
                        val address = info.host?.hostAddress
                        if (id == serverId && address != null) {
                            val host = if (address.contains(":")) address else address.substringBefore('%')
                            finish(Protocol.url(host, info.port))
                        } else {
                            next()
                        }
                    }
                })
            }

            listener = object : NsdManager.DiscoveryListener {
                override fun onDiscoveryStarted(serviceType: String) {}
                override fun onDiscoveryStopped(serviceType: String) {}
                override fun onServiceLost(info: NsdServiceInfo) {}
                override fun onStopDiscoveryFailed(serviceType: String, errorCode: Int) {}
                override fun onStartDiscoveryFailed(serviceType: String, errorCode: Int) = finish(null)
                override fun onServiceFound(info: NsdServiceInfo) {
                    found.addLast(info)
                    next()
                }
            }
            continuation.invokeOnCancellation { runCatching { nsd.stopServiceDiscovery(listener) } }
            nsd.discoverServices("_ostra._tcp", NsdManager.PROTOCOL_DNS_SD, listener)
        }
    }
}
